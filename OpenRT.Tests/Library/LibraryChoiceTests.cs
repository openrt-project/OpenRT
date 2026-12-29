using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Library;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The song the player chose stays chosen, whatever a reading, new ratings or another order bring later. Only what the
    /// player types chooses from the songs it finds, also when songs arrive before it is answered. Songs, tab, rows and choice
    /// change together.
    /// </summary>
    [TestFixture]
    public class LibraryChoiceTests
    {
        private string root = null!;
        private LibraryGameRig rig = null!;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-choice-" + Guid.NewGuid().ToString("N"));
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

        private static BeatmapSet Song(int number) => Song(number, "Nobody");

        // Titles are in the order of the numbers.
        private static BeatmapSet Song(int number, string mapper)
        {
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = $"Invented {number:00}", ArtistName = "Nobody", Mapper = mapper, Bpm = 120 },
                SetKey = $"choice-{number:00}",
                ArchivePath = $"charts/choice-{number:00}.rtm"
            };
            return With(set, ("Normal", 4, $"choice-{number:00}"));
        }

        private static BeatmapSet With(BeatmapSet set, params (string Name, int Keys, string Notes)[] charts)
        {
            set.Difficulties.Clear();
            foreach (var (name, keys, notes) in charts)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    ParentSet = set,
                    Name = name,
                    Mode = GameMode.Vsrg,
                    KeyCount = keys,
                    ChartHash = notes,
                    IsLoaded = true
                });
            }
            return set;
        }

        // The same song in another file and with other notes.
        private static BeatmapSet NewerCopyOf(int number, string mapper = "Nobody")
        {
            var set = Song(number, mapper);
            set.ArchivePath = $"charts/choice-{number:00}-newer.rtm";
            set.Difficulties[0].ChartHash += "-newer";
            return set;
        }

        // Five songs, then three by another mapper.
        private static List<BeatmapSet> SongsOfTwoMappers() =>
            Enumerable.Range(1, 8).Select(number => Song(number, number > 5 ? "Somebody" : "Nobody")).ToList();

        private ChartList List => rig.Get<ChartList>("chartList");

        private List<BeatmapSet> Loaded => rig.Get<List<BeatmapSet>>("loadedBeatmaps");

        private void TickUntil(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            rig.Tick();
            return condition();
        }, what);

        private object MadeReady(List<BeatmapSet> sets) => rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), sets, false, false)!;

        private void Portion(List<BeatmapSet> sets) => rig.Call("ShowLibrary", MadeReady(sets));

        private void Choose(BeatmapDifficulty chart) => List.Select(chart.ParentSet!, chart);

        private KeymodeKey Mode => rig.Get<SongSelectKeymodeTabs>("keymodeTabs").ActiveKeymode!.Value;

        private BeatmapDifficulty? Highlighted => rig.Get<ChartListItem?>("highlighted")?.Difficulty;

        private string[] Listed => List.Items.Select(item => item.Set.SetKey).ToArray();

        private bool SearchAnswered() => rig.Get<int>("searchMatches") >= 0 && double.IsNaN(rig.Get<double>("searchDueMs"))
            && rig.Get<Task?>("searchTask") is null or { IsCompleted: true } && rig.Get<object?>("pendingSearchResult") == null;

        // Lets a library that is made ready again arrive, and the search run.
        private void Settle() => TickUntil(
            () => rig.Get<Task?>("preparingAgain") is null or { IsCompleted: true } && rig.Get<object?>("pendingLibrary") == null && SearchAnswered(),
            "the library and the search");

        private void Type(string query)
        {
            rig.Set("searchQuery", query);
            rig.Call("SearchChanged", true);
        }

        private void Search(string query)
        {
            Type(query);
            TickUntil(SearchAnswered, "the search to be answered");
        }

        // The last song is a newer copy of the eleventh, as with an older and a newer download of one map.
        [Test]
        public void TheChosenSongStaysChosenWhenANewerCopyOfItIsReadLater()
        {
            using var go = new ManualResetEventSlim();
            var day = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var source = new InventedSource(songs: 200, charts: 1)
            {
                Copy = number => (number == 10 || number == 199) ? ("twice", day.AddDays(number)) : ($"invented-{number:D5}", day),
                Reading = number =>
                {
                    if (number >= 100) go.Wait(HangGuard.Limit);
                }
            };
            rig.Set("songLibrary", new SongLibrary(root, rig.Store) { Sources = () => new SongSource[] { source }, Readers = 2 });
            rig.Call("DiscoverBeatmaps");
            TickUntil(() => List.Items.Any(item => item.Set.SetKey == "twice"), "the first songs");
            var chosen = List.Items.First(item => item.Set.SetKey == "twice");
            List.Select(chosen.Set, chosen.Difficulty);

            go.Set();
            TickUntil(() => !rig.Get<bool>("libraryLoading"), "the rest to be read");

            Assert.That(Loaded.Single(set => set.SetKey == "twice").Meta.SongName, Is.EqualTo("Invented Song 00199"), "the newer copy is listed");
            Assert.That(List.SelectedSet?.SetKey, Is.EqualTo("twice"));
        }

        // The player looks for a song that is not read yet: the list is empty and the chosen song plays on.
        [Test]
        public void TheFirstSongsAPortionBringsForASearchWithoutAMatchChoose()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs.Take(5).ToList());
            Choose(songs[2].Difficulties[0]);
            Search("somebody");
            Assert.That(List.Items, Is.Empty);
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]), "a search without a match leaves the choice");

            Portion(songs.Where(song => song != songs[5]).ToList());
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[6].Difficulties[0]), "the first song it lists");
            Portion(songs);

            Assert.That(Listed, Is.EqualTo(new[] { "choice-06", "choice-07", "choice-08" }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[6].Difficulties[0]), "later songs move nothing");
        }

        // The one match is replaced by a newer copy, so that the row the list held is gone.
        [Test]
        public void TheChosenSongStaysChosenWhenTheOnlyMatchOfASearchIsReplaced()
        {
            var songs = new[] { 1, 2, 4, 5, 7 }.Select(Song).ToList();
            Portion(songs.Take(4).ToList());
            List.Select(songs[2], songs[2].Difficulties[0]);
            Search("Invented 07");
            Portion(songs);
            Choose(songs[2].Difficulties[0]);
            var newer = Song(7);
            newer.ArchivePath = "charts/newer.rtm";

            Portion(songs.Take(4).Append(newer).ToList());

            Assert.That(List.Items.Select(item => item.Set), Is.EqualTo(new[] { newer }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // A search typed a moment ago chooses from what it lists, also when a portion brings the answer.
        [Test]
        public void ASearchAnsweredByAPortionChoosesFromWhatItLists()
        {
            var songs = new[] { 1, 2, 4, 5, 7 }.Select(Song).ToList();
            Portion(songs.Take(4).ToList());
            List.Select(songs[2], songs[2].Difficulties[0]);
            rig.Set("searchQuery", "Invented 07");
            rig.Call("SearchChanged", false);

            Portion(songs);

            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[4].Difficulties[0]));
        }

        [Test]
        public void TheChosenSongStaysChosenWhenItsNewerCopyNamesItsChartsAnew()
        {
            var songs = new[] { 1, 2, 4, 5 }.Select(Song).ToList();
            Portion(songs);
            List.Select(songs[2], songs[2].Difficulties[0]);
            var newer = Song(4);
            newer.ArchivePath = "charts/newer.rtm";
            newer.Difficulties[0].Name = "Renamed";
            newer.Difficulties[0].ChartHash = "choice-renamed";

            Portion(songs.Select(song => song.SetKey == newer.SetKey ? newer : song).ToList());

            Assert.That(List.SelectedDifficulty, Is.SameAs(newer.Difficulties[0]));
        }

        // ---------------------------------------------------------------- a search that songs come in between

        // The songs were made ready before the player typed. They are shown before the search runs, or while it runs.
        [TestCase(false)]
        [TestCase(true)]
        public void ASearchTypedWhileAPortionIsMadeReadyChoosesFromWhatItLists(bool searchRuns)
        {
            var songs = SongsOfTwoMappers();
            Portion(songs);
            Choose(songs[2].Difficulties[0]);
            var portion = MadeReady(songs.Append(Song(9)).ToList());

            Type("somebody");
            if (searchRuns) rig.Call("UpdateSearch");
            rig.Call("ShowLibrary", portion);
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]), "until the search is answered");
            Settle();

            Assert.That(Loaded, Has.Count.EqualTo(9));
            Assert.That(Listed, Is.EqualTo(new[] { "choice-06", "choice-07", "choice-08" }));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[5].Difficulties[0]));
        }

        [Test]
        public void ASearchTypedOnAfterItsFirstSongsArrivedChoosesFromWhatItLists()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs.Take(5).ToList());
            Choose(songs[2].Difficulties[0]);
            Search("some");
            Portion(songs);
            Choose(songs[2].Difficulties[0]);

            Search("somebody");

            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[5].Difficulties[0]));
        }

        // The answer to the first letters comes when more are typed already, and leaves the chosen song out.
        [Test]
        public void OnlyTheAnswerToWhatIsTypedLastChooses()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs);
            Choose(songs[2].Difficulties[0]);
            Type("somebody");
            rig.Call("UpdateSearch");
            HangGuard.Wait("the first search", rig.Get<Task>("searchTask"));

            rig.Set("searchQuery", "body");
            rig.Call("SearchChanged", false);
            rig.Call("UpdateSearch");
            Assert.That(Listed, Has.Length.EqualTo(3), "the answer to the first search is shown");
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
            TickUntil(SearchAnswered, "the search to be answered");

            Assert.That(Listed, Has.Length.EqualTo(8));
            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        // A chart that the search leaves out can be chosen by its button. Another order is not a new search.
        [Test]
        public void AnotherOrderLeavesAChartChosenBesideTheSearch()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs);
            Search("somebody");
            Choose(songs[2].Difficulties[0]);

            rig.Set("searchSort", SortMode.Mapper);
            rig.Call("SearchChanged", true);
            TickUntil(SearchAnswered, "the new order");

            Assert.That(List.SelectedDifficulty, Is.SameAs(songs[2].Difficulties[0]));
        }

        [TestCase("somebody", false)]
        [TestCase("somebody", true)]
        [TestCase("nothing has this name", false)]
        [TestCase("nothing has this name", true)]
        public void TheNewerCopyOfTheChosenSongIsChosenWhenItArrivesBeforeASearchIsAnswered(string query, bool searchRuns)
        {
            var songs = SongsOfTwoMappers();
            Portion(songs);
            Choose(songs[6].Difficulties[0]);
            var newer = NewerCopyOf(7, "Somebody");
            var portion = MadeReady(songs.Select(song => song.SetKey == newer.SetKey ? newer : song).ToList());

            Type(query);
            if (searchRuns) rig.Call("UpdateSearch");
            rig.Call("ShowLibrary", portion);
            Settle();

            Assert.That(List.SelectedDifficulty, Is.SameAs(newer.Difficulties[0]));
        }

        // ---------------------------------------------------------------- a library made ready for something else

        public enum Change { Typing, Order, Tab, ModeLists, DroppedChart }

        // The reload has new objects of every song and leaves out the chosen one. Before it is taken, the player asks for
        // something else.
        private (List<BeatmapSet> Before, List<BeatmapSet> After) ReloadAskedOtherwise(Change change)
        {
            var before = SongsOfTwoMappers().Append(With(Song(9), ("Hard", 7, "nine"))).ToList();
            Portion(before);
            Choose(before[2].Difficulties[0]);
            var after = SongsOfTwoMappers().Where((_, i) => i != 2).Append(With(Song(9), ("Hard", 7, "nine"))).ToList();
            var library = MadeReady(after);
            switch (change)
            {
                case Change.Typing:
                    Type("Nobody");
                    break;
                case Change.Order:
                    rig.Set("searchSort", SortMode.Mapper);
                    rig.Call("SearchChanged", true);
                    break;
                case Change.Tab:
                    rig.Call("CycleKeymodeTab", 1);
                    break;
                case Change.ModeLists:
                    rig.Get<VsrgSettings>("vsrgSettings").SetListed(KeymodeKey.Vsrg(6), KeymodeKey.Vsrg(6, 1UL), true);
                    rig.Get<VsrgSettings>("vsrgSettings").SetListed(KeymodeKey.Vsrg(6, 1UL), KeymodeKey.Vsrg(6, 1UL), true);
                    break;
                default:
                    rig.Set("dropSelection", new DroppedFile(after[7].ArchivePath!, DropKind.Chart, DropOutcome.Added, after[7].ArchivePath));
                    break;
            }
            var shown = (Loaded, List.Items, Mode, List.Selected, Highlighted);
            rig.Call("ShowLibrary", library);
            Assert.That((Loaded, List.Items, Mode, List.Selected, Highlighted) == shown, Is.True, "nothing of the library is shown yet");
            return (before, after);
        }

        [Test]
        public void ALibraryMadeForSomethingElseIsShownWholeOnceItIsMadeReadyAgain([Values] Change change)
        {
            var (_, after) = ReloadAskedOtherwise(change);

            Settle();

            Assert.That(Loaded, Is.SameAs(after));
            Assert.That(after, Is.SupersetOf(List.Items.Select(item => item.Set)));
            Assert.That(List.Items.Select(item => item.Difficulty.Keymode), Has.All.EqualTo(Mode));
            Assert.That(List.Items, Does.Contain(List.Selected));
            Assert.That(Highlighted, Is.SameAs(List.SelectedDifficulty));
        }

        [Test]
        public void EnterStartsTheChosenSongWhileALibraryIsMadeReadyAgain()
        {
            var (before, _) = ReloadAskedOtherwise(Change.Order);
            var started = new List<BeatmapSet>();
            StartsNoPlay(started);

            List.SelectNext();
            List.ConfirmSelection();

            Assert.That(started, Is.EqualTo(new[] { before[3] }));
            Assert.That(Loaded, Does.Contain(started[0]));
        }

        private void StartsNoPlay(List<BeatmapSet> started) =>
            typeof(ChartList).GetField("OnStartGame", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(List, (Action<BeatmapSet, BeatmapDifficulty>)((set, _) => started.Add(set)));

        // The player types on while a library is made ready again, so it is asked for only once at a time.
        [Test]
        public void NoOtherLibraryIsTakenWhileOneIsMadeReadyAgain()
        {
            Portion(SongsOfTwoMappers());
            var making = new TaskCompletionSource();
            rig.Set("preparingAgain", making.Task);
            var next = SongsOfTwoMappers();
            rig.Call("Hand", MadeReady(next));

            rig.Tick();
            Assert.That(Loaded, Is.Not.SameAs(next));
            making.SetResult();
            rig.Tick();

            Assert.That(Loaded, Is.SameAs(next));
        }

        // The ratings cannot be asked for a moment.
        [Test]
        public void ALibraryThatCannotBeMadeReadyAgainIsShownAsItWasMade()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs.Take(4).ToList());
            var library = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), songs, true, true)!;
            rig.Set("libraryLoading", true);
            var ratings = rig.Get<object>("shownRatings");
            rig.Set("shownRatings", null);
            Type("rr>4");

            rig.Call("ShowLibrary", library);
            HangGuard.Wait("the making that fails", rig.Get<Task>("preparingAgain"));
            rig.Set("shownRatings", ratings);
            library = rig.Get<object>("pendingLibrary");
            rig.Set("pendingLibrary", null);
            rig.Call("ShowLibrary", library);

            Assert.That((Loaded, rig.Get<bool>("libraryLoading")), Is.EqualTo((songs, false)));
            Assert.That(Listed, Has.Length.EqualTo(8), "the rows it was made with");
            Settle();
            Assert.That(Listed, Is.Empty, "no song has a rating");
        }

        [Test]
        public void ASongThatIsGoneIsNotChosenAnyMoreOnceTheSongsWithoutItAreShown()
        {
            var songs = SongsOfTwoMappers();
            Portion(songs);
            Choose(songs[2].Difficulties[0]);
            var without = MadeReady(songs.Where(song => song != songs[2]).ToList());

            Type("nothing has this name");
            rig.Call("UpdateSearch");
            rig.Call("ShowLibrary", without);
            Settle();
            Assert.That((List.SelectedDifficulty, Highlighted), Is.EqualTo(((BeatmapDifficulty?)null, (BeatmapDifficulty?)null)));
            Search("");

            Assert.That(Loaded, Does.Contain(List.SelectedSet));
        }

        // ---------------------------------------------------------------- the tab of a library

        // Only the song's own mode has a tab for it, so the tab goes with the song.
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void TheLastSongOfItsModeLeavesWithItsTab(bool others, bool orderChanges)
        {
            var kept = others ? new List<BeatmapSet> { With(Song(2), ("Hard", 7, "two")) } : new List<BeatmapSet>();
            var last = With(Song(1), ("Hard", 5, "one"));
            Portion(kept.Prepend(last).ToList());
            Assert.That((Mode, List.SelectedSet), Is.EqualTo((KeymodeKey.Vsrg(5), last)));
            var library = rig.Call("PrepareLibrary", rig.Get<int>("libraryScan"), kept, true, true)!;
            if (orderChanges)
            {
                rig.Set("searchSort", SortMode.Mapper);
                rig.Call("SearchChanged", true);
            }

            rig.Call("ShowLibrary", library);
            if (orderChanges) Settle();

            Assert.That((Mode, List.SelectedSet, Highlighted?.ParentSet),
                Is.EqualTo((others ? KeymodeKey.Vsrg(7) : KeymodeKey.Typing, kept.SingleOrDefault(), kept.SingleOrDefault())));
            Assert.That(List.Items.Select(item => item.Set), Is.EqualTo(kept));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheFirstSongsChooseTheTabUnlessThePlayerHas(bool chosen)
        {
            rig.Call("ApplyLibrary", new List<BeatmapSet>(), true);
            if (chosen)
            {
                rig.Call("CycleKeymodeTab", 1);
                rig.Call("CycleKeymodeTab", 1);
            }

            Portion(SongsOfTwoMappers());

            Assert.That((Mode, List.Items.Count), Is.EqualTo(chosen ? (KeymodeKey.Vsrg(7), 0) : (KeymodeKey.Vsrg(4), 8)));
        }

        // The player comes back to the tab they started on, or asks for a chart of its mode on their profile, before the first
        // songs are made ready or meanwhile.
        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public void AnEmptyTabThePlayerChoseStaysWhenTheFirstSongsCome(bool fromTheProfile, bool madeReadyBefore)
        {
            rig.Call("ApplyLibrary", new List<BeatmapSet>(), true);
            var songs = SongsOfTwoMappers();
            object? ready = madeReadyBefore ? MadeReady(songs) : null;
            if (fromTheProfile)
            {
                rig.Call("FindChartFromProfile", KeymodeKey.Typing);
            }
            else
            {
                rig.Call("CycleKeymodeTab", 1);
                rig.Call("CycleKeymodeTab", -1);
            }

            rig.Call("ShowLibrary", ready ?? MadeReady(songs));
            Settle();

            Assert.That(Loaded, Is.SameAs(songs));
            Assert.That((Mode, List.Items.Count), Is.EqualTo((KeymodeKey.Typing, 0)));

            rig.Call("ApplyLibrary", SongsOfTwoMappers(), true);

            Assert.That(Mode, Is.EqualTo(KeymodeKey.Typing), "after another reading");
        }

        // Every song is of a mode that has a tab only while it has songs, and lies on a drive that is away for one reading.
        [Test]
        public void ATabThatStandsInForALostOneGivesWayWhenTheSongsComeBack()
        {
            var songs = new List<BeatmapSet> { With(Song(1), ("Hard", 5, "one")), With(Song(2), ("Hard", 5, "two")) };
            rig.Call("ApplyLibrary", songs, true);
            Assert.That(Mode, Is.EqualTo(KeymodeKey.Vsrg(5)));

            rig.Call("ApplyLibrary", new List<BeatmapSet>(), true);
            Assert.That(Mode, Is.EqualTo(KeymodeKey.Typing));
            rig.Call("ApplyLibrary", songs, true);

            Assert.That((Mode, List.Items.Count), Is.EqualTo((KeymodeKey.Vsrg(5), 2)));
        }

        // ---------------------------------------------------------------- a chart that is handed in

        // The search lists the song, and may leave this difficulty of it out.
        [TestCase("", false)]
        [TestCase("od>8", false)]
        [TestCase("od>8", true)]
        public void AChartGoneToFromElsewhereIsToldOnce(string query, bool chosenBefore)
        {
            var song = With(Song(1), ("Easy", 4, "easy"), ("Hard", 4, "hard"));
            song.Difficulties[1].OverallDifficulty = 9;
            Portion(new List<BeatmapSet> { song, With(Song(2), ("Hard", 7, "seven")) });
            if (!chosenBefore) rig.Call("CycleKeymodeTab", 1);
            if (query.Length > 0) Search(query);
            if (chosenBefore) Choose(song.Difficulties[0]);
            var told = new List<BeatmapDifficulty>();
            List.OnDifficultySelected += (_, chart) => told.Add(chart);

            rig.Call("SelectInSongSelect", song, song.Difficulties[0]);

            Assert.That(told, Is.EqualTo(new[] { song.Difficulties[0] }));
            Assert.That((Mode, List.SelectedDifficulty), Is.EqualTo((KeymodeKey.Vsrg(4), song.Difficulties[0])));
        }

        // The song keeps a chart of the same name in another mode, which this tab does not list.
        [TestCase("", 2)]
        [TestCase("nothing has this name", 0)]
        public void TheSongPlayingIsChosenWhenOnlyAnotherModeStillHasTheChosenChart(string query, int rows)
        {
            var playing = Song(2);
            var before = With(Song(4), ("Hard", 4, "four"), ("Hard", 7, "seven"));
            Portion(new List<BeatmapSet> { Song(1), playing, before });
            Assert.That(Mode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Choose(before.Difficulties[0]);
            Search(query);
            rig.Set("currentBeatmapSet", playing);
            rig.Set("currentDifficulty", playing.Difficulties[0]);

            Portion(new List<BeatmapSet> { Song(1), playing, With(NewerCopyOf(4), ("Hard", 7, "seven")) });

            Assert.That(List.Items, Has.Count.EqualTo(rows));
            Assert.That(List.SelectedDifficulty, Is.SameAs(playing.Difficulties[0]));
        }

        // ---------------------------------------------------------------- the same chart in a song read anew

        private void ReadAnew(BeatmapSet before, int chosen, BeatmapSet after, int expected)
        {
            var other = With(Song(1), ("First of its mode", 4, "other-4"), ("First of its mode", 7, "other-7"));
            Portion(new List<BeatmapSet> { other, before });
            var chart = before.Difficulties[chosen];
            var tabs = rig.Get<SongSelectKeymodeTabs>("keymodeTabs");
            if (tabs.SelectKeymode(chart.Keymode)) rig.Call("ApplyActiveKeymodeSwitch");
            Choose(chart);

            Portion(new List<BeatmapSet> { other, after });

            Assert.That(List.SelectedDifficulty, Is.SameAs(after.Difficulties[expected]));
        }

        [Test]
        public void OfTwoChartsOfOneNameTheOneOfTheSameKeymodeStaysChosen() => ReadAnew(
            With(Song(4), ("Hard", 4, "four"), ("Hard", 7, "seven")), 1,
            With(NewerCopyOf(4), ("Hard", 4, "four-newer"), ("Hard", 5, "five"), ("Hard", 7, "seven-newer")), 2);

        [Test]
        public void OfTwoChartsOfOneNameTheOneWithTheSameNotesStaysChosen() => ReadAnew(
            With(Song(4), ("Hard", 4, "one"), ("Hard", 4, "two")), 1,
            With(NewerCopyOf(4), ("Hard", 4, "new"), ("Hard", 4, "one"), ("Hard", 4, "two")), 2);

        [Test]
        public void OfTwoChartsWithTheSameNotesTheOneOfTheSameNameStaysChosen() => ReadAnew(
            With(Song(4), ("Hard", 4, "same"), ("Hard without a voice", 4, "same")), 1,
            With(NewerCopyOf(4), ("New", 4, "new"), ("Hard", 4, "same"), ("Hard without a voice", 4, "same")), 2);

        [Test]
        public void TheNotesDecideBeforeTheNameWhenChartsAreNamedAnew() => ReadAnew(
            With(Song(4), ("Hard", 4, "one"), ("Insane", 4, "two")), 0,
            With(NewerCopyOf(4), ("Hard", 4, "two"), ("Normal", 4, "one")), 1);
    }
}
