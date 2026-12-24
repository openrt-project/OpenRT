using System;
using System.Collections.Generic;
using System.IO;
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

        private static async Task SeedSchema4(string folder)
        {
            using var database = OpenRtDatabase.Open(folder);
            await new PlayStore(database).UpsertAsync(new PlayRecord { ReplayPath = "Replays/one.ortr", PlayedAtUtc = "2026-12-01T00:00:00Z" });
            database.ExecuteWriteTransaction(OldSchema.BackToVersion4);
        }

        private static long VersionOf(string path)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version;";
            return (long)command.ExecuteScalar()!;
        }

        private static void AssertUpgraded(string folder)
        {
            using var database = OpenRtDatabase.Open(folder);
            Assert.That(VersionOf(database.DatabasePath), Is.EqualTo((long)OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(1));
            Assert.That(Directory.GetFiles(folder, "*.partial*"), Is.Empty);
        }

        [Test]
        public async Task ACopyThatCannotBePutInPlaceDoesNotStopTheUpgrade()
        {
            await SeedSchema4(root);
            Directory.CreateDirectory(OpenRtDatabase.BackupPathOf(OpenRtDatabase.PathIn(root)));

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
            await SeedSchema4(deep);

            AssertUpgraded(deep);
            Assert.That(File.Exists(OpenRtDatabase.BackupPathOf(OpenRtDatabase.PathIn(deep))), Is.False);
        }

        [Test]
        public async Task AnUpgradeThatFailsTellsThePlayerAndKeepsThePlays()
        {
            await SeedSchema4(root);
            string path = OpenRtDatabase.PathIn(root);
            // A table under the name of a new index stops the upgrade, as a full disk would.
            void Sql(string text)
            {
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = text;
                command.ExecuteNonQuery();
            }
            Sql("CREATE TABLE idx_plays_chart_p7_acc (x);");
            var told = new List<(string Title, string Message)>();

            Assert.Throws<SqliteException>(() => Game.OpenDatabase(root, writable: true, (title, message) => told.Add((title, message))));

            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(told[0], Is.EqualTo((Texts.Messages.StartFailedTitle(), Texts.Messages.DatabaseUnreadable())));
            Assert.That(told[0].Message, Does.Not.Contain("ERR_"));
            Assert.That(VersionOf(path), Is.EqualTo(4L));

            Sql("DROP TABLE idx_plays_chart_p7_acc;");
            using (Game.OpenDatabase(root, writable: true, (title, message) => told.Add((title, message)))) { }
            Assert.That(told, Has.Count.EqualTo(1), "an upgrade that works says nothing");
            AssertUpgraded(root);
        }

        [Test]
        public async Task ADatabaseOfANewerGameTellsThePlayerToUpdate()
        {
            await SeedSchema4(root);
            using (var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = OpenRtDatabase.PathIn(root), Pooling = false }.ConnectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"PRAGMA user_version = {OpenRtDatabase.CurrentSchemaVersion + 1};";
                command.ExecuteNonQuery();
            }
            var told = new List<string>();

            Assert.Throws<InvalidOperationException>(() => Game.OpenDatabase(root, writable: true, (_, message) => told.Add(message)));

            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(told[0], Is.EqualTo(Texts.Messages.DatabaseNewer()).And.Not.Contain("ERR_"));
        }

        [Test]
        public void TheStartFailureHasItsWordsWithoutTheTextFiles()
        {
            using var none = TextStore.Use(TextStore.ReadGame(Path.Combine(root, "no-texts"), _ => { }));

            string[] said = { Texts.Messages.StartFailedTitle(), Texts.Messages.DatabaseUnreadable(), Texts.Messages.DatabaseNewer() };

            Assert.That(said, Has.All.Not.StartsWith(TextSet.OpenMark.ToString()));
        }

        [Test]
        public async Task ASecondUpgradeMakesANewCopyKeepsOneOlderAndRemovesAHalfWrittenOne()
        {
            await SeedSchema4(root);
            string backup = OpenRtDatabase.BackupPathOf(OpenRtDatabase.PathIn(root));
            File.WriteAllText(backup, "the copy of an earlier upgrade");
            File.WriteAllText(backup + ".old", "the one before that");
            File.WriteAllText(backup + ".0123456789abcdef.partial", "half a copy");
            File.WriteAllText(backup + ".0123456789abcdef.partial-journal", "its journal");

            AssertUpgraded(root);

            Assert.That(VersionOf(backup), Is.EqualTo(4L));
            Assert.That(File.ReadAllText(backup + ".old"), Is.EqualTo("the copy of an earlier upgrade"));
            Assert.That(Directory.GetFiles(root, "*.bak*"), Has.Length.EqualTo(2));
        }
    }
}
