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
    /// The mode lists while a library is read: what each keymode lists is told anew between, before and after the portions
    /// of a scan, and the tabs, their counts, the rows and the chosen chart go by one set of lists at every step.
    /// </summary>
    [TestFixture]
    public class LibraryModeListsTests
    {
        private static readonly KeymodeKey FourK = KeymodeKey.Vsrg(4);
        private static readonly KeymodeKey SixK = KeymodeKey.Vsrg(6);
        private static readonly KeymodeKey FiveOne = KeymodeKey.Vsrg(6, 1UL);
        private static readonly KeymodeKey SevenOne = KeymodeKey.Vsrg(8, 1UL);
        private static readonly KeymodeKey EightK = KeymodeKey.Vsrg(8);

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
            string root = Path.Combine(Path.GetTempPath(), "openrt-read-lists-" + Guid.NewGuid().ToString("N"));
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
            Song(5, FourK, SevenOne),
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

        private static void Choose(LibraryGameRig game, KeymodeKey mode)
        {
            Assert.That(Tabs(game).SelectKeymode(mode) || Tabs(game).ActiveKeymode == mode, Is.True, mode.Label);
            game.Call("ApplyActiveKeymodeSwitch");
        }

        private static void Choose(LibraryGameRig game, BeatmapDifficulty chart) => List(game).Select(chart.ParentSet!, chart);

        private static void TickUntil(LibraryGameRig game, Func<bool> condition, string what) =>
            HangGuard.Until(() =>
            {
                game.Tick();
                return condition();
            }, what);

        private static bool ShowsTheListsSet(LibraryGameRig game) => ReferenceEquals(Tabs(game).Lists, Settings(game).Lists);

        // 8K takes 7K+1 charts over from their own tab, and 5K+1 charts leave 6K for a tab of their own.
        private static void MoveLayouts(VsrgSettings settings)
        {
            settings.SetListed(EightK, SevenOne, true);
            settings.SetListed(SevenOne, SevenOne, false);
            settings.SetListed(FiveOne, FiveOne, true);
            settings.SetListed(SixK, FiveOne, false);
        }

        // The tabs, their counts, the rows and the chosen chart are all those of the lists the tabs go by.
        private static void AssertAgrees(LibraryGameRig game, string when)
        {
            var tabs = Tabs(game);
            var lists = tabs.Lists;
            var charts = Loaded(game).SelectMany(set => set.Difficulties).ToList();
            var active = tabs.ActiveKeymode!.Value;
            var rows = List(game).Items.Select(item => item.Difficulty).ToList();
            var input = (SongSelectInput)game.Call("SongSelectInputNow")!;

            Assert.That(tabs.Tabs.Select(tab => (tab.Keymode.Label, tab.ChartCount)),
                Is.EqualTo(tabs.Tabs.Select(tab => (tab.Keymode.Label, charts.Count(chart => lists.Lists(tab.Keymode, chart.Keymode))))),
                $"the counts of the tabs, {when}");
            Assert.That(charts.SelectMany(chart => lists.ModesOf(chart.Keymode)).Distinct(),
                Is.SubsetOf(tabs.Tabs.Select(tab => tab.Keymode)), $"a tab for every list with charts, {when}");
            Assert.That(rows.Select(chart => chart.ChartHash),
                Is.EquivalentTo(charts.Where(chart => lists.Lists(active, chart.Keymode)).Select(chart => chart.ChartHash)),
                $"the rows of {active.Label}, {when}");
            Assert.That((input.Lists, input.ModeTabs, input.ActiveKeymode),
                Is.EqualTo((lists, (IReadOnlyList<SongSelectKeymodeTab>?)tabs.Tabs, (KeymodeKey?)active)), $"the frame, {when}");
            if (rows.Count > 0)
            {
                Assert.That(rows, Does.Contain(List(game).SelectedDifficulty), $"the chosen chart is listed, {when}");
                Assert.That(game.Get<ChartListItem>("highlighted").Difficulty, Is.SameAs(List(game).SelectedDifficulty), when);
            }
        }

        // ---------------------------------------------------------------- a list told anew during a read

        [Test]
        public void AListToldAnewDuringAFirstReadShowsBeforeTheReadEnds()
        {
            var songs = Mixed();
            Portion(rig, songs.Take(3).ToList());

            MoveLayouts(Settings(rig));
            TickUntil(rig, () => ShowsTheListsSet(rig), "the lists to be shown");

            Assert.That(rig.Get<bool>("libraryApplied"), Is.False);
            AssertAgrees(rig, "after the lists changed");
        }

        [Test]
        public void APortionMadeByTheOldListsIsNotShownWithItsOldTabs()
        {
            var songs = new List<BeatmapSet> { Song(0, SixK, FiveOne), Song(1, FiveOne), Song(2, SixK), Song(3, FiveOne) };
            Portion(rig, songs.Take(2).ToList());
            var stale = Prepare(rig, songs);
            Settings(rig).SetListed(FiveOne, FiveOne, true);
            Settings(rig).SetListed(SixK, FiveOne, false);
            TickUntil(rig, () => ShowsTheListsSet(rig), "the lists to be shown");

            Show(rig, stale);
            Assert.That(ShowsTheListsSet(rig), Is.True, "the lists stay those told last");
            AssertAgrees(rig, "after the portion of before");

            TickUntil(rig, () => Loaded(rig).Count == songs.Count, "the songs of the portion");
            Assert.That(ShowsTheListsSet(rig), Is.True);
            AssertAgrees(rig, "after the portion was made anew");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AListToldAnewBeforeTheFirstPortionIsTheOneItIsShownWith(bool whilePrepared)
        {
            var songs = Mixed();
            if (!whilePrepared) MoveLayouts(Settings(rig));
            var first = Prepare(rig, songs.Take(3).ToList());
            if (whilePrepared) MoveLayouts(Settings(rig));

            Show(rig, first);
            Assert.That(Loaded(rig).Count == 0 || ShowsTheListsSet(rig), Is.True, "never with the lists of before");
            TickUntil(rig, () => Loaded(rig).Count > 0, "the first songs");

            Assert.That(ShowsTheListsSet(rig), Is.True);
            AssertAgrees(rig, "at the first portion");
        }

        // One made anew for changed lists can be ready after a later one, which is waiting to be shown or shown already.
        [TestCase(false)]
        [TestCase(true)]
        public void AnOlderPortionReadyLateDoesNotReplaceALaterOne(bool laterStillWaits)
        {
            var songs = Mixed();
            Portion(rig, songs.Take(2).ToList());
            var older = Prepare(rig, songs.Take(3).ToList());
            var later = Prepare(rig, songs.Take(5).ToList());

            if (laterStillWaits)
            {
                rig.Call("Hand", later);
                rig.Call("Hand", older);
                rig.Tick();
            }
            else
            {
                Show(rig, later);
                Show(rig, older);
            }

            Assert.That(Loaded(rig), Has.Count.EqualTo(5));
            AssertAgrees(rig, "after the older portion");
        }

        [Test]
        public void APortionWithTheFirstChartOfALayoutListedElsewhereAddsItThere()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, EightK), Song(2, SevenOne) };
            Settings(rig).SetListed(EightK, SevenOne, true);
            Settings(rig).SetListed(SevenOne, SevenOne, false);
            Portion(rig, songs.Take(2).ToList());
            Choose(rig, EightK);
            var chosen = songs[1].Difficulties[0];

            Portion(rig, songs);

            AssertAgrees(rig, "after the portion");
            Assert.That(List(rig).Items.Select(item => item.Difficulty), Is.EqualTo(new[] { chosen, songs[2].Difficulties[0] }));
            Assert.That(Tabs(rig).Tabs.Single(tab => tab.Keymode == SevenOne).ChartCount, Is.Zero);
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(chosen));
        }

        [Test]
        public void ATabThatAPortionEmptiesHandsOverToTheChosenChartsKeymode()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, FiveOne), Song(2, FiveOne) };
            Portion(rig, songs.Take(2).ToList());
            Choose(rig, SixK);
            var chosen = songs[1].Difficulties[0];
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(chosen));

            Settings(rig).SetListed(FiveOne, FiveOne, true);
            Settings(rig).SetListed(SixK, FiveOne, false);
            Portion(rig, songs);

            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(FiveOne));
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(chosen));
            AssertAgrees(rig, "after the portion");
        }

        // The only chart of the tab's own layout is deleted, and the tab is told to leave the other layout out. The player goes
        // to a chart of that one while the songs are made ready.
        [Test]
        public void ATabThatGoesHandsOverToTheKeymodeOfTheChartChosenMeanwhile()
        {
            var four = Song(0, FourK);
            var six = Song(1, SixK);
            var five = Song(2, FiveOne);
            Portion(rig, new List<BeatmapSet> { four, six, five });
            Choose(rig, SixK);
            Assert.That(List(rig).SelectedSet, Is.SameAs(six));
            Settings(rig).SetListed(FiveOne, FiveOne, true);
            Settings(rig).SetListed(SixK, FiveOne, false);
            var songs = new List<BeatmapSet> { four, five };
            object ready = Prepare(rig, songs, final: true);

            Choose(rig, five.Difficulties[0]);
            rig.Call("Hand", ready);
            TickUntil(rig, () => ReferenceEquals(Loaded(rig), songs), "the songs to be shown");

            Assert.That((Tabs(rig).ActiveKeymode, List(rig).SelectedSet), Is.EqualTo(((KeymodeKey?)FiveOne, five)));
            AssertAgrees(rig, "after the reload");
        }

        [Test]
        public void ADroppedChartIsChosenInTheTabThatListsIt()
        {
            var songs = new List<BeatmapSet> { Song(0, FourK), Song(1, EightK), Song(2, SevenOne) };
            Settings(rig).SetListed(EightK, SevenOne, true);
            Portion(rig, songs.Take(2).ToList(), final: true);
            Choose(rig, EightK);
            var added = songs[2];
            rig.Set("dropSelection", new DroppedFile(added.ArchivePath!, DropKind.Chart, DropOutcome.Added, added.ArchivePath));

            Portion(rig, songs);

            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(EightK));
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(added.Difficulties[0]));
            AssertAgrees(rig, "after the portion that brings the dropped chart");
        }

        [Test]
        public void AChartTheSearchLeavesOutStaysChosenInAKeymodeThatListsItWhenReadAnew()
        {
            static List<BeatmapSet> Read() => new() { Song(0, EightK), Song(1, SevenOne) };
            Settings(rig).SetListed(EightK, SevenOne, true);
            Portion(rig, Read(), final: true);
            Choose(rig, EightK);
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
            Settings(rig).SetListed(EightK, SevenOne, true);
            Portion(rig, songs.Take(1).ToList());
            Choose(rig, EightK);
            rig.Game.StartGameplay(songs[0], chart);
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK));
            var shown = (Loaded(rig), Tabs(rig).Lists, Tabs(rig).ActiveKeymode);

            // The read ends during the play, after 8K was told to leave the layout.
            Settings(rig).SetListed(EightK, SevenOne, false);
            rig.Call("Hand", Prepare(rig, songs, final: true));
            for (int i = 0; i < 5; i++) rig.Tick();

            Assert.That((Loaded(rig), Tabs(rig).Lists, Tabs(rig).ActiveKeymode), Is.EqualTo(shown), "a play keeps the list");
            rig.Call("RetryPlay");
            Assert.That(rig.Get<VsrgGameMode>("vsrgGameMode").Keymode, Is.EqualTo(EightK), "Try again plays as before");

            rig.Game.ReturnToSongSelect();
            TickUntil(rig, () => !rig.Get<bool>("libraryLoading") && ShowsTheListsSet(rig), "the read library");

            Assert.That(Loaded(rig), Has.Count.EqualTo(songs.Count));
            Assert.That(Tabs(rig).ActiveKeymode, Is.EqualTo(SevenOne), "the chosen chart's keymode takes the emptied tab's place");
            Assert.That(List(rig).SelectedDifficulty, Is.SameAs(chart));
            AssertAgrees(rig, "back on song select");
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

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void TheEndOfAReadInPortionsIsThatOfAReadAtOnce(bool changed, bool shownByAPortion)
        {
            var whole = NewRig();
            var songs = Mixed();
            var tab = changed ? EightK : SixK;
            // The chart the player picks, of the second or the fourth song.
            int picked = changed ? 3 : 1;

            Portion(rig, songs.Take(2).ToList());
            AssertAgrees(rig, "at the first portion");
            if (changed)
            {
                MoveLayouts(Settings(rig));
                if (!shownByAPortion) TickUntil(rig, () => ShowsTheListsSet(rig), "the lists to be shown");
            }
            Portion(rig, songs.Take(4).ToList());
            AssertAgrees(rig, "at the second portion");
            Choose(rig, tab);
            Choose(rig, Loaded(rig)[picked].Difficulties[0]);
            Portion(rig, songs.Take(6).ToList());
            AssertAgrees(rig, "at the third portion");
            Portion(rig, songs, final: true);
            AssertAgrees(rig, "at the end");

            if (changed) MoveLayouts(Settings(whole));
            Portion(whole, Mixed(), final: true);
            Choose(whole, tab);
            Choose(whole, Loaded(whole)[picked].Difficulties[0]);

            Assert.That(State(rig), Is.EqualTo(State(whole)));
        }
    }
}
