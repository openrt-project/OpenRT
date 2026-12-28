using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace OpenRT.Storage
{
    /// <summary>
    /// The game's SQLite database (<c>openrt.db</c>) in a data folder. Writable mode enables WAL,
    /// foreign keys, and schema migration; read-only mode opens an existing database read-only or falls
    /// back to an isolated shared in-memory database when none exists on disk, creating no files.
    /// </summary>
    public sealed class OpenRtDatabase : IDisposable
    {
        // The step that keeps every song in the database. Its number is named once, so that it can move when another step
        // of the database is released before it.
        private const int SongLibrarySchemaVersion = 6;

        // The step that gives the columns of Rhythm Judge their names, numbered once for the same reason.
        private const int RhythmJudgeSchemaVersion = 7;

        // The step that keeps the two halves of a lane layout, of a chart and of a play.
        private const int LaneHalvesSchemaVersion = 8;

        public const int CurrentSchemaVersion = LaneHalvesSchemaVersion;
        public const string DatabaseFileName = "openrt.db";
        private const int BusyTimeoutMs = 5000;

        // chart_ratings keys rows by (rating_key, rate, mode, key_count, calc_id) and omits a foreign key to charts so
        // cached ratings survive map_sets/charts rebuilds and keep Typing and VSRG calculators partitioned.
        private const string SchemaV1Sql = """
            CREATE TABLE IF NOT EXISTS map_sets (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                set_key TEXT NOT NULL,
                source_path TEXT NOT NULL UNIQUE,
                source_kind INTEGER NOT NULL DEFAULT 0,
                is_archive INTEGER NOT NULL,
                file_length INTEGER NOT NULL,
                write_ticks INTEGER NOT NULL,
                converted_ortm_path TEXT,
                converted_length INTEGER,
                converted_write_ticks INTEGER,
                mapset_id TEXT NOT NULL DEFAULT '',
                song_name TEXT NOT NULL DEFAULT '',
                title_romanized TEXT NOT NULL DEFAULT '',
                artist_name TEXT NOT NULL DEFAULT '',
                artist_romanized TEXT NOT NULL DEFAULT '',
                mapper TEXT NOT NULL DEFAULT '',
                source TEXT NOT NULL DEFAULT '',
                description TEXT NOT NULL DEFAULT '',
                tags TEXT NOT NULL DEFAULT '',
                language TEXT NOT NULL DEFAULT '',
                is_explicit INTEGER NOT NULL DEFAULT 0,
                bpm REAL NOT NULL DEFAULT 120.0,
                offset_ticks INTEGER NOT NULL DEFAULT 0,
                preview_time_ticks INTEGER NOT NULL DEFAULT 0,
                audio_file TEXT NOT NULL DEFAULT '',
                video_file TEXT,
                video_start_ticks INTEGER,
                has_custom_hitsounds INTEGER NOT NULL DEFAULT 0,
                has_storyboard INTEGER NOT NULL DEFAULT 0,
                audio_entry_name TEXT,
                background_entry_name TEXT,
                background_files_json TEXT NOT NULL DEFAULT '[]',
                timing_points_json TEXT NOT NULL DEFAULT '[]',
                date_added_ticks INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_map_sets_set_key ON map_sets(set_key);

            CREATE TABLE IF NOT EXISTS charts (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                map_set_id INTEGER NOT NULL REFERENCES map_sets(id) ON DELETE CASCADE,
                chart_hash TEXT NOT NULL DEFAULT '',
                sort_order INTEGER NOT NULL DEFAULT 0,
                diff_id TEXT NOT NULL DEFAULT '',
                entry_name TEXT NOT NULL DEFAULT '',
                name TEXT NOT NULL DEFAULT '',
                overall_difficulty REAL NOT NULL,
                star_rating REAL NOT NULL DEFAULT 1.0,
                star_rating_nc REAL,
                star_rating_ht REAL,
                bg_file TEXT,
                background_entry_name TEXT,
                custom_keys_enabled INTEGER NOT NULL DEFAULT 0,
                number_row_enabled INTEGER NOT NULL DEFAULT 0,
                spacebar_enabled INTEGER NOT NULL DEFAULT 0,
                note_count INTEGER NOT NULL DEFAULT 0,
                tap_count INTEGER NOT NULL DEFAULT 0,
                hold_count INTEGER NOT NULL DEFAULT 0,
                catch_count INTEGER NOT NULL DEFAULT 0,
                mine_count INTEGER NOT NULL DEFAULT 0,
                typing_section_count INTEGER NOT NULL DEFAULT 0,
                length_ticks INTEGER NOT NULL DEFAULT 0,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                scratch_mask INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_charts_hash ON charts(chart_hash);
            CREATE INDEX IF NOT EXISTS idx_charts_map_set ON charts(map_set_id);
            CREATE INDEX IF NOT EXISTS idx_charts_mode_keys ON charts(mode, key_count, scratch_mask);


            CREATE TABLE IF NOT EXISTS chart_ratings (
                rating_key TEXT NOT NULL,
                chart_hash TEXT NOT NULL DEFAULT '',
                rate REAL NOT NULL,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                calc_id TEXT NOT NULL DEFAULT 'typing',
                calc_version TEXT NOT NULL DEFAULT '',
                file_length INTEGER NOT NULL DEFAULT 0,
                write_ticks INTEGER NOT NULL DEFAULT 0,
                model_fingerprint TEXT NOT NULL,
                official_version TEXT NOT NULL,
                rr REAL,
                rr_status INTEGER NOT NULL,
                sr REAL,
                failed INTEGER NOT NULL DEFAULT 0,
                updated_utc TEXT NOT NULL,
                PRIMARY KEY (rating_key, rate, mode, key_count, calc_id)
            );
            CREATE INDEX IF NOT EXISTS idx_chart_ratings_hash ON chart_ratings(chart_hash, rate);

            CREATE TABLE IF NOT EXISTS plays (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                replay_path TEXT NOT NULL UNIQUE,
                replay_sha256 TEXT NOT NULL DEFAULT '',
                file_length INTEGER NOT NULL DEFAULT 0,
                write_ticks INTEGER NOT NULL DEFAULT 0,
                chart_hash TEXT NOT NULL,
                online_map_id TEXT,
                online_chart_id TEXT,
                chart_name TEXT,
                player TEXT,
                played_at_utc TEXT NOT NULL,
                game_version TEXT NOT NULL DEFAULT '',
                origin INTEGER NOT NULL DEFAULT 0,
                ruleset INTEGER NOT NULL DEFAULT 0,
                rules_version INTEGER NOT NULL DEFAULT 1,
                score INTEGER NOT NULL,
                accuracy REAL NOT NULL,
                accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                max_combo INTEGER NOT NULL,
                grade TEXT NOT NULL,
                marvelous INTEGER NOT NULL,
                perfect INTEGER NOT NULL,
                great INTEGER NOT NULL,
                good INTEGER NOT NULL,
                bad INTEGER NOT NULL,
                miss INTEGER NOT NULL,
                judge_level INTEGER,
                overall_difficulty REAL NOT NULL,
                od_override REAL,
                playback_rate REAL NOT NULL DEFAULT 1.0,
                rate_permille INTEGER NOT NULL DEFAULT 1000,
                mods TEXT NOT NULL DEFAULT '',
                audio_offset_ms INTEGER NOT NULL DEFAULT 0,
                visual_offset_ms INTEGER NOT NULL DEFAULT 0,
                release_offset_ms INTEGER NOT NULL DEFAULT 0,
                storyboard_visuals INTEGER,
                rhythm_score REAL,
                pp REAL,
                mean_error_ms REAL,
                unstable_rate REAL,
                j4_score INTEGER NOT NULL DEFAULT 0,
                j4_accuracy REAL NOT NULL,
                j4_accuracy_e5 INTEGER NOT NULL DEFAULT 0,
                j4_grade TEXT NOT NULL DEFAULT '',
                j4_marvelous INTEGER NOT NULL,
                j4_perfect INTEGER NOT NULL,
                j4_great INTEGER NOT NULL,
                j4_good INTEGER NOT NULL,
                j4_bad INTEGER NOT NULL,
                j4_miss INTEGER NOT NULL,
                mode INTEGER NOT NULL DEFAULT 0,
                key_count INTEGER NOT NULL DEFAULT 41,
                scratch_mask INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_plays_chart_score ON plays(chart_hash, score DESC);
            CREATE INDEX IF NOT EXISTS idx_plays_chart_ruleset_keys_score ON plays(chart_hash, ruleset, key_count, score DESC);
            CREATE INDEX IF NOT EXISTS idx_plays_chart_j4 ON plays(chart_hash, j4_score DESC, j4_accuracy_e5 DESC);
            CREATE INDEX IF NOT EXISTS idx_plays_chart_j4_acc ON plays(chart_hash, j4_accuracy_e5 DESC, j4_miss ASC, j4_score DESC);
            CREATE INDEX IF NOT EXISTS idx_plays_chart_std_rank ON plays(
                chart_hash,
                (CASE WHEN j4_grade != '' THEN j4_accuracy_e5 ELSE accuracy_e5 END) DESC,
                (CASE WHEN j4_grade != '' THEN j4_miss ELSE miss END) ASC,
                (CASE WHEN j4_grade != '' THEN j4_score ELSE score END) DESC,
                score DESC,
                played_at_utc DESC
            );
            """;

        // Songs are keyed by BeatmapSet.SetKey, never by map_sets.id, which a re-import replaces, and for the same reason no
        // foreign key ties these rows to map_sets. Sets from external folders have no map_sets row at all. The title and artist
        // find a song again after its file or folder is renamed.
        private const string SchemaV4Sql = """
            CREATE TABLE IF NOT EXISTS song_state (
                song_key TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL DEFAULT '',
                artist TEXT NOT NULL DEFAULT '',
                liked_at_utc TEXT,
                listen_count INTEGER NOT NULL DEFAULT 0,
                last_listened_utc TEXT
            );

            CREATE TABLE IF NOT EXISTS music_queue (
                position INTEGER NOT NULL PRIMARY KEY,
                song_key TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS music_state (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                current_song_key TEXT,
                position_ms REAL NOT NULL DEFAULT 0,
                shuffle INTEGER NOT NULL DEFAULT 0,
                repeat_mode INTEGER NOT NULL DEFAULT 0,
                speed REAL NOT NULL DEFAULT 1.0
            );
            """;

        // The J4 columns become the R7 ones. Their numbers stay until each play is judged at R7; an empty p7_grade says
        // that they are not one, and p7_version 0 puts the play in line.
        private const string SchemaV5Sql = """
            DROP INDEX IF EXISTS idx_plays_chart_j4;
            DROP INDEX IF EXISTS idx_plays_chart_j4_acc;
            DROP INDEX IF EXISTS idx_plays_chart_std_rank;

            ALTER TABLE plays RENAME COLUMN j4_score TO p7_score;
            ALTER TABLE plays RENAME COLUMN j4_accuracy TO p7_accuracy;
            ALTER TABLE plays RENAME COLUMN j4_accuracy_e5 TO p7_accuracy_e5;
            ALTER TABLE plays RENAME COLUMN j4_grade TO p7_grade;
            ALTER TABLE plays RENAME COLUMN j4_marvelous TO p7_marvelous;
            ALTER TABLE plays RENAME COLUMN j4_perfect TO p7_perfect;
            ALTER TABLE plays RENAME COLUMN j4_great TO p7_great;
            ALTER TABLE plays RENAME COLUMN j4_good TO p7_good;
            ALTER TABLE plays RENAME COLUMN j4_bad TO p7_bad;
            ALTER TABLE plays RENAME COLUMN j4_miss TO p7_miss;
            ALTER TABLE plays ADD COLUMN p7_version INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE plays ADD COLUMN pulse_level INTEGER;
            UPDATE plays SET p7_grade = '';

            CREATE INDEX idx_plays_chart_p7 ON plays(chart_hash, p7_score DESC, p7_accuracy_e5 DESC);
            CREATE INDEX idx_plays_chart_p7_acc ON plays(chart_hash, p7_accuracy_e5 DESC, p7_miss ASC, p7_score DESC);
            CREATE INDEX idx_plays_chart_std_rank ON plays(
                chart_hash,
                (CASE WHEN p7_grade != '' THEN p7_accuracy_e5 ELSE accuracy_e5 END) DESC,
                (CASE WHEN p7_grade != '' THEN p7_miss ELSE miss END) ASC,
                (CASE WHEN p7_grade != '' THEN p7_score ELSE score END) DESC,
                score DESC,
                played_at_utc DESC
            );
            """;

        // Version 5 names the columns of the result at R7 and of the level of a play after Pulse, the former name of Rhythm
        // Judge; this step gives them their names. SQLite writes the new names into idx_plays_chart_std_rank, and the two
        // indexes named after the columns are made again.
        private const string SchemaV7Sql = """
            DROP INDEX IF EXISTS idx_plays_chart_p7;
            DROP INDEX IF EXISTS idx_plays_chart_p7_acc;

            ALTER TABLE plays RENAME COLUMN p7_score TO r7_score;
            ALTER TABLE plays RENAME COLUMN p7_accuracy TO r7_accuracy;
            ALTER TABLE plays RENAME COLUMN p7_accuracy_e5 TO r7_accuracy_e5;
            ALTER TABLE plays RENAME COLUMN p7_grade TO r7_grade;
            ALTER TABLE plays RENAME COLUMN p7_marvelous TO r7_marvelous;
            ALTER TABLE plays RENAME COLUMN p7_perfect TO r7_perfect;
            ALTER TABLE plays RENAME COLUMN p7_great TO r7_great;
            ALTER TABLE plays RENAME COLUMN p7_good TO r7_good;
            ALTER TABLE plays RENAME COLUMN p7_bad TO r7_bad;
            ALTER TABLE plays RENAME COLUMN p7_miss TO r7_miss;
            ALTER TABLE plays RENAME COLUMN p7_version TO r7_version;
            ALTER TABLE plays RENAME COLUMN pulse_level TO rhythm_judge_level;

            CREATE INDEX idx_plays_chart_r7 ON plays(chart_hash, r7_score DESC, r7_accuracy_e5 DESC);
            CREATE INDEX idx_plays_chart_r7_acc ON plays(chart_hash, r7_accuracy_e5 DESC, r7_miss ASC, r7_score DESC);
            """;

        private readonly string connectionString;
        private readonly object writeLock = new();
        private SqliteConnection? keeperConnection;
        private int disposed;

        public string DatabasePath { get; }
        public bool IsWritable { get; }

        private OpenRtDatabase(string databasePath, string connectionString, bool isWritable, SqliteConnection? keeperConnection)
        {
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


        public static OpenRtDatabase Open(string dataRoot, bool writable = true)
        {
            string dbPath = PathIn(dataRoot);
            if (writable)
            {
                Directory.CreateDirectory(dataRoot);
                string connStr = BuildFileConnectionString(dbPath, SqliteOpenMode.ReadWriteCreate);
                var db = new OpenRtDatabase(dbPath, connStr, isWritable: true, keeperConnection: null);
                try
                {
                    db.InitializeWritable();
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
                var db = new OpenRtDatabase(dbPath, connStr, isWritable: false, keeperConnection: null);
                try
                {
                    using var probe = db.CreateConnection();
                    int version = ReadSchemaVersion(probe, null);
                    if (version < 0 || version > CurrentSchemaVersion)
                    {
                        throw new InvalidOperationException(
                            $"ERR_DB_SCHEMA_VERSION_UNSUPPORTED: schema version {version} is newer than supported version {CurrentSchemaVersion}");
                    }
                    if (version == CurrentSchemaVersion)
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
                MigrateSchema(keeper);
                ExecuteSql(keeper, null, "PRAGMA query_only=ON;");
                return new OpenRtDatabase(dbPath, memoryConnStr, isWritable: false, keeperConnection: keeper);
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

        private void InitializeWritable()
        {
            var deadline = Environment.TickCount64 + BusyTimeoutMs;
            int attempt = 0;
            while (true)
            {
                var connection = new SqliteConnection(connectionString);
                try
                {
                    connection.Open();
                    ExecuteSql(connection, null, $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA foreign_keys=ON;");
                    if (ReadSchemaVersion(connection, null) != CurrentSchemaVersion)
                        MigrateSchema(connection, BackUpBeforeUpgrade);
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


        /// <summary>Where the copy of a database goes before it is brought to the current schema.</summary>
        public static string BackupPathOf(string databasePath) => $"{databasePath}.before-schema-{CurrentSchemaVersion}.bak";

        // Copies a database of an older schema before anything in it changes; the copy of an earlier upgrade is kept
        // beside it, and no more than that one. The copy is made under another name and renamed when it is whole, so that
        // a copy cut short is never taken for one. A copy that fails SQLite's check goes beside a good one, never in its
        // place. The caller holds the database's write lock, so no other start makes a copy meanwhile and a partial one
        // found here belongs to a start that has ended. The upgrade goes on without a copy that cannot be made: it is one
        // transaction, and the replay files can rebuild the plays. A locked database (SQLite 5 and 6) is not such a
        // failure; opening tries again.
        private void BackUpBeforeUpgrade()
        {
            string backup = BackupPathOf(DatabasePath);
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

        private static bool IsSoundCopy(string path)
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
        private static bool IsSoundCopy(SqliteConnection connection)
        {
            try
            {
                int version = ReadSchemaVersion(connection, null);
                if (version < 1 || version >= CurrentSchemaVersion)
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
        private static void MigrateSchema(SqliteConnection connection, Action? beforeUpgrade = null)
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            try
            {
                int version = ReadSchemaVersion(connection, transaction);
                if (version < 0 || version > CurrentSchemaVersion)
                {
                    throw new InvalidOperationException(
                        $"ERR_DB_SCHEMA_VERSION_UNSUPPORTED: schema version {version} is newer than supported version {CurrentSchemaVersion}");
                }

                if (version >= 1 && version < CurrentSchemaVersion)
                    beforeUpgrade?.Invoke();

                if (version < 1)
                {
                    ExecuteSql(connection, transaction, SchemaV1Sql);
                }

                if (version < 2 && version >= 1)
                {
                    ExecuteSql(connection, transaction, "UPDATE plays SET write_ticks = 0;");
                    ExecuteSql(connection, transaction, "CREATE INDEX IF NOT EXISTS idx_plays_chart_j4_acc ON plays(chart_hash, j4_accuracy_e5 DESC, j4_miss ASC, j4_score DESC);");
                    ExecuteSql(connection, transaction, """
                        CREATE INDEX IF NOT EXISTS idx_plays_chart_std_rank ON plays(
                            chart_hash,
                            (CASE WHEN j4_grade != '' THEN j4_accuracy_e5 ELSE accuracy_e5 END) DESC,
                            (CASE WHEN j4_grade != '' THEN j4_miss ELSE miss END) ASC,
                            (CASE WHEN j4_grade != '' THEN j4_score ELSE score END) DESC,
                            score DESC,
                            played_at_utc DESC
                        );
                        """);
                }

                if (version < 3 && version >= 1)
                {
                    MigrateToV3(connection, transaction);
                }

                // New and old files run the same statements, so both end up with the same tables.
                if (version < 4)
                {
                    ExecuteSql(connection, transaction, SchemaV4Sql);
                }

                if (version < 5)
                {
                    ExecuteSql(connection, transaction, SchemaV5Sql);
                }

                if (version < SongLibrarySchemaVersion)
                {
                    AddSongLibraryColumns(connection, transaction);
                }

                if (version < RhythmJudgeSchemaVersion)
                {
                    ExecuteSql(connection, transaction, SchemaV7Sql);
                }

                if (version < LaneHalvesSchemaVersion)
                {
                    AddColumnIfMissing(connection, transaction, "charts", "two_halves", "INTEGER NOT NULL DEFAULT 0");
                    // 1 or 2 halves of the layout a play was played in; 0 where a play does not say.
                    AddColumnIfMissing(connection, transaction, "plays", "halves", "INTEGER NOT NULL DEFAULT 0");
                }

                if (version < CurrentSchemaVersion)
                {
                    ExecuteSql(connection, transaction, $"PRAGMA user_version = {CurrentSchemaVersion};");
                }

                transaction.Commit();
            }
            catch
            {
                RollbackQuietly(transaction);
                throw;
            }
        }

        // Columns only: map_sets is never rebuilt, because foreign keys are on and dropping it would empty charts. The
        // defaults describe the rows already there, which are all archives that were present when they were written.
        private static void AddSongLibraryColumns(SqliteConnection connection, SqliteTransaction transaction)
        {
            AddColumnIfMissing(connection, transaction, "map_sets", "state", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, transaction, "map_sets", "stamp", "TEXT NOT NULL DEFAULT ''");
            AddColumnIfMissing(connection, transaction, "map_sets", "read_by", "TEXT NOT NULL DEFAULT ''");
            AddColumnIfMissing(connection, transaction, "map_sets", "audio_is_key_sound", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, transaction, "map_sets", "video_entry_name", "TEXT");
            AddColumnIfMissing(connection, transaction, "charts", "earlier_chart_hash", "TEXT NOT NULL DEFAULT ''");
        }

        private static void MigrateToV3(SqliteConnection connection, SqliteTransaction transaction)
        {
            AddColumnIfMissing(connection, transaction, "charts", "mode", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, transaction, "charts", "key_count", "INTEGER NOT NULL DEFAULT 41");
            AddColumnIfMissing(connection, transaction, "charts", "scratch_mask", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, transaction, "charts", "mine_count", "INTEGER NOT NULL DEFAULT 0");
            ExecuteSql(connection, transaction, "CREATE INDEX IF NOT EXISTS idx_charts_mode_keys ON charts(mode, key_count, scratch_mask);");

            AddColumnIfMissing(connection, transaction, "plays", "mode", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, transaction, "plays", "key_count", "INTEGER NOT NULL DEFAULT 41");
            AddColumnIfMissing(connection, transaction, "plays", "scratch_mask", "INTEGER NOT NULL DEFAULT 0");
            ExecuteSql(connection, transaction, "CREATE INDEX IF NOT EXISTS idx_plays_chart_ruleset_keys_score ON plays(chart_hash, ruleset, key_count, score DESC);");

            if (!HasColumn(connection, transaction, "chart_ratings", "calc_id"))
            {
                ExecuteSql(connection, transaction, """
                    CREATE TABLE chart_ratings_v3 (
                        rating_key TEXT NOT NULL,
                        chart_hash TEXT NOT NULL DEFAULT '',
                        rate REAL NOT NULL,
                        mode INTEGER NOT NULL DEFAULT 0,
                        key_count INTEGER NOT NULL DEFAULT 41,
                        calc_id TEXT NOT NULL DEFAULT 'typing',
                        calc_version TEXT NOT NULL DEFAULT '',
                        file_length INTEGER NOT NULL DEFAULT 0,
                        write_ticks INTEGER NOT NULL DEFAULT 0,
                        model_fingerprint TEXT NOT NULL,
                        official_version TEXT NOT NULL,
                        rr REAL,
                        rr_status INTEGER NOT NULL,
                        sr REAL,
                        failed INTEGER NOT NULL DEFAULT 0,
                        updated_utc TEXT NOT NULL,
                        PRIMARY KEY (rating_key, rate, mode, key_count, calc_id)
                    );
                    INSERT INTO chart_ratings_v3 (
                        rating_key, chart_hash, rate, mode, key_count, calc_id, calc_version,
                        file_length, write_ticks, model_fingerprint, official_version,
                        rr, rr_status, sr, failed, updated_utc
                    )
                    SELECT
                        rating_key, chart_hash, rate, 0, 41, 'typing', '',
                        file_length, write_ticks, model_fingerprint, official_version,
                        rr, rr_status, sr, failed, updated_utc
                    FROM chart_ratings;
                    DROP TABLE chart_ratings;
                    ALTER TABLE chart_ratings_v3 RENAME TO chart_ratings;
                    """);
            }
            ExecuteSql(connection, transaction, "CREATE INDEX IF NOT EXISTS idx_chart_ratings_hash ON chart_ratings(chart_hash, rate);");
        }

        private static void AddColumnIfMissing(SqliteConnection connection, SqliteTransaction transaction, string table, string column, string definition)
        {
            if (!HasColumn(connection, transaction, table, column))
                ExecuteSql(connection, transaction, $"ALTER TABLE {table} ADD COLUMN {column} {definition};");
        }

        private static bool HasColumn(SqliteConnection connection, SqliteTransaction transaction, string table, string column)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info({table});";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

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
