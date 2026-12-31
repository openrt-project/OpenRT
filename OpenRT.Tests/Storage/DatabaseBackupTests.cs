using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Localization;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>The copy of a database made before it is brought to the current schema.</summary>
    [TestFixture]
    public class DatabaseBackupTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-backup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static async Task Seed(string folder)
        {
            using var database = OpenRtDatabase.Open(folder, writable: true, TestSchemas.Earlier);
            await new PlayStore(database).UpsertAsync(new PlayRecord { ReplayPath = "Replays/one.ortr", PlayedAtUtc = "2026-12-01T00:00:00Z" });
        }

        private static OpenRtDatabase Upgrade(string folder) => OpenRtDatabase.Open(folder, writable: true, TestSchemas.Later);

        private static string BackupOf(string path) => OpenRtDatabase.BackupPathOf(path, TestSchemas.Later.Version);

        private static SqliteConnection OpenFile(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            return connection;
        }

        private static void Execute(string path, string sql)
        {
            using var connection = OpenFile(path);
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static long VersionOf(string path)
        {
            // Opening a path without a file makes an empty database there, which would read as a copy of version 0.
            Assert.That(File.Exists(path), Is.True, $"there is no {Path.GetFileName(path)}");
            using var connection = OpenFile(path);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            return (long)command.ExecuteScalar()!;
        }

        private static void AssertUpgraded(string folder)
        {
            using var database = Upgrade(folder);
            Assert.That(VersionOf(database.DatabasePath), Is.EqualTo((long)TestSchemas.Later.Version));
            Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(1));
            Assert.That(Directory.GetFiles(folder, "*.partial*"), Is.Empty);
        }

        [Test]
        public async Task ACopyThatCannotBePutInPlaceDoesNotStopTheUpgrade()
        {
            await Seed(root);
            Directory.CreateDirectory(BackupOf(OpenRtDatabase.PathIn(root)));

            AssertUpgraded(root);
        }

        [Test]
        public async Task ACopyThatSqliteCannotWriteDoesNotStopTheUpgrade()
        {
            if (!OperatingSystem.IsLinux())
                Assert.Ignore("The test needs SQLite's limit on the length of a path, which Linux builds have at 512 bytes.");

            // The database fits under the limit and the longer name of its copy does not, so SQLite refuses the copy alone.
            string deep = root;
            while (OpenRtDatabase.PathIn(deep).Length < 380) deep = Path.Combine(deep, new string('d', 80));
            deep = Path.Combine(deep, new string('e', 480 - OpenRtDatabase.PathIn(deep).Length - 1));
            await Seed(deep);

            AssertUpgraded(deep);
            Assert.That(File.Exists(BackupOf(OpenRtDatabase.PathIn(deep))), Is.False);
        }

        [Test]
        public async Task AnUpgradeThatFailsTellsThePlayerAndKeepsThePlays()
        {
            await Seed(root);
            string path = OpenRtDatabase.PathIn(root);
            // A table under the name of a new index stops the upgrade, as a full disk would.
            Execute(path, $"CREATE TABLE {TestSchemas.LastIndex} (x);");
            var told = new List<(string Title, string Message)>();

            Assert.Throws<SqliteException>(() => Game.OpenDatabase(root, writable: true, (title, message) => told.Add((title, message)), TestSchemas.Later));

            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(told[0], Is.EqualTo((Texts.Messages.StartFailedTitle(), Texts.Messages.DatabaseUnreadable())));
            Assert.That(told[0].Message, Does.Not.Contain("ERR_"));
            Assert.That(VersionOf(path), Is.EqualTo((long)TestSchemas.Earlier.Version));

            Execute(path, $"DROP TABLE {TestSchemas.LastIndex};");
            using (Game.OpenDatabase(root, writable: true, (title, message) => told.Add((title, message)), TestSchemas.Later)) { }
            Assert.That(told, Has.Count.EqualTo(1), "an upgrade that works says nothing");
            AssertUpgraded(root);
        }

        [Test]
        public async Task ADatabaseOfANewerGameTellsThePlayerToUpdate()
        {
            await Seed(root);
            TestSchemas.SetVersion(OpenRtDatabase.PathIn(root), TestSchemas.FarAhead);
            var told = new List<string>();

            Assert.Throws<InvalidOperationException>(() => Game.OpenDatabase(root, writable: true, (_, message) => told.Add(message)));

            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(told[0], Is.EqualTo(Texts.Messages.DatabaseNewer()).And.Not.Contain("ERR_"));
        }

        [Test]
        public void TheStartFailureHasItsWordsWithoutTheTextFiles()
        {
            using var none = TextStore.Use(TextStore.ReadGame(Path.Combine(root, "no-texts"), _ => { }));

            string[] said =
            {
                Texts.Messages.StartFailedTitle(),
                Texts.Messages.DatabaseUnreadable(),
                Texts.Messages.DatabaseNewer(),
                Texts.Messages.ScoresStartAgainTitle(),
                Texts.Messages.ScoresStartAgain(root),
            };

            Assert.That(said, Has.All.Not.StartsWith(TextSet.OpenMark.ToString()));
        }

        [Test]
        public async Task ASecondUpgradeMakesANewCopyKeepsOneOlderAndRemovesAHalfWrittenOne()
        {
            await Seed(root);
            string backup = BackupOf(OpenRtDatabase.PathIn(root));
            File.WriteAllText(backup, "the copy of an earlier upgrade");
            File.WriteAllText(backup + ".old", "the one before that");
            File.WriteAllText(backup + ".0123456789abcdef.partial", "half a copy");
            File.WriteAllText(backup + ".0123456789abcdef.partial-journal", "its journal");

            AssertUpgraded(root);

            Assert.That(VersionOf(backup), Is.EqualTo((long)TestSchemas.Earlier.Version));
            Assert.That(File.ReadAllText(backup + ".old"), Is.EqualTo("the copy of an earlier upgrade"));
            Assert.That(Directory.GetFiles(root, "*.bak*"), Has.Length.EqualTo(2));
        }

        [Test]
        public async Task AStartLeavesTheCopiesAloneWhileAnotherUpgradesTheDatabase()
        {
            await Seed(root);
            string path = OpenRtDatabase.PathIn(root);
            string backup = BackupOf(path);
            // The copy another start is writing.
            string written = backup + ".0123456789abcdef.partial";
            File.WriteAllText(written, "half a copy");

            Task start;
            bool kept, placed;
            using (var other = OpenFile(path))
            using (other.BeginTransaction(deferred: false))
            {
                // A start that upgrades holds the database's write lock, as this transaction does.
                start = Task.Factory.StartNew(() => Upgrade(root).Dispose(), TaskCreationOptions.LongRunning);
                // Time enough to reach the copies, were nothing to hold the start back.
                SpinWait.SpinUntil(() => !File.Exists(written) || File.Exists(backup) || start.IsCompleted, TimeSpan.FromSeconds(1));
                kept = File.Exists(written);
                placed = File.Exists(backup);
            }
            await start;

            Assert.That(kept, Is.True, "the copy the other start writes is left alone");
            Assert.That(placed, Is.False, "no copy is put in place beside the start that upgrades");
            Assert.That(VersionOf(backup), Is.EqualTo((long)TestSchemas.Earlier.Version));
            AssertUpgraded(root);
        }

        [Test]
        public async Task StartsAtTheSameTimeUpgradeADatabaseOnce()
        {
            await Seed(root);

            Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 6 }, _ =>
            {
                using var database = Upgrade(root);
                Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(1));
            });

            AssertUpgraded(root);
            string backup = BackupOf(OpenRtDatabase.PathIn(root));
            Assert.That(VersionOf(backup), Is.EqualTo((long)TestSchemas.Earlier.Version), "the copy is of the database before the upgrade");
            Assert.That(File.Exists(backup + ".old"), Is.False, "the copy is made once");
        }

        // A game that was killed leaves its last plays in the write-ahead log, not yet in the database file.
        [Test]
        public async Task ACopyHoldsThePlaysThatWereOnlyInTheWriteAheadLog()
        {
            await Seed(root);
            string source = OpenRtDatabase.PathIn(root);
            string killed = Path.Combine(root, "killed");
            string path = OpenRtDatabase.PathIn(killed);
            Directory.CreateDirectory(killed);
            using (var writer = OpenFile(source))
            {
                using var command = writer.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; UPDATE plays SET score = 4711;";
                command.ExecuteNonQuery();
                // Taken while the writer is open, since closing it would move the log into the database.
                File.Copy(source, path);
                Assert.That(ScoreIn(path), Is.Not.EqualTo(4711L), "the score is in the log alone");
                File.Copy(source, path, overwrite: true);
                File.Copy(source + "-wal", path + "-wal", overwrite: true);
            }

            Upgrade(killed).Dispose();

            Assert.That(ScoreIn(path), Is.EqualTo(4711L));
            Assert.That(ScoreIn(BackupOf(path)), Is.EqualTo(4711L));
            Assert.That(VersionOf(BackupOf(path)), Is.EqualTo((long)TestSchemas.Earlier.Version));
        }

        private static long ScoreIn(string path)
        {
            Assert.That(File.Exists(path), Is.True, $"there is no {Path.GetFileName(path)}");
            using var connection = OpenFile(path);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT score FROM plays;";
            return (long)command.ExecuteScalar()!;
        }

        // A row that breaks the rule of its table is damage that SQLite's quick check reports and the upgrade passes over.
        private static void Damage(string path) => Execute(path,
            "CREATE TABLE damaged (x INTEGER CHECK (x = 1)); PRAGMA ignore_check_constraints = ON; INSERT INTO damaged VALUES (2);");

        [Test]
        public async Task ACopyOfADamagedDatabaseDoesNotReplaceAGoodOne()
        {
            await Seed(root);
            string path = OpenRtDatabase.PathIn(root);
            string backup = BackupOf(path);
            File.Copy(path, backup);
            byte[] good = File.ReadAllBytes(backup);
            Damage(path);

            AssertUpgraded(root);

            Assert.That(File.ReadAllBytes(backup), Is.EqualTo(good));
            Assert.That(VersionOf(backup + ".old"), Is.EqualTo((long)TestSchemas.Earlier.Version));
            Assert.That(File.ReadAllBytes(backup + ".old"), Is.Not.EqualTo(good), "the state before the upgrade is kept as well");
            Assert.That(Directory.GetFiles(root, "*.bak*"), Has.Length.EqualTo(2));
        }

        [Test]
        public async Task ADamagedDatabaseIsStillCopiedWhenNoGoodCopyIsThere()
        {
            await Seed(root);
            string path = OpenRtDatabase.PathIn(root);
            string backup = BackupOf(path);
            File.WriteAllText(backup, "not a database");
            Damage(path);

            AssertUpgraded(root);

            Assert.That(VersionOf(backup), Is.EqualTo((long)TestSchemas.Earlier.Version));
            Assert.That(File.ReadAllText(backup + ".old"), Is.EqualTo("not a database"));
        }
    }
}
