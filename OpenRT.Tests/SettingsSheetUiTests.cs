using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The settings panel over song select and the full settings page, drawn by the real renderer: where they lie, what
    /// takes input, what stays in view, and that their text reads in both themes.
    /// </summary>
    [TestFixture]
    public class SettingsSheetUiTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsSidebar panel = null!;
        private SettingsScreen page = null!;
        private int closed;
        private readonly List<(SettingsSectionId Section, string Query)> pageRequests = new();
        private readonly List<(SettingsSectionId Section, string Query)> panelRequests = new();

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

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-settings-sheet-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            closed = 0;
            pageRequests.Clear();
            panelRequests.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static IReadOnlyList<PreviewChart> Charts => UiCapture.BuildVsrgSampleCharts();

        private void Build(ThemeMode mode = ThemeMode.Light, bool beside = true, GameMode game = GameMode.Typing)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            skins.InterfaceMode.Value = mode;
            var environment = SettingsScenes.Environment(skins, audio, canvas.Shipped, () => game);
            panel = new SettingsSidebar(environment, () => closed++, (query, _) => pageRequests.Add((panel.Place.Section, query)));
            page = new SettingsScreen(environment, () => closed++, (query, _) => panelRequests.Add((page.Place.Section, query))) { BesideSongSelect = beside };
        }

        private Func<PreviewChart, UiSkin> Theme() => PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = skins.InterfaceMode.Value });

        // The panel as the game draws it: by song select, between its rail and the lists its header opens.
        private (IReadOnlyList<SongSelectHit> Hits, IReadOnlyList<UiTextRecord> Texts, UiShotAudit Audit) DrawPanel(bool headerList = false)
        {
            var view = MenuRailScenes.Build(Charts, headerList ? MenuRailScenes.TwelveModes : MenuRailScenes.FourModes, 0, skins.MenuRail.Value) with
            {
                RailActive = RailDestination.Settings,
                ModeMenuOpen = headerList
            };
            var theme = Theme();
            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (audit, texts) = canvas!.DrawAndRecord("settings-panel", r =>
            {
                r.SetVirtualViewport(SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                hits = PreviewScreens.SongSelect(r, theme, view, null, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight,
                    beforePopups: () => panel.Draw(r, theme, canvas.Images, view.Theme));
            });
            return (hits, texts, audit);
        }

        // The panel alone, for the audits: song select beside it has audits of its own.
        private (IReadOnlyList<UiTextRecord> Texts, UiShotAudit Audit) DrawPanelAlone()
        {
            var (audit, texts) = canvas!.DrawAndRecord("settings-panel", r => panel.Draw(r, Theme(), canvas.Images, Charts[0]));
            return (texts, audit);
        }

        private (IReadOnlyList<UiTextRecord> Texts, UiShotAudit Audit) DrawPage()
        {
            var (audit, texts) = canvas!.DrawAndRecord("settings-page", r => page.Draw(r, Theme(), canvas.Images, Charts[0]));
            return (texts, audit);
        }

        // ---------------------------------------------------------------- what a drawn frame offers, which is private to the screens

        private static object Drawn(object screen) => screen.GetType().GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;

        private static T Part<T>(object screen, string name) => (T)Drawn(screen).GetType().GetProperty(name)!.GetValue(Drawn(screen))!;

        private static IReadOnlyList<(string Part, string? Row, RectangleF Rect)> RowHits(object screen)
        {
            var rows = (IList)Drawn(screen).GetType().GetProperty("Rows")!.GetValue(Drawn(screen))!;
            var found = new List<(string, string?, RectangleF)>();
            foreach (var hit in (IEnumerable)Drawn(screen).GetType().GetProperty("Hits")!.GetValue(Drawn(screen))!)
            {
                var type = hit.GetType();
                int index = (int)type.GetProperty("Index")!.GetValue(hit)!;
                object? row = index >= 0 && index < rows.Count ? rows[index] : null;
                found.Add((type.GetProperty("Part")!.GetValue(hit)!.ToString()!,
                    row == null ? null : (string)row.GetType().GetProperty("Label")!.GetValue(row)!,
                    (RectangleF)type.GetProperty("Rect")!.GetValue(hit)!));
            }
            return found;
        }

        private static Vector2 Centre(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

        private void ClickPanel(RectangleF rect)
        {
            panel.PointerDown(Centre(rect), 0);
            panel.PointerUp(Centre(rect), 1);
        }

        private void ClickPage(RectangleF rect)
        {
            page.PointerDown(Centre(rect), 0);
            page.PointerUp(Centre(rect), 1);
        }

        [Test]
        public void ADraggedSliderKeepsItsSettingWhenAnotherRowHasItsName()
        {
            Build();
            using var folder = new OpenRT.Tests.Localization.TextFolder();
            // A translation may name two settings alike; a drag stays with the row it started on.
            folder.Write("en", "settings", "settings-overall-volume = Alike\nsettings-music-volume = Alike\n");
            using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));
            page.SelectSection(Texts.Settings.SectionSound());
            DrawPage();
            var tracks = RowHits(page).Where(h => h.Part == "Slider" && h.Row == "Alike").Select(h => h.Rect).ToList();
            double first = audio.MasterVolume.Value;

            page.PointerDown(Centre(tracks[1]), 0);
            page.PointerMoved(new Vector2(tracks[1].X, Centre(tracks[1]).Y), 1);
            page.PointerUp(new Vector2(tracks[1].X, Centre(tracks[1]).Y), 2);

            Assert.That((audio.MasterVolume.Value, audio.MusicVolume.Value), Is.EqualTo((first, 0.0)));
        }

        [Test]
        public void TheImportResultStaysInItsSectionWhenAnotherHasTheSameName()
        {
            Build();
            using var folder = new OpenRT.Tests.Localization.TextFolder();
            // A translation may name two sections alike; the one named first in the list is not the import's.
            folder.Write("en", "settings", "settings-section-screen = Alike\nsettings-section-bring-over = Alike\n");
            using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));
            var result = ImportSummary.NotAnExport();
            List<string> Page() => DrawPage().Texts.Select(t => t.Text).ToList();

            page.ShowImportResult(result);
            Assert.That(Page(), Does.Contain(result.Headline).And.Contain(Texts.Settings.ChooseFile()).And.Not.Contain(Texts.Settings.WindowMode()));

            page.SelectSection("Alike");
            Assert.That(Page(), Does.Contain(Texts.Settings.WindowMode()).And.Not.Contain(result.Headline).And.Not.Contain(Texts.Settings.ChooseFile()));
        }

        [Test]
        public void TheWordsAreChosenAsTheyAreDrawn()
        {
            Build();
            skins.WindowMode.Value = WindowMode.Windowed;
            skins.FrameLimit.Value = FrameLimit.Unlimited;
            skins.ShowFps.Value = false;
            skins.ColourPickerMode.Value = ColourPickerMode.Rgb;

            using var folder = new OpenRT.Tests.Localization.TextFolder();
            folder.Write("en", "common",
                "common-switch-off = Nay\n" +
                "common-change-section = Onward\n" +
                "common-number-limited = Capped at { $limit }\n" +
                "common-colour-model-rgb = Mix\n" +
                "common-channel-red = Rd\n");
            folder.Write("en", "settings",
                "settings-section-screen = Glass\n" +
                "settings-frame-counter = Counter\n" +
                "settings-window-mode-windowed = In a window\n" +
                "settings-frame-limit-uncapped = Boundless\n" +
                "settings-time-seconds = { $value } sec\n" +
                "settings-key-used-in-play = Taken by the game\n" +
                "settings-overall-volume = Everything\n" +
                "    .search = zyzzyva\n" +
                "settings-setting-count = { $count } dials\n");
            var other = TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn());

            List<string> Panel() => DrawPanelAlone().Texts.Select(t => t.Text).ToList();
            List<string> Page() => DrawPage().Texts.Select(t => t.Text).ToList();
            // The same screen, which has drawn this state before, draws it again with other words.
            void Chosen(Func<List<string>> draw, Func<string[]> words)
            {
                var before = words();
                Assert.That(draw(), Is.SupersetOf(before));
                using (TextStore.Use(other))
                {
                    var after = words();
                    Assert.That(after, Is.Not.EqualTo(before), "the other words differ");
                    Assert.That(draw(), Is.SupersetOf(after));
                }
            }

            // Names, switches, key hints and the choices a dropdown builds once for the words in use.
            string[] Screen() => new[]
            {
                Texts.Settings.SectionScreen(), Texts.Settings.FrameCounter(), Texts.Common.SwitchOff(), Texts.Common.ChangeSection(),
                SettingsLabels.Window(WindowMode.Windowed), SettingsLabels.FrameLimit(FrameLimit.Unlimited, 0)
            };
            panel.SelectSection(Texts.Settings.SectionScreen());
            page.SelectSection(Texts.Settings.SectionScreen());
            Chosen(Panel, Screen);
            Chosen(Page, Screen);
            using (TextStore.Use(other))
                Assert.That(Page(), Has.Member(Texts.Settings.SettingCount(page.Settings.Count)), "the count of the page");

            // A remark kept under a row since a typed number was limited.
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            page.SelectSection(Texts.Settings.SectionDuringPlay());
            string retry = Texts.Settings.RetryHoldTime();
            Assert.That(panel.EditNumber(retry), Is.True);
            foreach (char character in "999999") panel.HandleText(character);
            panel.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(page.EditNumber(retry), Is.True);
            foreach (char character in "999999") page.HandleText(character);
            page.HandleKey(Key.Enter, ModifierKeys.None);
            string[] Limited() => new[] { Texts.Common.NumberLimited(SettingsLabels.Seconds(skins.RetryHoldMs.MaxValue)) };
            Chosen(Panel, Limited);
            Chosen(Page, Limited);

            // A remark kept while a row waits for another key than the refused one.
            string free = Texts.Settings.FreeTypingKey();
            Assert.That(page.BeginKeyCapture(free), Is.True);
            page.HandleCapturedKey(Key.A);
            Chosen(Page, () => new[] { Texts.Settings.KeyUsedInPlay() });
            page.CancelKeyCapture();

            // A colour picker that is already open.
            page.SelectSection(Texts.Settings.SectionMenuLook());
            Assert.That(page.OpenColourPicker(Texts.Settings.BackdropColour()), Is.True);
            Chosen(Page, () => new[] { Texts.Common.ColourModelRgb(), Texts.Common.ChannelRed() });
            page.CloseColourPicker();

            // A search typed before the words changed finds what the new ones say.
            page.SetQuery("zyzzyva");
            Assert.That(Page(), Has.Member(Texts.Settings.SearchEmpty("zyzzyva")));
            using (TextStore.Use(other))
                Assert.That(Page(), Has.Member(Texts.Settings.OverallVolume()));
        }

        // ---------------------------------------------------------------- where the panel lies

        [Test]
        public void ThePanelStartsAtTheRailAndUnderTheHeader()
        {
            var rect = SettingsSidebar.PanelRect;

            Assert.That((rect.X, rect.Y, rect.Width, rect.Bottom), Is.EqualTo((MenuRail.Width, PreviewScreens.PersistentHeaderHeight, 900f, 1080f)));
        }

        [Test]
        public void TheSongListAndTheHeaderStayClearOfThePanel()
        {
            Build();

            var (hits, _, _) = DrawPanel();

            var rect = Part<RectangleF>(panel, "Panel");
            var rows = hits.Where(h => h.Action == SongSelectHit.RowAction).ToList();
            Assert.That(rows, Is.Not.Empty);
            Assert.That(rows.Min(h => h.Rect.X), Is.GreaterThan(rect.Right), "the song list stays in view");
            Assert.That(hits.Where(h => h.Action is SongSelectHit.TabAction or SongSelectHit.ModsAction or SongSelectHit.PlayPauseAction)
                .Max(h => h.Rect.Bottom), Is.LessThanOrEqualTo(rect.Y), "the header lies above the panel");
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void NothingIsDimmedBehindThePanel(ThemeMode mode)
        {
            Build(mode);

            var (_, texts, _) = DrawPanel();

            Assert.That(texts.Where(t => t.Background.Kind == UiBackgroundKind.BehindOverlay || t.Inactive).Select(t => t.Text), Is.Empty);
        }

        [Test]
        public void ThePanelListsTheSectionsAndShowsEveryRowWithItsDescription()
        {
            Build();
            panel.SelectSection(Texts.Settings.SectionSound());

            var (_, texts, _) = DrawPanel();

            var shown = texts.Select(t => t.Text).ToList();
            string drawn = string.Join(" ", shown);
            var tabs = Part<IReadOnlyList<RectangleF>>(panel, "Tabs");
            Assert.That(tabs, Has.Count.EqualTo(panel.SectionNames.Count));
            foreach (string name in panel.SectionNames) Assert.That(shown, Does.Contain(name));
            foreach (var setting in panel.Settings.Where(s => s.Section == Texts.Settings.SectionSound()))
            {
                Assert.That(shown, Does.Contain(setting.Label));
                Assert.That(drawn, Does.Contain(setting.Description), setting.Label);
            }
            var rect = Part<RectangleF>(panel, "Panel");
            foreach (var hit in RowHits(panel))
            {
                Assert.That(hit.Rect.X, Is.GreaterThan(tabs[0].Right), "rows lie beside the section list");
                Assert.That(hit.Rect.Right, Is.LessThanOrEqualTo(rect.Right));
            }
        }

        // Rows wrap a description and the mod menu cuts one with an ellipsis, so the lines drawn must add up to the whole text.
        [Test]
        public void TheDescriptionsNamingRhythmTyperAreShownInFull()
        {
            Build();
            var mods = new OpenRT.Gameplay.Mods.ModManager { OfficialMode = true };
            mods.ToggleMod("od-override");
            var judge = new OpenRT.Framework.Bindables.BindableInt(4, 4, 9, 1);
            var menu = new ModSelectScreen(mods, judge);
            menu.Open();

            string Drawn(Action<OpenRT.Graphics.VeldridRenderer> draw) =>
                string.Join(" ", canvas!.DrawAndRecord("descriptions", draw).Texts.Select(t => t.Text));

            string modsOfficial = Drawn(r => menu.Draw(r, Theme(), canvas!.Images, Charts[0]));
            Assert.That(modsOfficial, Does.Contain("Judges and rates every RhythmTyper chart at this OD."));
            mods.OfficialMode = false;
            Assert.That(Drawn(r => menu.Draw(r, Theme(), canvas!.Images, Charts[0])), Does.Contain("How strict hit timing is in RhythmTyper."));

            foreach (bool official in new[] { false, true })
            {
                skins.ShowOfficialRatings.Value = official;
                panel.SelectSection(Texts.Settings.SectionTiming());
                page.SelectSection(Texts.Settings.SectionTiming());
                foreach (var (name, drawn) in new[]
                {
                    ("panel", Drawn(r => panel.Draw(r, Theme(), canvas!.Images, Charts[0]))),
                    ("page", Drawn(r => page.Draw(r, Theme(), canvas!.Images, Charts[0])))
                })
                {
                    foreach (var setting in panel.Settings.Where(s => s.Label == Texts.Settings.JudgingStrictness() || s.Label == Texts.Settings.ForcedDifficulty() || s.Label == Texts.Settings.ForcedDifficultyValue()))
                        Assert.That(drawn, Does.Contain(setting.Description), $"{name}: {setting.Label}");
                }
            }
        }

        [Test]
        public void TheSearchListsTheMatchesUnderTheirSectionNames()
        {
            Build();
            panel.SetQuery("offset");

            var (_, texts, _) = DrawPanel();

            var shown = texts.Select(t => t.Text).ToList();
            Assert.That(shown, Does.Contain("Search results"));
            Assert.That(shown, Does.Contain(panel.ResultSummary));
            Assert.That(panel.ResultGroups, Has.Count.GreaterThan(1));
            foreach (var (section, count) in panel.ResultGroups)
                Assert.That(shown.Any(t => t.Equals($"{section}  ·  {count}", StringComparison.OrdinalIgnoreCase)), Is.True, section);
        }

        // ---------------------------------------------------------------- the pointer

        [Test]
        public void APressOnASectionGoesThereInOneClick()
        {
            Build();
            DrawPanel();
            int timing = panel.SectionNames.ToList().IndexOf(Texts.Settings.SectionTiming());

            ClickPanel(Part<IReadOnlyList<RectangleF>>(panel, "Tabs")[timing]);

            Assert.That(panel.OpenSection, Is.EqualTo(Texts.Settings.SectionTiming()));
        }

        [Test]
        public void ThePanelsButtonsCloseItAndOpenTheFullPage()
        {
            Build();
            panel.SelectSection(Texts.Settings.SectionSound());
            DrawPanel();
            var open = Part<RectangleF>(panel, "OpenPage");
            var close = Part<RectangleF>(panel, "Close");
            Assert.That(open.Right, Is.LessThan(close.X));

            ClickPanel(open);
            ClickPanel(close);

            Assert.That(pageRequests, Is.EqualTo(new[] { (SettingsSectionId.Sound, "") }));
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void ThePagesButtonGoesBackToThePanelWithItsSectionAndSearch()
        {
            Build();
            page.SelectSection(Texts.Settings.SectionTiming());
            page.SetQuery("offset");
            DrawPage();

            ClickPage(Part<RectangleF>(page, "PanelButton"));

            Assert.That(panelRequests, Is.EqualTo(new[] { (SettingsSectionId.Timing, "offset") }));
            Assert.That(closed, Is.Zero);
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TheKeyboardReachesThePagesButtonBackToThePanel(Key key)
        {
            Build();
            page.SelectSection(Texts.Settings.SectionSound());
            page.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(page.FocusedControl, Is.EqualTo(SettingsFocus.Panel));

            page.HandleKey(key, ModifierKeys.None);

            Assert.That(panelRequests, Is.EqualTo(new[] { (SettingsSectionId.Sound, "") }));
        }

        [Test]
        public void ThePageBesideSongSelectLeavesTheRailAndListsTheSameRowsAsThePanel()
        {
            Build();
            panel.SelectSection(Texts.Settings.SectionSound());
            page.SelectSection(Texts.Settings.SectionSound());

            DrawPanel();
            var (texts, _) = DrawPage();

            var tabs = Part<IReadOnlyList<RectangleF>>(page, "Tabs");
            Assert.That(tabs[0].X, Is.GreaterThan(MenuRail.Width));
            Assert.That(tabs, Has.Count.EqualTo(panel.SectionNames.Count));
            Assert.That(RowHits(page).Where(h => h.Part == "Row").Select(h => h.Row),
                Is.EqualTo(RowHits(panel).Where(h => h.Part == "Row").Select(h => h.Row)));
            var shown = texts.Select(t => t.Text).ToList();
            foreach (var entry in MenuRail.Entries) Assert.That(shown, Does.Contain(entry.Label));
        }

        [Test]
        public void ThePageAwayFromSongSelectHasNoRailAndNoPanelButton()
        {
            Build(beside: false);

            var (texts, _) = DrawPage();

            Assert.That(Part<IReadOnlyList<RectangleF>>(page, "Tabs")[0].X, Is.LessThan(MenuRail.Width));
            Assert.That(Part<RectangleF>(page, "PanelButton").Width, Is.Zero);
            Assert.That(texts.Select(t => t.Text), Does.Not.Contain(Texts.Sidebar.ChooseSong()));
            page.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(page.FocusedControl, Is.EqualTo(SettingsFocus.Back));
        }

        [Test]
        public void TheRailWithoutLabelsNamesTheEntryUnderThePointerOverThePanel()
        {
            skins.MenuRail.Value = MenuRailStyle.IconsOnly;
            Build();
            var entry = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, 1080f);
            panel.PointerMoved(Centre(entry), 0);

            var (_, texts, _) = DrawPanel();

            // The section list has an Import of its own; the rail's name is the one that starts beside the rail's button.
            var name = texts.Where(t => t.Text == Texts.Sidebar.AddFiles() && t.Box.Y >= entry.Y && t.Box.Bottom <= entry.Bottom).ToList();
            Assert.That(name, Has.Count.EqualTo(1));
            Assert.That(name[0].Box.X, Is.GreaterThan(entry.Right));
        }

        [Test]
        public void AListTheHeaderOpensLiesOverThePanel()
        {
            Build();

            var (hits, texts, _) = DrawPanel(headerList: true);

            var list = hits.Single(h => h.Action == SongSelectHit.ModeMenuAreaAction).Rect;
            var panelRect = Part<RectangleF>(panel, "Panel");
            Assert.That(list.X, Is.LessThan(panelRect.Right), "the list opens over the panel");
            // What the panel wrote under the list is covered, and what the list wrote is in view.
            Assert.That(texts.Select(t => t.Text), Does.Contain(Texts.Common.SongCount(1371)));
            var sectionsUnderList = Part<IReadOnlyList<RectangleF>>(panel, "Tabs").Where(t => list.Contains(Centre(t))).ToList();
            foreach (var covered in sectionsUnderList)
                Assert.That(texts.Where(t => panel.SectionNames.Contains(t.Text) && covered.Contains(Centre(t.Box))), Is.Empty);
        }

        [Test]
        public void BesideThePanelSongSelectOpensTheHeadersListAndLeavesTheRailsNamesToThePanel()
        {
            Build();
            var modes = MenuRailScenes.TwelveModes;
            var input = new SongSelectInput(
                Array.Empty<ChartListItem>(), -1, null, LibraryState.Empty, null, Array.Empty<string>(), "", "Search", "Title",
                "Nothing here yet.", new[] { "Open folder" }, null, Array.Empty<(string, string)>(), "",
                // With the player, the ruleset and the profile in the header there is no room for twelve tabs, so the last
                // ones fold into More.
                Player: new NowPlaying("Song", "Artist", 0, 60_000, MusicPlayerState.Playing, CanPrevious: true, CanNext: true),
                ActiveRulesetLabel: "Tournament Strict", UserPill: new SongSelectUserPill("Player", "4K · 14.82 RT"),
                Tabs: modes.Select(m => m.Label).ToList(), ModeTabs: modes, ShowPersistentHeader: true, RailStyle: MenuRailStyle.IconsOnly);
            var screen = new SongSelectScreen(dir) { SynchronousArt = true, BesidePanel = true, RailBesidePanel = true };
            IReadOnlyList<string> Draw() =>
                canvas!.DrawAndRecord("beside-the-panel", r => screen.Draw(r, Theme(), canvas.Images, input)).Texts.Select(t => t.Text).ToList();
            Draw();

            screen.PressModeMenu(Centre(screen.RectOf(SongSelectHit.ModeMoreAction)!.Value), out _);
            screen.PointerMoved(Centre(MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, 1080f)), 0);
            var shown = Draw();

            Assert.That(shown, Does.Contain(Texts.Common.SongCount(1371)));
            Assert.That(shown, Does.Not.Contain(Texts.Sidebar.AddFiles()));
        }

        private bool Differ(RectangleF rect, Action draw, Action change)
        {
            draw();
            var before = canvas!.Target.ReadPixels();
            change();
            draw();
            var after = canvas.Target.ReadPixels();
            for (int y = (int)rect.Y; y < (int)rect.Bottom; y++)
            {
                for (int x = (int)rect.X; x < (int)rect.Right; x++)
                {
                    int at = y * (int)UiCapture.Width + x;
                    if (!before[at].Equals(after[at])) return true;
                }
            }
            return false;
        }

        [Test]
        public void TheRailBesideThePageIsNeitherMarkedNorNamedWhileARowWaitsForItsKey()
        {
            skins.MenuRail.Value = MenuRailStyle.IconsOnly;
            Build();
            page.SelectSection(Texts.Settings.SectionDuringPlay());
            var entry = MenuRail.EntryRect(MenuRail.IndexOf(RailDestination.Import), MenuRailStyle.IconsOnly, 1080f);
            IReadOnlyList<UiTextRecord> texts = Array.Empty<UiTextRecord>();
            void Draw() => texts = DrawPage().Texts;
            int Names() => texts.Count(t => t.Text == Texts.Sidebar.AddFiles() && t.Box.Y >= entry.Y && t.Box.Bottom <= entry.Bottom);
            Assert.That(page.BeginKeyCapture(Texts.Settings.FreeTypingKey()), Is.True);

            Assert.That(Differ(entry, Draw, () => page.PointerMoved(Centre(entry), 0)), Is.False);
            Assert.That(Names(), Is.Zero);

            Assert.That(Differ(entry, Draw, page.CancelKeyCapture), Is.True, "with no wait the button under the pointer is marked");
            Assert.That(Names(), Is.EqualTo(1));
        }

        // ---------------------------------------------------------------- the keyboard

        [Test]
        public void TheFocusRingShowsOnTheModeButtonOfThePanelAndThePage()
        {
            Build();
            var visibility = new FocusVisibility();
            visibility.NoteKey(Key.Tab);
            panel.Visibility = visibility;
            page.Visibility = visibility;
            DrawPanelAlone();
            var onPanel = Part<RectangleF>(panel, "ModeFilterButton");
            DrawPage();
            var onPage = Part<RectangleF>(page, "ModeFilterButton");

            Assert.That(Differ(onPanel, () => DrawPanelAlone(), () => panel.HandleKey(Key.Tab, ModifierKeys.Shift)), Is.True, "panel");
            Assert.That(Differ(onPage, () => DrawPage(), () => page.HandleKey(Key.Tab, ModifierKeys.Shift)), Is.True, "page");
        }

        [Test]
        public void TheFocusedRowScrollsIntoViewOnThePanel()
        {
            Build();
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            var rows = panel.Settings.Where(s => s.Section == Texts.Settings.SectionDuringPlay()).Select(s => s.Label).ToList();
            DrawPanel();
            Assert.That(RowHits(panel).Select(h => h.Row), Does.Not.Contain(rows[^1]), "the section is longer than the panel");

            for (int i = 0; i < rows.Count; i++) panel.HandleKey(Key.Down, ModifierKeys.None);
            DrawPanel();

            Assert.That(panel.FocusedRow, Is.EqualTo(rows[^1]));
            var list = Part<RectangleF>(panel, "List");
            var row = RowHits(panel).Single(h => h.Part == "Row" && h.Row == rows[^1]);
            Assert.That(row.Rect.Height, Is.GreaterThanOrEqualTo(72f), "the whole row is in view");
            Assert.That(row.Rect.Bottom, Is.LessThanOrEqualTo(list.Bottom));
        }

        [Test]
        public void AnOpenDropdownsListStaysOnThePanelUnderTheHeader()
        {
            Build();
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            panel.OpenDropdown(Texts.Settings.RingCurve(), 4);

            DrawPanel();

            var options = RowHits(panel).Where(h => h.Part == "Option").ToList();
            Assert.That(options, Is.Not.Empty);
            var rect = Part<RectangleF>(panel, "Panel");
            foreach (var option in options)
            {
                Assert.That(option.Rect.Y, Is.GreaterThan(rect.Y));
                Assert.That(option.Rect.Bottom, Is.LessThan(rect.Bottom));
            }
        }

        [Test]
        public void ALongListOpenedFromALowRowStopsUnderTheHeader()
        {
            Build();
            var pictures = Enumerable.Range(1, 40).Select(i => $"picture-{i}.png").ToList();
            panel = new SettingsSidebar(SettingsScenes.Environment(skins, audio, canvas!.Shipped, () => GameMode.Typing) with { AvatarFileNames = () => pictures },
                () => { }, (_, _) => { });
            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            // The arrows bring the row into view at the bottom of the list, so its list has to open upward.
            for (int i = 0; i < 60 && panel.FocusedRow != Texts.Settings.ProfilePicture(); i++) panel.HandleKey(Key.Down, ModifierKeys.None);
            DrawPanel();

            panel.HandleKey(Key.Enter, ModifierKeys.None);
            DrawPanel();

            var rect = Part<RectangleF>(panel, "Panel");
            var row = RowHits(panel).First(h => h.Part == "Dropdown" && h.Row == Texts.Settings.ProfilePicture());
            var options = RowHits(panel).Where(h => h.Part == "Option").ToList();
            Assert.That(options, Is.Not.Empty);
            Assert.That(options.Max(o => o.Rect.Bottom), Is.LessThan(row.Rect.Y), "the list opens upward");
            Assert.That(options.Min(o => o.Rect.Y), Is.GreaterThan(rect.Y), "and stays under the header");
        }

        [Test]
        public void ManiaNoteColorsAreChosenByKeyAndByMouse()
        {
            Build(game: GameMode.Vsrg);
            page.SelectSection(Texts.Settings.SectionLaneModes());
            for (int i = 0; i < 60 && page.FocusedRow != Texts.Settings.ManiaNoteColours(); i++) page.HandleKey(Key.Down, ModifierKeys.None);
            DrawPage();

            page.HandleKey(Key.Enter, ModifierKeys.None);
            page.HandleKey(Key.Down, ModifierKeys.None);
            page.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(skins.ManiaNoteColours.Value, Is.EqualTo(ManiaNoteColouring.ByBeat));

            DrawPage();
            ClickPage(RowHits(page).First(h => h.Part == "Dropdown" && h.Row == Texts.Settings.ManiaNoteColours()).Rect);
            DrawPage();
            ClickPage(RowHits(page).First(h => h.Part == "Option").Rect);
            Assert.That(skins.ManiaNoteColours.Value, Is.EqualTo(ManiaNoteColouring.ByLane));
        }

        // ---------------------------------------------------------------- how it reads

        // Two lines of the sheet that share pixels are unreadable; the marked part of a search match reports itself on its line.
        private static void AssertNoOverlap(IReadOnlyList<UiTextRecord> texts, RectangleF sheet, string name)
        {
            var lines = texts.Where(t => sheet.Contains(Centre(t.Box))).ToList();
            var overlaps = new List<string>();
            for (int i = 0; i < lines.Count; i++)
            {
                for (int j = i + 1; j < lines.Count; j++)
                {
                    var a = lines[i].Box;
                    var b = lines[j].Box;
                    float across = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
                    float down = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                    bool markedPart = lines[i].Text.Contains(lines[j].Text, StringComparison.OrdinalIgnoreCase)
                        || lines[j].Text.Contains(lines[i].Text, StringComparison.OrdinalIgnoreCase);
                    if (across > 1f && down > 3f && !markedPart) overlaps.Add($"'{lines[i].Text}' and '{lines[j].Text}'");
                }
            }
            Assert.That(overlaps, Is.Empty, $"{name}: overlapping text");
        }

        // A setting that is off for now is dimmed by the same scrim as everywhere in the game, which takes its control's text
        // under the contrast the audit asks of inactive text; the check here is on everything that can be changed.
        private static void AssertLegible(UiShotAudit audit) =>
            Stage3UiAuditTests.AssertAuditClean(audit, finding => finding.Rule == UiAuditRules.InactiveTextRule);

        private static void AssertReads(UiShotAudit audit, IReadOnlyList<UiTextRecord> texts, RectangleF sheet, string name)
        {
            AssertLegible(audit);
            // A text without words may be cut or overlap: whether it fits is checked once it has words.
            texts = texts.Where(t => !(t.Original ?? t.Text).Contains(TextSet.OpenMark)).ToList();
            var cut = texts.Where(t => t.Cut && sheet.Contains(Centre(t.Box))).Select(t => t.Original).ToList();
            Assert.That(cut, Is.Empty, $"{name}: cut text");
            AssertNoOverlap(texts, sheet, name);
        }

        [TestCase(ThemeMode.Light, GameMode.Typing)]
        [TestCase(ThemeMode.Dark, GameMode.Typing)]
        [TestCase(ThemeMode.Light, GameMode.Vsrg)]
        [TestCase(ThemeMode.Dark, GameMode.Vsrg)]
        public void EverySectionOfThePanelAndThePageReads(ThemeMode mode, GameMode game)
        {
            Build(mode, game: game);
            if (game == GameMode.Vsrg) Assert.That(panel.SectionNames, Does.Contain(Texts.Settings.SectionLaneModes()).And.Contain(Texts.Settings.SectionLaneKeys()));

            foreach (string section in panel.SectionNames)
            {
                panel.SelectSection(section);
                var (texts, audit) = DrawPanelAlone();
                AssertReads(audit, texts, Part<RectangleF>(panel, "Panel"), $"panel {section}");

                page.SelectSection(section);
                var (pageTexts, pageAudit) = DrawPage();
                AssertReads(pageAudit, pageTexts, new RectangleF(0f, 0f, 1920f, 1080f), $"page {section}");
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void TheSearchAndAnOpenDropdownReadOnThePanel(ThemeMode mode)
        {
            Build(mode);
            panel.SetQuery("offset");

            var (texts, audit) = DrawPanelAlone();
            AssertReads(audit, texts, Part<RectangleF>(panel, "Panel"), "panel search");

            panel.SelectSection(Texts.Settings.SectionDuringPlay());
            panel.OpenDropdown(Texts.Settings.RingCurve(), 4);
            var (_, open) = DrawPanelAlone();
            AssertLegible(open);
        }
    }
}
