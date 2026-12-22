using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Storage;

namespace OpenRT.Tests
{
    [TestFixture]
    public class MusicSongListTests
    {
        private static readonly DateTime Day = new(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

        private static BeatmapSet Song(
            string title,
            string artist = "Artist",
            double bpm = 120,
            string? key = null,
            params BeatmapDifficulty[] difficulties)
        {
            var set = SearchTestData.Set(title, artist, bpm: bpm, key: key,
                difficulties: difficulties.Length > 0 ? difficulties : new[] { SearchTestData.Diff("Normal") });
            set.AudioEntryName = "audio.ogg";
            return set;
        }

        private static BeatmapDifficulty Chart(string hash, int lengthMs = 60000, string earlier = "", GameMode mode = GameMode.Typing, int keys = 41)
        {
            var difficulty = SearchTestData.Diff(hash, lengthMs: lengthMs);
            difficulty.ChartHash = hash;
            difficulty.EarlierChartHash = earlier;
            difficulty.Mode = mode;
            difficulty.KeyCount = keys;
            return difficulty;
        }

        private static IEnumerable<string> Titles(IEnumerable<MusicSong> songs) => songs.Select(s => s.Title);

        private static MusicActivity Activity(
            IEnumerable<SongState>? songs = null,
            params (string Hash, int Count, int Day)[] plays) => new(
            (songs ?? Array.Empty<SongState>()).ToDictionary(s => s.Key),
            plays.ToDictionary(p => p.Hash, p => new ChartPlays(p.Count, Day.AddDays(p.Day)), StringComparer.OrdinalIgnoreCase));

        private static SongState State(string key, bool liked = false, int listens = 0, int listenedDay = 0) =>
            new(key, key, "Artist", liked ? Day : null, listens, listens > 0 ? Day.AddDays(listenedDay) : null);

        [Test]
        public void ARowSaysWhatTheSetIs()
        {
            var set = Song("Title", "Band", 180, difficulties: new[]
            {
                Chart("one", 90_000, mode: GameMode.Vsrg, keys: 7),
                Chart("two", 120_000, mode: GameMode.Vsrg, keys: 4),
                Chart("three", 30_000),
                Chart("four", 30_000, mode: GameMode.Vsrg, keys: 4)
            });
            set.Meta.Mapper = "Someone";

            var list = MusicSongList.Build(new[] { set }, _ => Day);
            var row = list.Songs.Single();

            Assert.That(row.Set, Is.SameAs(set));
            Assert.That((row.Key, row.Title, row.Artist, row.Mapper, row.Bpm), Is.EqualTo(("Title", "Title", "Band", "Someone", 180.0)));
            Assert.That(row.Length, Is.EqualTo(TimeSpan.FromSeconds(120)));
            Assert.That(row.Modes, Is.EqualTo(new[] { KeymodeKey.Typing, KeymodeKey.Vsrg(4), KeymodeKey.Vsrg(7) }));
            Assert.That(row.DateAdded, Is.EqualTo(Day));
            Assert.That(list.Find("Title"), Is.SameAs(row));
            Assert.That(list.Contains("Title"), Is.True);
            Assert.That(list.Find("other"), Is.Null);
            Assert.That(list.Contains("other"), Is.False);
        }

        [Test]
        public void SetsWithoutMusicOfTheirOwnAreLeftOut()
        {
            var silent = Song("Silent");
            silent.AudioEntryName = null;
            var keySound = Song("Key sound");
            keySound.AudioIsKeySound = true;
            var folder = Song("Folder");
            folder.AudioEntryName = null;
            folder.AudioFilePath = "songs/folder/audio.ogg";
            var empty = Song("No charts");
            empty.Difficulties.Clear();

            var list = MusicSongList.Build(new[] { silent, keySound, folder, empty, Song("Archive") });

            Assert.That(Titles(list.Songs), Is.EqualTo(new[] { "Archive", "Folder" }));
            Assert.That(list.LeftOutSongs, Is.True);
            Assert.That(MusicSongList.Build(new[] { folder, empty }).LeftOutSongs, Is.False, "a set without charts is no song");
        }

        [Test]
        public void ASetWithoutAKeyIsLeftOut()
        {
            var keyless = Song("Keyless", key: "");

            var list = MusicSongList.Build(new[] { keyless, Song("Named") });

            Assert.That(Titles(list.Songs), Is.EqualTo(new[] { "Named" }));
        }

        [Test]
        public void NullNamesReadAsEmptyOnes()
        {
            var set = Song("Nameless", key: "nameless");
            set.Meta.SongName = null!;
            set.Meta.ArtistName = null!;
            set.Meta.Mapper = null!;

            var list = MusicSongList.Build(new[] { set, Song("Other") });
            var row = list.Find("nameless")!;

            Assert.That((row.Title, row.Artist, row.Mapper), Is.EqualTo(("", "", "")));
            Assert.That(Titles(list.Show(MusicSet.AllSongs, null, "other", MusicActivity.Empty)), Is.EqualTo(new[] { "Other" }));
        }

        [Test]
        public void TwoSetsOfOneSongAreTwoRowsAndOneKeyIsOne()
        {
            var list = MusicSongList.Build(new[] { Song("Same", key: "1"), Song("Same", key: "2"), Song("Again", key: "1") });

            Assert.That(list.Songs.Select(s => (s.Title, s.Key)), Is.EqualTo(new[] { ("Same", "1"), ("Same", "2") }));
        }

        [Test]
        public void TheListSortsByEachColumn()
        {
            var sets = new[]
            {
                Song("b", "x", 200, difficulties: new[] { Chart("b", 10_000) }),
                Song("C", "y", 100, difficulties: new[] { Chart("c", 30_000) }),
                Song("a", "z", 150, difficulties: new[] { Chart("a", 20_000) }),
                Song("d", "w", 150, difficulties: new[] { Chart("d", 40_000) })
            };
            var added = new Dictionary<string, DateTime> { ["b"] = Day, ["C"] = Day.AddDays(2), ["a"] = Day.AddDays(1) };
            var list = MusicSongList.Build(sets, set => added.GetValueOrDefault(set.SetKey));

            IEnumerable<string> By(MusicSort? sort) => Titles(list.Show(MusicSet.AllSongs, sort, "", MusicActivity.Empty));

            Assert.That(By(null), Is.EqualTo(new[] { "a", "b", "C", "d" }));
            Assert.That(By(MusicSort.Title), Is.EqualTo(new[] { "a", "b", "C", "d" }));
            Assert.That(By(MusicSort.Artist), Is.EqualTo(new[] { "d", "b", "C", "a" }));
            Assert.That(By(MusicSort.Bpm), Is.EqualTo(new[] { "C", "a", "d", "b" }));
            Assert.That(By(MusicSort.Length), Is.EqualTo(new[] { "b", "a", "C", "d" }));
            Assert.That(By(MusicSort.DateAdded), Is.EqualTo(new[] { "C", "a", "b", "d" }), "the unknown date is last");
        }

        [Test]
        public void SearchUsesTheSongSelectSyntaxOverEveryMode()
        {
            var sets = new[]
            {
                Song("Night Drive", "Band", 180, difficulties: new[] { Chart("night", mode: GameMode.Vsrg, keys: 4) }),
                Song("Morning", "Night Owls", 120),
                Song("Noon", "Band", 180)
            };
            var list = MusicSongList.Build(sets);

            IEnumerable<string> Find(string query, SearchContext? context = null) =>
                Titles(list.Show(MusicSet.AllSongs, null, query, MusicActivity.Empty, context));

            Assert.That(Find("night"), Is.EqualTo(new[] { "Morning", "Night Drive" }));
            Assert.That(Find("bpm>=150 band"), Is.EqualTo(new[] { "Night Drive", "Noon" }));
            Assert.That(Find("keys=4"), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Find("rr>=4", new SearchContext { RatingOf = d => d.ChartHash == "night" ? 5 : 1 }), Is.EqualTo(new[] { "Night Drive" }));
            Assert.That(Find("nothing like this"), Is.Empty);
            Assert.That(Find("   "), Has.Exactly(3).Items);
        }

        [Test]
        public void LikedShowsTheLikedSongs()
        {
            var list = MusicSongList.Build(new[] { Song("a"), Song("b"), Song("c") });
            var activity = Activity(new[] { State("c", liked: true), State("a", listens: 2), State("b", liked: true), State("gone", liked: true) });

            Assert.That(Titles(list.Show(MusicSet.Liked, null, "", activity)), Is.EqualTo(new[] { "b", "c" }));
            Assert.That(Titles(list.Show(MusicSet.Liked, null, "c", activity)), Is.EqualTo(new[] { "c" }));
        }

        [Test]
        public void PlayedSetsCountPlaysAndListensAlike()
        {
            var list = MusicSongList.Build(new[]
            {
                Song("played", difficulties: new[] { Chart("p1"), Chart("p2") }),
                Song("heard", difficulties: new[] { Chart("h") }),
                Song("both", difficulties: new[] { Chart("b", earlier: "old-b") }),
                Song("never", difficulties: new[] { Chart("") })
            });
            var activity = Activity(
                new[] { State("heard", listens: 4, listenedDay: 9), State("both", listens: 1, listenedDay: 1), State("never", liked: true) },
                ("P1", 2, 5), ("p2", 1, 3), ("old-b", 5, 7), ("b", 1, 2), ("unrelated", 50, 20));

            // Plays: played 3; heard 4 listens; both 1 listen and 6 plays.
            Assert.That(Titles(list.Show(MusicSet.MostPlayed, null, "", activity)), Is.EqualTo(new[] { "both", "heard", "played" }));
            // Last: heard on day 9, both on day 7, played on day 5.
            Assert.That(Titles(list.Show(MusicSet.RecentlyPlayed, null, "", activity)), Is.EqualTo(new[] { "heard", "both", "played" }));
            Assert.That(Titles(list.Show(MusicSet.MostPlayed, MusicSort.Title, "", activity)), Is.EqualTo(new[] { "both", "heard", "played" }));
            Assert.That(Titles(list.Show(MusicSet.RecentlyPlayed, MusicSort.Title, "", activity)), Is.EqualTo(new[] { "both", "heard", "played" }));
        }

        [Test]
        public void ChartsThatShareAHashInOneSetAreCountedOnce()
        {
            var list = MusicSongList.Build(new[]
            {
                Song("twins", difficulties: new[] { Chart("same"), Chart("same", earlier: "same") }),
                Song("other", difficulties: new[] { Chart("x") })
            });
            var activity = Activity(null, ("same", 3, 0), ("x", 4, 0));

            Assert.That(Titles(list.Show(MusicSet.MostPlayed, null, "", activity)), Is.EqualTo(new[] { "other", "twins" }));
        }

        [Test]
        public void TenThousandSongsAreReadOnceAndShownWithoutCopyingRows()
        {
            const int count = 10_000;
            var sets = Enumerable.Range(0, count).Select(i => Song($"Song {i:00000}", bpm: 100 + i % 97)).ToList();
            int datesAsked = 0;
            int ratingsAsked = 0;

            var list = MusicSongList.Build(sets, _ =>
            {
                datesAsked++;
                return Day;
            });

            Assert.That(datesAsked, Is.EqualTo(count));
            Assert.That(list.Songs, Has.Count.EqualTo(count));
            Assert.That(list.Show(MusicSet.AllSongs, null, "", MusicActivity.Empty), Is.SameAs(list.Songs), "the plain list is not copied");

            var sorted = list.Show(MusicSet.AllSongs, MusicSort.Bpm, "", MusicActivity.Empty);
            var found = list.Show(MusicSet.AllSongs, null, "rr>0", MusicActivity.Empty, new SearchContext
            {
                RatingOf = _ =>
                {
                    ratingsAsked++;
                    return 1;
                }
            });

            Assert.That(sorted, Has.Count.EqualTo(count));
            Assert.That(sorted[0], Is.SameAs(list.Find(sorted[0].Key)));
            Assert.That(found, Has.Count.EqualTo(count));
            // The search asks twice per chart, to match it and to order its set, and nothing asks more often.
            Assert.That(ratingsAsked, Is.LessThanOrEqualTo(2 * count));
            Assert.That(datesAsked, Is.EqualTo(count), "showing reads nothing again");
        }

        [Test]
        public void ACancelledBuildOrShowStops()
        {
            var list = MusicSongList.Build(new[] { Song("a"), Song("b") });
            var cancelled = new CancellationToken(canceled: true);

            Assert.Throws<OperationCanceledException>(() => MusicSongList.Build(new[] { Song("a") }, cancellationToken: cancelled));
            Assert.Throws<OperationCanceledException>(() => list.Show(MusicSet.Liked, null, "", MusicActivity.Empty, cancellationToken: cancelled));
        }
    }
}
