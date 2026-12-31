using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    /// <summary>Ratings belong to the notes of a chart: they stay while its song is away and follow it where it goes.</summary>
    [TestFixture]
    public class RatingByChartTests
    {
        private string folder = "";
        private OpenRtDatabase database = null!;
        private int calls;

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-rating-by-chart-" + Guid.NewGuid().ToString("N"));
            database = OpenRtDatabase.Open(folder);
            calls = 0;
        }

        [TearDown]
        public void TearDown()
        {
            database.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static BeatmapSet SetOf(string place, string hash, string ratingHash = "")
        {
            var set = new BeatmapSet { SetKey = place, FolderPath = "charts/" + place };
            set.Difficulties.Add(new BeatmapDifficulty { Name = "Hard", EntryName = "hard.json", ChartHash = hash, RatingHash = ratingHash, ParentSet = set });
            return set;
        }

        private static ChartRatings Ratings()
        {
            var ratings = new ChartRatings();
            foreach (double rate in RatingCache.Rates)
                ratings.At.Add(new RateRating { Rate = rate, Rr = rate, Sr = rate });
            return ratings;
        }

        private RatingCache Cache(Func<BeatmapDifficulty, ChartRatings>? rater = null) =>
            new(new RatingStore(database), workers: 1, rater: rater ?? (_ => { Interlocked.Increment(ref calls); return Ratings(); }));

        private static void Rate(RatingCache cache, params BeatmapSet[] sets)
        {
            cache.Start(sets);
            HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
        }

        private long DataVersion(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA data_version;";
            return (long)command.ExecuteScalar()!;
        }

        private object Scalar(string sql)
        {
            using var connection = database.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar()!;
        }

        [Test]
        public void ARatingOutlivesAMissingSongAndFollowsItsNotes()
        {
            var other = SetOf("other", "hash-other");
            using (var cache = Cache())
            {
                Rate(cache, SetOf("here", "hash-a"), other);
                Rate(cache, other);
            }
            Assert.That(calls, Is.EqualTo(2));

            var moved = SetOf("elsewhere", "hash-a");
            using var reopened = Cache();
            Assert.That(reopened.TryGet(moved.Difficulties[0], out _), Is.True, "the rating is there before anything is rated");
            Rate(reopened, moved, other);
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void RatingsKeptByPlaceMoveToTheChartAndASecondStartWritesNothing()
        {
            var before = SetOf("here", "");
            using (var cache = Cache()) Rate(cache, before);
            byte[] place = RatingKey.FromPlace(before.Difficulties[0]).ToBytes();
            Assert.That(Scalar("SELECT DISTINCT rating_key FROM chart_ratings"), Is.EqualTo(place));

            var identified = SetOf("here", "hash-a");
            using (var cache = Cache()) Rate(cache, identified);

            Assert.That(calls, Is.EqualTo(1), "moved, not rated again");
            Assert.That(Scalar("SELECT COUNT(DISTINCT rating_key) FROM chart_ratings"), Is.EqualTo(1L));
            Assert.That(Scalar("SELECT DISTINCT rating_key FROM chart_ratings"), Is.EqualTo(RatingKey.FromDifficulty(identified.Difficulties[0]).ToBytes()));
            Assert.That(Scalar("SELECT COUNT(*) FROM chart_ratings"), Is.EqualTo(2L));

            using var watcher = database.CreateConnection();
            long version = DataVersion(watcher);
            using (var cache = Cache()) Rate(cache, SetOf("here", "hash-a"));
            Assert.That(DataVersion(watcher), Is.EqualTo(version));
        }

        [Test]
        public void AChartIdentifiedAfterItsRatingKeepsIt()
        {
            var set = SetOf("here", "");
            using var cache = Cache();
            Rate(cache, set);

            set.Difficulties[0].ChartHash = "hash-a";

            Assert.That(cache.TryGet(set.Difficulties[0], out _), Is.True);
            cache.Prioritize(set.Difficulties);
            HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void AChartIdentifiedWhileItIsRatedIsNotLeftUnrated()
        {
            var set = SetOf("here", "");
            using var started = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            using var cache = Cache(_ =>
            {
                started.Set();
                release.Wait(HangGuard.Limit);
                return Ratings();
            });
            cache.Start(new[] { set });
            HangGuard.Wait(started, "the rating to start");

            set.Difficulties[0].ChartHash = "hash-a";
            release.Set();

            HangGuard.Until(() => !cache.Busy, "the cache to finish rating");
            Assert.That(cache.TryGet(set.Difficulties[0], out _), Is.True);
        }

        [Test]
        public void AFailedRatingIsTriedAgainOnlyWhenTheFilesChange()
        {
            string songs = Path.Combine(folder, "a.rtm");
            File.WriteAllText(songs, "one");
            var set = SetOf("here", "hash-a");
            set.ArchivePath = songs;
            ChartRatings Fail(BeatmapDifficulty _)
            {
                calls++;
                var info = new FileInfo(songs);
                return new ChartRatings { Failed = true, Length = info.Length, WriteTicks = info.LastWriteTimeUtc.Ticks };
            }
            var copy = SetOf("elsewhere", "hash-a");
            using var cache = Cache(Fail);
            Rate(cache, set);
            Rate(cache, set, copy);
            Assert.That(calls, Is.EqualTo(1), "a copy does not make the failure new");

            File.WriteAllText(songs, "a longer archive");
            Rate(cache, set);
            Assert.That(calls, Is.EqualTo(2));
        }

        private void WriteTypingSong(string path, int noteMs)
        {
            if (File.Exists(path)) File.Delete(path);
            if (path.EndsWith(".ortm", StringComparison.Ordinal))
            {
                var map = new OrtmMap
                {
                    Title = "Song",
                    Artist = "Artist",
                    Mapper = "Mapper",
                    Audio = "audio.ogg",
                    TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } },
                    Charts = new List<OrtmChart>
                    {
                        new()
                        {
                            Name = "Hard",
                            Notes = new List<OrtmNote>
                            {
                                new(noteMs * TimeSpan.TicksPerMillisecond, FormatKeys.FromRhythmTyper("a"), OrtmNoteKind.Tap),
                                new((noteMs + 300) * TimeSpan.TicksPerMillisecond, FormatKeys.FromRhythmTyper("s"), OrtmNoteKind.Tap)
                            }
                        }
                    }
                };
                using var assets = PackageArchive.Create();
                assets.SetEntry("audio.ogg", new byte[] { 1 });
                OrtmPackage.Write(path, map, assets);
                return;
            }

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            void Entry(string name, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
            Entry("meta.json", "{ 'songName': 'Song', 'difficulties': [ { 'name': 'Hard', 'filename': 'hard.rtm.json' } ] }");
            Entry("hard.rtm.json", "{ 'name': 'Hard', 'overallDifficulty': 5, 'notes': [ { 'key': 'a', 'time': " + noteMs
                + ", 'type': 'tap' }, { 'key': 's', 'time': " + (noteMs + 300) + ", 'type': 'tap' } ] }");
        }

        [Test]
        public void ARatingIsKeptForTheListedChartOnlyWhileTheFileHoldsItsNotes(
            [Values("song.rtm", "song.ortm")] string file,
            [Values] bool replaced,
            [Values] bool remembered)
        {
            string path = Path.Combine(folder, file);
            WriteTypingSong(path, noteMs: 1000);
            var set = RtmParser.ReadArchive(path)!;
            // As the database gives it back at a later start.
            if (remembered) set = ChartIndexEntry.From(set, new FileInfo(path)).ToSet(path);
            var listed = set.Difficulties.Single();
            // A .rtm gets its identity when its package is made; this is the one that gives.
            if (string.IsNullOrEmpty(listed.ChartHash))
                listed.ChartHash = NotesIdentity.Resolve(RtmParser.ReadDetached(listed)!)!;
            string identity = listed.ChartHash;

            if (replaced)
            {
                WriteTypingSong(path, noteMs: 2000);
                File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
            }
            using var cache = new RatingCache(new RatingStore(database), workers: 1);
            Assert.That(cache.RateNow(listed).Failed, Is.False);
            // A reload that looked at the file before it was replaced hands over the list it made.
            Rate(cache, set);

            var sameNotesElsewhere = SetOf("elsewhere", identity, listed.RatingHash).Difficulties[0];
            Assert.That(cache.TryGet(sameNotesElsewhere, out _), Is.EqualTo(!replaced));
            Assert.That(cache.TryGet(listed, out _), Is.True, "the rating of the new notes still shows at their place");
            Assert.That(listed.ChartHash, Is.EqualTo(identity));
        }

        [Test]
        public void AFolderEditedAfterItWasListedIsRatedAndPlayedAsItsNewNotes([Values] bool edited)
        {
            string song = Path.Combine(folder, "extracted");
            Directory.CreateDirectory(song);
            void Write(int noteMs) => File.WriteAllText(Path.Combine(song, "hard.rtm.json"),
                "{ 'name': 'Hard', 'overallDifficulty': 5, 'notes': [ { 'key': 'a', 'time': 500, 'type': 'tap' }, { 'key': 's', 'time': " + noteMs + ", 'type': 'tap' } ] }");
            Write(1000);
            var set = RtmParser.LoadFromDirectory(song)!;
            var listed = set.Difficulties.Single();
            // A folder's chart is named once a replay has asked for it, and is listed without its notes.
            string identity = NotesIdentity.Resolve(listed)!;
            listed.Notes.Clear();
            listed.IsLoaded = false;

            if (edited) Write(2000);
            using var cache = new RatingCache(new RatingStore(database), workers: 1);
            Assert.That(cache.RateNow(listed).Failed, Is.False);
            Assert.That(cache.TryGet(SetOf("elsewhere", identity, listed.RatingHash).Difficulties[0], out _), Is.EqualTo(!edited));

            Assert.That(RtmParser.LoadDifficulty(listed), Is.True);
            var recorder = new ReplayRecorder();
            Assert.That(recorder.Start(set, listed, new ScoreProcessor().TickWindows, 1.0, 0, 0, 0), Is.True);
            Assert.That(recorder.ActiveChartHash == identity, Is.EqualTo(!edited), "a play is saved under the notes that were played");
        }

        [Test]
        public void ARatingOfOtherNotesDoesNotBecomeTheListedCharts()
        {
            var set = SetOf("here", "hash-listed");
            using var cache = Cache(_ =>
            {
                var ratings = Ratings();
                ratings.ChartHash = "hash-read";
                return ratings;
            });
            Rate(cache, set);

            Assert.That(cache.TryGet(SetOf("elsewhere", "hash-listed").Difficulties[0], out _), Is.False);
        }
    }
}
