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

        private static JToken Read(OpenRtDatabase database, int version)
        {
            var songs = new LibraryStore(database).LoadEntries();
            var states = new MusicStore(database).LoadSongs();
            var plays = new PlayStore(database);
            var ratingStore = new RatingStore(database);
            var ratingScope = version < 2026123105
                ? new RatingScope(GameMode.Typing, FormatKeys.KeyCount, RatingStore.TypingCalcId, "")
                : RatingScope.Typing;
            var ratings = ratingStore.LoadValid(ratingScope, new[] { 1.0 }, "made-up", "made-up");
            if (version < 2026123105)
                Assert.That(ratingStore.LoadValid("made-up", "made-up", new[] { 1.0 }), Is.Empty);
            var music = new MusicStore(database).LoadQueue();
            return JToken.FromObject(new
            {
                songs = songs.Select(song => new
                {
                    path = song.Key,
                    key = song.Value.SetKey,
                    title = song.Value.Meta.SongName,
                    artist = song.Value.Meta.ArtistName,
                    bpm = song.Value.Meta.Bpm,
                    likedAt = states[song.Value.SetKey].LikedAtUtc?.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    listens = states[song.Value.SetKey].ListenCount
                }),
                charts = songs.Values.SelectMany(song => song.Difficulties).Select(chart =>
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
                }),
                ratings = ratings.Select(chart => new { chart = chart.Key, rating = chart.Value.RatingAt(1.0)?.Rr, stars = chart.Value.RatingAt(1.0)?.Sr }),
                plays = plays.LoadFileStamps().Keys.Select(path => plays.GetByReplayPath(path)!).OrderBy(play => play.PlayedAtUtc, StringComparer.Ordinal)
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
                    }),
                music = new
                {
                    current = music.Current?.Key,
                    upNext = music.UpNext.Select(song => song.Key),
                    positionMs = music.PositionMs,
                    shuffle = music.Shuffle,
                    repeat = music.Repeat.ToString(),
                    speed = music.Speed
                }
            });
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
                var expected = JsonConvert.DeserializeObject<JToken>(File.ReadAllText(Path.Combine(example, "expected.json")),
                    new JsonSerializerSettings { DateParseHandling = DateParseHandling.None })!;
                Assert.That(Read(database, NumberOf(version)).ToString(), Is.EqualTo(expected.ToString()), version);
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
    }
}
