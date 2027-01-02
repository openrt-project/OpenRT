using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// The examples of <c>docs/versions/database.md</c>: a database of each version, written out as SQL, and what the game reads
    /// from it.
    /// </summary>
    [TestFixture]
    public class DatabaseVersionsTests
    {
        private string root = null!;

        [SetUp]
        public void SetUp() => root = Directory.CreateTempSubdirectory("openrt-database-versions-").FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private static string[] Examples()
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "Versions", "database");
                if (Directory.Exists(candidate)) return Directory.GetDirectories(candidate).Order(StringComparer.Ordinal).ToArray();
            }
            throw new DirectoryNotFoundException("ERR_DATABASE_EXAMPLES_MISSING: no examples were found above the test directory");
        }

        // 2027-02-03 and 2027-02-03.2 are 2027020301 and 2027020302 in the file (docs/versions/README.md).
        private static int NumberOf(string version)
        {
            if (version.StartsWith("draft", StringComparison.Ordinal)) return OpenRtDatabase.DraftSchemaVersion;
            string[] parts = version.Split('.');
            int day = int.Parse(parts[0].Replace("-", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);
            return day * 100 + (parts.Length == 1 ? 1 : int.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        // The game's data folder with the database of the example in it.
        private string Restore(string example)
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, Path.GetFileName(example))).FullName;
            using var connection = new SqliteConnection($"Data Source={OpenRtDatabase.PathIn(folder)};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = File.ReadAllText(Path.Combine(example, "database.sql"));
            command.ExecuteNonQuery();
            return folder;
        }

        private static List<string> TablesOf(OpenRtDatabase database)
        {
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT type || ' ' || name || ' ' || COALESCE(sql, '') FROM sqlite_master ORDER BY type, name;";
            using var reader = command.ExecuteReader();
            var tables = new List<string>();
            while (reader.Read()) tables.Add(reader.GetString(0).ReplaceLineEndings("\n"));
            return tables;
        }

        // An example holds the ratings of the calculators of its time, so they are read under the version they are stored with.
        // The game asks for those of its current calculators only and rates a chart again when it finds none.
        private static List<(string Chart, double? Rating, double? Stars)> ReadRatings(RatingStore store)
        {
            double[] normalSpeed = { 1.0 };
            var stored = store.ListCalculators().Select(calculator => calculator.Info).ToList();
            CalcInfo? rhythmRating = stored.SingleOrDefault(info => info.Id == RatingCatalog.TypingCalcId);
            CalcInfo? officialStars = stored.SingleOrDefault(info => info.Id == RatingCatalog.TypingStarsCalcId);
            if (rhythmRating == null || officialStars == null) return new List<(string, double?, double?)>();

            var ratings = store.LoadValid(rhythmRating, normalSpeed);
            var stars = store.LoadValid(officialStars, normalSpeed);
            Assert.That(store.LoadValid("made-up", "made-up", normalSpeed), Has.Count.EqualTo(rhythmRating.Version == RhythmRating.Version ? ratings.Count : 0));

            // Read on its own, each calculator gives its number as the rating.
            return ratings.Select(chart => (chart.Key.ToHex(), chart.Value.RatingAt(1.0)?.Rr, stars.GetValueOrDefault(chart.Key)?.RatingAt(1.0)?.Rr)).ToList();
        }

        private static JToken Read(OpenRtDatabase database, int version)
        {
            var songs = new LibraryStore(database).LoadEntries();
            var states = new MusicStore(database).LoadSongs();
            var chartOffsets = new ChartStateStore(database).LoadAudioOffsets();
            var plays = new PlayStore(database);
            var ratingStore = new RatingStore(database);
            var ratings = ReadRatings(ratingStore);
            if (version < 2026123108)
                Assert.That(ratings, Is.Empty, "upgrading from per-rate chart_ratings clears cached ratings to recompute as packed blobs");
            var music = new MusicStore(database).LoadQueue();
            var result = new JObject
            {
                ["songs"] = JToken.FromObject(songs.Select(song => new
                {
                    path = song.Key,
                    key = song.Value.SetKey,
                    title = song.Value.Meta.SongName,
                    artist = song.Value.Meta.ArtistName,
                    bpm = song.Value.Meta.Bpm,
                    likedAt = states[song.Value.SetKey].LikedAtUtc?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    listens = states[song.Value.SetKey].ListenCount
                })),
                ["charts"] = JToken.FromObject(songs.Values.SelectMany(song => song.Difficulties).Select(chart =>
                {
                    var item = new JObject
                    {
                        ["name"] = chart.Name,
                        ["stars"] = chart.StarRating,
                        ["notes"] = chart.NoteCount
                    };
                    if (version >= 2026123102) item["rolls"] = chart.RollCount;
                    item["mode"] = (int)chart.Mode;
                    item["lanes"] = chart.KeyCount;
                    item["twoHalves"] = chart.TwoHalves;
                    return item;
                }))
            };
            if (version >= 2026123110)
            {
                result["chartOffsets"] = JToken.FromObject(chartOffsets.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Select(entry => new { chart = entry.Key, audioOffsetMs = entry.Value }));
            }
            result["ratings"] = JToken.FromObject(ratings.Select(chart => new { chart = chart.Chart, rating = chart.Rating, stars = chart.Stars }));
            result["plays"] = JToken.FromObject(plays.LoadFileStamps().Keys.Select(path => plays.GetByReplayPath(path)!).OrderBy(play => play.PlayedAtUtc, StringComparer.Ordinal)
                .Select(play => new
                {
                    replay = play.ReplayPath,
                    playedAt = play.PlayedAtUtc,
                    score = play.Score,
                    grade = play.Grade,
                    r7Score = play.R7Score,
                    r7Grade = play.R7Grade,
                    level = play.RhythmJudgeLevel,
                    mode = (int)play.Mode,
                    lanes = play.KeyCount,
                    halves = play.Halves
                }));
            result["music"] = JToken.FromObject(new
            {
                current = music.Current?.Key,
                upNext = music.UpNext.Select(song => song.Key),
                positionMs = music.PositionMs,
                shuffle = music.Shuffle,
                repeat = music.Repeat.ToString(),
                speed = music.Speed
            });
            return result;
        }

        [Test]
        public void TheGameReadsADatabaseOfEveryVersionAsBefore()
        {
            foreach (string example in Examples())
            {
                string version = Path.GetFileName(example);
                string folder = Restore(example);
                using var database = OpenRtDatabase.Open(folder);

                // The dates stay texts, as they are in the database.
                int number = NumberOf(version);
                var expected = JsonConvert.DeserializeObject<JToken>(File.ReadAllText(Path.Combine(example, "expected.json")),
                    new JsonSerializerSettings { DateParseHandling = DateParseHandling.None })!;
                if (number < 2026123108 && expected is JObject obj)
                    obj["ratings"] = new JArray();
                Assert.That(Read(database, number).ToString(), Is.EqualTo(expected.ToString()), version);
            }
        }

        // Tables that change need a version of their own, or saved databases would go without the change.
        [Test]
        public void TheTablesOfTheNewestVersionAreThoseOfANewDatabase()
        {
            string newest = Examples().Single(example => NumberOf(Path.GetFileName(example)) == OpenRtDatabase.CurrentSchemaVersion);
            using var stored = OpenRtDatabase.Open(Restore(newest));
            using var made = OpenRtDatabase.Open(Path.Combine(root, "new"));

            Assert.That(TablesOf(stored), Is.EqualTo(TablesOf(made)));
        }

        [Test]
        public void UpgradeFrom2026123107PreservesStoredFilesAndDifficultySong()
        {
            string previous = Examples().Single(example => NumberOf(Path.GetFileName(example)) == 2026123107);
            string folder = Restore(previous);
            byte[] storedFilesBlob = { 0x01, 0x02, 0x03, 0x04 };
            const string songJson = "{\"AudioName\":\"alt.ogg\",\"Title\":\"Alt Song\"}";
            using (var seed = new SqliteConnection($"Data Source={OpenRtDatabase.PathIn(folder)};Pooling=False"))
            {
                seed.Open();
                using var cmd = seed.CreateCommand();
                cmd.CommandText = """
                    UPDATE map_sets SET stored_files = $stored WHERE id = 1;
                    UPDATE charts SET song = $song WHERE map_set_id = 1 AND sort_order = 0;
                    """;
                cmd.Parameters.AddWithValue("$stored", storedFilesBlob);
                cmd.Parameters.AddWithValue("$song", songJson);
                cmd.ExecuteNonQuery();
            }

            using var upgraded = OpenRtDatabase.Open(folder);
            using var conn = upgraded.CreateConnection();
            using var checkSet = conn.CreateCommand();
            checkSet.CommandText = "SELECT stored_files, stamp, reader_key FROM map_sets WHERE id = 1;";
            using (var r = checkSet.ExecuteReader())
            {
                Assert.That(r.Read(), Is.True);
                Assert.That(r.GetFieldValue<byte[]>(0), Is.EqualTo(storedFilesBlob));
                Assert.That(r.GetInt64(1), Is.Zero);
                Assert.That(r.IsDBNull(2), Is.True);
            }

            using var checkChart = conn.CreateCommand();
            checkChart.CommandText = "SELECT hex(chart_hash), song FROM charts WHERE map_set_id = 1 AND sort_order = 0;";
            using (var r = checkChart.ExecuteReader())
            {
                Assert.That(r.Read(), Is.True);
                Assert.That(r.GetString(0).ToLowerInvariant(), Is.EqualTo("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));
                Assert.That(r.GetString(1), Is.EqualTo(songJson));
            }
        }

        [Test]
        public void UpgradeFrom2026123108DropsPlaybackRatePreservesPlaysAndAddsSpeedIndexes()
        {
            string previous = Examples().Single(example => NumberOf(Path.GetFileName(example)) == 2026123108);
            string folder = Restore(previous);
            byte[] skillsetsBlob = { 0x10, 0x20, 0x30, 0x40 };
            using (var seed = new SqliteConnection($"Data Source={OpenRtDatabase.PathIn(folder)};Pooling=False"))
            {
                seed.Open();
                using var cmd = seed.CreateCommand();
                cmd.CommandText = """
                    UPDATE plays
                    SET playback_rate = 1.5, rate_permille = 1500, rhythm_score = 24.5, chart_skillsets = $skills
                    WHERE replay_path = 'Replays/2026-12/typing.ortr';
                    UPDATE plays
                    SET playback_rate = 1.25, rate_permille = 1000, rhythm_score = 18.25
                    WHERE replay_path = 'Replays/2026-12/double.ortr';
                    """;
                cmd.Parameters.AddWithValue("$skills", skillsetsBlob);
                cmd.ExecuteNonQuery();
            }

            using var upgraded = OpenRtDatabase.Open(folder);
            using var conn = upgraded.CreateConnection();

            using (var verCmd = conn.CreateCommand())
            {
                verCmd.CommandText = "PRAGMA user_version;";
                Assert.That(Convert.ToInt32(verCmd.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            }

            var playColumns = new List<string>();
            using (var colCmd = conn.CreateCommand())
            {
                colCmd.CommandText = "PRAGMA table_info(plays);";
                using var r = colCmd.ExecuteReader();
                while (r.Read()) playColumns.Add(r.GetString(1));
            }
            Assert.That(playColumns, Does.Not.Contain("playback_rate"));
            Assert.That(playColumns, Does.Contain("rate_permille"));

            var indexes = new List<string>();
            using (var idxCmd = conn.CreateCommand())
            {
                idxCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'plays';";
                using var r = idxCmd.ExecuteReader();
                while (r.Read()) indexes.Add(r.GetString(0));
            }
            Assert.That(indexes, Does.Contain("idx_plays_chart_rate_score").And.Contain("idx_plays_chart_rhythm_score"));

            var store = new PlayStore(upgraded);
            PlayRecord typing = store.GetByReplayPath("Replays/2026-12/typing.ortr")!;
            PlayRecord doubled = store.GetByReplayPath("Replays/2026-12/double.ortr")!;
            Assert.Multiple(() =>
            {
                Assert.That(typing.RatePermille, Is.EqualTo(1500));
                Assert.That(typing.RhythmScore, Is.EqualTo(24.5));
                Assert.That(typing.RatingCalcKey, Is.EqualTo(1));
                Assert.That(typing.ChartRating, Is.EqualTo(1250));
                Assert.That(typing.ChartSkillsets, Is.EqualTo(skillsetsBlob));
                Assert.That(doubled.RatePermille, Is.EqualTo(1250));
                Assert.That(store.GetTopPlaysForChartAtRate(typing.ChartHash, 1500).Select(p => p.ReplayPath),
                    Is.EqualTo(new[] { "Replays/2026-12/typing.ortr" }));
                Assert.That(store.GetTopPlaysForChartByRhythmScore(typing.ChartHash).Select(p => p.ReplayPath),
                    Is.EqualTo(new[] { "Replays/2026-12/typing.ortr" }));
            });
        }

        [Test]
        public void UpgradeFrom2026123109CreatesChartStateAndPreservesExistingData()
        {
            string previous = Examples().Single(example => NumberOf(Path.GetFileName(example)) == 2026123109);
            string folder = Restore(previous);

            using var upgraded = OpenRtDatabase.Open(folder);
            using var fresh = OpenRtDatabase.Open(Path.Combine(root, "fresh-2026123110"));
            using var conn = upgraded.CreateConnection();

            using (var verCmd = conn.CreateCommand())
            {
                verCmd.CommandText = "PRAGMA user_version;";
                Assert.That(Convert.ToInt32(verCmd.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(OpenRtDatabase.CurrentSchemaVersion));
            }

            Assert.That(TablesOf(upgraded), Is.EqualTo(TablesOf(fresh)));

            var chartState = new ChartStateStore(upgraded);
            const string chartHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            Assert.That(chartState.LoadAudioOffsets(), Is.Empty);
            Assert.That(chartState.TrySetAudioOffset(chartHash, -25), Is.True);
            Assert.That(chartState.GetAudioOffset(chartHash), Is.EqualTo(-25));

            var songs = new LibraryStore(upgraded).LoadEntries();
            var plays = new PlayStore(upgraded);
            Assert.That(songs.Count, Is.EqualTo(1));
            Assert.That(plays.GetByReplayPath("Replays/2026-12/typing.ortr")?.Score, Is.EqualTo(912345));
        }
    }
}
