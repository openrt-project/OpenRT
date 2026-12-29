using System;
using System.Collections.Generic;
using OpenRT.Graphics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>What the player looks at while a library is read: the list, the choice and what a scan started anew shows.</summary>
    [TestFixture]
    public class LibraryViewTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = null!;
        private LibraryGameRig rig = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-view-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            rig = new LibraryGameRig(root);
        }

        [TearDown]
        public void TearDown()
        {
            rig.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        // Titles, artists, makers, tempos and lengths that each order the songs their own way.
        private static BeatmapSet Song(int number)
        {
            var difficulty = SearchTestData.Diff("Normal", od: 8, lengthMs: 60_000 + number * 37 % 101 * 1000, id: $"d{number}");
            difficulty.Mode = GameMode.Vsrg;
            difficulty.KeyCount = 4;
            difficulty.ChartHash = $"view-{number}";
            var set = SearchTestData.Set($"Invented {number * 7 % 101:000}", $"Artist {number * 11 % 101:000}", $"Maker {number * 13 % 101:000}",
                bpm: 100 + number * 17 % 101, difficulties: new[] { difficulty });
            set.ArchivePath = $"charts/view-{number}.rtm";
            return set;
        }

        private ChartList List => rig.Get<ChartList>("chartList");

        private void Portion(List<BeatmapSet> sets)
        {
            var prepared = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), sets, false, false);
            rig.Call("ShowLibrary", prepared);
        }

        private void Frame()
        {
            var screen = rig.Get<SongSelectScreen>("songSelectScreen");
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            canvas.DrawAndRecord("library-view", renderer =>
                screen.Draw(renderer, theme, canvas.Images, (SongSelectInput)rig.Call("SongSelectInputNow")!));
        }

        private RectangleF? RowOf(BeatmapDifficulty difficulty)
        {
            int row = List.Items.Select(item => item.Difficulty).ToList().IndexOf(difficulty);
            return rig.Get<SongSelectScreen>("songSelectScreen").RectOf(SongSelectHit.RowAction, row);
        }

        // The row the list keeps in place: the chosen one while it is in view, else the first in view.
        private BeatmapDifficulty Anchor(BeatmapDifficulty chosen) =>
            RowOf(chosen) != null ? chosen : List.Items.Select(item => item.Difficulty).First(difficulty => RowOf(difficulty) != null);

        [TestCase(SortMode.Title, "")]
        [TestCase(SortMode.Artist, "")]
        [TestCase(SortMode.Mapper, "")]
        [TestCase(SortMode.Bpm, "")]
        [TestCase(SortMode.Length, "")]
        [TestCase(SortMode.Rating, "")]
        [TestCase(SortMode.DateAdded, "")]
        [TestCase(SortMode.Title, "invented")]
        [TestCase(SortMode.Title, "od>7")]
        public void APortionLeavesTheChoiceAndTheRowsInViewWhereTheyAre(SortMode sort, string query)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var shown = Enumerable.Range(0, 40).Select(Song).OrderBy(s => s.Meta.SongName, StringComparer.Ordinal).ToList();
            rig.Set("searchSort", sort);
            rig.Set("searchQuery", query);
            rig.Call("ApplyLibrary", shown, true);
            var screen = rig.Get<SongSelectScreen>("songSelectScreen");
            screen.SynchronousArt = true;
            var chosen = List.Items[20];
            List.Select(chosen.Set, chosen.Difficulty);
            Frame();
            Frame();

            // Scrolled a little past the chosen song, so that it is still in view, and then far from it.
            foreach (float rows in new[] { 2f, 14f })
            {
                screen.Scroll(rows, List.Items.Count);
                Frame();
                Frame();
                var anchor = Anchor(chosen.Difficulty);
                var before = RowOf(anchor)!.Value;

                var more = shown.Concat(Enumerable.Range(shown.Count, 15).Select(Song)).OrderBy(s => s.Meta.SongName, StringComparer.Ordinal).ToList();
                Portion(more);
                shown = more;
                Frame();
                Frame();

                var after = RowOf(anchor);
                Assert.That(after, Is.Not.Null, $"the row stays in view after scrolling {rows} rows");
                Assert.That(after!.Value.Y, Is.EqualTo(before.Y).Within(1f), $"after scrolling {rows} rows");
                Assert.That(List.SelectedDifficulty, Is.SameAs(chosen.Difficulty));
                Assert.That(List.Items, Has.Count.EqualTo(shown.Count));
            }
        }

        // Ratings arrive, or the speed changes, after a portion's rows were sorted and before they are taken over: the list
        // is sorted again, whether that was still to run or had run on the rows of before.
        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void APortionSortedBeforeTheRatingsChangedIsSortedAgain(bool speedChanged, bool sortedBeforeTheTakeover)
        {
            // By song: the rating at normal speed, then at one and a half times.
            var ratings = new Dictionary<string, (double Normal, double Fast)>
            {
                ["view-0"] = (3, 2),
                ["view-1"] = (2, 3),
                ["view-2"] = (1, 1)
            };
            var cache = new RatingCache(Path.Combine(root, "view-ratings.json"), persist: false, rater: difficulty => new ChartRatings
            {
                At =
                {
                    new RateRating { Rate = 1.0, Rr = ratings[difficulty.ChartHash].Normal, RrStatus = RatingStatus.Rated },
                    new RateRating { Rate = 1.5, Rr = ratings[difficulty.ChartHash].Fast, RrStatus = RatingStatus.Rated }
                }
            });
            rig.Set("ratingCache", cache);
            var shownRatings = new ShownRatings(cache);
            rig.Set("shownRatings", shownRatings);
            rig.Set("searchSort", SortMode.Rating);
            // Their titles are in the order of their numbers.
            var songs = Enumerable.Range(0, 3).Select(Song).ToList();
            void Arrive()
            {
                foreach (var song in songs) cache.RateNow(song.Difficulties[0]);
                rig.Call("UpdateRatings");
            }
            IEnumerable<string> Rows() => List.Items.Select(item => item.Difficulty.ChartHash);
            void UntilRows(params string[] expected) => HangGuard.Until(() =>
            {
                rig.Tick();
                return Rows().SequenceEqual(expected);
            }, $"the rows {string.Join(", ", expected)}");

            if (speedChanged) Arrive();
            Portion(songs.Take(2).ToList());
            var prepared = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), songs, false, false);
            if (speedChanged)
            {
                shownRatings.Rate = 1.5;
                rig.Call("RatingDisplayChanged");
            }
            else
            {
                Arrive();
            }
            // The two songs of before, lowest rating first.
            var before = speedChanged ? new[] { "view-0", "view-1" } : new[] { "view-1", "view-0" };
            if (sortedBeforeTheTakeover) UntilRows(before);

            rig.Call("ShowLibrary", prepared);

            UntilRows(speedChanged ? new[] { "view-2", "view-0", "view-1" } : new[] { "view-2", "view-1", "view-0" });
        }

        [Test]
        public void AChartWhoseFileChangedSinceItWasListedIsRatedAnewWithoutScrolling()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string songs = Path.Combine(root, "songs"), folder = Path.Combine(songs, "set");
            Directory.CreateDirectory(folder);
            void Write(int od) => File.WriteAllText(Path.Combine(folder, "chart.osu"),
                "osu file format v14\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n[Metadata]\nTitle:Made Up\nVersion:4K\n\n"
                + $"[Difficulty]\nCircleSize:4\nOverallDifficulty:{od}\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n"
                + "64,192,1000,1,0,0:0:0:0:\n192,192,2000,1,0,0:0:0:0:\n");
            Write(8);
            var cache = new RatingCache(Path.Combine(root, "anew-ratings.json"), persist: false);
            rig.Set("ratingCache", cache);
            rig.Set("shownRatings", new ShownRatings(cache));
            List<BeatmapSet> sets = new OpenRT.Formats.ExternalFolderChartSource(songs).ScanSets().ToList();
            BeatmapDifficulty chart = sets.Single().Difficulties.Single();
            rig.Call("ApplyLibrary", sets, true);
            Frame();
            void AskForTheRowsInView()
            {
                // The question is put again while the queue is busy, as the game does with its next tick.
                HangGuard.Until(() =>
                {
                    rig.Call("UpdateRatings");
                    return rig.Get<object?>("ratedViewItems") != null;
                }, "the rows in view to be asked for");
                HangGuard.Until(() => !cache.Busy, "the ratings");
            }
            AskForTheRowsInView();
            Assert.That(cache.TryGet(chart, out _), Is.True, "rated as it is listed");
            string listed = chart.RatingHash;

            Write(5);
            rig.Call("LoadChartData", sets[0], chart);
            Assert.That(chart.RatingHash, Is.Not.EqualTo(listed));
            Assert.That(cache.TryGet(chart, out _), Is.False, "it is rated by something else now");
            AskForTheRowsInView();

            Assert.That(cache.TryGet(chart, out _), Is.True);
        }

        // Songs of two modes, more charts than the update thread passes over itself.
        private int ShowALargeLibrary()
        {
            const int songs = 2_000;
            var sets = Enumerable.Range(0, songs).Select(number =>
            {
                var set = Song(number);
                set.SetKey = $"both-{number}";
                var seven = SearchTestData.Diff("Seven", od: 8, lengthMs: 60_000, id: $"s{number}");
                seven.Mode = GameMode.Vsrg;
                seven.KeyCount = 7;
                seven.ChartHash = $"seven-{number}";
                seven.ParentSet = set;
                set.Difficulties.Add(seven);
                return set;
            }).ToList();
            Portion(sets);
            Assert.That(List.Items, Has.Count.EqualTo(songs));
            return songs;
        }

        private string? ListMessage => ((SongSelectInput)rig.Call("SongSelectInputNow")!).ListMessage;

        [Test]
        public void ATabOfALargeLibraryIsListedWithoutTheUpdateThreadPassingOverItsCharts()
        {
            int songs = ShowALargeLibrary();
            int shown = List.Items[0].Difficulty.KeyCount;

            Assert.That(rig.Call("CycleKeymodeTab", 1), Is.True);

            Assert.That(List.Items, Is.Empty, "nothing of the tab left can be chosen meanwhile");
            var active = rig.Get<SongSelectKeymodeTabs>("keymodeTabs").ActiveKeymode;
            Assert.That(ListMessage, Is.Not.EqualTo(SongSelectKeymodeTabs.EmptyLibraryMessage(active)), "the tab is not said to be empty");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return List.Items.Count > 0;
            }, "the rows of the tab");
            Assert.That(List.Items, Has.Count.EqualTo(songs));
            Assert.That(List.Items.Select(item => item.Difficulty.KeyCount), Has.None.EqualTo(shown));
            Assert.That(List.Items.Select(item => item.Difficulty), Does.Contain(List.SelectedDifficulty));
        }

        [Test]
        public void ATabWhoseRowsTakeLongSaysThatTheChartsAreRead()
        {
            ShowALargeLibrary();
            Assert.That(rig.Call("CycleKeymodeTab", 1), Is.True);

            // No update step runs, so the rows do not arrive; longer than a wait that stays silent.
            Thread.Sleep(700);

            Assert.That(ListMessage, Is.EqualTo(OpenRT.Texts.SongSelect.LibraryLoading()));
        }

        [Test]
        public void ADroppedChartIsChosenByThePortionThatBringsItAndTheSearchIsCleared()
        {
            var shown = Enumerable.Range(0, 5).Select(Song).OrderBy(s => s.Meta.SongName, StringComparer.Ordinal).ToList();
            rig.Call("ApplyLibrary", shown, true);
            rig.Set("searchQuery", "000");
            var added = Song(50);
            rig.Set("dropSelection", new DroppedFile(added.ArchivePath!, DropKind.Chart, DropOutcome.Added, added.ArchivePath));

            Portion(shown.Append(added).OrderBy(s => s.Meta.SongName, StringComparer.Ordinal).ToList());

            Assert.That(List.SelectedDifficulty, Is.SameAs(added.Difficulties[0]));
            Assert.That(rig.Get<string>("searchQuery"), Is.Empty);
            Assert.That(rig.Get<DroppedFile?>("dropSelection"), Is.Null);
        }

        // The rows made ready with the chart are in another order than the player asks for by now, so they are made again. The
        // player goes to another song meanwhile. A chart of another mode brings its tab along, and only then.
        [TestCase(4)]
        [TestCase(7)]
        public void ADroppedChartIsChosenWhenTheOrderChangesWhileItIsMadeReady(int keys)
        {
            var shown = Enumerable.Range(0, 5).Select(Song).OrderBy(s => s.Meta.SongName, StringComparer.Ordinal).ToList();
            rig.Call("ApplyLibrary", shown, true);
            var added = Song(50);
            added.Difficulties[0].KeyCount = keys;
            var tabs = rig.Get<SongSelectKeymodeTabs>("keymodeTabs");
            rig.Set("dropSelection", new DroppedFile(added.ArchivePath!, DropKind.Chart, DropOutcome.Added, added.ArchivePath));
            object ready = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), shown.Append(added).ToList(), false, false)!;
            rig.Set("searchSort", SortMode.Artist);
            rig.Call("SearchChanged", true);

            rig.Call("ShowLibrary", ready);
            List.SelectNext();
            Assert.That((tabs.ActiveKeymode, List.SelectedDifficulty?.KeyCount, List.Items.Count), Is.EqualTo(((KeymodeKey?)KeymodeKey.Vsrg(4), (int?)4, 5)));
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count == shown.Count + 1;
            }, "the dropped chart");

            Assert.That(List.SelectedDifficulty, Is.SameAs(added.Difficulties[0]));
            Assert.That((tabs.ActiveKeymode, List.Items.Count), Is.EqualTo(((KeymodeKey?)KeymodeKey.Vsrg(keys), keys == 4 ? 6 : 1)));
        }

        [Test]
        public void ASongSavedAgainComesFirstInTheOrderOfDatesOnceItIsRead()
        {
            string pack = Path.GetRelativePath(Path.GetTempPath(), Path.Combine(root, "pack"));
            var written = Enumerable.Range(1, 3).Select(day => new DateTime(2020, 1, day, 12, 0, 0, DateTimeKind.Utc)).ToArray();
            var source = new InventedSource(songs: 3, charts: 1, pack) { Copy = number => ($"saved-{number}", written[number]) };
            void Save(int number, DateTime when)
            {
                written[number] = when;
                string song = Directory.CreateDirectory(Path.Combine(source.Root, $"song-{number:D5}")).FullName;
                Directory.SetLastWriteTimeUtc(song, when);
            }
            for (int i = 0; i < written.Length; i++) Save(i, written[i]);
            rig.Set("songLibrary", new SongLibrary(root, rig.Store) { Sources = () => new SongSource[] { source } });
            rig.Set("searchSort", SortMode.DateAdded);
            // Without ticks in between, so that no search can put a wrong order right.
            string[] Read()
            {
                rig.Call("DiscoverBeatmaps");
                HangGuard.Until(() =>
                {
                    if (rig.Get<object?>("pendingLibrary") is { } ready)
                    {
                        rig.Set("pendingLibrary", null);
                        rig.Call("ShowLibrary", ready);
                    }
                    return !rig.Get<bool>("libraryLoading");
                }, "the songs to be read");
                return List.Items.Select(row => row.Set.SetKey).ToArray();
            }
            Assert.That(Read(), Is.EqualTo(new[] { "saved-2", "saved-1", "saved-0" }));
            // The list is searched once more in this order, which asks for the dates of before.
            rig.Call("ApplyActiveKeymodeSwitch");

            Save(0, written[2].AddDays(1));

            Assert.That(Read(), Is.EqualTo(new[] { "saved-0", "saved-2", "saved-1" }));
        }

        [Test]
        public void AScanStartedAnewMidwayListsTheSongsOfBothAndKeepsTheChoice()
        {
            using var go = new ManualResetEventSlim();
            var first = new InventedSource(songs: 200, charts: 1, name: "first-pack")
            {
                // The second half waits until the other folder has been added.
                Reading = number =>
                {
                    if (number >= 100) go.Wait(HangGuard.Limit);
                }
            };
            var second = new InventedSource(songs: 50, charts: 1, name: "second-pack")
            {
                Copy = number => ($"second-{number}", new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            };
            IReadOnlyList<SongSource> sources = new SongSource[] { first };
            var library = new SongLibrary(root, rig.Store) { Sources = () => sources, Readers = 2 };
            rig.Set("songLibrary", library);
            rig.Call("DiscoverBeatmaps");
            HangGuard.Until(() =>
            {
                rig.Tick();
                return rig.Get<List<BeatmapSet>>("loadedBeatmaps").Count >= 50;
            }, "the first songs");
            var chosen = List.Items[10];
            List.Select(chosen.Set, chosen.Difficulty);

            sources = new SongSource[] { first, second };
            rig.Call("DiscoverBeatmaps");
            go.Set();
            HangGuard.Until(() =>
            {
                rig.Tick();
                return !rig.Get<bool>("libraryLoading");
            }, "both folders to be read");

            Assert.That(rig.Get<List<BeatmapSet>>("loadedBeatmaps"), Has.Count.EqualTo(250));
            Assert.That(List.SelectedDifficulty, Is.SameAs(chosen.Difficulty));
        }

        [Test]
        public void ALongNameIsNotCutInTheMiddleOfACharacter()
        {
            string name = new string('a', 38) + "\U0001F3B5 and more of the name";
            var shorten = typeof(Game).GetMethod("Shortened", BindingFlags.NonPublic | BindingFlags.Static)!;

            string shown = (string)shorten.Invoke(null, new object[] { name })!;

            Assert.That(shown.EnumerateRunes().ToArray(), Has.None.EqualTo(Rune.ReplacementChar), shown);
        }

        [Test]
        public void ASongNewSinceTheRatingsBeganIsRatedAndKeptWhenItIsInView()
        {
            var cache = new RatingCache(Path.Combine(root, "view-ratings.json"), persist: false, rater: _ => new ChartRatings());
            try
            {
                cache.Start(new[] { Song(1) });
                var added = Song(2);

                cache.Prioritize(added.Difficulties);

                HangGuard.Until(() => cache.TryGet(added.Difficulties[0], out _), "the new song's rating");
            }
            finally
            {
                cache.Dispose();
            }
        }
    }
}
