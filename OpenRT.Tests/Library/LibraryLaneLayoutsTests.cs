using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Library;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The mode tabs while a library is read: a layout is chosen between, before and after the portions of a scan, and the
    /// tabs, their names, their counts, the rows and the chosen chart agree at every step.
    /// </summary>
    [TestFixture]
    public class LibraryLaneLayoutsTests
    {
        private static readonly KeymodeKey FourK = KeymodeKey.Vsrg(4);
        private static readonly KeymodeKey SixK = KeymodeKey.Vsrg(6);
        private static readonly KeymodeKey FiveOne = KeymodeKey.Vsrg(6, 1UL);
        private static readonly KeymodeKey SevenOne = KeymodeKey.Vsrg(8, 1UL);
        private static readonly KeymodeKey EightK = KeymodeKey.Vsrg(8);
        private static readonly KeymodeKey FourDouble = KeymodeKey.Double(8);

        private readonly List<(string Root, LibraryGameRig Rig)> rigs = new();
        // The game under test; a test that compares two makes a second one.
        private LibraryGameRig rig => rigs[0].Rig;

        [SetUp]
        public void SetUp() => NewRig();

        [TearDown]
        public void TearDown()
        {
            foreach (var (root, game) in rigs)
            {
                game.Dispose();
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
            rigs.Clear();
        }

        private LibraryGameRig NewRig()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-read-layouts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var game = new LibraryGameRig(root);
            rigs.Add((root, game));
            return game;
        }

        // ---------------------------------------------------------------- the library

        // Titles are in the order of the numbers. A chart has a tap in its first and last lane, so that it can be played.
        private static BeatmapSet Song(int number, params KeymodeKey[] layouts)
        {
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { SongName = $"Invented {number:00}", ArtistName = "Nobody", Mapper = "Nobody", Bpm = 120 },
                SetKey = $"lists-{number}",
                ArchivePath = $"charts/lists-{number}.rtm"
            };
            foreach (var layout in layouts)
            {
                var difficulty = new BeatmapDifficulty
                {
                    ParentSet = set,
                    Name = layout.Label,
                    Mode = layout.Mode,
                    KeyCount = layout.KeyCount,
                    ScratchMask = layout.ScratchMask,
                    TwoHalves = layout.IsDouble,
                    OverallDifficulty = 8.0,
                    ChartHash = $"lists-{number}-{layout.Label}",
                    IsLoaded = true,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0 } }
                };
                foreach (var (lane, ms) in new[] { (0, 1200), (layout.KeyCount - 1, 9000) })
                {
                    difficulty.Notes.Add(new HitNote
                    {
                        Column = (byte)lane,
                        StartTime = TimeSpan.FromMilliseconds(ms),
                        EndTime = TimeSpan.FromMilliseconds(ms),
                        TypeString = "tap"
                    });
                }
                set.Difficulties.Add(difficulty);
            }
            return set;
        }

        private static List<BeatmapSet> Mixed() => new()
        {
            Song(0, FourK),
            Song(1, SixK, FiveOne),
            Song(2, SevenOne),
            Song(3, EightK),
            Song(4, FiveOne),
            Song(5, FourK, FourDouble),
            Song(6, SixK)
        };

        // ---------------------------------------------------------------- the game

        private static VsrgSettings Settings(LibraryGameRig game) => game.Get<VsrgSettings>("vsrgSettings");

        private static SongSelectKeymodeTabs Tabs(LibraryGameRig game) => game.Get<SongSelectKeymodeTabs>("keymodeTabs");

        private static ChartList List(LibraryGameRig game) => game.Get<ChartList>("chartList");

        private static List<BeatmapSet> Loaded(LibraryGameRig game) => game.Get<List<BeatmapSet>>("loadedBeatmaps");

        private static object Prepare(LibraryGameRig game, List<BeatmapSet> sets, bool final = false) =>
            game.Call("PrepareLibrary", game.Get<int>("libraryScan"), sets, final, final)!;

        private static void Show(LibraryGameRig game, object prepared) => game.Call("ShowLibrary", prepared);

        private static void Portion(LibraryGameRig game, List<BeatmapSet> sets, bool final = false) =>
            Show(game, Prepare(game, sets, final));

        private static void Choose(LibraryGameRig game, KeymodeKey tab)
        {
            Assert.That(Tabs(game).SelectKeymode(tab) || Tabs(game).ActiveKeymode!.Value.IsInterchangeableWith(tab), Is.True, tab.Label);
            game.Call("ApplyActiveKeymodeSwitch");
        }

        private static void Choose(LibraryGameRig game, BeatmapDifficulty chart) => List(game).Select(chart.ParentSet!, chart);

        // A layout as the header chooses it; its list is made at the next update.
        private static void Play(LibraryGameRig game, KeymodeKey layout)
        {
            game.Call("ChooseLayout", layout);
            game.Call("RelistIfDue");
        }

        private static void TickUntil(LibraryGameRig game, Func<bool> condition, string what) =>
            HangGuard.Until(() =>
            {
                game.Tick();
                return condition();
            }, what);

        // Every tab counts the charts of its lanes and is named by the layout in use; the rows are those that layout lists.
        private static void AssertAgrees(LibraryGameRig game, string when)
        {
            var tabs = Tabs(game);
            var charts = Loaded(game).SelectMany(set => set.Difficulties).ToList();
            var layouts = charts.Select(chart => chart.Keymode).Distinct().ToList();
            var active = tabs.ActiveKeymode!.Value;
            var rows = List(game).Items.Select(item => item.Difficulty).ToList();
            var input = (SongSelectInput)game.Call("SongSelectInputNow")!;

            Assert.That(tabs.Tabs.Select(tab => (tab.Keymode.Label, tab.ChartCount)),
                Is.EqualTo(tabs.Tabs.Select(tab => (InUse(game, tab.Keymode, layouts).Label,
                    charts.Count(chart => tab.Keymode.IsInterchangeableWith(chart.Keymode))))),
                $"the names and counts of the tabs, {when}");
            Assert.That(charts, Has.All.Matches<BeatmapDifficulty>(chart => tabs.Tabs.Count(tab => tab.Keymode.IsInterchangeableWith(chart.Keymode)) == 1),
                $"one tab for each chart, {when}");
            Assert.That(rows.Select(chart => chart.ChartHash),
                Is.EquivalentTo(charts.Where(chart => Settings(game).Layouts.Shows(active, chart.Keymode)).Select(chart => chart.ChartHash)),
                $"the rows of {active.Label}, {when}");
            Assert.That((input.ModeTabs, input.ActiveKeymode),
                Is.EqualTo(((IReadOnlyList<SongSelectKeymodeTab>?)tabs.Tabs, (KeymodeKey?)active)), $"the frame, {when}");
            if (rows.Count > 0)
            {
                Assert.That(rows, Does.Contain(List(game).SelectedDifficulty), $"the chosen chart is listed, {when}");
                Assert.That(game.Get<ChartListItem>("highlighted").Difficulty, Is.SameAs(List(game).SelectedDifficulty), when);
            }
        }

        private static KeymodeKey InUse(LibraryGameRig game, KeymodeKey tab, IReadOnlyList<KeymodeKey> library) =>
            tab.Mode == GameMode.Vsrg ? Settings(game).Layouts.Chosen(tab.KeyCount, library) : tab;

        // ---------------------------------------------------------------- a layout chosen during a read

        [Test]
        public void ALayoutChosenDuringAFirstReadNamesTheTabAndListsItsCharts()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(4).ToList());
            Choose(rig, SevenOne);

            Play(rig, EightK);

            Assert.That(rig.Get<bool>("libraryApplied"), Is.False);
            Assert.That((Tabs(rig).ActiveKeymode, List(rig).Items.Single().Difficulty),
                Is.EqualTo(((KeymodeKey?)EightK, songs[3].Difficulties[0])));
            AssertAgrees(rig, "after the choice");

            Portion(rig, songs);
            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(EightK));
            AssertAgrees(rig, "after the next portion");
        }

        [Test]
        public void ALayoutFromASettingsFileIsTakenAtTheNextUpdate()
        {
            Portion(rig, Mixed(), final: true);

            Settings(rig).ChooseLayout(FiveOne);
            rig.Tick();

            Assert.That(Tabs(rig).Tabs.Single(tab => tab.Keymode.KeyCount == 6).Keymode, Is.EqualTo(FiveOne));
            AssertAgrees(rig, "after the update");
        }

        [Test]
        public void ALayoutChosenBeforeTheFirstPortionNamesItsTab()
        {
            Play(rig, FiveOne);

            Portion(rig, Mixed().Take(3).ToList());

            Assert.That(Tabs(rig).Tabs.Single(tab => tab.Keymode.KeyCount == 6).Keymode, Is.EqualTo(FiveOne));
            AssertAgrees(rig, "at the first portion");
        }

        [Test]
        public void ALayoutOfOtherLanesChosenWhileAPortionIsPreparedKeepsTheListWhole()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(3).ToList());
            var prepared = Prepare(rig, songs.Take(4).ToList());

            // It is made ready again by the choices as they are now.
            Play(rig, FiveOne);
            Show(rig, prepared);
            TickUntil(rig, () => Loaded(rig).Count == 4, "the portion");

            Assert.That(rig.Get<double>("searchDueMs"), Is.NaN, "the rows are those of the portion");
            AssertAgrees(rig, "after the portion");
        }

        [Test]
        public void ALayoutChosenWhileAPortionIsPreparedShowsItsOwnRows()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(3).ToList());
            Choose(rig, SevenOne);
            var prepared = Prepare(rig, songs.Take(4).ToList());

            Play(rig, EightK);
            Show(rig, prepared);
            // The rows of 7K+1 are as many as those of 8K, so it is every row shown that is looked at, not their number.
            TickUntil(rig, () =>
            {
                Assert.That(List(rig).Items.Select(item => item.Difficulty.Keymode), Has.All.EqualTo(EightK),
                    "rows prepared for the layout left are never shown");
                return Loaded(rig).Count == 4 && Settled(rig);
            }, "the rows of 8K");

            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(EightK));
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { songs[3].Difficulties[0] }));
            AssertAgrees(rig, "after the portion");
        }

        [Test]
        public void APortionWithTheFirstChartOfAnotherLayoutLeavesTheListUntilItIsSwitchedOn()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, SevenOne), Song(2, FourDouble) };
            Portion(rig, songs.Take(2).ToList());
            Choose(rig, SevenOne);
            var chosen = songs[1].Difficulties[0];

            Portion(rig, songs);

            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { chosen }));
            AssertAgrees(rig, "after the portion");

            Settings(rig).SetShown(SevenOne, FourDouble, true);
            rig.Tick();

            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { chosen, songs[2].Difficulties[0] }));
            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty), Is.EqualTo(((KeymodeKey?)SevenOne, chosen)));
            AssertAgrees(rig, "after the switch");
        }

        // The only chart of the tab is deleted, and the player goes to a chart of other lanes while the songs are made ready.
        [Test]
        public void ATabThatGoesHandsOverToTheTabOfTheChartChosenMeanwhile()
        {
            var four = Song(0, FourK);
            var six = Song(1, SixK);
            var eight = Song(2, EightK);
            Portion(rig, new List<BeatmapSet> { four, six, eight });
            Choose(rig, SixK);
            Assert.That(List(rig).SelectedSet, Is.SameAs(six));
            var songs = new List<BeatmapSet> { four, eight };
            object ready = Prepare(rig, songs, final: true);

            Choose(rig, eight.Difficulties[0]);
            rig.Call("Hand", ready);
            TickUntil(rig, () => ReferenceEquals(Loaded(rig), songs), "the songs to be shown");

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedSet), Is.EqualTo(((KeymodeKey?)EightK, eight)));
            AssertAgrees(rig, "after the reload");
        }

        // The layout of the tab of 8 lanes holds charts of its own kind before the drop. A new library would give a tab with
        // no choice 7K+1 or 8K ahead of 4K Double, so the layout in use has to be that of the charts held.
        [TestCase("7K+1", "4K Double", false)]
        [TestCase("7K+1", "4K Double", true)]
        [TestCase("4K Double", "8K", false)]
        public void ADroppedChartIsListedByTheLayoutInUse(string inUse, string droppedKind, bool shown)
        {
            Assert.That(KeymodeKey.TryParse(inUse, out var held), Is.True);
            Assert.That(KeymodeKey.TryParse(droppedKind, out var kind), Is.True);
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, held), Song(2, kind) };
            Settings(rig).SetShown(held, kind, shown);
            Portion(rig, songs.Take(2).ToList(), final: true);
            Choose(rig, FourK);
            var added = songs[2];
            rig.Set("dropSelection", new DroppedFile(added.ArchivePath!, DropKind.Chart, DropOutcome.Added, added.ArchivePath));

            Portion(rig, songs);

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty),
                Is.EqualTo(((KeymodeKey?)held, added.Difficulties[0])));
            Assert.That(Settings(rig).Layouts.AlsoShown, Is.EqualTo(new[] { (held, kind) }));
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Does.Contain(added.Difficulties[0]));
            Assert.That(rig.Get<double>("searchDueMs"), Is.NaN, "the rows were prepared for that layout");
            AssertAgrees(rig, "after the portion that brings the dropped chart");
        }

        // ---------------------------------------------------------------- a layout that stays

        [Test]
        public void ALayoutPlayedInStaysWhenSongsOfAnotherArrive()
        {
            var songs = new List<BeatmapSet> { Song(0, EightK), Song(1, SevenOne) };
            Portion(rig, songs.Take(1).ToList(), final: true);
            Choose(rig, EightK);
            rig.Game.StartGameplay(songs[0], songs[0].Difficulties[0]);
            rig.Game.ReturnToSongSelect();

            Portion(rig, songs, final: true);

            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(EightK));
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { songs[0].Difficulties[0] }));
        }

        // The chart is one the chosen layout does not list, so it is played in its own.
        [Test]
        public void APlayInAnotherLayoutLeavesTheChosenOne()
        {
            var songs = new List<BeatmapSet> { Song(0, EightK), Song(1, SevenOne) };
            Play(rig, SevenOne);
            Portion(rig, songs, final: true);

            rig.Game.StartGameplay(songs[0], songs[0].Difficulties[0]);

            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK));
            Assert.That(Settings(rig).Layouts.Choices, Is.EqualTo(new[] { SevenOne }));
        }

        [Test]
        public void AChartTheSearchLeavesOutStaysChosenWhenReadAnew()
        {
            static List<BeatmapSet> Read() => new() { Song(0, SevenOne), Song(1, FourDouble) };
            Settings(rig).SetShown(SevenOne, FourDouble, true);
            Portion(rig, Read(), final: true);
            Choose(rig, SevenOne);
            rig.Set("searchQuery", "Invented 00");
            Portion(rig, Loaded(rig), final: true);
            Choose(rig, Loaded(rig)[1].Difficulties[0]);

            var again = Read();
            Portion(rig, again, final: true);

            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { again[0].Difficulties[0] }));
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(again[1].Difficulties[0]));
        }

        [Test]
        public void TryAgainAfterAReadInTheMiddleOfAPlayKeepsItsKeymode()
        {
            var songs = new List<BeatmapSet> { Song(0, SevenOne), Song(1, FourK) };
            var chart = songs[0].Difficulties[0];
            Settings(rig).SetShown(EightK, SevenOne, true);
            Play(rig, EightK);
            Portion(rig, songs.Take(1).ToList());
            Choose(rig, SevenOne);
            rig.Game.StartGameplay(songs[0], chart);
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK));
            var shown = Loaded(rig);

            // The read ends during the play, after another layout was chosen by a settings file taken over.
            Settings(rig).ChooseLayout(SevenOne);
            rig.Call("Hand", Prepare(rig, songs, final: true));
            for (int i = 0; i < 5; i++) rig.Tick();

            Assert.That(Loaded(rig), Is.SameAs(shown), "a play keeps the list");
            rig.Call("RetryPlay");
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK), "Try again plays as before");

            rig.Game.ReturnToSongSelect();
            TickUntil(rig, () => !ReferenceEquals(Loaded(rig), shown), "the read library");
            rig.Tick();

            Assert.That((Loaded(rig).Count, Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty),
                Is.EqualTo((songs.Count, (KeymodeKey?)SevenOne, chart)));
            AssertAgrees(rig, "back on song select");
        }

        // ---------------------------------------------------------------- the chosen chart

        // The search leaves the 8K chart out of the rows, and it is chosen by its button among the difficulties of its song.
        [TestCase(true)]
        [TestCase(false)]
        public void AChartTheListNoLongerHasIsNotPlayed(bool switchedOff)
        {
            var songs = new List<BeatmapSet> { Song(0, SevenOne, EightK), Song(1, SevenOne) };
            Settings(rig).SetShown(SevenOne, EightK, true);
            Settings(rig).SetShown(FourDouble, SevenOne, true);
            Portion(rig, songs, final: true);
            Choose(rig, SevenOne);
            rig.Set("searchQuery", "7k+1");
            rig.Call("SearchChanged", true);
            TickUntil(rig, () => Settled(rig), "the search");
            var hidden = songs[0].Difficulties[1];
            Choose(rig, songs[0].Difficulties[0]);
            rig.Call("ChooseDifficulty", new ChartListItem(songs[0], hidden));
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(hidden));

            rig.Call("ChooseMode", switchedOff
                ? new SongSelectHit(SongSelectHit.ModeToggleAction, 0, default, EightK)
                : new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, default, FourDouble));
            TickUntil(rig, () => Settled(rig), "the list");
            List(rig).ConfirmSelection();

            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EquivalentTo(songs.Select(song => song.Difficulties[0])));
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Does.Contain(rig.Get<VsrgGameMode>("vsrgGameMode").SourceDifficulty));
        }

        // An osu!mania file with the special style, and its copy without the mark, have the same notes and so the same plays.
        [TestCase(true)]
        [TestCase(false)]
        public void APlayIsMarkedByTheLayoutOfTheChartChosen(bool markedFirst)
        {
            var songs = new List<BeatmapSet> { Song(0, SevenOne), Song(1, EightK) };
            string notes = new('a', 64);
            foreach (var song in songs) song.Difficulties[0].ChartHash = notes;
            rig.Get<PlayStore>("playStore").UpsertAsync(new PlayRecord
            {
                ReplayPath = "Replays/a.ortr",
                ReplaySha256 = new string('b', 64),
                ChartHash = notes,
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = SevenOne.ScratchMask,
                PlayedAtUtc = "2026-12-21T10:00:00.000Z",
                Grade = "A",
                R7Grade = "A",
                Score = 900_000,
                Accuracy = 97.0,
                R7Score = 900_000,
                R7Accuracy = 97.0
            }).GetAwaiter().GetResult();
            Settings(rig).SetShown(SevenOne, EightK, true);
            Portion(rig, songs, final: true);
            Choose(rig, SevenOne);

            var marks = new Dictionary<KeymodeKey, string>();
            foreach (var song in markedFirst ? songs : Enumerable.Reverse(songs))
            {
                Choose(rig, song.Difficulties[0]);
                SongSelectInput input = null!;
                HangGuard.Until(() =>
                {
                    input = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                    return input.ScoreState != ScoreListState.Loading && !input.ScoresStale;
                }, "Song Select scores to settle");
                marks[song.Difficulties[0].Keymode] = input.Scores!.Single().Mods;
            }

            Assert.That((marks[SevenOne], marks[EightK]), Is.EqualTo(("", TextNames.Mode(SevenOne))));
        }

        // ---------------------------------------------------------------- a tab whose rows are still being made

        // No search is due, running or waiting to be shown, so the rows are those that stay.
        private static bool Settled(LibraryGameRig game) =>
            double.IsNaN(game.Get<double>("searchDueMs")) && game.Get<Task?>("searchTask") is not { IsCompleted: false }
            && game.Get<object?>("pendingSearchResult") == null;

        // Enough charts of 6 and of 8 lanes that the rows of a tab are made off the update thread.
        private static List<BeatmapSet> Many() => Enumerable.Range(0, 1_700)
            .Select(i => i < 100 ? Song(i, FourK) : i % 2 == 0 ? Song(i, SevenOne, FourDouble) : Song(i, SixK, FiveOne))
            .ToList();

        [Test]
        public void ALayoutChosenWhileATabWaitsForItsRowsGetsItsOwn()
        {
            Portion(rig, Many());
            Choose(rig, SevenOne);
            Assert.That(List(rig).Items, Is.Empty, "the rows are on their way");

            // The search for the rows of 7K+1 has run and is not yet taken when the other layout is chosen.
            rig.Tick();
            HangGuard.Until(() => rig.Get<Task?>("searchTask") is { IsCompleted: true }, "the search for 7K+1");

            Play(rig, FourDouble);

            TickUntil(rig, () =>
            {
                Assert.That(List(rig).Items.Select(item => item.Difficulty.Keymode), Has.All.EqualTo(FourDouble),
                    "no row of the layout left is ever shown");
                return Settled(rig) && List(rig).Items.Count > 0;
            }, "the rows");
            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(FourDouble));
            Assert.That(List(rig).Items.Select(item => item.Difficulty.Keymode).Distinct(), Is.EqualTo(new[] { FourDouble }));
            AssertAgrees(rig, "when the rows are there");
        }

        [Test]
        public void ALayoutPickedBehindMoreNamesItsTabWhileItsRowsAreMade()
        {
            Portion(rig, Many());
            Choose(rig, FourK);
            int searches = rig.Get<int>("searchGeneration");

            rig.Call("ChooseMode", new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, default, FiveOne));

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).Items.Count), Is.EqualTo(((KeymodeKey?)FiveOne, 0)));
            TickUntil(rig, () => List(rig).Items.Count > 0, "the rows");
            Assert.That(rig.Get<int>("searchGeneration"), Is.EqualTo(searches + 1), "one search for the tab gone to");
            AssertAgrees(rig, "when the rows are there");
        }

        // Opening a chart from a result or a dropped file searches its own song alone and leaves the list to the tab.
        [TestCase("Invented 101", "Invented 101")]
        [TestCase("Invented 05", "")]
        public void AChartOpenedInALargeLibraryIsListedOffTheUpdateThread(string query, string kept)
        {
            Portion(rig, Many(), final: true);
            Choose(rig, FourK);
            TickUntil(rig, () => Settled(rig) && List(rig).Items.Count > 0, "the rows of 4K");
            var song = Loaded(rig)[101];
            var chart = song.Difficulties[0];
            rig.Set("searchQuery", query);

            rig.Call("SelectInSongSelect", song, chart);

            Assert.That(List(rig).Items, Is.Empty, "the rows are on their way");
            Assert.That((rig.Get<string>("searchQuery"), List(rig).SelectedDifficulty), Is.EqualTo((kept, chart)));
            TickUntil(rig, () => Settled(rig) && List(rig).Items.Count > 0, "the rows of 6K");
            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty), Is.EqualTo(((KeymodeKey?)SixK, chart)));
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Does.Contain(chart));
        }

        // The search finds the song by its other difficulty, so it stays, and the list has no row of the chart opened.
        [Test]
        public void AChartOpenedInALargeLibraryStaysChosenBesideASearchThatFindsItsSong()
        {
            Settings(rig).SetShown(SixK, FiveOne, true);
            Portion(rig, Many(), final: true);
            Choose(rig, FourK);
            TickUntil(rig, () => Settled(rig) && List(rig).Items.Count > 0, "the rows of 4K");
            var song = Loaded(rig)[101];
            rig.Set("searchQuery", "5k+1");

            rig.Call("SelectInSongSelect", song, song.Difficulties[0]);
            TickUntil(rig, () => Settled(rig) && List(rig).Items.Count > 0, "the rows of 5K+1");

            Assert.That(List(rig).Items.Select(item => item.Difficulty.Keymode), Has.All.EqualTo(FiveOne));
            Assert.That((rig.Get<string>("searchQuery"), List(rig).SelectedDifficulty), Is.EqualTo(("5k+1", song.Difficulties[0])));
        }

        // ---------------------------------------------------------------- the end of a read

        // The tabs, the chosen chart and the rows as they stand, then the rows of every tab.
        private static string State(LibraryGameRig game)
        {
            var tabs = Tabs(game);
            string Rows() => string.Join(", ", List(game).Items.Select(item => item.Difficulty.ChartHash));
            var lines = new List<string>
            {
                string.Join(", ", tabs.Tabs.Select(tab => $"{tab.Keymode.Label} {tab.ChartCount}/{tab.SongCount}")),
                $"{tabs.ActiveKeymode!.Value.Label} chosen {List(game).SelectedDifficulty?.ChartHash}: {Rows()}"
            };
            foreach (var tab in tabs.Tabs.ToArray())
            {
                Choose(game, tab.Keymode);
                lines.Add($"{tab.Keymode.Label}: {Rows()}");
            }
            return string.Join("\n", lines);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheEndOfAReadInPortionsIsThatOfAReadAtOnce(bool chosenLayouts)
        {
            var whole = NewRig();
            var songs = Mixed();
            // The 8K chart chosen below is listed by both layouts the tab has here.
            foreach (var game in new[] { rig, whole })
            {
                Settings(game).SetShown(SevenOne, EightK, true);
                Settings(game).SetShown(FourDouble, EightK, true);
            }

            Portion(rig, songs.Take(2).ToList());
            AssertAgrees(rig, "at the first portion");
            if (chosenLayouts)
            {
                Play(rig, FiveOne);
                Play(rig, FourDouble);
            }
            Portion(rig, songs.Take(4).ToList());
            AssertAgrees(rig, "at the second portion");
            Choose(rig, SevenOne);
            Choose(rig, Loaded(rig)[3].Difficulties[0]);
            Portion(rig, songs.Take(6).ToList());
            AssertAgrees(rig, "at the third portion");
            Portion(rig, songs, final: true);
            AssertAgrees(rig, "at the end");

            if (chosenLayouts)
            {
                Play(whole, FiveOne);
                Play(whole, FourDouble);
            }
            Portion(whole, Mixed(), final: true);
            Choose(whole, SevenOne);
            Choose(whole, Loaded(whole)[3].Difficulties[0]);

            Assert.That(State(rig), Is.EqualTo(State(whole)));
        }
    }
}
