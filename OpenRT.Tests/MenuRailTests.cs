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
using OpenRT.UI.Audit;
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
            public void ShowMusic() => Calls.Add("music");
            public void ShowProfile() => Calls.Add("profile");
            public void ShowSettingsPanel(RailDestination opener, SettingsSectionId? section) =>
                Calls.Add($"panel {opener} {section?.ToString() ?? "as left"}");
            public void ShowRulesets() => Calls.Add("rulesets");
        }

        private static Vector2 Centre(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

        [TestCase(MenuRailStyle.IconsAndLabels, 68f, 62f)]
        [TestCase(MenuRailStyle.IconsOnly, 52f, 52f)]
        public void TheButtonsStackUnderTheLogoWithSettingsAtTheFoot(MenuRailStyle style, float width, float height)
        {
            var rects = Enumerable.Range(0, MenuRail.Entries.Count).Select(i => MenuRail.EntryRect(i, style, 1080f)).ToList();

            Assert.That(MenuRail.Entries.Select(e => e.Label), Is.EqualTo(new[]
            {
                Texts.Sidebar.ChooseSong(), Texts.Sidebar.OpenMusic(), Texts.Sidebar.OpenProfile(), Texts.Sidebar.AddFiles(),
                Texts.Sidebar.OpenRulesets(), Texts.Sidebar.OpenSkins(), Texts.Sidebar.OpenSettings()
            }));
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
                "song select", "music", "profile", "panel Import BringOver", "rulesets", "panel Skins Skin",
                "panel Settings as left"
            }));
        }

        // A test case can only hold a constant, so it names a section by its text and the words are asked for here.
        internal static string? SectionName(string? text) => text switch
        {
            null => null,
            nameof(Texts.Settings.SectionMenuLook) => Texts.Settings.SectionMenuLook(),
            nameof(Texts.Settings.SectionSkin) => Texts.Settings.SectionSkin(),
            nameof(Texts.Settings.SectionSound) => Texts.Settings.SectionSound(),
            nameof(Texts.Settings.SectionBringOver) => Texts.Settings.SectionBringOver(),
            _ => throw new ArgumentOutOfRangeException(nameof(text), text, "no such section")
        };

        [TestCase(false, false, RailDestination.Settings, null, RailDestination.Play)]
        [TestCase(true, false, RailDestination.Settings, null, RailDestination.Profile)]
        [TestCase(false, true, RailDestination.Settings, SettingsSectionId.MenuLook, RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Settings, SettingsSectionId.BringOver, RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Import, SettingsSectionId.BringOver, RailDestination.Import)]
        [TestCase(false, true, RailDestination.Import, SettingsSectionId.Sound, RailDestination.Settings)]
        [TestCase(false, true, RailDestination.Skins, SettingsSectionId.Skin, RailDestination.Skins)]
        [TestCase(false, true, RailDestination.Skins, null, RailDestination.Settings)]
        public void TheHighlightFollowsTheScreenThatIsUp(bool profile, bool panel, RailDestination opener, SettingsSectionId? section, RailDestination expected)
        {
            Assert.That(MenuRail.ActiveFor(profile, panel, opener, section), Is.EqualTo(expected));
        }

        [Test]
        public void SettingsGlyphIsASixToothGearJoinedToItsBodyRing()
        {
            var glyph = MenuRailGlyphs.Settings;
            var center = new Vector2(12f, 12f);

            Assert.Multiple(() =>
            {
                Assert.That(glyph.Lines.Length, Is.EqualTo(6), "six gear teeth");
                Assert.That(glyph.Arcs.Length, Is.EqualTo(2), "outer gear body ring and inner bore circle");
                Assert.That(glyph.Dots, Is.Empty);

                var outerRing = glyph.Arcs.OrderByDescending(a => a.Radius).First();
                var innerBore = glyph.Arcs.OrderBy(a => a.Radius).First();
                Assert.That((outerRing.X, outerRing.Y, outerRing.Sweep), Is.EqualTo((12f, 12f, 360f)));
                Assert.That((innerBore.X, innerBore.Y, innerBore.Sweep), Is.EqualTo((12f, 12f, 360f)));
                // At 2px stroke thickness (1px half-width), leave a clear gap between bore outer edge and body inner edge.
                Assert.That(outerRing.Radius - innerBore.Radius, Is.GreaterThanOrEqualTo(3.5f));

                foreach (var tooth in glyph.Lines)
                {
                    Assert.That(tooth.Length, Is.EqualTo(4), "stub tooth polyline");
                    // Both root endpoints sit on the outer gear body ring so no tooth floats detached.
                    Assert.That(Vector2.Distance(tooth[0], center), Is.EqualTo(outerRing.Radius).Within(0.3f));
                    Assert.That(Vector2.Distance(tooth[^1], center), Is.EqualTo(outerRing.Radius).Within(0.3f));
                    foreach (var pt in tooth)
                    {
                        Assert.That(pt.X, Is.InRange(1.5f, 22.5f));
                        Assert.That(pt.Y, Is.InRange(1.5f, 22.5f));
                    }
                }
            });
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

            for (int i = 0; i < 5; i++)
            {
                screen.MoveFocus(1);
                seen.Add(screen.FocusedStop);
            }

            Assert.That(seen, Is.EqualTo(new[] { SongSelectFocus.Rail, SongSelectFocus.Speed, SongSelectFocus.Mods, SongSelectFocus.Search, SongSelectFocus.List }));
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
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate(fullPicture: true);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        private string dir = "";
        private Game game = null!;
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsSidebar sidebar = null!;
        private SettingsScreen page = null!;
        private SongSelectScreen songSelect = null!;
        private ProfileScreen profile = null!;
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
            sidebar = new SettingsSidebar(environment, () => { }, (query, bySpace) => Invoke<object>("OpenSettingsPageFromSidebar", query, bySpace));
            page = new SettingsScreen(environment, () => Invoke<object>("CloseSettings"),
                (query, bySpace) => Invoke<object>("OpenSettingsPanelFromPage", query, bySpace));
            songSelect = new SongSelectScreen(dir);
            profile = new ProfileScreen(new ProfileScreenEnvironment { LoadSummary = (_, token) => new TaskCompletionSource<ProfileModeSummary>().Task.WaitAsync(token) });
            var library = new RulesetLibrary(Path.Combine(dir, "Rulesets"));
            rulesets = new RulesetManagerScreen(new RulesetManagerEnvironment(
                library, () => GameMode.Typing, _ => RulesetLibrary.IdTypingStandardJ4, (_, _) => { }, () => false,
                (_, _) => { }, _ => { }, _ => { }, (_, _) => { }), () => { });

            game = new Game(new StorageLocation(dir, StorageKind.Temporary));
            SetField("skinManager", skins);
            SetField("audioManager", audio);
            SetField("modManager", mods);
            SetField("modSelect", new ModSelectScreen(mods, skins.RhythmJudgeLevel));
            SetField("songSelectScreen", songSelect);
            SetField("settingsSidebar", sidebar);
            SetField("settingsScreen", page);
            // Closing the page puts away the skin editor, open or not.
            SetField("currentSkinEditor", new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => { }));
            SetField("profileScreen", profile);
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

        [TestCase(RailDestination.Import, nameof(Texts.Settings.SectionBringOver))]
        [TestCase(RailDestination.Skins, nameof(Texts.Settings.SectionSkin))]
        public void ImportAndSkinsOpenTheSettingsPanelOnTheirSectionAndAreHighlighted(RailDestination destination, string section)
        {
            Click(destination);

            Assert.That(SidebarOpen, Is.True);
            Assert.That(sidebar.OpenSection, Is.EqualTo(MenuRailTests.SectionName(section)));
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

        private bool PageOpen => (bool)typeof(Game).GetField("settingsOpen", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        [TestCase(RailDestination.Settings)]
        [TestCase(RailDestination.Import)]
        [TestCase(RailDestination.Skins)]
        public void ASecondPressOnTheEntryThatOpenedThePanelClosesIt(RailDestination destination)
        {
            Click(destination);

            Click(destination);

            Assert.That((SidebarOpen, Highlighted), Is.EqualTo((false, RailDestination.Play)));
        }

        [Test]
        public void SettingsOpensThePanelAtTheLastSection()
        {
            Click(RailDestination.Settings);
            sidebar.SelectSection(Texts.Settings.SectionTiming());
            Click(RailDestination.Settings);

            Click(RailDestination.Settings);

            Assert.That((SidebarOpen, sidebar.OpenSection), Is.EqualTo((true, Texts.Settings.SectionTiming())));
        }

        [Test]
        public void ThePanelAndThePageKeepTheSectionAndTheSearchBetweenThem()
        {
            Click(RailDestination.Skins);
            sidebar.SetQuery("offset");

            sidebar.HandleKey(Key.Tab, ModifierKeys.None);
            sidebar.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That((SidebarOpen, PageOpen, page.ShownSection, page.Query), Is.EqualTo((false, true, Texts.Settings.SectionSkin(), "offset")));
            Assert.That(page.BesideSongSelect, Is.True);

            page.SelectSection(Texts.Settings.SectionTiming());
            page.SetQuery("delay");
            page.HandleKey(Key.Tab, ModifierKeys.None);
            page.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That((SidebarOpen, PageOpen, sidebar.OpenSection, sidebar.Query), Is.EqualTo((true, false, Texts.Settings.SectionTiming(), "delay")));
        }

        [Test]
        public void TheRailBesideThePageChangesItsSectionAndClosesIt()
        {
            Click(RailDestination.Settings);
            sidebar.HandleKey(Key.Tab, ModifierKeys.None);
            sidebar.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(Highlighted, Is.EqualTo(RailDestination.Settings));

            Click(RailDestination.Skins);
            Assert.That((PageOpen, page.ShownSection, Highlighted), Is.EqualTo((true, Texts.Settings.SectionSkin(), RailDestination.Skins)));

            Click(RailDestination.Skins);
            Assert.That((PageOpen, SidebarOpen), Is.EqualTo((false, false)));

            Click(RailDestination.Settings);
            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionSkin()), "the panel opens at the section last looked at");
        }

        [Test]
        public void PlayClosesThePage()
        {
            Click(RailDestination.Settings);
            sidebar.HandleKey(Key.Tab, ModifierKeys.None);
            sidebar.HandleKey(Key.Enter, ModifierKeys.None);

            Click(RailDestination.Play);

            Assert.That((PageOpen, SidebarOpen, Highlighted), Is.EqualTo((false, false, RailDestination.Play)));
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

            foreach (var key in new[] { Key.Tab, Key.Down, Key.Down, Key.Down, Key.Enter })
                stack.KeyDown(new TimestampedKeyEvent(key, true, ModifierKeys.None, 0));

            Assert.That(SidebarOpen, Is.True);
            Assert.That(sidebar.OpenSection, Is.EqualTo(Texts.Settings.SectionBringOver()));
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
            var history = (OpenRT.Audio.ShuffleHistory<BeatmapDifficulty>)typeof(Game).GetField("shuffle", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            foreach (var song in songs) history.Note(song.Difficulties[0]);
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

            page.BesideSongSelect = true;
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.EqualTo(VolumeHitKind.Outside), "the page from song select has the rail");

            SetField("skinEditorOpen", true);
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.Not.EqualTo(VolumeHitKind.Outside), "the skin editor over it has none");
            SetField("skinEditorOpen", false);

            SetField("settingsOpen", false);
            rulesets.Open();
            Assert.That(host.VolumeHitAt(AtTheWindowsEdge).Kind, Is.Not.EqualTo(VolumeHitKind.Outside), "over the ruleset manager");
        }

        [TestCase(false, TestName = "AListHeldByThePointerDoesNotScrollUnderTheProfile")]
        [TestCase(true, TestName = "AListHeldByThePointerDoesNotScrollUnderTheSettingsPanel")]
        public void AListHeldByThePointerDoesNotScrollUnderAPanel(bool settings)
        {
            var row = new RectangleF(900f, 500f, 800f, 80f);
            Drawn(new SongSelectHit(SongSelectHit.ListAction, -1, new RectangleF(900f, 100f, 800f, 900f)),
                new SongSelectHit(SongSelectHit.RowAction, 0, row));
            host.PressSongSelect(Centre(row), 0);

            var above = Centre(row) - new Vector2(0f, 300f);
            if (settings) host.MovePointerBesidePanel(above, 16);
            else host.MoveMenuRailPointer(above, 16);

            Assert.That(songSelect.ReleaseList(Centre(row), 32, out _), Is.EqualTo(DragOutcome.Click), "the held press saw no movement");
        }

        [Test]
        public void AHeldSeekBarFollowsThePointerBesideTheSettingsPanel()
        {
            var bar = new RectangleF(800f, 36f, 200f, 10f);
            Drawn(new SongSelectHit(SongSelectHit.SeekAction, -1, bar));
            host.PressSongSelect(new Vector2(850f, 41f), 0);

            host.MovePointerBesidePanel(new Vector2(950f, 41f), 16);

            var fraction = (double?)typeof(SongSelectScreen).GetField("seekFraction", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(songSelect);
            Assert.That(fraction, Is.EqualTo(0.75).Within(0.05));
        }

        private bool RailBesidePanel => (bool)typeof(Game).GetProperty("IsRailBesidePanel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        [Test]
        public void TheRailIsNotMarkedWhileAListAKeyWaitOrTheColourPickerTakesThePress()
        {
            Click(RailDestination.Settings);
            Assert.That(RailBesidePanel, Is.True);

            Assert.That(sidebar.OpenColourPicker(Texts.Settings.BackdropColour()), Is.True);
            Assert.That(RailBesidePanel, Is.False, "colour picker");
            sidebar.CloseColourPicker();

            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            Assert.That(sidebar.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            Assert.That(RailBesidePanel, Is.False, "waiting for a key");
            sidebar.CancelKeyCapture();

            sidebar.SelectSection(Texts.Settings.SectionMenuLook());
            for (int i = 0; i < 20 && sidebar.FocusedRow != Texts.Settings.MenuTheme(); i++) sidebar.HandleKey(Key.Down, ModifierKeys.None);
            sidebar.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(sidebar.HasOpenDropdown, Is.True);
            Assert.That(RailBesidePanel, Is.False, "open list");
        }

        // ---------------------------------------------------------------- the header beside the settings panel

        private static PreviewChart Art => UiCapture.BuildVsrgSampleCharts()[0];

        private static Func<PreviewChart, UiSkin> Theme() => PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });

        private static void NeedCanvas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
        }

        private (IReadOnlyList<UiTextRecord> Texts, RgbaPixel[] Pixels) DrawPanel()
        {
            var (_, texts) = canvas!.DrawAndRecord("panel", r => sidebar.Draw(r, Theme(), canvas.Images, Art));
            return (texts, canvas.Target.ReadPixels());
        }

        // The panel drawn by song select between its rail and the header's lists, as the game draws the two.
        private RgbaPixel[] DrawBesidePanel(SongSelectInput input)
        {
            canvas!.DrawAndRecord("beside-the-panel", r =>
                songSelect.Draw(r, Theme(), canvas.Images, input, () => sidebar.Draw(r, Theme(), canvas.Images, Art)));
            return canvas.Target.ReadPixels();
        }

        private static bool Same(RgbaPixel[] a, RgbaPixel[] b, RectangleF rect)
        {
            for (int y = (int)rect.Y + 2; y < (int)rect.Bottom - 2; y++)
            {
                for (int x = (int)rect.X + 2; x < (int)rect.Right - 2; x++)
                {
                    int at = y * (int)UiCapture.Width + x;
                    if (!a[at].Equals(b[at])) return false;
                }
            }
            return true;
        }

        // The panel as it is in the game: opened from the rail, its layer on the stack, and a drawn frame to press on.
        private void PanelUp()
        {
            NeedCanvas();
            stack.Push(new SettingsSidebarInputLayer(host, sidebar));
            Click(RailDestination.Settings);
            DrawPanel();
        }

        private object PanelFrame => typeof(SettingsSidebar).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sidebar)!;

        private T PanelPart<T>(string name) => (T)PanelFrame.GetType().GetProperty(name)!.GetValue(PanelFrame)!;

        private RectangleF SectionTabOnPanel(string section) => PanelPart<IReadOnlyList<RectangleF>>("Tabs")[sidebar.SectionNames.ToList().IndexOf(section)];

        private RectangleF ButtonOnPanel(string row)
        {
            var rows = (System.Collections.IList)PanelFrame.GetType().GetProperty("Rows")!.GetValue(PanelFrame)!;
            foreach (var hit in (System.Collections.IEnumerable)PanelFrame.GetType().GetProperty("Hits")!.GetValue(PanelFrame)!)
            {
                var type = hit.GetType();
                int index = (int)type.GetProperty("Index")!.GetValue(hit)!;
                if (type.GetProperty("Part")!.GetValue(hit)!.ToString() != "Button" || index < 0 || index >= rows.Count || rows[index] == null) continue;
                if ((string)rows[index]!.GetType().GetProperty("Label")!.GetValue(rows[index])! == row)
                    return (RectangleF)type.GetProperty("Rect")!.GetValue(hit)!;
            }
            throw new InvalidOperationException($"The panel drew no button for {row}.");
        }

        private SongSelectKeymodeTabs Tabs =>
            (SongSelectKeymodeTabs)typeof(Game).GetField("keymodeTabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        private int ActiveKeys => Tabs.ActiveKeymode!.Value.KeyCount;

        // A 4K and 7K library with 4K in use; returns the tab of 7K.
        private int FourAndSevenKeys()
        {
            var four = Song("Four", 4);
            Library(4, new[] { four, Song("Seven", 7) }, four);
            return Tabs.Labels.ToList().IndexOf("7K");
        }

        private bool RulesetListOpen => (bool)typeof(Game).GetField("rulesetMenuOpen", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

        private static SongSelectHit HeaderTab(int tab) => new(SongSelectHit.TabAction, tab, new RectangleF(420f, 16f, 60f, 32f));

        // More pressed in the header, its list lying over the panel; returns the tab its one row picks.
        private int OpenMoreOverThePanel()
        {
            int seven = FourAndSevenKeys();
            Drawn(MoreTab, ModeList, ModeRow(seven));
            stack.PointerDown(Centre(MoreTab.Rect));
            Assert.That(songSelect.IsModeMenuOpen, Is.True);
            return seven;
        }

        [Test]
        public void BesideThePanelOnlyTheRailAndTheHeaderAreMarkedUnderThePointer()
        {
            NeedCanvas();
            stack.Push(new SettingsSidebarInputLayer(host, sidebar));
            Click(RailDestination.Settings);
            var first = Song("First", 4, 4);
            var second = Song("Second", 4);
            var items = new[] { first, second }.Select(s => new ChartListItem(s, s.Difficulties[0])).ToList();
            var input = new SongSelectInput(
                items, 0, (first, first.Difficulties[0]), LibraryState.Loaded, null, Array.Empty<string>(), "", "Search", "Title",
                "", Array.Empty<string>(), null, Array.Empty<(string, string)>(), "",
                ShowPersistentHeader: true, RailActive: RailDestination.Settings);
            songSelect.SynchronousArt = true;
            songSelect.BesidePanel = true;
            songSelect.RailBesidePanel = RailBesidePanel;
            DrawBesidePanel(input);
            var row = songSelect.RectOf(SongSelectHit.RowAction, 1)!.Value;
            var difficulty = songSelect.RectOf(SongSelectHit.PillAction, 1)!.Value;
            var mods = songSelect.RectOf(SongSelectHit.ModsAction)!.Value;
            var profileButton = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Profile), MenuRailStyle.IconsAndLabels, 1080f);
            Assert.That(difficulty.Right, Is.LessThan(SettingsSidebar.PanelRect.Right), "the song's details lie under the panel");

            // Whether song select itself marks the control: the panel's own mark is taken away before the frame is drawn.
            bool Marked(RectangleF control)
            {
                songSelect.ClearHover();
                sidebar.ClearHover();
                var rest = DrawBesidePanel(input);
                stack.PointerMove(Centre(control), 1);
                sidebar.ClearHover();
                return !Same(rest, DrawBesidePanel(input), control);
            }

            Assert.That((Marked(row), Marked(difficulty), Marked(mods), Marked(profileButton)), Is.EqualTo((false, false, true, true)));

            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            Assert.That(sidebar.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            songSelect.RailBesidePanel = RailBesidePanel;
            Assert.That((Marked(mods), Marked(profileButton)), Is.EqualTo((false, false)), "a press now only ends the wait for a key");

            songSelect.BesidePanel = false;
            Assert.That((Marked(row), Marked(difficulty)), Is.EqualTo((true, true)), "without the panel both take the mark");
        }

        [Test]
        public void AModeTabPressedBesideThePanelSwitchesTheModeAndLeavesThePanelUp()
        {
            PanelUp();
            int seven = FourAndSevenKeys();
            Drawn(HeaderTab(seven));

            stack.PointerDown(Centre(HeaderTab(seven).Rect));

            Assert.That((ActiveKeys, SidebarOpen), Is.EqualTo((7, true)));
        }

        [Test]
        public void AModeIsPickedFromTheListLyingOverThePanel()
        {
            PanelUp();
            int seven = OpenMoreOverThePanel();
            Assert.That(sidebar.PanelContains(Centre(ModeRow(seven).Rect)), Is.True);

            stack.PointerDown(Centre(ModeRow(seven).Rect));

            Assert.That((ActiveKeys, songSelect.IsModeMenuOpen, SidebarOpen), Is.EqualTo((7, false, true)));
        }

        [TestCase(true, TestName = "APressOnThePanelUnderAnOpenListOnlyClosesTheList")]
        [TestCase(false, TestName = "APressBesideThePanelWithAListOpenOnlyClosesTheList")]
        public void APressWithAListOpenOnlyClosesIt(bool onPanel)
        {
            PanelUp();
            OpenMoreOverThePanel();
            string section = sidebar.OpenSection!;

            stack.PointerDown(onPanel ? Centre(SectionTabOnPanel(Texts.Settings.SectionTiming())) : new Vector2(1500f, 500f));

            Assert.That((songSelect.IsModeMenuOpen, SidebarOpen, sidebar.OpenSection, ActiveKeys), Is.EqualTo((false, true, section, 4)));
        }

        [Test]
        public void ModsOpensFromTheHeaderOverThePanel()
        {
            PanelUp();
            var mods = new SongSelectHit(SongSelectHit.ModsAction, -1, new RectangleF(600f, 16f, 80f, 32f));
            Drawn(mods);

            stack.PointerDown(Centre(mods.Rect));

            var modSelect = (ModSelectScreen)typeof(Game).GetField("modSelect", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            Assert.That((modSelect.IsOpen, SidebarOpen), Is.EqualTo((true, true)));
        }

        [TestCase(RailDestination.Play)]
        [TestCase(RailDestination.Profile)]
        [TestCase(RailDestination.Rulesets)]
        public void APressOnTheRailBesideThePanelOnlyEndsTheModeListTheHeaderOpened(RailDestination destination)
        {
            PanelUp();
            OpenMoreOverThePanel();
            string section = sidebar.OpenSection!;

            stack.PointerDown(ButtonOf(destination));

            Assert.That((songSelect.IsModeMenuOpen, SidebarOpen, sidebar.OpenSection, profile.IsOpen), Is.EqualTo((false, true, section, false)));
        }

        [Test]
        public void APressOnTheRailsSettingsButtonEndsTheRulesetListAndOnlyTheNextClosesThePanel()
        {
            PanelUp();
            SetField("rulesetMenuOpen", true);

            stack.PointerDown(ButtonOf(RailDestination.Settings));
            Assert.That((RulesetListOpen, SidebarOpen), Is.EqualTo((false, true)));

            stack.PointerDown(ButtonOf(RailDestination.Settings));
            Assert.That(SidebarOpen, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThePanelOpenedByItsShortcutLeavesNoHeaderListOpen(bool rulesetList)
        {
            PanelUp();
            if (rulesetList) SetField("rulesetMenuOpen", true);
            else OpenMoreOverThePanel();
            Assert.That(host.IsSongSelectHeaderPopupOpen, Is.True);

            host.OpenSettingsSidebar();

            Assert.That((RulesetListOpen, host.IsSongSelectHeaderPopupOpen, SidebarOpen), Is.EqualTo((false, false, true)));
        }

        [Test]
        public void TheSpaceThatPicksAModeOverThePanelIsNoSearchText()
        {
            PanelUp();
            sidebar.SetQuery("offset");
            OpenMoreOverThePanel();
            var keyText = (BoundKeyTextGuard)typeof(Game).GetField("keyText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

            // As the game does with one press: the key, then the character it types unless that was taken.
            keyText.KeyPressed(Key.Space, ModifierKeys.None, 0);
            stack.KeyDown(new TimestampedKeyEvent(Key.Space, true, ModifierKeys.None, 0));
            if (!keyText.TakesCharacter(0)) stack.Text(' ');

            Assert.That((ActiveKeys, sidebar.Query), Is.EqualTo((7, "offset")));
        }

        [Test]
        public void NothingOnThePanelIsMarkedUnderAnOpenHeaderListAndTheRailStillIs()
        {
            skins.MenuRail.Value = MenuRailStyle.IconsOnly;
            PanelUp();
            var section = SectionTabOnPanel(Texts.Settings.SectionTiming());
            var entry = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, 1080f);
            bool SectionMarked()
            {
                sidebar.ClearHover();
                var rest = DrawPanel().Pixels;
                stack.PointerMove(Centre(section), 1);
                return !Same(rest, DrawPanel().Pixels, section);
            }
            Assert.That(SectionMarked(), Is.True);

            OpenMoreOverThePanel();

            Assert.That(SectionMarked(), Is.False);
            stack.PointerMove(Centre(entry), 2);
            var railName = DrawPanel().Texts.Where(t => t.Text == Texts.Sidebar.AddFiles() && t.Box.Y >= entry.Y && t.Box.Bottom <= entry.Bottom);
            Assert.That(railName.Count(), Is.EqualTo(1));
        }

        [Test]
        public void ARightClickUnderAnOpenHeaderListClearsNoKey()
        {
            skins.FreeTypingKey.Value = Key.F6;
            PanelUp();
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            // Starting and ending a wait for the key brings its row into view.
            Assert.That(sidebar.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);
            sidebar.CancelKeyCapture();
            DrawPanel();
            var button = Centre(ButtonOnPanel(Texts.Settings.FreeTypingKey()));
            OpenMoreOverThePanel();

            stack.SecondaryPointerDown(button);
            Assert.That(skins.FreeTypingKey.Value, Is.EqualTo(Key.F6));

            songSelect.CloseModeMenu();
            stack.SecondaryPointerDown(button);
            Assert.That(skins.FreeTypingKey.Value, Is.Null, "with no list open the same press clears the key");
        }

        [Test]
        public void TheWheelUnderAnOpenHeaderListDoesNotScrollThePanel()
        {
            float Scrolled() => (float)typeof(SettingsSidebar).GetField("scroll", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(sidebar)!;
            PanelUp();
            sidebar.SelectSection(Texts.Settings.SectionDuringPlay());
            DrawPanel();
            var onPanel = new Vector2(SettingsSidebar.PanelRect.X + SettingsSidebar.PanelRect.Width / 2f, SettingsSidebar.PanelRect.Y + SettingsSidebar.PanelRect.Height / 2f);
            var panel = new SettingsSidebarInputLayer(host, sidebar);
            OpenMoreOverThePanel();

            panel.HandleWheel(-1f, onPanel);
            Assert.That(Scrolled(), Is.EqualTo(0f));

            songSelect.CloseModeMenu();
            panel.HandleWheel(-1f, onPanel);
            Assert.That(Scrolled(), Is.GreaterThan(0f), "with no list open the same turn scrolls");
        }

        [Test]
        public void InAWideWindowTheMarginsBesideTheCanvasTakeNoClicks()
        {
            // 21:9: the canvas is drawn at its own size with 320 units of margin on each side of it.
            const float margin = 320f;
            SetField("canvasWindowSize", (Func<(int Width, int Height)>)(() => (2560, 1080)));
            var button = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Music), skins.MenuRail.Value, 1080f);
            var onButton = new Vector2(margin + button.X + button.Width / 2f, button.Y + button.Height / 2f);
            var besideButton = new Vector2(margin / 2f, onButton.Y);
            float headerY = PreviewScreens.PersistentHeaderHeight / 2f;

            Assert.Multiple(() =>
            {
                Assert.That(host.IsOnMenuRail(onButton), Is.True, "the button stays where it is on the canvas");
                Assert.That(host.IsOnMenuRail(besideButton), Is.False, "the rail's surface reaches into the margin");
                Assert.That(host.PressMenuRail(besideButton), Is.False);
                Assert.That(host.IsForSongSelectHeader(new Vector2(margin + 1000f, headerY)), Is.True);
                Assert.That(host.IsForSongSelectHeader(new Vector2(2560f - margin / 2f, headerY)), Is.False, "so does the header's");
                Assert.That(host.IsForSongSelectHeader(new Vector2(margin / 2f, headerY)), Is.False);
            });
        }

        [Test]
        public void InATallWindowAPressOnThePanelBelowTheCanvasKeepsSettingsOpen()
        {
            PanelUp();
            // 4:3: the canvas is drawn at three quarters, with a margin of 135 window units above and below it.
            SetField("canvasWindowSize", (Func<(int Width, int Height)>)(() => (1440, 1080)));
            var panel = SettingsSidebar.PanelRect;

            stack.PointerDown(new Vector2((panel.X + panel.Width / 2f) * 0.75f, 1040f));
            Assert.That(SidebarOpen, Is.True);

            stack.PointerDown(new Vector2((panel.Right + 100f) * 0.75f, 1040f));
            Assert.That(SidebarOpen, Is.False, "beside the panel, as anywhere else");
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
            var row = page.Settings.Single(s => s.Label == Texts.Settings.SideMenu());
            Assert.That(row.Section, Is.EqualTo(Texts.Settings.SectionMenuLook()));

            page.SelectSection(Texts.Settings.SectionMenuLook());
            for (int i = 0; i < 20 && page.FocusedRow != Texts.Settings.SideMenu(); i++) page.HandleKey(Key.Down, ModifierKeys.None);
            page.HandleKey(Key.Right, ModifierKeys.None);

            Assert.That(skins.MenuRail.Value, Is.EqualTo(MenuRailStyle.IconsOnly));
        }
    }
}
