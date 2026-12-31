using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>The first start in a data folder with the database of an earlier build.</summary>
    [TestFixture]
    public class ScoresStartAgainTests
    {
        private string root = null!, data = null!, elsewhere = null!;
        private readonly List<string> told = new();
        private Action whileShown = null!;

        [SetUp]
        public void SetUp()
        {
            root = Directory.CreateTempSubdirectory("openrt-scores-again-").FullName;
            data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            elsewhere = Path.Combine(root, "elsewhere");
            told.Clear();
            whileShown = () => { };
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        // As a killed game leaves them: the last play is in the log beside the database alone.
        private async Task FilesOfAnEarlierBuild(string folder)
        {
            Directory.CreateDirectory(Path.Combine(folder, "Replays"));
            foreach (string file in new[] { "openrt.db.before-schema-8.bak", "Replays/old.ortr" }) File.WriteAllText(Path.Combine(folder, file), file);
            using var open = OpenRtDatabase.Open(Path.Combine(root, "earlier"));
            await new PlayStore(open).UpsertAsync(new PlayRecord { ReplayPath = "Replays/old.ortr", PlayedAtUtc = "2026-12-01T00:00:00Z" });
            foreach (string log in new[] { "", "-wal" }) File.Copy(open.DatabasePath + log, Path.Combine(folder, "openrt.db" + log));
        }

        private Dictionary<string, string> Files() => Directory.GetFiles(data, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => $"{File.GetLastWriteTimeUtc(file):O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}");

        private static SqliteConnection Connect(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            return connection;
        }

        private static SqliteCommand Command(SqliteConnection connection, string sql)
        {
            var command = connection.CreateCommand();
            command.CommandText = sql;
            return command;
        }

        private OpenRtDatabase Start() => Game.OpenDatabase(data, writable: true, (_, message) => Assert.Fail(message), note: (_, message) =>
        {
            using (var made = Connect(OpenRtDatabase.PathIn(data)))
            using (var count = Command(made, "SELECT COUNT(*) FROM sqlite_master;"))
                Assert.That(count.ExecuteScalar(), Is.Zero, "said before the tables are made");
            told.Add(message);
            whileShown();
        });

        private async Task<PlaySaveOutcome> StartAndPlay(int seed)
        {
            using var database = Start();
            var plays = new PlayStore(database);
            var (set, chart) = R7RatingFixtures.LaneChart(seed);
            var play = new FinishedPlay(R7RatingFixtures.Play(chart, seed), set, chart, null, Task.FromResult<R7Judgement?>(null));
            var saved = await PlaySaver.SaveAsync(data, plays, play, _ => { });
            using var scanner = new ReplayRepairScanner(data, plays, report: _ => { });
            scanner.ScanOnce();
            Assert.That(plays.CountPlays(), Is.EqualTo(seed), "saved plays are kept once while earlier files stay untouched");
            return saved.Outcome;
        }

        [Test]
        public async Task TheFilesOfAnEarlierBuildStayAsTheyAre()
        {
            await FilesOfAnEarlierBuild(data);
            var before = Files();

            Assert.That(await StartAndPlay(1), Is.EqualTo(PlaySaveOutcome.Saved));
            Assert.That(await StartAndPlay(2), Is.EqualTo(PlaySaveOutcome.Saved));

            Assert.That(Files().Where(file => before.ContainsKey(file.Key)), Is.EquivalentTo(before));
            Assert.That(Directory.GetFiles(data, "openrt.db*"), Has.Length.EqualTo(3));
        }

        [Test]
        public async Task TheMessageComesUntilTheNewDatabaseIsMade()
        {
            Game.OpenDatabase(elsewhere, writable: true, (_, _) => { }, note: (_, message) => told.Add(message)).Dispose();
            Assert.That(told, Is.Empty, "a new data folder");

            await FilesOfAnEarlierBuild(data);
            Assert.That(() => Game.OpenDatabase(data, writable: true, (_, _) => { }, note: (_, _) => throw new OperationCanceledException()),
                Throws.InstanceOf<OperationCanceledException>(), "a start that ends while the message is shown");
            var full = DatabaseSchema.Current with { Tables = "SELECT there_is_no_such_function();" };
            Assert.That(() => Game.OpenDatabase(data, writable: true, (_, _) => { }, full, (_, message) => told.Add(message)),
                Throws.InstanceOf<SqliteException>(), "a start that cannot make the tables, as on a full disk");
            Start().Dispose();
            Start().Dispose();
            Assert.That(told, Is.EqualTo(new[] { Texts.Messages.ScoresStartAgain(data), Texts.Messages.ScoresStartAgain(data) }));
        }

        // The files of a game that was killed before the tables were saved.
        [Test]
        public async Task TheMessageComesAgainAfterAStartThatLeftNoTables([Values("-journal", "-wal")] string log)
        {
            await FilesOfAnEarlierBuild(data);
            string killed = Path.Combine(root, "killed.db"), path = OpenRtDatabase.PathIn(data);
            // With so small a cache, SQLite writes the first tables to the file before all of them are made.
            using (var writer = Connect(killed))
            using (var making = Command(writer, log == "-wal"
                ? "PRAGMA journal_mode=WAL; CREATE TABLE made (up INTEGER); DROP TABLE made;"
                : $"PRAGMA cache_size=1; PRAGMA cache_spill=1; BEGIN IMMEDIATE; {DatabaseSchema.Current.Tables} INSERT INTO song_state (song_key) VALUES (hex(zeroblob(100000)));"))
            {
                making.ExecuteNonQuery();
                foreach (string part in new[] { "", log }) File.Copy(killed + part, path + part);
            }
            Assert.That(new[] { path, path + log }.Select(file => new FileInfo(file).Length), Has.All.GreaterThan(0), "both hold something");

            Start().Dispose();
            Start().Dispose();
            Assert.That(told, Has.Count.EqualTo(1));
        }

        // The message names the folder, where a player finds an empty file. Windows moves and deletes only what no game has open.
        [Test]
        public async Task TheNewFileMayGoWhileTheMessageIsShown([Values] bool withItsFolder)
        {
            await FilesOfAnEarlierBuild(data);
            whileShown = () =>
            {
                if (withItsFolder) Directory.Move(data, elsewhere);
                else File.Delete(OpenRtDatabase.PathIn(data));
            };

            Assert.That(await StartAndPlay(1), Is.EqualTo(PlaySaveOutcome.Saved));
            Assert.That(await StartAndPlay(2), Is.EqualTo(PlaySaveOutcome.Saved));
            Assert.That(told, Has.Count.EqualTo(1));
        }

        // As a program that keeps two folders alike puts it there: under another name first, and then renamed.
        [Test]
        public async Task ADatabasePutInPlaceWhileTheMessageIsShownKeepsItsPlays([Values] bool theyAreInItsLogAlone)
        {
            // The same play twice: in the log beside a copy, and in a file that was closed, which has no log.
            await FilesOfAnEarlierBuild(elsewhere);
            File.WriteAllText(Path.Combine(data, "openrt.db"), "scores of an earlier version");
            string another = theyAreInItsLogAlone ? Path.Combine(elsewhere, "openrt.db") : OpenRtDatabase.PathIn(Path.Combine(root, "earlier"));
            Assert.That(File.Exists(another + "-wal"), Is.EqualTo(theyAreInItsLogAlone));
            whileShown = () =>
            {
                foreach (string log in theyAreInItsLogAlone ? new[] { "", "-wal" } : [""])
                    File.Move(another + log, OpenRtDatabase.PathIn(data) + log, overwrite: true);
            };

            for (int start = 0; start < 2; start++)
            {
                using var database = Start();
                Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(1));
            }
            Assert.That(told, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task ADatabaseOfANewerGamePutInPlaceWhileTheMessageIsShownIsRefused()
        {
            await FilesOfAnEarlierBuild(data);
            string path = OpenRtDatabase.PathIn(data);
            OpenRtDatabase.Open(elsewhere, writable: true, TestSchemas.Later).Dispose();
            byte[] newer = File.ReadAllBytes(OpenRtDatabase.PathIn(elsewhere));

            Assert.That(() => Game.OpenDatabase(data, writable: true, (_, message) => told.Add(message), TestSchemas.Earlier, (_, message) =>
            {
                told.Add(message);
                File.Move(OpenRtDatabase.PathIn(elsewhere), path, overwrite: true);
            }), Throws.InvalidOperationException);

            Assert.That(told, Is.EqualTo(new[] { Texts.Messages.ScoresStartAgain(data), Texts.Messages.DatabaseNewer() }));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(newer));
        }

        [Test]
        public async Task AStartThatOnlyReadsSaysNothingAndWritesNothing()
        {
            await FilesOfAnEarlierBuild(data);
            var before = Files();

            Game.OpenDatabase(data, writable: false, (_, message) => Assert.Fail(message), note: (_, message) => told.Add(message)).Dispose();

            Assert.That(told, Is.Empty);
            Assert.That(Files(), Is.EquivalentTo(before));
        }

        [Test]
        public async Task LinksInPlaceOfTheFilesKeepNobodyOut([Values] bool theyLeadSomewhere)
        {
            if (theyLeadSomewhere) await FilesOfAnEarlierBuild(elsewhere);
            try
            {
                File.CreateSymbolicLink(Path.Combine(data, "openrt.db"), Path.Combine(elsewhere, "openrt.db"));
                Directory.CreateSymbolicLink(Path.Combine(data, "Replays"), Path.Combine(elsewhere, "Replays"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Assert.Ignore("This account may not make links.");
            }

            Assert.That(await StartAndPlay(1), Is.EqualTo(theyLeadSomewhere ? PlaySaveOutcome.Saved : PlaySaveOutcome.ReplayUnsaved));
            Assert.That(told, Has.Count.EqualTo(1));
            Assert.That(Directory.Exists(elsewhere), Is.EqualTo(theyLeadSomewhere), "nothing is made where the links lead");
        }
    }
}
