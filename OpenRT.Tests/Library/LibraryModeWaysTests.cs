using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Library;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Library
{
    /// <summary>
    /// The mode tabs while a library is read: a way to play is chosen between, before and after the portions of a scan, and
    /// the tabs, their names, their counts, the rows and the chosen chart agree at every step.
    /// </summary>
    [TestFixture]
    public class LibraryModeWaysTests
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
            string root = Path.Combine(Path.GetTempPath(), "openrt-read-ways-" + Guid.NewGuid().ToString("N"));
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

        // A way as the header chooses it.
        private static void Play(LibraryGameRig game, KeymodeKey way) => game.Call("ChooseWay", way);

        private static void TickUntil(LibraryGameRig game, Func<bool> condition, string what) =>
            HangGuard.Until(() =>
            {
                game.Tick();
                return condition();
            }, what);

        // Every tab counts the charts of its lanes and is named by the way chosen; the rows are those of the tab shown.
        private static void AssertAgrees(LibraryGameRig game, string when)
        {
            var tabs = Tabs(game);
            var charts = Loaded(game).SelectMany(set => set.Difficulties).ToList();
            var layouts = charts.Select(chart => chart.Keymode).Distinct().ToList();
            var active = tabs.ActiveKeymode!.Value;
            var rows = List(game).Items.Select(item => item.Difficulty).ToList();
            var input = (SongSelectInput)game.Call("SongSelectInputNow")!;

            Assert.That(tabs.Tabs.Select(tab => (tab.Keymode.Label, tab.ChartCount)),
                Is.EqualTo(tabs.Tabs.Select(tab => (Settings(game).Ways.PlayIn(tab.Keymode, layouts).Label,
                    charts.Count(chart => tab.Keymode.IsInterchangeableWith(chart.Keymode))))),
                $"the names and counts of the tabs, {when}");
            Assert.That(charts, Has.All.Matches<BeatmapDifficulty>(chart => tabs.Tabs.Count(tab => tab.Keymode.IsInterchangeableWith(chart.Keymode)) == 1),
                $"one tab for each chart, {when}");
            Assert.That(rows.Select(chart => chart.ChartHash),
                Is.EquivalentTo(charts.Where(chart => active.IsInterchangeableWith(chart.Keymode)).Select(chart => chart.ChartHash)),
                $"the rows of {active.Label}, {when}");
            Assert.That((input.ModeTabs, input.ActiveKeymode),
                Is.EqualTo(((IReadOnlyList<SongSelectKeymodeTab>?)tabs.Tabs, (KeymodeKey?)active)), $"the frame, {when}");
            if (rows.Count > 0)
            {
                Assert.That(rows, Does.Contain(List(game).SelectedDifficulty), $"the chosen chart is listed, {when}");
                Assert.That(game.Get<ChartListItem>("highlighted").Difficulty, Is.SameAs(List(game).SelectedDifficulty), when);
            }
        }

        // ---------------------------------------------------------------- a way chosen during a read

        [Test]
        public void AWayChosenDuringAFirstReadNamesTheTabAndKeepsTheRows()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(4).ToList());
            Choose(rig, SevenOne);
            var rows = List(rig).Items;
            var chosen = List(rig).SelectedDifficulty;

            Play(rig, FourDouble);

            Assert.That(rig.Get<bool>("libraryApplied"), Is.False);
            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty), Is.EqualTo(((KeymodeKey?)FourDouble, chosen)));
            Assert.That(List(rig).Items, Is.SameAs(rows), "neither searched nor sorted again");
            AssertAgrees(rig, "after the choice");

            Portion(rig, songs);
            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(FourDouble));
            AssertAgrees(rig, "after the next portion");
        }

        [Test]
        public void AWayFromASettingsFileNamesTheTabsAtTheNextUpdate()
        {
            Portion(rig, Mixed(), final: true);

            Settings(rig).ChooseWay(FiveOne);
            rig.Tick();

            Assert.That(Tabs(rig).Tabs.Single(tab => tab.Keymode.KeyCount == 6).Keymode, Is.EqualTo(FiveOne));
            AssertAgrees(rig, "after the update");
        }

        [Test]
        public void AWayChosenBeforeTheFirstPortionNamesItsTab()
        {
            Play(rig, FiveOne);

            Portion(rig, Mixed().Take(3).ToList());

            Assert.That(Tabs(rig).Tabs.Single(tab => tab.Keymode.KeyCount == 6).Keymode, Is.EqualTo(FiveOne));
            AssertAgrees(rig, "at the first portion");
        }

        [Test]
        public void AWayChosenWhileAPortionIsPreparedNamesTheTabWithItsSongs()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(3).ToList());
            Choose(rig, SevenOne);
            var prepared = Prepare(rig, songs.Take(4).ToList());

            Play(rig, FourDouble);
            Show(rig, prepared);
            TickUntil(rig, () => Loaded(rig).Count == 4, "the portion");

            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(FourDouble));
            AssertAgrees(rig, "after the portion");
        }

        [Test]
        public void APortionWithTheFirstChartOfAnotherLayoutJoinsTheTabShown()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, SevenOne), Song(2, FourDouble) };
            Portion(rig, songs.Take(2).ToList());
            Choose(rig, SevenOne);
            var chosen = songs[1].Difficulties[0];

            Portion(rig, songs);

            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { chosen, songs[2].Difficulties[0] }));
            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty), Is.EqualTo(((KeymodeKey?)SevenOne, chosen)));
            AssertAgrees(rig, "after the portion");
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

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedSet), Is.EqualTo(((KeymodeKey?)SevenOne, eight)));
            AssertAgrees(rig, "after the reload");
        }

        [Test]
        public void ADroppedChartIsChosenInTheTabOfItsLanes()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, SevenOne), Song(2, FourDouble) };
            Portion(rig, songs.Take(2).ToList(), final: true);
            Choose(rig, FourK);
            var added = songs[2];
            rig.Set("dropSelection", new DroppedFile(added.ArchivePath!, DropKind.Chart, DropOutcome.Added, added.ArchivePath));

            Portion(rig, songs);

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty),
                Is.EqualTo(((KeymodeKey?)SevenOne, added.Difficulties[0])));
            AssertAgrees(rig, "after the portion that brings the dropped chart");
        }

        [Test]
        public void AChartTheSearchLeavesOutStaysChosenWhenReadAnew()
        {
            static List<BeatmapSet> Read() => new() { Song(0, SevenOne), Song(1, FourDouble) };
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
            Play(rig, EightK);
            Portion(rig, songs.Take(1).ToList());
            Choose(rig, SevenOne);
            rig.Game.StartGameplay(songs[0], chart);
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK));
            var shown = Loaded(rig);

            // The read ends during the play, after another way was chosen by a settings file taken over.
            Settings(rig).ChooseWay(FourDouble);
            rig.Call("Hand", Prepare(rig, songs, final: true));
            for (int i = 0; i < 5; i++) rig.Tick();

            Assert.That(Loaded(rig), Is.SameAs(shown), "a play keeps the list");
            rig.Call("RetryPlay");
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK), "Try again plays as before");

            rig.Game.ReturnToSongSelect();
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading"), "the read library");

            Assert.That((Loaded(rig).Count, Tabs(rig).ActiveKeymode, List(rig).SelectedDifficulty),
                Is.EqualTo((songs.Count, (KeymodeKey?)FourDouble, chart)));
            AssertAgrees(rig, "back on song select");
        }

        // ---------------------------------------------------------------- a tab whose rows are still being made

        // Enough charts of 6 and of 8 lanes that the rows of a tab are made off the update thread.
        private static List<BeatmapSet> Many() => Enumerable.Range(0, 1_700)
            .Select(i => i < 100 ? Song(i, FourK) : i % 2 == 0 ? Song(i, SevenOne, FourDouble) : Song(i, SixK, FiveOne))
            .ToList();

        [Test]
        public void AWayChosenWhileATabWaitsForItsRowsNeitherSearchesAgainNorDropsThem()
        {
            Portion(rig, Many());
            Choose(rig, SevenOne);
            var awaited = List(rig).Items;
            Assert.That(awaited, Is.Empty, "the rows are on their way");
            int searches = rig.Get<int>("searchGeneration");

            Play(rig, FourDouble);

            Assert.That((List(rig).Items, rig.Get<int>("searchGeneration")), Is.EqualTo((awaited, searches)));
            TickUntil(rig, () => List(rig).Items.Count > 0, "the rows");
            Assert.That(rig.Get<int>("searchGeneration"), Is.EqualTo(searches));
            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(FourDouble));
            AssertAgrees(rig, "when the rows are there");
        }

        [Test]
        public void AWayPickedBehindMoreNamesItsTabWhileItsRowsAreMade()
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
        public void TheEndOfAReadInPortionsIsThatOfAReadAtOnce(bool chosenWays)
        {
            var whole = NewRig();
            var songs = Mixed();

            Portion(rig, songs.Take(2).ToList());
            AssertAgrees(rig, "at the first portion");
            if (chosenWays)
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

            if (chosenWays)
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
