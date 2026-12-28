using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// Data saved before Rhythm Judge had its names reads as it was and is written under today's names. The files under
    /// <c>Fixtures/SavedData</c> were written by the storage code of two builds: 0.1.0-alpha.1 (schema 4, without Rhythm
    /// Judge), and a development build of 0.1.0 from before the names (schema 6, Rhythm Judge saved as Pulse). The
    /// databases are kept as SQL.
    /// </summary>
    [TestFixture]
    public class RhythmJudgeNamesUpgradeTests
    {
        private const string Release = "0.1.0-alpha.1";
        private const string Development = "before-rhythm-judge";
        private static readonly string CopyName = $"openrt.db.before-schema-{OpenRtDatabase.CurrentSchemaVersion}.bak";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-names-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static string Fixture(string build, string file)
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "SavedData", build, file);
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException($"ERR_SAVED_DATA_FIXTURE_MISSING: {build}/{file} was not found above the test directory");
        }

        private static SqliteConnection OpenFile(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            return connection;
        }

        // Opening a path without a file makes an empty database there, which would read as a copy of version 0.
        private static SqliteConnection OpenCopy(string path)
        {
            Assert.That(File.Exists(path), Is.True, "there is a copy of the database");
            return OpenFile(path);
        }

        private static void Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static List<Dictionary<string, object>> Query(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<Dictionary<string, object>>();
            while (reader.Read())
            {
                var row = new Dictionary<string, object>();
                for (int i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }

        private static long VersionOf(SqliteConnection connection) => (long)Query(connection, "PRAGMA user_version;")[0]["user_version"];

        private static List<string> SchemaOf(SqliteConnection connection) =>
            Query(connection, "SELECT type || ' ' || name || ' ' || COALESCE(sql, '') AS entry FROM sqlite_master ORDER BY type, name;")
                .Select(row => (string)row["entry"]).ToList();

        // The database of an old build, and the rows of its plays.
        private List<Dictionary<string, object>> WriteDatabase(string build)
        {
            using var connection = OpenFile(OpenRtDatabase.PathIn(root));
            Execute(connection, File.ReadAllText(Fixture(build, "database.sql")));
            return Query(connection, "SELECT * FROM plays ORDER BY id;");
        }

        private static string NameToday(string column) =>
            column == "pulse_level" ? "rhythm_judge_level"
            : column.StartsWith("p7_", StringComparison.Ordinal) || column.StartsWith("j4_", StringComparison.Ordinal) ? "r7_" + column[3..]
            : column;

        private void AssertSchemaIsThatOfANewDatabase(SqliteConnection upgraded)
        {
            using var fresh = OpenRtDatabase.Open(Path.Combine(root, "new"));
            using var connection = fresh.CreateConnection();
            Assert.That(SchemaOf(upgraded), Is.EqualTo(SchemaOf(connection)));
        }

        [Test]
        public void ADevelopmentDatabaseKeepsEveryValueUnderTodaysNamesAndACopyOfTheOldFile()
        {
            List<Dictionary<string, object>> before = WriteDatabase(Development);
            string copy = Path.Combine(root, CopyName);

            using (var database = OpenRtDatabase.Open(root))
            {
                using var connection = database.CreateConnection();
                Assert.That(VersionOf(connection), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                List<Dictionary<string, object>> after = Query(connection, "SELECT * FROM plays ORDER BY id;");
                Assert.That(after, Has.Count.EqualTo(2));
                for (int i = 0; i < before.Count; i++)
                {
                    Assert.That(after[i].Keys, Is.EquivalentTo(before[i].Keys.Select(NameToday).Append("halves")));
                    foreach (var (column, value) in before[i])
                        Assert.That(after[i][NameToday(column)], Is.EqualTo(value), $"row {i}, {column}");
                }
                AssertSchemaIsThatOfANewDatabase(connection);

                var store = new PlayStore(database);
                Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(2),
                    "results of an earlier R7Evaluator.Version wait to be judged again, and stand until then");
                PlayRecord typing = store.GetTopPlaysForChart(new string('a', 64)).Single();
                Assert.That((typing.RhythmJudgeLevel, typing.R7Grade, typing.R7Score, typing.R7AccuracyE5, typing.R7Miss),
                    Is.EqualTo(((int?)9, "S", 901234L, 9650000L, 1)));
            }

            using var old = OpenCopy(copy);
            Assert.That(VersionOf(old), Is.EqualTo(6));
            Assert.That(Query(old, "SELECT * FROM plays ORDER BY id;"), Is.EqualTo(before));
        }

        [Test]
        public void AReleaseDatabaseComesToTodaysNamesAndItsCopyIsNamedAfterTheSchemaItWasCopiedFor()
        {
            List<Dictionary<string, object>> before = WriteDatabase(Release);
            string copy = Path.Combine(root, CopyName);

            using (var database = OpenRtDatabase.Open(root))
            {
                using var connection = database.CreateConnection();
                Assert.That(VersionOf(connection), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
                List<Dictionary<string, object>> after = Query(connection, "SELECT * FROM plays ORDER BY id;");
                Assert.That(after, Has.Count.EqualTo(2));
                for (int i = 0; i < before.Count; i++)
                {
                    foreach (var (column, value) in before[i])
                        Assert.That(after[i][NameToday(column)], Is.EqualTo(column == "j4_grade" ? "" : value), $"row {i}, {column}");
                    Assert.That((after[i]["r7_version"], after[i]["rhythm_judge_level"]), Is.EqualTo(((object)0L, (object)DBNull.Value)));
                }
                AssertSchemaIsThatOfANewDatabase(connection);
                Assert.That(new PlayStore(database).LoadPlaysWithoutR7(), Has.Count.EqualTo(2));
            }

            using var old = OpenCopy(copy);
            Assert.That(VersionOf(old), Is.EqualTo(4));
            Assert.That(Query(old, "SELECT * FROM plays ORDER BY id;"), Is.EqualTo(before));
        }

        [Test]
        public void ARenameCutShortLeavesTheDevelopmentDatabaseAsItWasAndTheNextStartFinishesIt()
        {
            List<Dictionary<string, object>> before = WriteDatabase(Development);
            string path = OpenRtDatabase.PathIn(root);
            List<string> schema;
            // A table under the name of the last new index stops the step after every column was renamed.
            using (var connection = OpenFile(path))
            {
                Execute(connection, "CREATE TABLE idx_plays_chart_r7_acc (x);");
                schema = SchemaOf(connection);
            }

            Assert.Throws<SqliteException>(() => OpenRtDatabase.Open(root));

            using (var connection = OpenFile(path))
            {
                Assert.That(VersionOf(connection), Is.EqualTo(6));
                Assert.That(SchemaOf(connection), Is.EqualTo(schema));
                Assert.That(Query(connection, "SELECT * FROM plays ORDER BY id;"), Is.EqualTo(before));
                Execute(connection, "DROP TABLE idx_plays_chart_r7_acc;");
            }
            using var database = OpenRtDatabase.Open(root);
            using var upgraded = database.CreateConnection();
            Assert.That(VersionOf(upgraded), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(2));
        }

        [TestCase(Release, 4)]
        [TestCase(Development, 6)]
        public void StartsAtTheSameTimeUpgradeAnOldDatabaseOnce(string build, long version)
        {
            WriteDatabase(build);

            Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 6 }, _ =>
            {
                using var database = OpenRtDatabase.Open(root);
                Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(2));
            });

            using var upgraded = OpenFile(OpenRtDatabase.PathIn(root));
            Assert.That(VersionOf(upgraded), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            AssertSchemaIsThatOfANewDatabase(upgraded);
            using var old = OpenCopy(Path.Combine(root, CopyName));
            Assert.That(VersionOf(old), Is.EqualTo(version), "the copy is of the database before the upgrade");
            Assert.That(Query(old, "SELECT * FROM plays;"), Has.Count.EqualTo(2));
            Assert.That(File.Exists(Path.Combine(root, CopyName + ".old")), Is.False, "the copy is made once");
            Assert.That(Directory.GetFiles(root, "*.partial*"), Is.Empty);
        }

        // A game that was killed leaves its last plays in the write-ahead log, not yet in openrt.db.
        [Test]
        public void ACopyHoldsThePlaysThatWereOnlyInTheWriteAheadLog()
        {
            WriteDatabase(Development);
            string source = OpenRtDatabase.PathIn(root);
            string second = Path.Combine(root, "killed");
            Directory.CreateDirectory(second);
            using (var writer = OpenFile(source))
            {
                Execute(writer, "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
                Execute(writer, "CREATE TEMP TABLE third AS SELECT * FROM plays WHERE id = 1;" +
                    "UPDATE third SET id = 3, replay_path = 'Replays/2026-12/third.ortr';" +
                    "INSERT INTO plays SELECT * FROM third;");

                string bare = Path.Combine(root, "bare.db");
                File.Copy(source, bare);
                using (var alone = OpenFile(bare))
                    Assert.That(Query(alone, "SELECT id FROM plays;"), Has.Count.EqualTo(2), "the third play is in the log alone");

                // Taken while the writer is open, since closing it would move the log into the database.
                File.Copy(source, OpenRtDatabase.PathIn(second));
                File.Copy(source + "-wal", OpenRtDatabase.PathIn(second) + "-wal");
            }

            using (var database = OpenRtDatabase.Open(second))
                Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(3));

            using var copy = OpenCopy(Path.Combine(second, CopyName));
            Assert.That(VersionOf(copy), Is.EqualTo(6));
            Assert.That(Query(copy, "SELECT id FROM plays;"), Has.Count.EqualTo(3));
        }

        private sealed record Choices(int Level, string Typing, string Lanes, string FourKeys, string SevenKeys, bool StandardScores);

        // One run of the game: what it starts with, then whether the player changes a setting before leaving.
        private Choices Run(bool change = false, Action<string>? report = null)
        {
            report ??= _ => { };
            var player = new SkinManager(Path.Combine(root, "Skins"));
            var lanes = new VsrgSettings(report);
            using var store = new SettingsStore(root, report);
            SettingsMigrations.Apply(store);
            lanes.BindTo(store);
            store.Bind("timing.rhythmJudge", player.RhythmJudgeLevel);
            store.Bind("scores.standardizeJ4", player.StandardizeR7Scores);
            store.Bind("display.showFps", player.ShowFps);
            var choices = new Choices(player.RhythmJudgeLevel.Value, lanes.TypingActiveRulesetId.Value,
                lanes.Resolve(KeymodeKey.Vsrg(5)).ActiveRulesetId, lanes.Resolve(KeymodeKey.Vsrg(4)).ActiveRulesetId,
                lanes.Resolve(KeymodeKey.Vsrg(7)).ActiveRulesetId, player.StandardizeR7Scores.Value);
            if (change) player.ShowFps.Value = !player.ShowFps.Value;
            return choices;
        }

        private JObject SettingsFile() => JObject.Parse(File.ReadAllText(Path.Combine(root, SettingsStore.FileName)));

        private void CopySettings(string build) =>
            File.Copy(Fixture(build, "settings.json"), Path.Combine(root, SettingsStore.FileName), overwrite: true);

        [Test]
        public void DevelopmentSettingsKeepEveryChoiceAndAreWrittenUnderTodaysNames()
        {
            CopySettings(Development);
            var expected = new Choices(9, "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r9",
                "builtin:vsrg-continuous-j5", "builtin:vsrg-rhythm-judge-r11", true);
            var said = new List<string>();

            Assert.That(Run(change: true, said.Add), Is.EqualTo(expected));

            JObject file = SettingsFile();
            Assert.That((int?)file["timing.rhythmJudge"], Is.EqualTo(9));
            JToken modes = file["modes"]!;
            Assert.That((string?)modes["typing"]!["activeRulesetId"], Is.EqualTo("builtin:typing-rhythm-judge"));
            Assert.That((string?)modes["vsrg"]!["defaults"]!["activeRulesetId"], Is.EqualTo("builtin:vsrg-rhythm-judge-r9"));
            Assert.That((string?)modes["vsrg"]!["profiles"]!["7K"]!["activeRulesetId"], Is.EqualTo("builtin:vsrg-rhythm-judge-r11"));
            Assert.That(Run(report: said.Add), Is.EqualTo(expected));
            Assert.That(said, Is.Empty);
        }

        [Test]
        public void ALevelSavedUnderTodaysNameGoesBeforeBothOlderOnes()
        {
            CopySettings(Development);
            JObject file = SettingsFile();
            file["timing.rhythmJudge"] = 3;
            file["timing.judge"] = 6;
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), file.ToString());
            Assert.That((int?)file["timing.pulse"], Is.EqualTo(9), "the file holds all three");

            Assert.That(Run().Level, Is.EqualTo(3));
        }

        [Test]
        public void ReleaseSettingsBecomeRhythmJudgeAboutAsStrict()
        {
            CopySettings(Release);
            var expected = new Choices(11, "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r7",
                "builtin:vsrg-rhythm-judge-r7", "builtin:vsrg-continuous-j5", true);

            Assert.That(Run(change: true), Is.EqualTo(expected));
            Assert.That(Run(), Is.EqualTo(expected));
            Assert.That((int?)SettingsFile()["timing.rhythmJudge"], Is.EqualTo(11));
        }

        [Test]
        public void ASavedLevelGoesBeforeTheOneWorkedOutFromTheJudgeLevel()
        {
            CopySettings(Development);
            JObject file = SettingsFile();
            file["timing.judge"] = 6;
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName), file.ToString());

            Assert.That(Run().Level, Is.EqualTo(9));
        }

        [TestCase("builtin:vsrg-pulse-p14")]
        [TestCase("builtin:vsrg-rhythm-judge-r0")]
        [TestCase("builtin:rules-of-a-newer-build")]
        public void AnIdThisBuildDoesNotHaveIsKeptAndSaid(string id)
        {
            File.WriteAllText(Path.Combine(root, SettingsStore.FileName),
                new JObject { ["modes"] = new JObject { ["vsrg"] = new JObject { ["defaults"] = new JObject { ["activeRulesetId"] = id } } } }.ToString());
            var said = new List<string>();

            Choices choices = Run(change: true, said.Add);

            Assert.That(choices.Lanes, Is.EqualTo(id));
            Assert.That(VsrgRulesetChoice.Parse(choices.Lanes), Is.EqualTo(VsrgRulesetChoice.Default));
            Assert.That(said, Has.Some.Contains("ERR_SETTINGS_RULESET_UNKNOWN").And.Some.Contains(id));
            Assert.That((string?)SettingsFile()["modes"]!["vsrg"]!["defaults"]!["activeRulesetId"], Is.EqualTo(id));
        }

        [Test]
        public void EveryIdOfTheFormerNameNamesTheSameRulesToday()
        {
            Assert.That(RulesetLibrary.CurrentRulesetId("builtin:typing-pulse"), Is.EqualTo(RulesetLibrary.IdTypingRhythmJudge));
            for (int level = 1; level <= 13; level++)
            {
                string today = RulesetLibrary.CurrentRulesetId($"Builtin:VSRG-pulse-p{level}");
                Assert.That(today, Is.EqualTo($"builtin:vsrg-rhythm-judge-r{level}"));
                Assert.That(VsrgRulesetChoice.Parse(today).RhythmJudgeLevel, Is.EqualTo(level));
            }
            foreach (string kept in new[] { "builtin:vsrg-continuous-j4", "builtin:vsrg-rhythm-judge-r3", "my-pulse-rules" })
                Assert.That(RulesetLibrary.CurrentRulesetId(kept), Is.EqualTo(kept));
        }

        [TestCase(Development, new[] { "builtin:typing-rhythm-judge", "builtin:vsrg-rhythm-judge-r7" })]
        [TestCase(Release, new[] { "builtin:typing-standard-j4" })]
        public void PinnedRulesetsStayPinned(string build, string[] expected)
        {
            var library = new RulesetLibrary(root);
            library.EnsureDirectory();
            File.Copy(Fixture(build, "pinned.json"), library.PinnedFilePath);

            Assert.That(library.PinnedIds, Is.EquivalentTo(expected));

            library.TogglePinned(RulesetLibrary.IdVsrgTimedOd9);
            Assert.That(JArray.Parse(File.ReadAllText(library.PinnedFilePath)).Select(id => (string?)id),
                Is.EquivalentTo(expected.Append(RulesetLibrary.IdVsrgTimedOd9)));
        }
    }
}
