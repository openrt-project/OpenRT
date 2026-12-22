using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Where the menu rail's buttons sit, what each opens, which is highlighted, and the keyboard on it.</summary>
    [TestFixture]
    public class MenuRailTests
    {
        private sealed class Targets : IMenuRailTargets
        {
            public List<string> Calls { get; } = new();

            public void ShowSongSelect() => Calls.Add("song select");
            public void ShowProfile() => Calls.Add("profile");
            public void ShowSettingsPanel(RailDestination opener, string? section) => Calls.Add($"panel {opener} {section ?? "as left"}");
            public void ShowRulesets() => Calls.Add("rulesets");
        }

        private static Vector2 Centre(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

        [TestCase(MenuRailStyle.IconsAndLabels, 68f, 62f)]
        [TestCase(MenuRailStyle.IconsOnly, 52f, 52f)]
        public void TheButtonsStackUnderTheLogoWithSettingsAtTheFoot(MenuRailStyle style, float width, float height)
        {
            var rects = Enumerable.Range(0, MenuRail.Entries.Count).Select(i => MenuRail.EntryRect(i, style, 1080f)).ToList();

            Assert.That(MenuRail.Entries.Select(e => e.Label), Is.EqualTo(new[] { "Play", "Profile", "Import", "Rulesets", "Skins", "Settings" }));
            Assert.Multiple(() =>
            {
                foreach (var r in rects)
                {
                    Assert.That((r.Width, r.Height), Is.EqualTo((width, height)));
                    Assert.That(r.X + r.Width / 2f, Is.EqualTo(MenuRail.Width / 2f), "centred on the rail");
                    Assert.That(r.Y, Is.GreaterThan(64f), "below the logo");
                }
                for (int i = 1; i < rects.Count; i++)
                    Assert.That(rects[i].Y, Is.GreaterThanOrEqualTo(rects[i - 1].Bottom + 8f), "no button overlaps the one above");
                Assert.That(rects[^1].Bottom, Is.EqualTo(1080f - 18f));
            });
        }

        [TestCase(MenuRailStyle.IconsAndLabels)]
        [TestCase(MenuRailStyle.IconsOnly)]
        public void APointOnAButtonNamesItsEntryAndTheRestOfTheRailNamesNone(MenuRailStyle style)
        {
            for (int i = 0; i < MenuRail.Entries.Count; i++)
                Assert.That(MenuRail.IndexAt(Centre(MenuRail.EntryRect(i, style, 1080f)), style, 1080f), Is.EqualTo(i));

            Assert.That(MenuRail.IndexAt(new Vector2(42f, 30f), style, 1080f), Is.EqualTo(-1), "the logo");
            Assert.That(MenuRail.IndexAt(new Vector2(42f, 700f), style, 1080f), Is.EqualTo(-1), "the gap above Settings");
        }

        [Test]
        public void EachEntryOpensItsOwnScreen()
        {
            var targets = new Targets();

            foreach (var entry in MenuRail.Entries) entry.Open(targets);

            Assert.That(targets.Calls, Is.EqualTo(new[]
            {
                "song select", "profile", "panel Import Import", "rulesets", "panel Skins Skin", "panel Settings as left"
            }));
        }

        [TestCase(false, false, RailDestination.Settings, null, RailDestination.Play)]
        [TestCase(true, false, RailDestination.Settings, null, RailDestination.Profile)]
        [TestCase(false, true, RailDestination.Settings, "Appearance", RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Settings, "Import", RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Import, "Import", RailDestination.Import)]
        [TestCase(false, true, RailDestination.Import, "Audio", RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Skins, "Skin", RailDestination.Skins)]
        [TestCase(false, true, RailDestination.Skins, null, RailDestination.Settings)]
        public void TheHighlightFollowsTheScreenThatIsUp(bool profile, bool panel, RailDestination opener, string? section, RailDestination expected)
        {
            Assert.That(MenuRail.ActiveFor(profile, panel, opener, section), Is.EqualTo(expected));
        }

        // ---------------------------------------------------------------- keyboard on song select

        private static SongSelectScreen ScreenWithRail(RailDestination active = RailDestination.Play)
        {
            var screen = new SongSelectScreen(Path.GetTempPath());
            screen.SyncRail(true, active);
            return screen;
        }

        [Test]
        public void TabStartsOnTheRailAndSettingsIsNoSeparateStop()
        {
            var screen = ScreenWithRail();
            var seen = new List<SongSelectFocus>();

            for (int i = 0; i < 4; i++)
            {
                screen.MoveFocus(1);
                seen.Add(screen.FocusedStop);
            }

            Assert.That(seen, Is.EqualTo(new[] { SongSelectFocus.Rail, SongSelectFocus.Mods, SongSelectFocus.Search, SongSelectFocus.List }));
        }

        [Test]
        public void UpAndDownMoveOverTheRailFromTheHighlightedEntryAndStopAtTheEnds()
        {
            var screen = ScreenWithRail(RailDestination.Import);
            Assert.That(screen.MoveRail(1), Is.False, "the focus is on the list, so the arrows are its");
            screen.MoveFocus(1);
            Assert.That(screen.FocusedRailEntry, Is.EqualTo(RailDestination.Import));

            Assert.That(screen.MoveRail(1), Is.True);
            Assert.That(screen.FocusedRailEntry, Is.EqualTo(RailDestination.Rulesets));
            for (int i = 0; i < 10; i++) screen.MoveRail(1);
            Assert.That(screen.FocusedRailEntry, Is.EqualTo(RailDestination.Settings));
            for (int i = 0; i < 10; i++) screen.MoveRail(-1);
            Assert.That(screen.FocusedRailEntry, Is.EqualTo(RailDestination.Play));
        }

        [Test]
        public void HidingTheRailPutsAFocusOnItBackOnTheList()
        {
            var screen = ScreenWithRail();
            screen.MoveFocus(1);

            screen.SyncRail(false, RailDestination.Play);

            Assert.That(screen.FocusedStop, Is.EqualTo(SongSelectFocus.List));
            Assert.That(screen.FocusedRailEntry, Is.Null);
        }
    }

    /// <summary>The rail in the game itself: its buttons open the real screens, and its setting is kept.</summary>
    [TestFixture]
    public class MenuRailGameTests
    {
        private string dir = "";
        private Game game = null!;
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsSidebar sidebar = null!;
        private SongSelectScreen songSelect = null!;
        private ProfileOverlayScreen profile = null!;
        private RulesetManagerScreen rulesets = null!;
        private InputStack stack = null!;
        private IGameInputHost host = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-menu-rail-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var mods = new ModManager();
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            sidebar = new SettingsSidebar(environment, () => { }, (_, _, _) => { });
            songSelect = new SongSelectScreen(dir);
            profile = new ProfileOverlayScreen((_, _) => new TaskCompletionSource<ProfileModeSummary>().Task);
            var library = new RulesetLibrary(Path.Combine(dir, "Rulesets"));
            rulesets = new RulesetManagerScreen(new RulesetManagerEnvironment(
                library, () => GameMode.Typing, _ => RulesetLibrary.IdTypingStandardJ4, (_, _) => { }, () => false,
                (_, _) => { }, _ => { }, _ => { }, (_, _) => { }), () => { });

            game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            SetField("skinManager", skins);
            SetField("audioManager", audio);
            SetField("modManager", mods);
            SetField("modSelect", new ModSelectScreen(mods, skins.JudgeLevel));
            SetField("songSelectScreen", songSelect);
            SetField("settingsSidebar", sidebar);
            SetField("profileOverlay", profile);
            SetField("rulesetManager", rulesets);

            var hostType = typeof(Game).GetNestedType("InputHost", BindingFlags.NonPublic)!;
            host = (IGameInputHost)Activator.CreateInstance(hostType, game)!;
            stack = new InputStack(new RootShortcutsLayer(host));
            stack.Push(new SongSelectInputLayer(host));
            // Window units and canvas units are the same, as in a window of the canvas's size.
            SetField("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1920, 1080)));
        }

        [TearDown]
        public void TearDown()
        {
            profile.Dispose();
            game.Dispose();
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private void SetField(string name, object value) =>
            typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);

        private T Invoke<T>(string method, params object?[] arguments) =>
            (T)typeof(Game).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, arguments)!;

        private void Click(RailDestination destination) =>
            Invoke<object>("ClickSongSelect", new SongSelectHit(SongSelectHit.RailAction, MenuRail.IndexOf(destination), default), null);

        private RailDestination Highlighted => Invoke<RailDestination>("ActiveRailEntry");

        private bool SidebarOpen => (bool)typeof(Game).GetField("settingsSidebarOpen", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        [TestCase(RailDestination.Import, "Import")]
        [TestCase(RailDestination.Skins, "Skin")]
        public void ImportAndSkinsOpenTheSettingsPanelOnTheirSectionAndAreHighlighted(RailDestination destination, string section)
        {
            Click(destination);

            Assert.That(SidebarOpen, Is.True);
            Assert.That(sidebar.OpenSection, Is.EqualTo(section));
            Assert.That(Highlighted, Is.EqualTo(destination));
        }

        [Test]
        public void SettingsOpensThePanelAndIsHighlightedWhateverSectionItKept()
        {
            Click(RailDestination.Import);

            Click(RailDestination.Settings);

            Assert.That(SidebarOpen, Is.True);
            Assert.That(Highlighted, Is.EqualTo(RailDestination.Settings));
        }

        [Test]
        public void TheEntryOfThePanelThatIsUpLeavesItsSearchAlone()
        {
            Click(RailDestination.Settings);
            sidebar.SetQuery("offset");

            Click(RailDestination.Settings);

            Assert.That(sidebar.Query, Is.EqualTo("offset"));
        }

        [Test]
        public void ProfileRulesetsAndPlayOpenTheProfileTheManagerAndSongSelect()
        {
            Click(RailDestination.Settings);
            Click(RailDestination.Profile);
            Assert.That((profile.IsOpen, SidebarOpen, Highlighted), Is.EqualTo((true, false, RailDestination.Profile)));

            Click(RailDestination.Play);
            Assert.That((profile.IsOpen, SidebarOpen, Highlighted), Is.EqualTo((false, false, RailDestination.Play)));

            Click(RailDestination.Rulesets);
            Assert.That(rulesets.IsOpen, Is.True);
        }

        [Test]
        public void TabArrowsAndEnterOpenAnEntryFromTheKeyboard()
        {
            songSelect.SyncRail(true, RailDestination.Play);

            foreach (var key in new[] { Key.Tab, Key.Down, Key.Down, Key.Enter })
                stack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.None, 0));

            Assert.That(SidebarOpen, Is.True);
            Assert.That(sidebar.OpenSection, Is.EqualTo("Import"));
        }

        // ---------------------------------------------------------------- the pointer, the player and the mode list

        /// <summary>Gives song select a drawn frame with <paramref name="hits"/>, as if it had just drawn them.</summary>
        private void Drawn(params SongSelectHit[] hits)
        {
            var field = typeof(SongSelectScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(songSelect, Activator.CreateInstance(field.FieldType, hits, Array.Empty<ChartListItem>(), null));
        }

        private void DrawnRail() => Drawn(Enumerable.Range(0, MenuRail.Entries.Count)
            .Select(i => new SongSelectHit(SongSelectHit.RailAction, i, MenuRail.EntryRect(i, MenuRailStyle.IconsAndLabels, 1080f)))
            .ToArray());

        private static Vector2 Centre(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

        private static Vector2 ButtonOf(RailDestination destination) =>
            Centre(MenuRail.EntryRect(MenuRail.IndexOf(destination), MenuRailStyle.IconsAndLabels, 1080f));

        private static BeatmapSet Song(string name, params int[] keyCounts)
        {
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = name, ArtistName = "Artist" } };
            foreach (int keys in keyCounts)
                set.Difficulties.Add(new BeatmapDifficulty { Name = $"{keys}K", Mode = GameMode.Vsrg, KeyCount = keys, ParentSet = set });
            return set;
        }

        /// <summary>A library in <paramref name="keys"/>K, the list holding <paramref name="listed"/>; returns what gets selected.</summary>
        private List<BeatmapDifficulty> Library(int keys, IReadOnlyList<BeatmapSet> sets, params BeatmapSet[] listed)
        {
            SetField("loadedBeatmaps", sets.ToList());
            SetField("shownRatings", new ShownRatings(new RatingCache(Path.Combine(dir, "ratings.json"), persist: false)));
            var tabs = (SongSelectKeymodeTabs)typeof(Game).GetField("keymodeTabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            tabs.Rebuild(sets);
            tabs.SelectKeymode(KeymodeKey.Vsrg(keys));
            var list = new ChartList();
            list.PopulateFiltered(listed.Select(s => (s, (IReadOnlyList<BeatmapDifficulty>)s.Difficulties.Where(d => d.KeyCount == keys).ToList())));
            SetField("chartList", list);
            var selected = new List<BeatmapDifficulty>();
            list.OnDifficultySelected += (_, difficulty) => selected.Add(difficulty);
            return selected;
        }

        private void Played(params BeatmapSet[] songs)
        {
            var history = (OpenRT.Audio.ShuffleHistory<BeatmapSet>)typeof(Game).GetField("shuffle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            foreach (var song in songs) history.Note(song);
            SetField("currentBeatmapSet", songs[^1]);
        }

        [Test]
        public void PreviousGoesBackOnlyToASongWithAChartInTheModeInUse()
        {
            var seven = Song("Seven", 7);
            var four = Song("Four", 4);
            var now = Song("Now", 7);
            var selected = Library(7, new[] { seven, four, now }, seven, now);
            Played(seven, four, now);

            Invoke<object>("PlayerPrevious");

            Assert.That(selected, Is.EqualTo(new[] { seven.Difficulties[0] }), "the 4K song played in between is passed over");
        }

        [Test]
        public void PreviousPicksTheChartOfTheModeInUseForASongTheSearchHides()
        {
            var both = Song("Both", 4, 7);
            var now = Song("Now", 7);
            var selected = Library(7, new[] { both, now }, now);
            Played(both, now);

            Invoke<object>("PlayerPrevious");

            Assert.That(selected, Is.EqualTo(new[] { both.Difficulties[1] }));
        }

        [Test]
        public void TheSongThatPlaysOnInAModeWithoutSongsIsStillNamed()
        {
            SetField("currentBeatmapSet", Song("Still Playing", 4));
            SetField("hasMusicTrack", true);

            var model = Invoke<NowPlaying>("PlayerNow", Array.Empty<ChartListItem>(), null);

            Assert.That((model.Title, model.Artist), Is.EqualTo(("Still Playing", "Artist")));
        }

        private static SongSelectHit MoreTab => new(SongSelectHit.ModeMoreAction, -1, new RectangleF(300f, 16f, 70f, 32f));
        private static SongSelectHit ModeList => new(SongSelectHit.ModeMenuAreaAction, -1, new RectangleF(300f, 60f, 250f, 50f));
        private static SongSelectHit ModeRow(int tab) => new(SongSelectHit.ModeChoiceAction, tab, new RectangleF(306f, 66f, 238f, 36f));

        private void OpenModeListWithTheRailFocused(out int sevenTab)
        {
            var four = Song("Four", 4);
            Library(4, new[] { four, Song("Seven", 7) }, four);
            var tabs = (SongSelectKeymodeTabs)typeof(Game).GetField("keymodeTabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            sevenTab = tabs.Labels.ToList().IndexOf("7K");
            songSelect.SyncRail(true, RailDestination.Play);
            songSelect.SetFocus(SongSelectFocus.Rail);
            Drawn(MoreTab, ModeList, ModeRow(sevenTab));
            host.PressSongSelect(Centre(MoreTab.Rect), 0);
            Assert.That(songSelect.IsModeMenuOpen, Is.True);
        }

        [Test]
        public void AModePickedFromTheListWithTheMouseLeavesTheFocusOnTheCharts()
        {
            OpenModeListWithTheRailFocused(out int sevenTab);

            host.PressSongSelect(Centre(ModeRow(sevenTab).Rect), 0);

            Assert.That(songSelect.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void AModePickedWithAKeyWhileTheRailHadTheFocusLeavesItOnTheChartsToo()
        {
            OpenModeListWithTheRailFocused(out _);

            host.HandleSongSelectModeMenuKey(Key.Enter);

            Assert.That(songSelect.FocusedStop, Is.EqualTo(SongSelectFocus.List));
        }

        [Test]
        public void TypingWithTheRailFocusedMovesTheFocusToTheSearch()
        {
            songSelect.SyncRail(true, RailDestination.Play);
            songSelect.SetFocus(SongSelectFocus.Rail);

            host.TypeSearch('a');

            Assert.That(songSelect.FocusedStop, Is.EqualTo(SongSelectFocus.Search));
        }

        [Test]
        public void TheRailTakesNoPressOutsideSongSelect()
        {
            DrawnRail();
            Assert.That(host.IsOnMenuRail(ButtonOf(RailDestination.Profile)), Is.True);

            SetField("currentScreen", ScreenState.Gameplay);

            Assert.That(host.IsOnMenuRail(ButtonOf(RailDestination.Profile)), Is.False);
            Assert.That(host.PressMenuRail(ButtonOf(RailDestination.Profile)), Is.False);
            Assert.That(profile.IsOpen, Is.False);
        }

        [Test]
        public void APressOnTheRailBesideTheRealSidebarOpensWhatItPointsAt()
        {
            stack.Push(new SettingsSidebarInputLayer(host, sidebar));
            Click(RailDestination.Settings);
            DrawnRail();

            stack.PointerDown(ButtonOf(RailDestination.Profile));

            Assert.That((profile.IsOpen, SidebarOpen), Is.EqualTo((true, false)));
        }

        private static readonly Vector2 AtTheWindowsEdge = new(30f, 540f);

        [Test]
        public void TheVolumeCardStaysAtTheWindowsEdgeWhileNoRailIsShown()
        {
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.EqualTo(VolumeHitKind.Outside), "the rail is there on song select");

            SetField("currentScreen", ScreenState.Gameplay);
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.Not.EqualTo(VolumeHitKind.Outside), "during a play");

            SetField("currentScreen", ScreenState.SongSelect);
            SetField("settingsOpen", true);
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.Not.EqualTo(VolumeHitKind.Outside), "over the settings page");

            SetField("settingsOpen", false);
            rulesets.Open();
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.Not.EqualTo(VolumeHitKind.Outside), "over the ruleset manager");
        }

        [Test]
        public void AListHeldByThePointerDoesNotScrollUnderAPanel()
        {
            var row = new RectangleF(900f, 500f, 800f, 80f);
            Drawn(new SongSelectHit(SongSelectHit.ListAction, -1, new RectangleF(900f, 100f, 800f, 900f)),
                new SongSelectHit(SongSelectHit.RowAction, 0, row));
            host.PressSongSelect(Centre(row), 0);

            host.MoveMenuRailPointer(Centre(row) - new Vector2(0f, 300f), 16);

            Assert.That(songSelect.ReleaseList(Centre(row), 32, out _), Is.EqualTo(DragOutcome.Click), "the held press saw no movement");
        }

        private bool RailBesidePanel => (bool)typeof(Game).GetProperty("IsRailBesidePanel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        [Test]
        public void TheRailIsNotMarkedWhileAListAKeyWaitOrTheColourPickerTakesThePress()
        {
            Click(RailDestination.Settings);
            Assert.That(RailBesidePanel, Is.True);

            Assert.That(sidebar.OpenColourPicker("Background color"), Is.True);
            Assert.That(RailBesidePanel, Is.False, "colour picker");
            sidebar.CloseColourPicker();

            sidebar.SelectSection("Gameplay");
            Assert.That(sidebar.BeginKeyCapture("Free typing key"), Is.True);
            Assert.That(RailBesidePanel, Is.False, "waiting for a key");
            sidebar.CancelKeyCapture();

            sidebar.SelectSection("Appearance");
            for (int i = 0; i < 20 && sidebar.FocusedRow != "Menu theme"; i++) sidebar.HandleKey(Key.Down, ModifierKeys.None);
            sidebar.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(sidebar.HasOpenDropdown, Is.True);
            Assert.That(RailBesidePanel, Is.False, "open list");
        }

        [Test]
        public void TheRailStyleIsSavedAndLoadedByTheGame()
        {
            SetField("shownRatings", new ShownRatings(new RatingCache(Path.Combine(dir, "ratings.json"), persist: false)));
            Invoke<object>("BindSettings");
            skins.MenuRail.Value = MenuRailStyle.IconsOnly;
            var settings = (SettingsStore)typeof(Game).GetField("settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            settings.Flush();

            var restarted = new SkinManager(Path.Combine(dir, "Restarted"));
            SetField("skinManager", restarted);
            Invoke<object>("BindSettings");

            Assert.That(restarted.MenuRail.Value, Is.EqualTo(MenuRailStyle.IconsOnly));
        }

        [Test]
        public void TheMenuRailRowUnderAppearanceChoosesTheStyle()
        {
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { });
            var page = new SettingsScreen(environment, () => { });
            var row = page.Settings.Single(s => s.Label == "Menu rail");
            Assert.That(row.Section, Is.EqualTo("Appearance"));

            page.SelectSection("Appearance");
            for (int i = 0; i < 20 && page.FocusedRow != "Menu rail"; i++) page.HandleKey(Key.Down, ModifierKeys.None);
            page.HandleKey(Key.Right, ModifierKeys.None);

            Assert.That(skins.MenuRail.Value, Is.EqualTo(MenuRailStyle.IconsOnly));
        }
    }
}
