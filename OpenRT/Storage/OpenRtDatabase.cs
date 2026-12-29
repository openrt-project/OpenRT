using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace OpenRT.Storage
{
    /// <summary>
    /// The game's SQLite database (<see cref="DatabaseFileName"/>) in a data folder. Writable mode enables WAL,
    /// foreign keys, and schema migration; read-only mode opens an existing database read-only or falls
    /// back to an isolated shared in-memory database when none exists on disk, creating no files.
    /// </summary>
    public sealed class OpenRtDatabase : IDisposable
    {
        /// <summary>The version of tables that are still being worked on. It is never compared with another one.</summary>
        public const int DraftSchemaVersion = -1;

        /// <summary>
        /// The version of the tables in <see cref="DatabaseSchema.Current"/>: the UTC day they were settled on and a number for that
        /// day, written <c>YYYYMMDDNN</c>, or <see cref="DraftSchemaVersion"/> until then. SQLite keeps it as <c>user_version</c>.
        /// </summary>
        // The day is set last, just before the change to the tables is merged.
        public const int CurrentSchemaVersion = -1;

        public const string DatabaseFileName = "playdata.db";

        // The database of the builds from before versions were dates. It is only looked for, never opened, moved or deleted, so
        // that such a build finds it as it left it.
        private const string EarlierFileName = "openrt.db";

        private const int BusyTimeoutMs = 5000;

        private readonly DatabaseSchema schema;
        private readonly string connectionString;
        private readonly object writeLock = new();
        private SqliteConnection? keeperConnection;
        private int disposed;

        public string DatabasePath { get; }
        public bool IsWritable { get; }

        private OpenRtDatabase(string databasePath, string connectionString, bool isWritable, DatabaseSchema schema, SqliteConnection? keeperConnection = null)
        {
            this.schema = schema;
            DatabasePath = databasePath;
            this.connectionString = connectionString;
            IsWritable = isWritable;
            this.keeperConnection = keeperConnection;
        }

        public static string PathIn(string dataRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            return Path.Combine(dataRoot, DatabaseFileName);
        }

        /// <summary>
        /// Whether an earlier build kept its database in <paramref name="dataRoot"/>. A link counts wherever it leads.
        /// </summary>
        internal static bool HasEarlierDatabase(string dataRoot) => File.Exists(Path.Combine(dataRoot, EarlierFileName));

        public static OpenRtDatabase Open(string dataRoot, bool writable = true) => Open(dataRoot, writable, DatabaseSchema.Current);

        /// <summary>
        /// <see cref="Open(string, bool)"/> with the tables given, so that tests have an earlier version to upgrade.
        /// <paramref name="beforeTables"/> runs before the tables are made on the disk, so not where they are there already and
        /// not when the database is only read. It may take as long as a player needs to read a message: nothing is open meanwhile, and
        /// what lies in the folder afterwards is opened afresh.
        /// </summary>
        internal static OpenRtDatabase Open(string dataRoot, bool writable, DatabaseSchema schema, Action? beforeTables = null)
        {
            string dbPath = PathIn(dataRoot);
            if (writable)
            {
                string connStr = BuildFileConnectionString(dbPath, SqliteOpenMode.ReadWriteCreate);
                var db = new OpenRtDatabase(dbPath, connStr, isWritable: true, schema);
                try
                {
                    db.InitializeWritable(beforeTables);
                    return db;
                }
                catch
                {
                    db.Dispose();
                    throw;
                }
            }

            if (File.Exists(dbPath))
            {
                string connStr = BuildFileConnectionString(dbPath, SqliteOpenMode.ReadOnly);
                var db = new OpenRtDatabase(dbPath, connStr, isWritable: false, schema);
                try
                {
                    using var probe = db.CreateConnection();
                    int version = ReadSchemaVersion(probe, null);
                    StoredDatabase stored = schema.Judge(version);
                    if (stored == StoredDatabase.Unknown)
                        throw Unsupported(version, schema);
                    if (stored == StoredDatabase.Current)
                        return db;
                }
                catch
                {
                    db.Dispose();
                    throw;
                }
                db.Dispose();
            }

            // Keeping one connection open anchors the named shared in-memory DB until Dispose() without touching disk.
            string memoryUri = $"file:openrt_ro_{Guid.NewGuid():N}?mode=memory&cache=shared";
            string memoryConnStr = BuildInMemoryConnectionString(memoryUri);
            var keeper = new SqliteConnection(memoryConnStr);
            try
            {
                keeper.Open();
                ExecuteSql(keeper, null, $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA foreign_keys=ON;");
                MigrateSchema(keeper, schema);
                ExecuteSql(keeper, null, "PRAGMA query_only=ON;");
                return new OpenRtDatabase(dbPath, memoryConnStr, isWritable: false, schema, keeper);
            }
            catch
            {
                keeper.Dispose();
                throw;
            }
        }

        public SqliteConnection CreateConnection()
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            var connection = new SqliteConnection(connectionString);
            try
            {
                connection.Open();
                ApplyConnectionPragmas(connection);
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }


        public void ExecuteWriteTransaction(Action<SqliteConnection, SqliteTransaction> work)
        {
            ArgumentNullException.ThrowIfNull(work);
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            if (!IsWritable)
                throw new InvalidOperationException("ERR_DB_READ_ONLY: database is opened read-only; writes are not permitted.");

            lock (writeLock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                using var connection = CreateConnection();
                using var transaction = connection.BeginTransaction(deferred: false);
                try
                {
                    work(connection, transaction);
                    transaction.Commit();
                }
                catch
                {
                    RollbackQuietly(transaction);
                    throw;
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            lock (writeLock)
            {
                keeperConnection?.Dispose();
                keeperConnection = null;
            }
        }

        private void InitializeWritable(Action? beforeTables)
        {
            var deadline = Environment.TickCount64 + BusyTimeoutMs;
            int attempt = 0;
            while (true)
            {
                // In every round, because the folder can go while beforeTables runs.
                Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
                var connection = new SqliteConnection(connectionString);
                try
                {
                    connection.Open();
                    ExecuteSql(connection, null, $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA foreign_keys=ON;");
                    int version = ReadSchemaVersion(connection, null);
                    if (version != schema.Version)
                    {
                        // Asked of what is in the file: a start that ended early can leave an empty or half-written one.
                        if (beforeTables != null && schema.Judge(version) == StoredDatabase.Nothing)
                        {
                            // A connection left open would go on with a file that was deleted or replaced meanwhile, and SQLite
                            // would delete the log of a database put in its place.
                            connection.Dispose();
                            beforeTables();
                            // The next round does not say it again, and has as long as the first.
                            beforeTables = null;
                            deadline = Environment.TickCount64 + BusyTimeoutMs;
                            continue;
                        }
                        MigrateSchema(connection, schema, BackUpBeforeUpgrade);
                    }
                    // Set after the upgrade, so that nothing in an older database changes before its copy is made.
                    ExecuteSql(connection, null, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
                    // A connection joins the write-ahead log with its first read after that. Only one that has joined
                    // keeps the log in place when another connection closes.
                    ReadSchemaVersion(connection, null);

                    // Keeping one idle connection open prevents Pooling=false from checkpointing and
                    // unlinking -wal/-shm on every batch commit until Dispose() closes the last handle.
                    keeperConnection = connection;
                    return;
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && Environment.TickCount64 < deadline)
                {
                    // Closing the connection drops any SHARED lock that triggered SQLite's immediate
                    // lock-upgrade deadlock return during a simultaneous first-open WAL transition.
                    connection.Dispose();
                    attempt++;
                    Thread.Sleep(Math.Min(25, attempt * 2));
                }
                catch
                {
                    connection.Dispose();
                    throw;
                }
            }
        }

        /// <summary>Where the copy of a database goes before it is brought to <paramref name="version"/>.</summary>
        internal static string BackupPathOf(string databasePath, int version) =>
            string.Create(CultureInfo.InvariantCulture, $"{databasePath}.before-schema-{version}.bak");

        // Copies a database of an older schema before anything in it changes; the copy of an earlier upgrade is kept
        // beside it, and no more than that one. The copy is made under another name and renamed when it is whole, so that
        // a copy cut short is never taken for one. A copy that fails SQLite's check goes beside a good one, never in its
        // place. The caller holds the database's write lock, so no other start makes a copy meanwhile and a partial one
        // found here belongs to a start that has ended. The upgrade goes on without a copy that cannot be made: it is one
        // transaction, and the replay files can rebuild the plays. A locked database (SQLite 5 and 6) is not such a
        // failure; opening tries again.
        private void BackUpBeforeUpgrade()
        {
            string backup = BackupPathOf(DatabasePath, schema.Version);
            RemovePartialCopies(backup);
            string partial = $"{backup}.{Guid.NewGuid():N}.partial";
            try
            {
                bool sound;
                // SQLite copies nothing from a connection with an open write transaction, so another one reads.
                using (var source = CreateConnection())
                using (var copy = new SqliteConnection(BuildFileConnectionString(partial, SqliteOpenMode.ReadWriteCreate)))
                {
                    copy.Open();
                    source.BackupDatabase(copy);
                    // Reading the whole copy pays only where it could take the place of another.
                    sound = !File.Exists(backup) || IsSoundCopy(copy);
                }
                if (File.Exists(backup))
                {
                    if (!sound && IsSoundCopy(backup))
                    {
                        // Only the new copy holds what was saved since the good one, so it is kept as well.
                        Console.WriteLine($"[WARN] ERR_DB_BACKUP_KEPT: {backup}: the database fails SQLite's check, so this copy stays and the new one goes beside it");
                        FileReplacement.Move(partial, backup + ".old", overwrite: true);
                        return;
                    }
                    FileReplacement.Move(backup, backup + ".old", overwrite: true);
                }
                FileReplacement.Move(partial, backup, overwrite: false);
            }
            // Not an "or" pattern: a filter beside a finally must not use one (docs/testing.md).
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                || (ex is SqliteException sqlite && sqlite.SqliteErrorCode != 5 && sqlite.SqliteErrorCode != 6))
            {
                Console.WriteLine($"[WARN] ERR_DB_BACKUP_FAILED: {backup}: {ex.Message}");
            }
            finally
            {
                DeleteCopy(partial);
            }
        }

        private bool IsSoundCopy(string path)
        {
            using var connection = new SqliteConnection(BuildFileConnectionString(path, SqliteOpenMode.ReadWrite));
            try
            {
                connection.Open();
            }
            catch (SqliteException)
            {
                return false;
            }
            return IsSoundCopy(connection);
        }

        // Whether it is a database of an older schema that passes SQLite's quick check.
        private bool IsSoundCopy(SqliteConnection connection)
        {
            try
            {
                if (schema.Judge(ReadSchemaVersion(connection, null)) != StoredDatabase.Upgradable)
                    return false;
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA quick_check(1);";
                return command.ExecuteScalar() is "ok";
            }
            catch (SqliteException)
            {
                return false;
            }
        }

        // A copy that a power loss or a killed game cut short, and the journal beside it.
        private static void RemovePartialCopies(string backup)
        {
            string[] left;
            try
            {
                left = Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(backup))!, Path.GetFileName(backup) + ".*.partial*");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_DB_BACKUP_CLEANUP_FAILED: {backup}: {ex.Message}");
                return;
            }
            foreach (string file in left)
                DeleteCopy(file);
        }

        private static void DeleteCopy(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_DB_BACKUP_CLEANUP_FAILED: {path}: {ex.Message}");
            }
        }

        // The write lock held here lets one start at a time deal with an older database. beforeUpgrade runs under it, so
        // nothing changes the database between that call and the upgrade.
        private static void MigrateSchema(SqliteConnection connection, DatabaseSchema schema, Action? beforeUpgrade = null)
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            try
            {
                int version = ReadSchemaVersion(connection, transaction);
                switch (schema.Judge(version))
                {
                    case StoredDatabase.Current:
                        break;
                    case StoredDatabase.Nothing:
                        ExecuteSql(connection, transaction, schema.Tables);
                        break;
                    case StoredDatabase.Upgradable:
                        beforeUpgrade?.Invoke();
                        foreach (string step in schema.StepsFrom(version))
                            ExecuteSql(connection, transaction, step);
                        break;
                    case StoredDatabase.Outdated:
                        throw new InvalidOperationException(
                            $"ERR_DB_SCHEMA_VERSION_OUTDATED: nothing brings schema version {version} to {schema.Version}");
                    default:
                        throw Unsupported(version, schema);
                }

                // Some languages have a minus sign of their own, which SQLite reads as 0.
                if (version != schema.Version)
                    ExecuteSql(connection, transaction, string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {schema.Version};"));

                transaction.Commit();
            }
            catch
            {
                RollbackQuietly(transaction);
                throw;
            }
        }

        private static InvalidOperationException Unsupported(int version, DatabaseSchema schema) =>
            new($"ERR_DB_SCHEMA_VERSION_UNSUPPORTED: schema version {version} is not known to a game with version {schema.Version}");

        private void ApplyConnectionPragmas(SqliteConnection connection)
        {
            string pragmas = IsWritable
                ? $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;"
                : $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA foreign_keys=ON; PRAGMA query_only=ON;";
            ExecuteSql(connection, null, pragmas);
        }

        private static string BuildFileConnectionString(string path, SqliteOpenMode mode) =>
            new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = mode,
                Pooling = false
            }.ConnectionString;

        private static string BuildInMemoryConnectionString(string uri) =>
            new SqliteConnectionStringBuilder
            {
                DataSource = uri,
                Pooling = false
            }.ConnectionString;

        private static int ReadSchemaVersion(SqliteConnection connection, SqliteTransaction? transaction)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "PRAGMA user_version;";
            object? raw = command.ExecuteScalar();
            return raw is null or DBNull ? 0 : Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }

        private static void ExecuteSql(SqliteConnection connection, SqliteTransaction? transaction, string sql)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static void RollbackQuietly(SqliteTransaction transaction)
        {
            try
            {
                transaction.Rollback();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] ERR_DB_ROLLBACK_FAILED: {ex.Message}");
            }
        }
    }
}
