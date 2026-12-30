using System.Linq;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Beatmaps.Filtering;
using OpenRT.Configuration;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Notifications;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The chosen song of song select, in the game itself: its own list, tabs, search, library and preview code, driven by
    /// the keys and pointer presses of the real input layers on the silent device. What the last frame drew is set by hand,
    /// except where the list has to move or a list of modes is open, and a selection loads only when a test lets it, so
    /// nothing depends on how fast the machine is.
    /// </summary>
    [TestFixture]
    public class SongSelectChoiceTests
    {
        private MusicTestLibrary library = null!;
        private List<BeatmapSet> sets = null!;
        private Game game = null!;
        private InputStack stack = null!;
        private string data = "";
        private double pointerMs;
        // For the tests whose list has to move: null where there is no Vulkan device to draw with.
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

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
            library = new MusicTestLibrary();
            data = Path.Combine(library.Root, "data");
            Directory.CreateDirectory(data);
            sets = ReadLibrary();
            var skins = new SkinManager(Path.Combine(data, "Skins"));
            var mods = new ModManager();
            var scores = new ScoreProcessor();
            var environment = new SettingsEnvironment(skins, library.Audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            var database = OpenRtDatabase.Open(data);
            var writes = new DatabaseWriteQueue(database);
            var plays = new PlayStore(database, writes);
            var playfield = new PlayfieldDrawable(skins, library.Audio, scores);
            var ratings = new RatingCache(Path.Combine(data, "ratings.json"), persist: false, rater: _ => new ChartRatings
            {
                At = { new RateRating { Rate = 1.0, Rr = 5.0, RrStatus = RatingStatus.Rated } }
            });

            game = new Game(new StorageLocation(data, StorageKind.Temporary));
            Set("skinManager", skins);
            Set("audioManager", library.Audio);
            Set("modManager", mods);
            Set("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            Set("songSelectScreen", new SongSelectScreen(data));
            Set("volumeControl", new VolumeControlState(new AudioVolumeLevels(library.Audio)));
            Set("settingsSidebar", new SettingsSidebar(environment, () => { }, (_, _) => { }));
            Set("scoreProcessor", scores);
            Set("playfield", playfield);
            Set("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
            Set("notificationOverlay", new NotificationOverlay(_ => UiSkin.CreateDefault()));
            Set("database", database);
            Set("dbWriteQueue", writes);
            Set("playStore", plays);
            Set("ratingStore", new RatingStore(database, writes));
            Set("ratingCache", ratings);
            Set("shownRatings", new ShownRatings(ratings));
            Set("rulesetLibrary", new RulesetLibrary(data));
            Set("replayRepairScanner", new ReplayRepairScanner(data, plays));
            Set("odRatings", new OdOverrideRatings());
            Set("ortmConversionWorker", new OrtmConversionWorker(data, new LibraryStore(database, writes), persist: false));
            // The background work a play pauses does not exist without a window.
            Set("ratingsPausedForPlay", true);
            // A window the size of the canvas, so that a point of the window is the same point of the screen.
            Set("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1920, 1080)));
            Call("CreateChartList");
            Call("CreateMusic");
            Call("CreateProfile");
            Call("ApplyLibrary", sets, true);
            WaitFor(() => Player.Library != null, "the library to be listed");

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            var host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            stack = new InputStack(new RootShortcutsLayer(host));
            stack.Push(new SongSelectInputLayer(host));
        }

        [TearDown]
        public void TearDown()
        {
            game.Dispose();
            try
            {
                library.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Work the game began on a worker can outlast a test, and Windows deletes no open file.
                HangGuard.Until(() => TryDelete(library.Root), "the game to let go of its files");
            }
        }

        private static bool TryDelete(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        // ---------------------------------------------------------------- the library

        // A second, harder chart of a four key song.
        private static BeatmapDifficulty AddHard(BeatmapSet set)
        {
            var hard = SearchTestData.Diff("Hard", od: 9);
            hard.Mode = GameMode.Vsrg;
            hard.KeyCount = 4;
            hard.ChartHash = "hard-" + set.SetKey;
            hard.IsLoaded = true;
            SearchTestData.With(set, hard);
            return hard;
        }

        // Three songs of four keys and three of seven, read afresh: the same files and names every time, in new objects.
        // Songs from a chart folder have no archive.
        private List<BeatmapSet> ReadLibrary(bool folders = false, string? folderSong = null)
        {
            var read = new List<BeatmapSet>();
            foreach (var (title, keys) in new[] { ("Alpha", 4), ("Bravo", 4), ("Charlie", 4), ("Delta", 7), ("Echo", 7), ("Foxtrot", 7) })
            {
                var set = library.Song(title);
                if (!folders && title != folderSong) set.ArchivePath = Path.Combine(data, title + ".rtm");
                var difficulty = set.Difficulties[0];
                difficulty.KeyCount = keys;
                difficulty.ParentSet = set;
                difficulty.IsLoaded = true;
                read.Add(set);
            }
            return read;
        }

        // ---------------------------------------------------------------- the game

        private static FieldInfo Field(string name) => typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

        private void Set(string name, object value) => Field(name).SetValue(game, value);

        private T Get<T>(string name) => (T)Field(name).GetValue(game)!;

        private object? Call(string method, params object?[] arguments) =>
            typeof(Game).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments);

        private MusicPlayer Player => Get<MusicPlayer>("musicPlayer");
        private SongSelectScreen Screen => Get<SongSelectScreen>("songSelectScreen");
        private ChartList List => Get<ChartList>("chartList");
        private ScreenState State => Get<ScreenState>("currentScreen");
        private string Query => Get<string>("searchQuery");
        private string? Chosen => Get<ChartListItem?>("highlighted")?.Set.Meta.SongName;
        private string? Loaded => ((BeatmapSet?)Field("currentBeatmapSet").GetValue(game))?.Meta.SongName;
        private AudioTrack? Track => (AudioTrack?)Field("currentTrack").GetValue(game);
        private int Selections => Get<int>("previewGeneration");
        private string[] Listed => List.Items.Select(i => i.Set.Meta.SongName).ToArray();
        private SongSelectInput Input => (SongSelectInput)Call("SongSelectInputNow")!;

        private static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        private void Tick()
        {
            double now = Now;
            // Later than the selection's delay, so that a selection is loaded at once.
            Call("UpdatePreview", now + 10_000);
            Call("UpdateMusic", now);
        }

        private void WaitFor(Func<bool> condition, string what) => HangGuard.Until(() =>
        {
            if (condition()) return true;
            Tick();
            return false;
        }, what);

        // Lets the chosen song load, as when the player stays on it.
        private void Settle() => WaitFor(() => Get<int>("previewAppliedGeneration") == Selections && Loaded == Chosen, "the selection to be applied");

        // Runs the search that is due and lists what it found, without waiting out the typing pause.
        private void Search()
        {
            Set("searchDueMs", 0.0);
            Call("UpdateSearch");
            HangGuard.Until(() => Get<Task?>("searchTask") is not { IsCompleted: false }, "the search to finish");
            Call("UpdateSearch");
        }

        // ---------------------------------------------------------------- the layouts of a number of lanes

        private static readonly KeymodeKey FiveOne = KeymodeKey.Vsrg(6, 1UL);
        private static readonly KeymodeKey SevenOne = KeymodeKey.Vsrg(8, 1UL);
        private static readonly KeymodeKey EightK = KeymodeKey.Vsrg(8);
        private static readonly KeymodeKey FourDouble = KeymodeKey.Double(8);

        private static void Shape(BeatmapSet set, KeymodeKey layout)
        {
            var difficulty = set.Difficulties[0];
            difficulty.KeyCount = layout.KeyCount;
            difficulty.ScratchMask = layout.ScratchMask;
            difficulty.TwoHalves = layout.IsDouble;
        }

        // Alpha and Bravo of four keys, Charlie of 5K+1, and three songs of 8 lanes made for two layouts.
        private List<BeatmapSet> LayoutsLibrary()
        {
            var read = ReadLibrary();
            Shape(read[2], FiveOne);
            Shape(read[3], SevenOne);
            Shape(read[4], FourDouble);
            Shape(read[5], SevenOne);
            return read;
        }

        private SongSelectKeymodeTabs Tabs => Get<SongSelectKeymodeTabs>("keymodeTabs");

        private VsrgSettings Settings => Get<VsrgSettings>("vsrgSettings");

        // Draws the screen as it stands and returns the words drawn.
        private List<string> Shown()
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            return canvas.DrawAndRecord("song-layouts", renderer => Screen.Draw(renderer, theme, canvas.Images, Input))
                .Texts.Select(text => text.Text).ToList();
        }

        // What the last frame drew.
        private IReadOnlyList<SongSelectHit> Hits
        {
            get
            {
                var drawn = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Screen)!;
                return (IReadOnlyList<SongSelectHit>)drawn.GetType().GetProperty("Hits")!.GetValue(drawn)!;
            }
        }

        private IEnumerable<SongSelectHit> Choices => Hits.Where(hit => hit.Action == SongSelectHit.ModeChoiceAction);

        private RectangleF DrawnTab(int index) => Hits.Single(hit => hit.Action == SongSelectHit.TabAction && hit.Index == index).Rect;

        private void FocusTabs()
        {
            for (int i = 0; i < 12 && Screen.FocusedStop != SongSelectFocus.Tabs; i++) Press(Key.Tab);
            Assert.That(Screen.FocusedStop, Is.EqualTo(SongSelectFocus.Tabs));
        }

        // The layouts library, on the tab of its 8 lanes, where 7K+1 also shows 4K Double, with Echo chosen and playing.
        private void ShowEightLanes()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            Settings.SetShown(SevenOne, FourDouble, true);
            Call("ApplyLibrary", LayoutsLibrary(), true);
            Assert.That(Tabs.SelectKeymode(SevenOne), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            Choose("Echo", mouse: false);
            Settle();
            Shown();
            Shown();
        }

        private void OpenLayouts(bool mouse)
        {
            Shown();
            if (mouse)
            {
                Click(DrawnTab(Tabs.ActiveIndex));
            }
            else
            {
                FocusTabs();
                Press(Key.Down);
            }
            Assert.That(Screen.IsModeMenuOpen, Is.True);
            Shown();
        }

        // Picks a row of the open list, by a click or with the arrows from the top.
        private void Pick(KeymodeKey layout, bool mouse)
        {
            var rows = Choices.ToList();
            int row = rows.FindIndex(hit => hit.Layout == layout);
            Assert.That(row, Is.GreaterThanOrEqualTo(0), layout.Label);
            if (mouse)
            {
                Click(rows[row].Rect);
            }
            else
            {
                for (int i = 0; i < rows.Count; i++) Press(Key.Up);
                for (int i = 0; i < row; i++) Press(Key.Down);
                Press(Key.Enter);
            }
            Assert.That(Screen.IsModeMenuOpen, Is.False);
        }

        [Test]
        public void ATabWithALayoutToChooseHasRoomForItsArrowBesideItsName()
        {
            ShowEightLanes();
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var words = canvas.DrawAndRecord("song-layouts", renderer => Screen.Draw(renderer, theme, canvas.Images, Input)).Texts;

            // How much wider each tab is than its name.
            var spare = Tabs.Tabs.Select((tab, i) =>
            {
                var rect = DrawnTab(i);
                var name = words.Single(word => word.Text == tab.Label && rect.Contains(CentreOf(word.Box)));
                return (tab.HasTabMenu, Math.Round(rect.Width - name.Box.Width));
            }).ToList();

            var plain = spare.Where(tab => !tab.HasTabMenu).Select(tab => tab.Item2).Distinct().Single();
            var withMenu = spare.Where(tab => tab.HasTabMenu).Select(tab => tab.Item2).ToList();
            Assert.That(withMenu, Has.Count.EqualTo(3).And.All.GreaterThan(plain + 8));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ALayoutPickedOnTheTabListsItsOwnChartsAndKeepsTheChartAndTheMusic(bool mouse)
        {
            ShowEightLanes();
            Assert.That(Listed, Is.EqualTo(new[] { "Delta", "Echo", "Foxtrot" }), "7K+1 and what it also shows");
            var track = Track;
            int selections = Selections;

            OpenLayouts(mouse);
            Assert.That(Choices.Select(hit => hit.Layout), Is.EqualTo(new KeymodeKey?[] { SevenOne, EightK, FourDouble }));
            Pick(FourDouble, mouse);
            Tick();
            Shown();

            Assert.That((Tabs.ActiveKeymode, Input.Tabs![Input.ActiveTabIndex]), Is.EqualTo(((KeymodeKey?)FourDouble, TextNames.Mode(FourDouble))));
            Assert.That(Listed, Is.EqualTo(new[] { "Echo" }), "the charts made for 4K Double");
            Assert.That((Chosen, Selections, Track), Is.EqualTo(("Echo", selections, track)));
            Assert.That(Settings.Layouts.Choices, Is.EqualTo(new[] { FourDouble }));
            Assert.That((KeymodeKey)Call("ActiveSettingsKeymode")!, Is.EqualTo(FourDouble), "the settings are those of the layout");
            var made = List.Items[0].Difficulty;
            Assert.That((made.Keymode, (KeymodeKey)Call("PlayKeymodeOf", made)!), Is.EqualTo((FourDouble, FourDouble)));
        }

        private IEnumerable<SongSelectHit> Switches => Hits.Where(hit => hit.Action == SongSelectHit.ModeToggleAction);

        // Flips a switch of the open list, by a click or with the arrows from the top.
        private void Flip(KeymodeKey other, bool mouse)
        {
            var rows = Hits.Where(hit => SongSelectHit.IsModeRow(hit.Action)).ToList();
            int row = rows.FindIndex(hit => hit.Action == SongSelectHit.ModeToggleAction && hit.Layout == other);
            Assert.That(row, Is.GreaterThanOrEqualTo(0), other.Label);
            if (mouse)
            {
                Click(rows[row].Rect);
            }
            else
            {
                for (int i = 0; i < rows.Count; i++) Press(Key.Up);
                for (int i = 0; i < row; i++) Press(Key.Down);
                Press(Key.Enter);
            }
            Assert.That(Screen.IsModeMenuOpen, Is.True, "a switch keeps its list open");
            Tick();
            Shown();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ASwitchUnderTheLayoutsAddsAndTakesTheChartsOfAnother(bool mouse)
        {
            ShowEightLanes();
            var track = Track;
            int selections = Selections;
            OpenLayouts(mouse);
            Assert.That(Shown(), Does.Contain(Texts.Sidebar.AlsoShow()));
            Assert.That(Switches.Select(hit => hit.Layout), Is.EqualTo(new KeymodeKey?[] { FourDouble }),
                "one for each other layout the library has charts of");

            Flip(FourDouble, mouse);

            Assert.That((Tabs.ActiveKeymode, Settings.Layouts.AlsoShown.Count()), Is.EqualTo(((KeymodeKey?)SevenOne, 0)));
            Assert.That(Listed, Is.EqualTo(new[] { "Delta", "Foxtrot" }));
            Assert.That(Chosen, Is.Not.EqualTo("Echo"), "the chart chosen is one listed");

            Flip(FourDouble, mouse);

            Assert.That(Listed, Is.EqualTo(new[] { "Delta", "Echo", "Foxtrot" }));
            Assert.That(Settings.Layouts.AlsoShown, Is.EqualTo(new[] { (SevenOne, FourDouble) }));
            var other = List.Items.Single(item => item.Set.Meta.SongName == "Echo").Difficulty;
            Assert.That((other.Keymode, (KeymodeKey)Call("PlayKeymodeOf", other)!), Is.EqualTo((FourDouble, SevenOne)),
                "it keeps its own layout's mark and is played in 7K+1");
        }

        [Test]
        public void ALayoutThatShowsNoneOfTheModesSongsSaysWhereTheyAre()
        {
            ShowEightLanes();
            OpenLayouts(mouse: false);
            Pick(EightK, mouse: false);
            Tick();
            Shown();

            Assert.That(Listed, Is.Empty);
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.LibraryCount(0)), "the count is that of the list");
            Assert.That((Input.ListMessage, Input.EmptyMessage),
                Is.EqualTo((Texts.SongSelect.LayoutEmptyHelp(), Texts.SongSelect.LayoutEmptyHelp())));
        }

        [TestCase(Key.Down)]
        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TheFocusedTabOpensItsLayoutsWithTheOneInUseMarked(Key key)
        {
            ShowEightLanes();
            Settings.ChooseLayout(EightK);
            Call("TakeLaneLayouts");
            Shown();
            FocusTabs();

            Press(key);
            Assert.That(Screen.IsModeMenuOpen, Is.True);
            Shown();
            // Enter with the arrows left alone picks what is marked.
            Press(Key.Enter);

            Assert.That((Screen.IsModeMenuOpen, Tabs.ActiveKeymode), Is.EqualTo((false, (KeymodeKey?)EightK)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheLayoutsCloseAgainWithoutAChoice(bool mouse)
        {
            ShowEightLanes();
            OpenLayouts(mouse);

            if (mouse) Click(DrawnTab(Tabs.ActiveIndex));
            else Press(Key.Escape);

            Assert.That((Screen.IsModeMenuOpen, Tabs.ActiveKeymode, State), Is.EqualTo((false, (KeymodeKey?)SevenOne, ScreenState.SongSelect)));
        }

        [Test]
        public void ATabWithNoLayoutToChooseActsAsATab()
        {
            ShowEightLanes();
            Assert.That(Tabs.SelectKeymode(KeymodeKey.Vsrg(4)), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            Shown();

            Click(DrawnTab(Tabs.ActiveIndex));
            FocusTabs();
            // Down acts on the list as always, and takes the focus there.
            Press(Key.Down);
            Assert.That(Screen.IsModeMenuOpen, Is.False);
            FocusTabs();
            Press(Key.Enter);

            Assert.That((Screen.IsModeMenuOpen, Tabs.ActiveKeymode), Is.EqualTo((false, (KeymodeKey?)FiveOne)), "Enter goes on to the next tab");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnotherTabIsGoneToWithTheLayoutLastChosenForIt(bool mouse)
        {
            ShowEightLanes();
            OpenLayouts(mouse);
            Pick(FourDouble, mouse);
            void Go(KeymodeKey to, int direction)
            {
                Shown();
                for (int i = 0; i < 8 && Tabs.ActiveKeymode != to; i++)
                {
                    if (mouse) Click(DrawnTab(Tabs.Tabs.ToList().FindIndex(tab => tab.Keymode == to)));
                    else Press(Key.Tab, direction > 0 ? ModifierKeys.Control : ModifierKeys.Control | ModifierKeys.Shift);
                }
                Assert.That(Tabs.ActiveKeymode, Is.EqualTo(to));
            }

            Go(KeymodeKey.Vsrg(4), -1);
            Go(FourDouble, 1);

            Assert.That(Screen.IsModeMenuOpen, Is.False);
            Assert.That(Listed, Is.EqualTo(new[] { "Echo" }));
        }

        [Test]
        public void CtrlTabStepsFromTabToTabAndNotFromLayoutToLayout()
        {
            Call("ApplyLibrary", LayoutsLibrary(), true);
            var seen = new List<string>();

            for (int i = 0; i < Tabs.Tabs.Count; i++)
            {
                Press(Key.Tab, ModifierKeys.Control);
                seen.Add(Tabs.ActiveKeymode!.Value.Label);
            }

            Assert.That(seen, Is.EqualTo(new[] { "5K+1", "7K", "7K+1", "Typing", "4K" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ALayoutPickedInTheListBehindMoreBringsItsTab(bool mouse)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var read = LayoutsLibrary();
            // Enough numbers of lanes that the header cannot hold every tab.
            foreach (int lanes in new[] { 5, 9, 10, 12, 14, 16, 18 })
            {
                var set = library.Song($"Keys{lanes:00}");
                set.ArchivePath = Path.Combine(data, $"Keys{lanes:00}.rtm");
                set.Difficulties[0].IsLoaded = true;
                Shape(set, LaneLayouts.UsualLayout(lanes));
                read.Add(set);
            }
            Call("ApplyLibrary", read, true);
            Shown();

            if (mouse)
            {
                Click(Hits.Single(hit => hit.Action == SongSelectHit.ModeMoreAction).Rect);
            }
            else
            {
                FocusTabs();
                Press(Key.Down);
            }
            var words = Shown();
            Assert.That(words, Does.Contain(Texts.Sidebar.LanesHeading(6)));
            var six = Tabs.Tabs.ToList().FindIndex(tab => tab.Keymode.KeyCount == 6);
            Assert.That(Choices.Where(hit => hit.Index == six).Select(hit => hit.Layout), Is.EqualTo(new KeymodeKey?[] { FiveOne, KeymodeKey.Vsrg(6) }));
            Pick(FiveOne, mouse);

            Assert.That((Tabs.ActiveKeymode, Settings.Layouts.Choices.Single()), Is.EqualTo(((KeymodeKey?)FiveOne, FiveOne)));
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));
        }

        [TestCase(true, "4K Double")]
        [TestCase(false, "7K+1")]
        public void AChartPlayedFromAProfilePageIsPlayedInThePagesLayoutWhereThatListsIt(bool shown, string playedIn)
        {
            // Only a page of its own for each layout names one the player asked for.
            Settings.SplitRatings.Value = true;
            Settings.SetShown(FourDouble, SevenOne, shown);
            Call("ApplyLibrary", LayoutsLibrary(), true);
            Call("OpenProfile");

            Call("PlayChartFromProfile", "hash-Delta", "Normal", FourDouble);

            var chart = List.SelectedDifficulty!;
            Assert.That((Chosen, Tabs.ActiveKeymode!.Value.Label, ((KeymodeKey)Call("PlayKeymodeOf", chart)!).Label),
                Is.EqualTo(("Delta", playedIn, playedIn)));
            Assert.That(Listed, Does.Contain("Delta"));
        }

        [Test]
        public void AChartOfAKindTheChosenLayoutDoesNotListJoinsWhatItShows()
        {
            Settings.ChooseLayout(EightK);
            Call("ApplyLibrary", LayoutsLibrary(), true);
            Call("OpenProfile");

            Call("PlayChartFromProfile", "hash-Echo", "Normal", EightK);

            Assert.That((Chosen, Tabs.ActiveKeymode, Settings.Layouts.Choices.Single()),
                Is.EqualTo(("Echo", (KeymodeKey?)EightK, EightK)), "the layout stays the one chosen");
            Assert.That(Settings.Layouts.AlsoShown, Is.EqualTo(new[] { (EightK, FourDouble) }));
            Assert.That(Listed, Is.EqualTo(new[] { "Echo" }));
            Assert.That((KeymodeKey)Call("PlayKeymodeOf", List.SelectedDifficulty!)!, Is.EqualTo(EightK));
        }

        // Two songs of 8K with a second chart for one, and with `withUsual` one of 7K+1, the usual layout of 8 lanes.
        private List<BeatmapSet> EightLanes(bool withUsual)
        {
            var read = ReadLibrary();
            Shape(read[3], EightK);
            Shape(read[4], EightK);
            Shape(read[5], SevenOne);
            var harder = SearchTestData.Diff("Harder", od: 9);
            harder.Mode = GameMode.Vsrg;
            harder.KeyCount = EightK.KeyCount;
            harder.ChartHash = "harder-" + read[3].SetKey;
            harder.IsLoaded = true;
            SearchTestData.With(read[3], harder);
            return withUsual ? read : read.Take(5).ToList();
        }

        [TestCase("nothing", false)]
        [TestCase("arrow key", true)]
        [TestCase("row", true)]
        [TestCase("difficulty", true)]
        public void ALayoutAChartWasChosenInByHandStaysWhenSongsOfAnotherArrive(string how, bool stays)
        {
            Call("ApplyLibrary", EightLanes(withUsual: false), true);
            Assert.That(Tabs.SelectKeymode(EightK), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            switch (how)
            {
                case "arrow key":
                    Press(Key.Down);
                    break;
                case "row":
                    Draw();
                    Click(RowRect(List.Items.Count - 1));
                    break;
                case "difficulty":
                    Call("ChooseDifficulty", List.Items[1]);
                    break;
            }

            Call("ApplyLibrary", EightLanes(withUsual: true), true);

            Assert.That(Tabs.ActiveKeymode, Is.EqualTo((KeymodeKey?)(stays ? EightK : SevenOne)));
        }

        // A play of a chart of 8 lanes, judged and rated.
        private PlayRecord Rated(char chart, KeymodeKey playedIn, double rhythmScore) => new()
        {
            ReplayPath = $"Replays/{chart}.ortr",
            ReplaySha256 = new string(chart, 64),
            ChartHash = new string(chart, 64),
            ProfileId = Get<SkinManager>("skinManager").PlayerProfileId.Value,
            Mode = GameMode.Vsrg,
            KeyCount = playedIn.KeyCount,
            ScratchMask = playedIn.ScratchMask,
            PlayedAtUtc = "2026-12-21T10:00:00Z",
            RatePermille = 1000,
            RhythmScore = rhythmScore,
            R7Version = R7Evaluator.Version,
            R7Grade = "S"
        };

        private double? HeaderRating()
        {
            HangGuard.Wait("the rating reads to end", Get<List<Task>>("ratingReads").ToArray());
            object? read = Field("cachedModeRating").GetValue(game);
            return (double?)read?.GetType().GetProperty("Rating")!.GetValue(read);
        }

        [Test]
        public void TheHeaderRatingIsReadAnewWhenRatingsAreSplitByLayout()
        {
            var plays = Get<PlayStore>("playStore");
            plays.UpsertAsync(Rated('a', SevenOne, 10.0)).GetAwaiter().GetResult();
            plays.UpsertAsync(Rated('b', EightK, 20.0)).GetAwaiter().GetResult();
            Call("ApplyLibrary", LayoutsLibrary(), true);
            Assert.That(Tabs.SelectKeymode(SevenOne), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            Call("RefreshModeRatingAsync", SevenOne);
            Assert.That(HeaderRating(), Is.EqualTo(15.0), "both layouts of 8 lanes counted together");

            Settings.SplitRatings.Value = true;
            Assert.That(HeaderRating(), Is.EqualTo(10.0), "the plays of 7K+1 alone");

            Settings.SplitRatings.Value = false;
            Assert.That(HeaderRating(), Is.EqualTo(15.0));
        }

        // Songs that arrive can put a tab before those of a list already drawn, whose rows then point at the tab beside theirs.
        [Test]
        public void ARowPickedFromAListDrawnBeforeTheTabsChangedGoesToItsKeymode()
        {
            Call("ApplyLibrary", LayoutsLibrary(), true);

            Call("ChooseMode", new SongSelectHit(SongSelectHit.ModeChoiceAction, 0, default, FiveOne));

            Assert.That((Tabs.ActiveKeymode, Settings.Layouts.Choices.Single()), Is.EqualTo(((KeymodeKey?)FiveOne, FiveOne)));
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));
        }

        [Test]
        public void TheLayoutNamedOnTheProfileIsTheOneItsChartsAreFoundIn()
        {
            Settings.SplitRatings.Value = true;
            Call("ApplyLibrary", LayoutsLibrary(), true);

            Call("FindChartFromProfile", FourDouble);

            Assert.That((Tabs.ActiveKeymode, Settings.Layouts.Choices.Single()), Is.EqualTo(((KeymodeKey?)FourDouble, FourDouble)));
            Assert.That(Listed, Is.EqualTo(new[] { "Echo" }));
        }

        // A page that counts all layouts of its lanes together stands for none of them, whatever it is named: the built-in
        // 7K+1 tab shows while the tabs load, and stays when they cannot be read.
        [TestCase(true)]
        [TestCase(false)]
        public void AProfilePageOfAllLayoutsLeavesTheChosenOne(bool find)
        {
            Settings.ChooseLayout(EightK);
            Call("ApplyLibrary", LayoutsLibrary(), true);
            Call("OpenProfile");

            if (find) Call("FindChartFromProfile", SevenOne);
            else Call("PlayChartFromProfile", "hash-Delta", "Normal", SevenOne);

            Assert.That((Tabs.ActiveKeymode, Settings.Layouts.Choices.Single()), Is.EqualTo(((KeymodeKey?)EightK, EightK)));
        }

        [Test]
        public void ADrawnFrameReadsNoChartOfTheLibrary()
        {
            var read = ReadLibrary();
            Call("ApplyLibrary", read, true);
            // A set whose charts cannot be read, added after the tabs were built: a frame that walks the library fails on it.
            read.Add(new BeatmapSet { Difficulties = null! });

            Assert.That(() => Input, Throws.Nothing);
        }

        // ---------------------------------------------------------------- RhythmTyper keymode variations

        private List<BeatmapSet> TypingVariationsLibrary()
        {
            var read = ReadLibrary();
            // Alpha: 30K, Bravo: 31K, Charlie: 40K, Delta: 30K (leaves 41K empty for empty-state test), Echo/Foxtrot: 4K.
            void AsTyping(BeatmapSet set, bool numberRow, bool spacebar)
            {
                var d = set.Difficulties[0];
                d.Mode = GameMode.Typing;
                d.KeyCount = OpenRT.Formats.FormatKeys.KeyCount;
                d.ScratchMask = 0UL;
                d.TwoHalves = false;
                d.NumberRowEnabled = numberRow;
                d.SpacebarEnabled = spacebar;
            }
            AsTyping(read[0], false, false);
            AsTyping(read[1], false, true);
            AsTyping(read[2], true, false);
            AsTyping(read[3], false, false);
            read[4].Difficulties[0].KeyCount = 4;
            read[5].Difficulties[0].KeyCount = 4;
            return read;
        }

        private void ShowRhythmTyper()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            Call("ApplyLibrary", TypingVariationsLibrary(), true);
            Assert.That(Tabs.SelectKeymode(KeymodeKey.Typing), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Shown();
            Shown();
        }

        private void PickTyping(TypingVariation variation, bool mouse)
        {
            var rows = Choices.ToList();
            int row = rows.FindIndex(hit => hit.TypingVariation == variation);
            Assert.That(row, Is.GreaterThanOrEqualTo(0), TypingVariations.Label(variation));
            if (mouse)
            {
                Click(rows[row].Rect);
            }
            else
            {
                for (int i = 0; i < rows.Count + 4; i++) Press(Key.Up);
                for (int i = 0; i < row; i++) Press(Key.Down);
                Press(Key.Enter);
            }
            Assert.That(Screen.IsModeMenuOpen, Is.False);
            Tick();
            Shown();
        }

        private void FlipTyping(TypingVariation variation, bool mouse)
        {
            var rows = Hits.Where(hit => SongSelectHit.IsModeRow(hit.Action)).ToList();
            int row = rows.FindIndex(hit => hit.Action == SongSelectHit.ModeToggleAction && hit.TypingVariation == variation);
            Assert.That(row, Is.GreaterThanOrEqualTo(0), TypingVariations.Label(variation));
            if (mouse)
            {
                Click(rows[row].Rect);
            }
            else
            {
                for (int i = 0; i < rows.Count; i++) Press(Key.Up);
                for (int i = 0; i < row; i++) Press(Key.Down);
                Press(Key.Enter);
            }
            Assert.That(Screen.IsModeMenuOpen, Is.True, "a switch keeps its list open");
            Tick();
            Shown();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RhythmTyperTabDropdownSwitchesVariationsCombinesAlsoShowAndUpdatesLabels(bool mouse)
        {
            ShowRhythmTyper();
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Delta" }), "defaults to 30K only");
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.Common.TypingMode()));

            OpenLayouts(mouse);
            var words = Shown();
            Assert.That(words, Does.Contain(Texts.Sidebar.AlsoShow()));
            Assert.That(words, Does.Contain(Texts.SongSelect.DifficultyCount(2)), "30K count");
            Assert.That(words, Does.Contain(Texts.SongSelect.DifficultyCount(1)), "31K and 40K counts");
            Assert.That(words, Does.Contain(Texts.SongSelect.DifficultyCount(0)), "41K count");
            Assert.That(Choices.Select(hit => hit.TypingVariation),
                Is.EqualTo(new TypingVariation?[] { TypingVariation.Keys30, TypingVariation.Keys31, TypingVariation.Keys40, TypingVariation.Keys41 }));

            // Switch to 40K only.
            PickTyping(TypingVariation.Keys40, mouse);
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));
            Assert.That(Settings.Layouts.TypingChoice, Is.EqualTo(TypingVariation.Keys40));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(), TextNames.TypingVariation(TypingVariation.Keys40))));

            // Switch to 4K tab and back: RhythmTyper choice is preserved.
            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));

            // Open dropdown, pick 30K, then toggle Also show for 31K, 40K, 41K.
            OpenLayouts(mouse);
            PickTyping(TypingVariation.Keys30, mouse);
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.Common.TypingMode()));

            OpenLayouts(mouse);
            FlipTyping(TypingVariation.Keys31, mouse);
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Bravo", "Delta" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(),
                $"{TextNames.TypingVariation(TypingVariation.Keys30)} + {TextNames.TypingVariation(TypingVariation.Keys31)}")));

            FlipTyping(TypingVariation.Keys40, mouse);
            FlipTyping(TypingVariation.Keys41, mouse);
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Bravo", "Charlie", "Delta" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(), Texts.SongSelect.TypingVariationsAll())));
        }

        [Test]
        public void RhythmTyperEmptyVariationShowsVariationEmptyCopyAndDismissesCleanly()
        {
            ShowRhythmTyper();
            OpenLayouts(mouse: true);
            PickTyping(TypingVariation.Keys41, mouse: true);

            Assert.That(Listed, Is.Empty);
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.LibraryCount(0)));
            Assert.That((Input.ListMessage, Input.EmptyMessage),
                Is.EqualTo((Texts.SongSelect.TypingVariationEmptyHelp(), Texts.SongSelect.TypingVariationEmptyHelp())));

            // Escape closes an open RhythmTyper dropdown without leaving Song Select.
            OpenLayouts(mouse: false);
            Press(Key.Escape);
            Assert.That((Screen.IsModeMenuOpen, State), Is.EqualTo((false, ScreenState.SongSelect)));

            // Clicking outside closes the dropdown without triggering the click underneath.
            OpenLayouts(mouse: true);
            Click(new RectangleF(1400f, 500f, 20f, 20f));
            Assert.That((Screen.IsModeMenuOpen, Tabs.ActiveKeymode), Is.EqualTo((false, (KeymodeKey?)KeymodeKey.Typing)));
        }

        [Test]
        public void RhythmTyperTabMenuDrivesGameListLabelsCountsEmptyCopyAndTabPersistenceWithoutGpu()
        {
            var lib = TypingVariationsLibrary();
            Call("ApplyLibrary", lib, true);
            Assert.That(Tabs.SelectKeymode(KeymodeKey.Typing), Is.True);
            Call("ApplyActiveKeymodeSwitch");

            // Defaults to RhythmTyper 30K only with clean "RhythmTyper" label and live counts.
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Delta" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.Common.TypingMode()));
            Assert.That(Input.ModeTabs![0].TypingVariations, Is.EqualTo(new[]
            {
                new TypingVariationCount(TypingVariation.Keys30, 2),
                new TypingVariationCount(TypingVariation.Keys31, 1),
                new TypingVariationCount(TypingVariation.Keys40, 1),
                new TypingVariationCount(TypingVariation.Keys41, 0)
            }));

            // Populate drawn hits for the RhythmTyper tab dropdown without needing a Vulkan device.
            void DrawRtMenu()
            {
                var rtTab = Input.ModeTabs![0];
                var hits = new List<SongSelectHit>
                {
                    new(SongSelectHit.TabAction, 0, TabRect(0)),
                    new(SongSelectHit.TabAction, 1, TabRect(1)),
                    new(SongSelectHit.ModeMenuAreaAction, -1, new RectangleF(100f, 70f, 250f, 340f)),
                    new(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 76f, 238f, 36f), null, TypingVariation.Keys30),
                    new(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 112f, 238f, 36f), null, TypingVariation.Keys31),
                    new(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 148f, 238f, 36f), null, TypingVariation.Keys40),
                    new(SongSelectHit.ModeChoiceAction, 0, new RectangleF(106f, 184f, 238f, 36f), null, TypingVariation.Keys41)
                };
                float ty = 248f;
                foreach (var sw in rtTab.TypingAlsoShow!)
                {
                    hits.Add(new SongSelectHit(SongSelectHit.ModeToggleAction, 0, new RectangleF(106f, ty, 238f, 36f), null, sw.Variation));
                    ty += 36f;
                }
                var drawnField = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
                object frame = Activator.CreateInstance(drawnField.FieldType, hits.ToArray(), List.Items, Get<ChartListItem?>("highlighted")?.Set)!;
                drawnField.FieldType.GetProperty("Modes")!.SetValue(frame, Input.ModeTabs);
                drawnField.SetValue(Screen, frame);
            }

            // Clicking active RhythmTyper tab opens menu; choosing 40K closes menu and filters to Charlie.
            DrawRtMenu();
            Click(TabRect(0));
            Assert.That(Screen.IsModeMenuOpen, Is.True);
            Click(Hits.Single(h => h.Action == SongSelectHit.ModeChoiceAction && h.TypingVariation == TypingVariation.Keys40).Rect);
            Assert.That(Screen.IsModeMenuOpen, Is.False);
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(), TextNames.TypingVariation(TypingVariation.Keys40))));

            // Switching to 4K and back preserves 40K selection.
            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(Tabs.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(Listed, Is.EqualTo(new[] { "Charlie" }));

            // Selecting empty variation (41K) shows TypingVariationEmptyHelp.
            DrawRtMenu();
            Click(TabRect(0));
            Click(Hits.Single(h => h.Action == SongSelectHit.ModeChoiceAction && h.TypingVariation == TypingVariation.Keys41).Rect);
            Assert.That(Listed, Is.Empty);
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.LibraryCount(0)));
            Assert.That((Input.ListMessage, Input.EmptyMessage),
                Is.EqualTo((Texts.SongSelect.TypingVariationEmptyHelp(), Texts.SongSelect.TypingVariationEmptyHelp())));

            // Switching back to 30K and toggling Also show for 31K, 40K, 41K reaches "RhythmTyper · All".
            DrawRtMenu();
            Click(TabRect(0));
            Click(Hits.Single(h => h.Action == SongSelectHit.ModeChoiceAction && h.TypingVariation == TypingVariation.Keys30).Rect);
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.Common.TypingMode()));

            DrawRtMenu();
            Click(TabRect(0));
            Click(Hits.Single(h => h.Action == SongSelectHit.ModeToggleAction && h.TypingVariation == TypingVariation.Keys31).Rect);
            Assert.That(Screen.IsModeMenuOpen, Is.True, "Also show toggle keeps menu open");
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Bravo", "Delta" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(),
                $"{TextNames.TypingVariation(TypingVariation.Keys30)} + {TextNames.TypingVariation(TypingVariation.Keys31)}")));

            Click(Hits.Single(h => h.Action == SongSelectHit.ModeToggleAction && h.TypingVariation == TypingVariation.Keys40).Rect);
            Click(Hits.Single(h => h.Action == SongSelectHit.ModeToggleAction && h.TypingVariation == TypingVariation.Keys41).Rect);
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Bravo", "Charlie", "Delta" }));
            Assert.That(Input.Tabs![Input.ActiveTabIndex], Is.EqualTo(Texts.SongSelect.TypingTabFiltered(
                Texts.Common.TypingMode(), Texts.SongSelect.TypingVariationsAll())));

            // Escape closes menu; outside click also closes menu.
            Press(Key.Escape);
            Assert.That(Screen.IsModeMenuOpen, Is.False);
            DrawRtMenu();
            Click(TabRect(0));
            Assert.That(Screen.IsModeMenuOpen, Is.True);
            Click(new RectangleF(1400f, 500f, 20f, 20f));
            Assert.That(Screen.IsModeMenuOpen, Is.False);

            // Opening a hidden 40K chart via SelectInSongSelect reveals it without replacing 30K as primary.
            Call("ChooseTypingVariation", TypingVariation.Keys30);
            Settings.SetTypingShown(TypingVariation.Keys30, TypingVariation.Keys31, false);
            Settings.SetTypingShown(TypingVariation.Keys30, TypingVariation.Keys40, false);
            Settings.SetTypingShown(TypingVariation.Keys30, TypingVariation.Keys41, false);
            Call("TakeLaneLayouts");
            Call("RelistIfDue");
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Delta" }));

            Call("SelectInSongSelect", lib[2], lib[2].Difficulties[0]);
            Assert.That(Settings.Layouts.TypingChoice, Is.EqualTo(TypingVariation.Keys30));
            Assert.That(Listed, Does.Contain("Charlie"));
            Assert.That(Chosen, Is.EqualTo("Charlie"));
        }

        // ---------------------------------------------------------------- keys and the pointer

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => stack.KeyDown(new TimestampedKeyEvent(key, true, modifiers, 0));

        private void Type(string text)
        {
            foreach (char character in text) stack.Text(character);
        }

        private static RectangleF RowRect(int row) => new(1000f, 100f + row * 100f, 800f, 90f);

        private static RectangleF TabRect(int tab) => new(100f + tab * 150f, 10f, 140f, 60f);

        private static RectangleF PillRect(int pill) => new(100f + pill * 150f, 900f, 140f, 60f);

        // What a frame of the list as it stands would have drawn: a row per listed chart, the mode tabs and the difficulty buttons.
        private void Draw()
        {
            var items = List.Items;
            var shown = Get<ChartListItem?>("highlighted")?.Set;
            var hits = new List<SongSelectHit> { new(SongSelectHit.ListAction, -1, new RectangleF(1000f, 100f, 800f, 700f)) };
            for (int i = 0; i < items.Count; i++) hits.Add(new SongSelectHit(SongSelectHit.RowAction, i, RowRect(i)));
            for (int i = 0; i < Input.Tabs!.Count; i++) hits.Add(new SongSelectHit(SongSelectHit.TabAction, i, TabRect(i)));
            for (int i = 0; i < (shown?.Difficulties.Count ?? 0); i++) hits.Add(new SongSelectHit(SongSelectHit.PillAction, i, PillRect(i)));
            var drawn = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            drawn.SetValue(Screen, Activator.CreateInstance(drawn.FieldType, hits.ToArray(), items, shown));
        }

        private static Vector2 CentreOf(RectangleF rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);

        private void PointerDown(RectangleF rect) => stack.PointerDown(CentreOf(rect), pointerMs += 20.0);

        private void PointerUp(RectangleF rect) => stack.PointerUp(CentreOf(rect), pointerMs += 20.0);

        private void Click(RectangleF rect)
        {
            PointerDown(rect);
            PointerUp(rect);
        }

        private RectangleF Row(string title) => RowRect(Array.IndexOf(Listed, title));

        private RectangleF Tab(string label) => TabRect(Input.Tabs!.ToList().IndexOf(label));

        // Chooses a listed song with the arrow keys or with a click on its row.
        private void Choose(string title, bool mouse)
        {
            if (mouse)
            {
                Draw();
                Click(Row(title));
            }
            else
            {
                for (int i = 0; i < Listed.Length && Chosen != title; i++) Press(Key.Down);
            }
            Assert.That(Chosen, Is.EqualTo(title));
        }

        // Goes to the other mode's tab, by Ctrl+Tab and Ctrl+Shift+Tab or by a click on the tab.
        private void SwitchTab(string label, int direction, bool mouse)
        {
            if (mouse)
            {
                Draw();
                Click(Tab(label));
            }
            else
            {
                Press(Key.Tab, direction > 0 ? ModifierKeys.Control : ModifierKeys.Control | ModifierKeys.Shift);
            }
            Assert.That(Input.ActiveKeymode?.Label, Is.EqualTo(label));
        }

        // ---------------------------------------------------------------- mode tabs

        [TestCase(false)]
        [TestCase(true)]
        public void EachModeTabComesBackOnTheSongItWasLeftOn(bool mouse)
        {
            Choose("Bravo", mouse);
            Settle();

            SwitchTab("7K", 1, mouse);
            Assert.That(Chosen, Is.EqualTo("Delta"), "a tab not visited begins on its first song");
            Choose("Foxtrot", mouse);
            Settle();
            SwitchTab("4K", -1, mouse);

            Assert.That((Chosen, List.SelectedDifficulty), Is.EqualTo(("Bravo", List.Items[1].Difficulty)));
            SwitchTab("7K", 1, mouse);
            Assert.That(Chosen, Is.EqualTo("Foxtrot"));
        }

        [Test]
        public void ATabSelectsOnceAndNeverPassesOverItsFirstSong()
        {
            Choose("Bravo", mouse: false);
            SwitchTab("7K", 1, mouse: false);
            var selected = new List<string>();
            List.OnDifficultySelected += (set, _) => selected.Add(set.Meta.SongName);

            SwitchTab("4K", -1, mouse: false);

            Assert.That(selected, Is.EqualTo(new[] { "Bravo" }));
        }

        [Test]
        public void TheSongPlayingGoesOnThroughATabWithoutMatches()
        {
            Choose("Bravo", mouse: false);
            Settle();
            var track = Track;
            Type("bravo");
            Search();
            SwitchTab("7K", 1, mouse: false);
            Assert.That((Listed.Length, Chosen), Is.EqualTo((0, (string?)null)));

            SwitchTab("4K", -1, mouse: false);
            Press(Key.Escape);
            Search();
            Tick();

            Assert.That(Chosen, Is.EqualTo("Bravo"));
            Settle();
            Assert.That(Track, Is.SameAs(track), "the music is neither stopped nor loaded again");
        }

        // ---------------------------------------------------------------- search

        [TestCase(false)]
        [TestCase(true)]
        public void ASearchWithoutAMatchKeepsTheChosenSong(bool mouse)
        {
            Choose("Bravo", mouse);
            Settle();
            var track = Track;
            int selections = Selections;

            Type("zzz");
            Search();
            Assert.That(Listed, Is.Empty);
            Press(Key.Enter);
            Assert.That(State, Is.EqualTo(ScreenState.SongSelect), "nothing is listed to start");
            Press(Key.Escape);
            Search();

            Assert.That((Chosen, List.SelectedDifficulty?.ParentSet?.Meta.SongName, List.SelectedIndex), Is.EqualTo(("Bravo", "Bravo", 1)));
            Assert.That((Selections, Track), Is.EqualTo((selections, track)), "the music is neither stopped nor loaded again");
        }

        [Test]
        public void NewRatingsKeepTheChosenSong()
        {
            Choose("Charlie", mouse: false);
            Settle();
            int selections = Selections;

            Call("RefreshSearch");
            Search();

            Assert.That((Chosen, List.SelectedIndex, Selections), Is.EqualTo(("Charlie", 2, selections)));
        }

        [Test]
        public void ADifficultyChosenBesideTheSearchStaysAndIsTheOneStarted()
        {
            var read = ReadLibrary();
            var hard = AddHard(read[2]);
            Call("ApplyLibrary", read, true);
            Type("od>8");
            Search();
            Assert.That(List.SelectedDifficulty, Is.SameAs(hard), "the only match");
            // The song's other difficulty has a button, though the search leaves it out of the list.
            Draw();
            Click(PillRect(0));

            Call("RefreshSearch");
            Search();
            var starts = new List<string>();
            List.OnStartGame += (_, difficulty) => starts.Add(difficulty.Name);
            Press(Key.Enter);

            Assert.That((State, starts.FirstOrDefault()), Is.EqualTo((ScreenState.Gameplay, "Normal")));
        }

        // ---------------------------------------------------------------- a library read again

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void AReadLibraryKeepsASongChosenAMomentBefore(bool mouse, bool folders)
        {
            if (folders) Call("ApplyLibrary", ReadLibrary(folders), true);
            Settle();
            // Chosen, and not yet loaded: the music is still Alpha's.
            Choose("Charlie", mouse);

            Call("ApplyLibrary", ReadLibrary(folders), true);

            Assert.That((Chosen, List.SelectedIndex), Is.EqualTo(("Charlie", 2)));
            Settle();
            Assert.That(Loaded, Is.EqualTo("Charlie"));
        }

        [Test]
        public void AReadLibraryWithoutTheChosenSongChoosesTheOnePlaying()
        {
            Choose("Bravo", mouse: false);
            Settle();
            // Chosen, and not yet loaded: the music is still Bravo's.
            Choose("Charlie", mouse: false);

            Call("ApplyLibrary", ReadLibrary().Where(set => set.Meta.SongName != "Charlie").ToList(), true);

            Assert.That((Chosen, List.SelectedIndex), Is.EqualTo(("Bravo", 1)));
        }

        // Takes the library that is made ready again for what the player asks for by now.
        private void TakeTheLibrary(List<BeatmapSet> read)
        {
            if (ReferenceEquals(Get<List<BeatmapSet>>("loadedBeatmaps"), read)) return;
            HangGuard.Until(() => Field("pendingLibrary").GetValue(game) != null, "the library to be made ready again");
            object ready = Field("pendingLibrary").GetValue(game)!;
            Field("pendingLibrary").SetValue(game, null);
            Call("ShowLibrary", ready);
        }

        // The order or the search changes while the library is made ready, and the music plays on for ten seconds.
        [TestCase(null, 3)]
        [TestCase("bra", 1)]
        [TestCase("zzz", 0)]
        public void TheMusicGoesOnWhereItWasWhenTheSongPlayingIsReadAnew(string? types, int rows)
        {
            Choose("Bravo", mouse: false);
            Settle();
            var read = ReadLibrary();
            object ready = Call("PrepareLibrary", Get<int>("libraryScan"), read, true, true)!;
            Track!.CurrentTime = 20_000;
            if (types != null) Type(types);
            else Press(Key.F3);

            Call("ShowLibrary", ready);
            Track!.CurrentTime = 30_000;
            Search();
            TakeTheLibrary(read);
            Settle();

            Assert.That(((BeatmapSet?)Field("currentBeatmapSet").GetValue(game), List.Items.Count), Is.EqualTo((read[1], rows)));
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(29_000));
        }

        // Another difficulty of the song that plays has just been chosen, and is not loaded yet.
        [Test]
        public void TheMusicGoesOnWhenTheSongIsReadAnewRightAfterAnotherDifficultyIsChosen()
        {
            List<BeatmapSet> Read()
            {
                var songs = ReadLibrary();
                AddHard(songs[1]);
                return songs;
            }
            var first = Read();
            Call("ApplyLibrary", first, true);
            Choose("Bravo", mouse: false);
            Settle();
            Track!.CurrentTime = 30_000;
            List.Select(first[1], first[1].Difficulties[1]);

            var second = Read();
            Call("ApplyLibrary", second, true);
            Settle();

            Assert.That((BeatmapDifficulty?)Field("currentDifficulty").GetValue(game), Is.SameAs(second[1].Difficulties[1]));
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(29_000));
        }

        // The song that plays is the same as before, so its music is neither opened again nor moved.
        [TestCase(false)]
        [TestCase(true)]
        public void TheMusicPlaysOnWhenOnlyTheSongChosenAMomentAgoIsDeleted(bool paused)
        {
            Choose("Bravo", mouse: false);
            Settle();
            var track = Track!;
            track.CurrentTime = 30_000;
            if (paused) Call("TogglePlayerPause");
            Choose("Charlie", mouse: false);

            Call("ApplyLibrary", sets.Where(set => set.Meta.SongName != "Charlie").ToList(), true);
            Settle();

            Assert.That((Chosen, Loaded, Get<SongSelectMusic>("songMusic").Paused), Is.EqualTo(("Bravo", "Bravo", paused)));
            Assert.That(Track, Is.SameAs(track));
            Assert.That(track.CurrentTime, Is.GreaterThanOrEqualTo(29_000));
        }

        // The song that plays is the same as before, but its drive was away for a while.
        [Test]
        public void ASongWithoutItsMusicIsOpenedAgainOnceTheLibraryIsRead([Values] bool played)
        {
            UnreadableMusicTests.DyingFile? file = null;
            library.Audio.OpenSong = path => played
                ? file = new UnreadableMusicTests.DyingFile(File.ReadAllBytes(path))
                : throw new IOException("the drive is gone");
            Choose("Bravo", mouse: false);
            Settle();
            if (file != null) file.Gone = true;
            WaitFor(() => played ? Track!.IsLost : Track == null, "the song to be silent");

            library.Audio.OpenSong = path => new MemoryStream(File.ReadAllBytes(path));
            Call("ApplyLibrary", sets.ToList(), true);
            Settle();

            Assert.That((Chosen, Track?.ReadFailed), Is.EqualTo(("Bravo", (bool?)false)));
        }

        // A track whose file failed to read is opened again after a reading even while it is paused or still playing.
        [Test]
        public void ASongWhoseMusicFailedToReadIsOpenedAgainBeforeItStops([Values] bool paused)
        {
            byte[] content = UnreadableMusicTests.SilentMp3(20);
            library.Audio.OpenSong = _ =>
            {
                var file = new UnreadableMusicTests.DyingFile(content) { FailuresFrom = content.Length / 2 };
                file.Fail(1);
                return file;
            };
            Choose("Bravo", mouse: false);
            Settle();
            if (paused) Call("TogglePlayerPause");
            var before = Track!;
            Assert.That((before.ReadFailed, before.IsLost, before.IsPlaying), Is.EqualTo((true, false, !paused)));

            library.Audio.OpenSong = path => new MemoryStream(File.ReadAllBytes(path));
            Call("ApplyLibrary", sets.ToList(), true);
            Settle();

            Assert.That(Track, Is.Not.Null.And.Not.SameAs(before));
            Assert.That((Chosen, Track!.ReadFailed), Is.EqualTo(("Bravo", false)));
        }

        // The music of an archive is unpacked elsewhere, so it can play while the notes cannot be read.
        [Test]
        public void NotesThatCouldNotBeReadAreReadOnceTheLibraryIsReadAndTheMusicPlaysOn()
        {
            var (song, chart) = (sets[1], sets[1].Difficulties[0]);
            (song.ArchivePath, song.SourceKind) = (null, RtmParser.ExternalFolderSourceKind);
            song.FolderPath = Path.Combine(library.Root, "away");
            (chart.IsLoaded, chart.ChartHash) = (false, "");
            Choose("Bravo", mouse: false);
            Settle();
            var track = Track;
            Assert.That((track != null, chart.IsLoaded), Is.EqualTo((true, false)));

            Directory.CreateDirectory(song.FolderPath);
            File.WriteAllText(Path.Combine(song.FolderPath, "chart.osu"), StepManiaMusicTests.Mania);
            Call("ApplyLibrary", sets.ToList(), true);
            Settle();

            Assert.That((chart.IsLoaded, chart.Notes.Count), Is.EqualTo((true, 1)));
            Assert.That(Track, Is.SameAs(track));
        }

        // The archives of these songs do not exist, so no picture is unpacked.
        [Test]
        public void ASongsPictureIsAskedForAgainOnceTheLibraryIsRead()
        {
            var (named, without) = (sets[0], sets[1]);
            named.BackgroundEntryName = "picture.png";
            var art = Screen.Art;
            art.Synchronous = true;
            art.Request(named, 0);
            art.Request(without, 0);
            art.Drain();
            Assert.That((art.IsUnpacked(named), art.IsUnpacked(without)), Is.EqualTo((true, true)), "neither is asked for on every frame");

            Call("ApplyLibrary", sets.ToList(), true);

            Assert.That((art.IsUnpacked(named), art.IsUnpacked(without)), Is.EqualTo((false, true)));
        }

        public enum NextReading
        {
            DueBeforeTheLibraryIsShown,
            DueOnceItIsShown,
            RunningOnceItIsShown
        }

        // Another reading may write the song's audio again, so its music is let go and opened anew: as the song is chosen, or
        // when its choice has stayed long enough.
        [Test]
        public void TheMusicGoesOnWhereItWasWhenOnlyTheChosenSongIsDeletedAndAnotherReadingFollows([Values] NextReading next, [Values] bool paused)
        {
            Choose("Bravo", mouse: false);
            Settle();
            var track = Track!;
            track.CurrentTime = 30_000;
            if (paused) Call("TogglePlayerPause");
            Choose("Charlie", mouse: false);

            if (next == NextReading.DueBeforeTheLibraryIsShown) Set("libraryReloadDue", true);
            Call("ApplyLibrary", sets.Where(set => set.Meta.SongName != "Charlie").ToList(), true);
            if (next == NextReading.DueOnceItIsShown) Set("libraryReloadDue", true);
            if (next == NextReading.RunningOnceItIsShown) Set("libraryLoading", true);
            Settle();

            Assert.That((Chosen, Loaded, Get<SongSelectMusic>("songMusic").Paused), Is.EqualTo(("Bravo", "Bravo", paused)));
            Assert.That(Track, Is.Not.SameAs(track), "the music is opened anew");
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(29_000));
        }

        // The first choice lets the music go, and the second comes before it is opened again.
        [TestCase(false)]
        [TestCase(true)]
        public void TheMusicGoesOnWhenTwoDifficultiesOfItsSongAreChosenDuringAReading(bool paused)
        {
            var normal = sets[1].Difficulties[0];
            var hard = AddHard(sets[1]);
            Call("ApplyLibrary", sets.ToList(), true);
            List.Select(sets[1], normal);
            Settle();
            Track!.CurrentTime = 30_000;
            if (paused) Call("TogglePlayerPause");
            Set("libraryLoading", true);

            List.Select(sets[1], hard);
            List.Select(sets[1], normal);
            Settle();

            Assert.That((BeatmapDifficulty?)Field("currentDifficulty").GetValue(game), Is.SameAs(normal));
            Assert.That(Get<SongSelectMusic>("songMusic").Paused, Is.EqualTo(paused));
            Assert.That(Track!.CurrentTime, Is.GreaterThanOrEqualTo(29_000));
        }

        [Test]
        public void AReadLibraryKeepsTheChosenSongThroughASearchWithoutAMatch()
        {
            Choose("Bravo", mouse: false);
            Settle();
            Type("zzz");
            Search();

            var read = ReadLibrary();
            Call("ApplyLibrary", read, true);
            Settle();
            Assert.That(List.SelectedDifficulty, Is.SameAs(read[1].Difficulties[0]), "the song is the one read now");
            Press(Key.Escape);
            Search();

            Assert.That((Chosen, List.SelectedIndex), Is.EqualTo(("Bravo", 1)));
        }

        [Test]
        public void AReadLibraryKeepsAFolderSongChosenWhileAnArchiveSongPlays()
        {
            Call("ApplyLibrary", ReadLibrary(folderSong: "Charlie"), true);
            Settle();
            var track = Loaded;
            // Chosen, and not yet loaded: the music is still Alpha's.
            Choose("Charlie", mouse: false);
            Assert.That(track, Is.EqualTo("Alpha"));

            Call("ApplyLibrary", ReadLibrary(folderSong: "Charlie"), true);

            Assert.That((Chosen, List.SelectedIndex), Is.EqualTo(("Charlie", 2)));
        }

        // The typed search has not run, or has run and its result is not listed yet.
        [TestCase(false)]
        [TestCase(true)]
        public void ASearchNotAnsweredWhenTheLibraryIsReadChoosesWhatItLists(bool running)
        {
            Settle();
            Type("li");
            if (running)
            {
                Set("searchDueMs", 0.0);
                Call("UpdateSearch");
                HangGuard.Until(() => Get<Task?>("searchTask") is not { IsCompleted: false }, "the search to finish");
            }

            Call("ApplyLibrary", ReadLibrary(), true);
            Search();
            Assert.That((Chosen, string.Join(", ", Listed)), Is.EqualTo(("Charlie", "Charlie")));
            var starts = new List<string>();
            List.OnStartGame += (set, _) => starts.Add(set.Meta.SongName);
            Press(Key.Enter);

            Assert.That(starts, Is.EqualTo(new[] { "Charlie" }));
        }

        [Test]
        public void ARowHeldWhileTheModeChangesIsNotChosenOnRelease()
        {
            Draw();
            var held = Row("Bravo");
            PointerDown(held);

            SwitchTab("7K", 1, mouse: false);
            PointerUp(held);

            Assert.That(Chosen, Is.EqualTo("Delta"));
        }

        // ---------------------------------------------------------------- clicks

        [Test]
        public void AClickBackOnTheSongStillPlayingDoesNotStartTheOneLeft()
        {
            Settle();
            var track = Track;
            Draw();

            Click(Row("Bravo"));
            Click(Row("Alpha"));

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, "Alpha")));
            Settle();
            Assert.That(Track, Is.SameAs(track), "the music is neither stopped nor loaded again");
        }

        [Test]
        public void ADoubleClickOnANewSongStartsIt()
        {
            var starts = new List<string>();
            List.OnStartGame += (set, _) => starts.Add(set.Meta.SongName);
            Draw();

            Click(Row("Charlie"));
            Assert.That(starts, Is.Empty, "the first click chooses");
            Click(Row("Charlie"));

            Assert.That((State, starts.Count, starts.FirstOrDefault()), Is.EqualTo((ScreenState.Gameplay, 1, "Charlie")));
        }

        [Test]
        public void EnterStartsTheChosenSong()
        {
            Press(Key.Down);
            var starts = new List<string>();
            List.OnStartGame += (set, _) => starts.Add(set.Meta.SongName);

            Press(Key.Enter);

            Assert.That((State, starts.FirstOrDefault()), Is.EqualTo((ScreenState.Gameplay, "Bravo")));
        }

        // The list changes while the button is held, and another chart then lies under the pointer.
        [Test]
        public void AClickActsOnTheRowPressedThoughTheListChangedUnderIt()
        {
            Choose("Charlie", mouse: false);
            Settle();
            Draw();
            PointerDown(Row("Bravo"));
            Call("ApplyLibrary", sets.Where(set => set.Meta.SongName != "Alpha").ToList(), true);
            Draw();
            Assert.That(Row("Charlie"), Is.EqualTo(RowRect(1)));

            PointerUp(RowRect(1));

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, "Bravo")));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ARowPressedAndNotListedAnyMoreIsNotChosenOnRelease(bool deleted)
        {
            Choose("Charlie", mouse: false);
            Settle();
            Draw();
            PointerDown(Row("Alpha"));
            if (deleted) Call("ApplyLibrary", sets.Where(set => set.Meta.SongName != "Alpha").ToList(), true);
            else Type("li");
            Search();
            Draw();
            Assert.That(Listed, Does.Not.Contain("Alpha"));

            PointerUp(RowRect(0));

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, "Charlie")));
        }

        // The buttons are still those of the frame before the reload, which has new objects of every song.
        [Test]
        public void ADifficultyButtonOfASongReadAnewChoosesNothingUntilItIsDrawnAgain()
        {
            var first = ReadLibrary();
            AddHard(first[0]);
            Call("ApplyLibrary", first, true);
            Draw();
            var second = ReadLibrary();
            AddHard(second[0]);
            Call("ApplyLibrary", second, true);

            Click(PillRect(1));
            Assert.That(List.SelectedDifficulty, Is.SameAs(second[0].Difficulties[0]));
            Draw();
            Click(PillRect(1));

            Assert.That(List.SelectedDifficulty, Is.SameAs(second[0].Difficulties[1]));
        }

        // Clicks a difficulty button of the frame drawn last, or goes to it with the arrow keys and presses Enter.
        private void PressPill(int pill, bool mouse)
        {
            if (mouse)
            {
                Click(PillRect(pill));
                return;
            }
            // As the drawn frame would count the buttons.
            typeof(SongSelectScreen).GetField("pillCount", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(Screen, pill + 1);
            Screen.SetFocus(SongSelectFocus.Difficulties);
            for (int i = 0; i < pill; i++) Screen.MovePill(1);
            Press(Key.Enter);
        }

        // The buttons are still those of the frame before the player went to another song or mode.
        [Test]
        public void ADifficultyButtonOfASongLeftSinceItWasDrawnChoosesNothing([Values] bool mouse, [Values] bool otherMode)
        {
            AddHard(sets[0]);
            Call("ApplyLibrary", sets.ToList(), true);
            Assert.That(List.SelectedDifficulty, Is.SameAs(sets[0].Difficulties[0]));
            Draw();
            if (otherMode) SwitchTab("7K", 1, mouse: false);
            else List.Select(sets[1], sets[1].Difficulties[0]);
            var chosen = List.SelectedDifficulty;

            PressPill(1, mouse);

            Assert.That((State, List.SelectedDifficulty), Is.EqualTo((ScreenState.SongSelect, chosen)));
        }

        // The tab is told to leave the layout of the second difficulty out after its button was drawn.
        [Test]
        public void ADifficultyButtonOfALayoutTheTabLeavesOutChoosesNothing()
        {
            var six = KeymodeKey.Vsrg(6);
            var fiveAndScratch = KeymodeKey.Vsrg(6, 1UL);
            var settings = Get<VsrgSettings>("vsrgSettings");
            settings.SetShown(six, fiveAndScratch, true);
            var read = ReadLibrary();
            read[0].Difficulties[0].KeyCount = 6;
            var other = AddHard(read[0]);
            other.KeyCount = 6;
            other.ScratchMask = 1UL;
            Call("ApplyLibrary", read, true);
            var tabs = Get<SongSelectKeymodeTabs>("keymodeTabs");
            Assert.That(tabs.SelectKeymode(six), Is.True);
            Call("ApplyActiveKeymodeSwitch");
            Assert.That(List.Items.Select(item => item.Difficulty), Is.EquivalentTo(read[0].Difficulties));
            List.Select(read[0], read[0].Difficulties[0]);
            Draw();
            settings.SetShown(six, fiveAndScratch, false);
            Call("TakeLaneLayouts");
            Call("RelistIfDue");

            PressPill(1, mouse: true);

            Assert.That((tabs.ActiveKeymode, List.SelectedDifficulty), Is.EqualTo(((KeymodeKey?)six, read[0].Difficulties[0])));
        }

        // The search matches nothing, and the player comes back from a mode that lists nothing either: no chart is chosen, and
        // the screen shows the song that plays.
        [Test]
        public void ADifficultyButtonOfTheSongThatPlaysChoosesItWhenNoSongIsChosen()
        {
            var hard = AddHard(sets[0]);
            Call("ApplyLibrary", sets.ToList(), true);
            Settle();
            Draw();
            Type("zzz");
            Search();
            SwitchTab("7K", 1, mouse: false);
            SwitchTab("4K", -1, mouse: false);
            Assert.That((List.Selected, Input.Selected?.Set), Is.EqualTo(((ChartListItem?)null, sets[0])));

            PressPill(1, mouse: true);

            Assert.That(List.SelectedDifficulty, Is.SameAs(hard));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChoosingTheChosenDifficultyDoesNotLoadItAgain(bool mouse)
        {
            Choose("Bravo", mouse: false);
            int selections = Selections;
            Draw();

            PressPill(0, mouse);

            Assert.That((State, Chosen, Selections), Is.EqualTo((ScreenState.SongSelect, "Bravo", selections)));
        }

        // ---------------------------------------------------------------- a double click on a list that moves

        [Test]
        public void ADoubleClickFarFromTheMiddleStartsTheClickedSongAndChoosesNoOther()
        {
            var spot = SpotOnALongList("Song 07");
            var chosen = new List<string>();
            var starts = new List<string>();
            List.OnDifficultySelected += (set, _) => chosen.Add(set.Meta.SongName);
            List.OnStartGame += (set, _) => starts.Add(set.Meta.SongName);

            ClickAt(spot, 1000.0);
            Frame();
            Assert.That(Under(spot), Is.Not.Null.And.Not.EqualTo("Song 07"), "the list has moved under the pointer");
            ClickAt(spot, 1200.0);

            Assert.That((State, string.Join(", ", chosen), string.Join(", ", starts)),
                Is.EqualTo((ScreenState.Gameplay, "Song 07", "Song 07")));
        }

        [TestCase(400.0, 0f, true)]
        [TestCase(401.0, 0f, false)]
        [TestCase(200.0, 8f, true)]
        [TestCase(200.0, 9f, false)]
        public void ASecondPressCountsForTheFirstChoiceOnlySoonAndCloseEnough(double afterMs, float apart, bool doubled)
        {
            var spot = SpotOnALongList("Song 07");
            ClickAt(spot, 1000.0);
            Frame();
            var second = spot + new Vector2(apart, 0f);
            string neighbour = Under(second)!;

            ClickAt(second, 1000.0 + afterMs);

            Assert.That((State, Chosen), Is.EqualTo(doubled ? (ScreenState.Gameplay, "Song 07") : (ScreenState.SongSelect, neighbour)));
        }

        [Test]
        public void AWheelStepBetweenTheClicksEndsTheDoubleClick()
        {
            var spot = SpotOnALongList("Song 07");
            ClickAt(spot, 1000.0);
            Frame();

            stack.Wheel(-1f, spot);
            Frame();
            string neighbour = Under(spot)!;
            ClickAt(spot, 1200.0);

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, neighbour)));
        }

        [Test]
        public void AChoiceByKeyBetweenTheClicksEndsTheDoubleClick()
        {
            var spot = SpotOnALongList("Song 07");
            ClickAt(spot, 1000.0);
            Frame();

            Press(Key.Down);
            Frame();
            string neighbour = Under(spot)!;
            ClickAt(spot, 1200.0);

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, neighbour)));
        }

        [Test]
        public void ADragBetweenTheClicksEndsTheDoubleClick()
        {
            var spot = SpotOnALongList("Song 07");
            ClickAt(spot, 1000.0);
            Frame();

            // Held long enough at its end that the list does not glide on.
            var end = spot - new Vector2(0f, 60f);
            stack.PointerDown(spot, 1050.0);
            stack.PointerMove(end, 1060.0);
            stack.PointerUp(end, 1220.0);
            Frame();
            string neighbour = Under(spot)!;
            ClickAt(spot, 1300.0);

            Assert.That((State, Chosen), Is.EqualTo((ScreenState.SongSelect, neighbour)));
        }

        [Test]
        public void AListWithoutTheClickedSongEndsTheDoubleClick()
        {
            var spot = SpotOnALongList("Song 07", search: "Song");
            ClickAt(spot, 1000.0);

            // The seven key tab has nothing the search matches, so nothing there replaces the choice.
            SwitchTab("7K", 1, mouse: false);
            Frame();
            ClickAt(spot, 1200.0);

            Assert.That((State, Chosen, List.SelectedDifficulty), Is.EqualTo((ScreenState.SongSelect, (string?)null, (BeatmapDifficulty?)null)));
        }

        // Thirty songs of four keys and one of seven, so the list is longer than the screen and scrolls to a choice; draws it
        // and returns the middle of the row of <paramref name="title"/>.
        private Vector2 SpotOnALongList(string title, string search = "")
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var read = new List<BeatmapSet>();
            for (int i = 0; i <= 30; i++)
            {
                var set = library.Song(i < 30 ? $"Song {i:00}" : "Delta", seconds: 1);
                set.ArchivePath = Path.Combine(data, set.SetKey + ".rtm");
                set.Difficulties[0].KeyCount = i < 30 ? 4 : 7;
                set.Difficulties[0].ParentSet = set;
                set.Difficulties[0].IsLoaded = true;
                read.Add(set);
            }
            Call("ApplyLibrary", read, true);
            if (search.Length > 0)
            {
                Type(search);
                Search();
            }
            // Each frame takes the list all the way to where it is heading, however long the machine needed for it.
            Screen.SynchronousArt = true;
            Frame();
            return CentreOf(Screen.RectOf(SongSelectHit.RowAction, Array.IndexOf(Listed, title))!.Value);
        }

        // Draws song select as the game does, which moves the list and records what can be clicked.
        private void Frame()
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            canvas.DrawAndRecord("song-choice", renderer => Screen.Draw(renderer, theme, canvas.Images, Input));
        }

        private string? Under(Vector2 point) => Screen.HitAt(point)?.Item?.Set.Meta.SongName;

        private void ClickAt(Vector2 point, double timeMs)
        {
            stack.PointerDown(point, timeMs);
            stack.PointerUp(point, timeMs + 20.0);
        }

        // ---------------------------------------------------------------- a play opened from the profile page

        // "li" is in one title; "a" is in every song's artist.
        [TestCase("li", "hash-Charlie", "Charlie", 1)]
        [TestCase("a", "hash-Bravo", "Bravo", 3)]
        [TestCase("a", "hash-Echo", "Echo", 3)]
        public void OpeningAPlayFromProfileKeepsASearchThatListsItsChart(string query, string chart, string song, int listed)
        {
            Type(query);
            Search();
            Call("OpenProfile");

            Call("PlayChartFromProfile", chart, "Normal", KeymodeKey.Vsrg(4));

            Assert.That((Query, Chosen, Listed.Length), Is.EqualTo((query, song, listed)));
        }

        [Test]
        public void OpeningAPlayFromProfileKeepsASearchThatListsAnotherDifficultyOfItsSong()
        {
            var read = ReadLibrary();
            var first = AddHard(read[0]);
            AddHard(read[2]);
            Call("ApplyLibrary", read, true);
            Type("od>8");
            Search();
            Assert.That(Listed, Is.EqualTo(new[] { "Alpha", "Charlie" }), "only the hard charts match");
            Call("OpenProfile");

            Call("PlayChartFromProfile", "hash-Charlie", "Normal", KeymodeKey.Vsrg(4));

            Assert.That((Query, Chosen, List.SelectedDifficulty?.Name), Is.EqualTo(("od>8", "Charlie", "Normal")));
            // The arrows go on from the song's row, not from the one chosen before.
            Press(Key.Up);
            Assert.That(List.SelectedDifficulty, Is.SameAs(first));
        }

        [TestCase("Hard", "Hard")]
        [TestCase("Normal", "Normal")]
        [TestCase("renamed since", "Normal")]
        [TestCase(null, "Normal")]
        public void OfTwoChartsWithTheSameNotesTheOneThatThePlayNamesIsChosen(string? played, string chosen)
        {
            var read = ReadLibrary();
            AddHard(read[2]).ChartHash = read[2].Difficulties[0].ChartHash;
            Call("ApplyLibrary", read, true);
            Call("OpenProfile");

            Call("PlayChartFromProfile", "hash-Charlie", played, KeymodeKey.Vsrg(4));

            Assert.That((Chosen, List.SelectedDifficulty?.Name), Is.EqualTo(("Charlie", chosen)));
        }

        [TestCase("hash-Bravo", "Bravo", 3)]
        [TestCase("hash-Echo", "Echo", 3)]
        public void OpeningAPlayFromProfileClearsASearchThatHidesItsChart(string chart, string song, int listed)
        {
            Type("li");
            Search();
            Call("OpenProfile");

            Call("PlayChartFromProfile", chart, "Normal", KeymodeKey.Vsrg(4));

            Assert.That((Query, Chosen, Listed.Length), Is.EqualTo(("", song, listed)));
        }

        // ---------------------------------------------------------------- the count

        [Test]
        public void TheCountKeepsItsLastValueUntilTheSearchHasRun()
        {
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.LibraryCount(3)));

            Type("i");
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(3, 3)));
            Search();
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(1, 3)));

            Type("x");
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(1, 3)));
            Search();
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(0, 3)));
        }

        [Test]
        public void TheCountIsNotZeroWhileTheSearchForMatchesIsStillToRun()
        {
            Type("ix");
            Search();
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(0, 3)));

            Press(Key.BackSpace);
            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.LibraryCount(3)));
            Search();

            Assert.That(Input.CountText, Is.EqualTo(Texts.SongSelect.SearchCount(1, 3)));
        }
    }
}
