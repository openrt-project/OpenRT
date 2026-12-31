using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// A song folder on a drive that is not connected when the game starts: its row says so, and what the player did with its
    /// songs waits for them.
    /// </summary>
    [TestFixture]
    public class SongFolderAwayTests
    {
        private TestLibraryFolder folder = null!;

        [SetUp]
        public void SetUp() => folder = new TestLibraryFolder();

        [TearDown]
        public void TearDown() => folder.Dispose();

        private long Count(string table) => folder.Query<long>("SELECT COUNT(*) FROM " + table);

        private string Liked() => folder.Query<string>("SELECT group_concat(song_key) FROM song_state WHERE liked_at_utc IS NOT NULL");

        private static ChartRatings Rated(BeatmapDifficulty difficulty) => new()
        {
            At = RatingCache.Rates.Select(rate => new RateRating { Rate = rate, Rr = 5.0 * rate, RrStatus = RatingStatus.Rated }).ToList()
        };

        // Starts the game, lets it read the library and rate the charts, and returns what the folder's row says.
        private string StartTheGame(out List<string> songs)
        {
            using var rig = new LibraryGameRig(folder.Root);
            var ratings = new RatingCache(new RatingStore(rig.Get<OpenRtDatabase>("database")), rater: Rated);
            rig.Get<RatingCache>("ratingCache").Dispose();
            rig.Set("ratingCache", ratings);
            var screen = new SettingsScreen(rig.Settings with
            {
                ExternalFolders = () => ChartLibrary.ExternalFolders(folder.Root),
                IsExternalFolderAway = path => rig.Get<SongLibrary>("songLibrary").IsAway(path)
            }, () => { });
            rig.Call("DiscoverBeatmaps");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<bool>("libraryApplied");
            }, "the library to be taken");

            var sets = rig.Get<List<BeatmapSet>>("loadedBeatmaps");
            HangGuard.Until(() => sets.SelectMany(set => set.Difficulties).All(chart => ratings.TryGet(chart, out _)), "the charts to be rated");
            songs = sets.Select(set => set.SetKey).ToList();
            return screen.Settings.Single(setting => setting.Label == Texts.Settings.SongFolder("external")).Description;
        }

        private void PlayAndLikeTheOnlySong()
        {
            var set = folder.Load(out _).Single();
            using var database = OpenRtDatabase.Open(folder.Root);
            Assert.That(new MusicStore(database).TrySetLiked(SongRef.Of(set), true, DateTime.UtcNow), Is.True);
            new PlayStore(database).UpsertAsync(new PlayRecord
            {
                ReplayPath = "Replays/2030-01/play.ortr",
                ChartHash = set.Difficulties[0].ChartHash,
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                PlayedAtUtc = "2030-01-02T03:04:05.000Z",
                Grade = "A"
            }).GetAwaiter().GetResult();
        }

        /// <param name="mountPointStays">On Linux the folder a drive is mounted on can stay, empty, while the drive is away.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void TheRowSaysThatTheFolderIsAwayAndNothingOfItsSongsIsLost(bool mountPointStays)
        {
            folder.OsuFolder("b-liked", "Same Title");
            PlayAndLikeTheOnlySong();
            Assert.That(StartTheGame(out var songs), Is.EqualTo(folder.External));
            Assert.That(songs, Is.EqualTo(new[] { "b-liked" }));
            // The song of the folder is the only one of Mania; the other one's rating may be made anew at any start.
            string maniaRatings = "chart_ratings cr JOIN rating_calculators rc ON rc.calc_key = cr.calc_key WHERE rc.calc_id LIKE 'mania-%'";
            long ratings = Count(maniaRatings);
            Assert.That(ratings, Is.Positive);
            // Of the same title and artist: a like follows a renamed song to such a one.
            folder.Rtm("a-namesake", "Same Title");

            string drive = Path.Combine(folder.Root, "drive");
            Directory.Move(folder.External, drive);
            if (mountPointStays) Directory.CreateDirectory(folder.External);
            for (int start = 1; start <= 2; start++)
            {
                Assert.That(StartTheGame(out songs), Is.EqualTo(Texts.Settings.SongFolderAway(folder.External)), $"start {start}");
                Assert.That(songs, Is.EqualTo(new[] { "a-namesake" }));
                Assert.That((Liked(), Count("plays"), Count(maniaRatings)), Is.EqualTo(("b-liked", 1L, ratings)), $"start {start}");
            }

            if (mountPointStays) Directory.Delete(folder.External);
            Directory.Move(drive, folder.External);
            Assert.That(StartTheGame(out songs), Is.EqualTo(folder.External));
            Assert.That(songs, Is.EquivalentTo(new[] { "a-namesake", "b-liked" }));
            Assert.That((Liked(), Count("plays")), Is.EqualTo(("b-liked", 1L)));
        }

        [Test]
        public void AFolderThatNeverHeldASongIsNotAway()
        {
            Assert.That(StartTheGame(out _), Is.EqualTo(folder.External));
        }

        [TestCase(true, "a note", "away")]
        [TestCase(false, "a note", "a note")]
        [TestCase(false, null, "the path")]
        public void TheRowSaysThatAFolderIsAwayBeforeAnythingElse(bool away, string? note, string said)
        {
            using var rig = new LibraryGameRig(folder.Root);
            var screen = new SettingsScreen(rig.Settings with
            {
                ExternalFolders = () => new[] { folder.External },
                IsExternalFolderAway = _ => away,
                FolderNote = _ => note
            }, () => { });

            string description = screen.Settings.Single(setting => setting.Label == Texts.Settings.SongFolder("external")).Description;

            Assert.That(description, Is.EqualTo(said switch
            {
                "away" => Texts.Settings.SongFolderAway(folder.External),
                "the path" => folder.External,
                _ => said
            }));
        }
    }
}
