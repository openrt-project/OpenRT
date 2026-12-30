using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Headless UI audit (text size, contrast, and truncation) across every new Stage 3 screen and view
    /// in both Light and Dark themes using the game's real <see cref="VeldridRenderer"/> and <see cref="UiAudits"/>.
    /// </summary>
    [TestFixture]
    public class Stage3UiAuditTests
    {
        private static HeadlessCanvas? sharedCanvas;
        private string tempRoot = "";

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            sharedCanvas = HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            sharedCanvas?.Dispose();
            sharedCanvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            UiPainter.Audit = null;
            tempRoot = Path.Combine(Path.GetTempPath(), "openrt-stage3-audit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            UiPainter.Audit = null;
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        internal sealed class HeadlessCanvas : IDisposable
        {
            public GraphicsDevice Device { get; }
            public OffscreenTarget Target { get; }
            public VeldridRenderer Renderer { get; }
            public UiImageCache Images { get; }
            public UiSkin Shipped { get; }

            private HeadlessCanvas(GraphicsDevice device, bool fullPicture)
            {
                Device = device;
                Target = fullPicture
                    ? new OffscreenTarget(device, UiCapture.Width, UiCapture.Height)
                    : ReducedTarget(device, UiCapture.Width, UiCapture.Height);
                Renderer = new VeldridRenderer(device, UiCapture.Width, UiCapture.Height, Target.Framebuffer.OutputDescription);
                Images = new UiImageCache(Renderer.TextureManager);
                var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory);
                Shipped = skins.TryGetValue(UiSkinLoader.DefaultName, out var found) ? found : UiSkin.CreateDefault();
            }

            /// <summary>The shipped skin in <paramref name="mode"/> once per audited accent (see <see cref="AuditAccents"/>).</summary>
            public IEnumerable<(string Accent, Func<PreviewChart, UiSkin> Theme)> ThemesFor(ThemeMode mode) =>
                AuditAccents.In(Shipped, mode).Select(a => (a.Name, PreviewTheme.For(Shipped, a.Preferences)));

            /// <summary>
            /// A target for a window of <paramref name="width"/> by <paramref name="height"/> pixels whose picture nobody reads:
            /// up to eight times smaller each way. The renderer is made for the size of the window, so a screen lays itself out
            /// and draws the same texts and shapes at the same places, and only the painting of the pixels, which is most of the
            /// work where the processor paints them, gets less. The factor is a power of two that divides both sides, so no
            /// position is rounded another way.
            /// </summary>
            public static OffscreenTarget ReducedTarget(GraphicsDevice device, uint width, uint height)
            {
                uint factor = 8;
                while (width % factor != 0 || height % factor != 0) factor /= 2;
                return new OffscreenTarget(device, width / factor, height / factor);
            }

            /// <param name="fullPicture">
            /// Paints every pixel of the window. A test that reads the pixels of <see cref="Target"/> needs it; for one that
            /// asks which texts are drawn and where, a <see cref="ReducedTarget"/> says the same.
            /// </param>
            public static HeadlessCanvas? TryCreate(bool fullPicture = false)
            {
                if (!HeadlessVulkanGuard.CanCreateDevice())
                    return null;
                try
                {
                    var device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                    {
                        PreferStandardClipSpaceYDirection = true,
                        PreferDepthRangeZeroToOne = true
                    });
                    return new HeadlessCanvas(device, fullPicture);
                }
                catch (Exception ex) when (ex is VeldridException or DllNotFoundException or TypeInitializationException)
                {
                    return null;
                }
            }

            public (UiShotAudit Audit, IReadOnlyList<UiTextRecord> Texts) DrawAndRecord(
                string shotName, Action<VeldridRenderer> draw, OffscreenTarget? into = null)
            {
                var recorder = new UiTextRecorder();
                recorder.Begin();
                UiPainter.Audit = recorder;
                try
                {
                    Renderer.Begin((into ?? Target).Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    draw(Renderer);
                    Renderer.End(present: false);
                }
                finally
                {
                    UiPainter.Audit = null;
                }
                var texts = recorder.End();
                return (UiAudits.Run(shotName, texts, UiAuditRules.Default, recorder.Unattributed), texts);
            }

            public UiShotAudit DrawAndAudit(string shotName, Action<VeldridRenderer> draw) =>
                DrawAndRecord(shotName, draw).Audit;

            public void Dispose()
            {
                Images.Dispose();
                Renderer.Dispose();
                Target.Dispose();
                Device.Dispose();
            }
        }

        internal static void AssertAuditClean(UiShotAudit audit, Func<UiFinding, bool>? ignoreContrast = null)
        {
            Assert.That(audit.TextCount, Is.GreaterThan(0), $"{audit.Shot}: expected rendered UI text");
            Assert.That(audit.Unattributed, Is.EqualTo(0), $"{audit.Shot}: unattributed glyphs found");

            var sizeFails = audit.Findings.Where(f => f.AuditId == "text-size" && f.Severity == UiSeverity.Fail).ToList();
            var contrastFails = audit.Findings
                .Where(f => f.AuditId == "text-contrast" && f.Severity == UiSeverity.Fail && (ignoreContrast == null || !ignoreContrast(f)))
                .ToList();
            var cutWarns = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn).ToList();
            var leakedCodes = audit.Findings.Where(f => f.Text.Contains("ERR_", StringComparison.Ordinal)).ToList();

            string Format(IEnumerable<UiFinding> items) =>
                string.Join("\n", items.Select(f => $"  [{f.AuditId}/{f.Severity}] \"{f.Text}\" ({f.Group}; {f.Detail}; measured={f.Measured:0.##}, threshold={f.Threshold:0.##})"));

            Assert.That(sizeFails, Is.Empty, $"{audit.Shot}: text-size failures:\n{Format(sizeFails)}");
            Assert.That(contrastFails, Is.Empty, $"{audit.Shot}: text-contrast failures:\n{Format(contrastFails)}");
            Assert.That(cutWarns, Is.Empty, $"{audit.Shot}: cut-text warnings:\n{Format(cutWarns)}");
            Assert.That(leakedCodes, Is.Empty, $"{audit.Shot}: internal error code leaked in UI:\n{Format(leakedCodes)}");
        }

        [TestCase(ThemeMode.Light, ScoringPopoverTab.RhythmJudge)]
        [TestCase(ThemeMode.Dark, ScoringPopoverTab.RhythmJudge)]
        [TestCase(ThemeMode.Light, ScoringPopoverTab.Etterna)]
        [TestCase(ThemeMode.Dark, ScoringPopoverTab.Etterna)]
        [TestCase(ThemeMode.Light, ScoringPopoverTab.OsuMania)]
        [TestCase(ThemeMode.Dark, ScoringPopoverTab.OsuMania)]
        public void VsrgSongSelectPassesUiAudits(ThemeMode mode, ScoringPopoverTab popoverTab)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var view = UiCapture.BuildVsrgSongSelectView(charts, popoverTab);
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var audit = sharedCanvas.DrawAndAudit($"vsrg-song-select-{popoverTab}-{mode}-{accent}", r =>
                    PreviewScreens.SongSelect(r, theme, view, sharedCanvas.Images, UiCapture.Width, UiCapture.Height));

                // Pre-existing difficulty-band rating numbers share Typing's RatingTint palette; every persistent header control,
                // User Pill, Scoring System popover tab/chip/row, badge, and card label must pass all contrast, size, and truncation audits cleanly.
                AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));
            }
        }

        // The classes that share this canvas rest on it: what they ask of the texts holds for the window's own size.
        [Test]
        public void AReducedTargetRecordsTheTextsOfTheWholePicture()
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var audio = new OpenRT.Audio.AudioManager(OpenRT.Audio.AudioManager.NoSoundDevice);
            var names = new HashSet<string>(StringComparer.Ordinal)
            {
                "default-light-songselect-loaded", "default-dark-results", "shape-settings-panel-tall", "shape-profile-wide"
            };
            var scenes = UiCapture.Scenes(PreviewData.Samples(), sharedCanvas.Images, audio, tempRoot).Where(s => names.Contains(s.Name)).ToList();
            Assert.That(scenes, Has.Count.EqualTo(names.Count));

            foreach (var scene in scenes)
            {
                using var whole = new OffscreenTarget(sharedCanvas.Device, scene.Width, scene.Height);
                using var reduced = HeadlessCanvas.ReducedTarget(sharedCanvas.Device, scene.Width, scene.Height);
                Assert.That(reduced.Width * (ulong)scene.Height, Is.EqualTo(reduced.Height * (ulong)scene.Width), $"{scene.Name}: the window's shape");
                Assert.That(reduced.Width, Is.LessThan(whole.Width), scene.Name);
                sharedCanvas.Renderer.Resize(scene.Width, scene.Height);
                try
                {
                    var expected = sharedCanvas.DrawAndRecord(scene.Name, scene.Draw, whole).Texts;
                    var recorded = sharedCanvas.DrawAndRecord(scene.Name, scene.Draw, reduced).Texts;

                    Assert.That(expected, Is.Not.Empty, scene.Name);
                    // Records compare every value exactly: the text, its boxes, size, color and background.
                    Assert.That(recorded, Is.EqualTo(expected), scene.Name);
                }
                finally
                {
                    sharedCanvas.Renderer.Resize(UiCapture.Width, UiCapture.Height);
                    // The driver may still paint the last frame, and its target is freed next.
                    sharedCanvas.Device.WaitForIdle();
                }
            }
        }

        // A row left at R7 while R9 is in use would call the wrong level active.
        [Test]
        public void TheRhythmJudgeRowsAreDrawnAtTheLevelInUse()
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string root = Path.Combine(Path.GetTempPath(), "openrt-rhythm-judge-row-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                    new OpenRT.Storage.RulesetLibrary(root),
                    () => OpenRT.Beatmaps.GameMode.Vsrg,
                    mode => mode == OpenRT.Beatmaps.GameMode.Vsrg ? "builtin:vsrg-rhythm-judge-r9" : "builtin:typing-rhythm-judge",
                    (_, _) => { }, () => false, (_, _) => { },
                    TypingRhythmJudgeLevel: () => 5), () => { });
                manager.Open(RulesetModeFilter.All);
                var (_, theme) = sharedCanvas.ThemesFor(ThemeMode.Light).First();
                var chart = UiCapture.BuildVsrgSampleCharts()[0];

                var (_, texts) = sharedCanvas.DrawAndRecord("rulesets-rhythm-judge-row", r => manager.Draw(r, theme, sharedCanvas.Images, chart));
                var drawn = texts.Select(t => t.Text).ToList();

                // The lane row, which the screen opens on, is named in the list and above its details.
                Assert.That(drawn.Count(t => t == "Rhythm Judge (R9)"), Is.EqualTo(2));
                Assert.That(drawn, Does.Contain("OPENRT · R9").And.Contain("Continuous curve (R9) · ±12.3 ms to ±124.5 ms"));
                Assert.That(drawn, Does.Contain("Rhythm Judge (R5, RhythmTyper)").And.Contain("OPENRT · R5"));
                Assert.That(drawn.Where(t => t.Contains("(R7", StringComparison.Ordinal) || t.Contains("· R7", StringComparison.Ordinal)), Is.Empty);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        // The list has no wheel in the mod menu, so every level has to be on screen for the mouse to reach it.
        [Test]
        public void EveryLevelOfTheModMenusRhythmJudgeListCanBeClicked()
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var level = new OpenRT.Framework.Bindables.BindableInt(7, 1, 13, 1);
            var menu = new ModSelectScreen(new OpenRT.Gameplay.Mods.ModManager(), level);
            var (_, theme) = sharedCanvas.ThemesFor(ThemeMode.Light).First();
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            void Draw() => sharedCanvas.DrawAndRecord("mods-rhythm-judge-list", r => menu.Draw(r, theme, sharedCanvas.Images, chart));

            for (int wanted = 1; wanted <= 13; wanted++)
            {
                menu.Open();
                while (menu.FocusedModId != ModSelectScreen.RhythmJudgeId) menu.HandleKey(Veldrid.Key.Down, Veldrid.ModifierKeys.None);
                level.Value = 7;
                menu.HandleKey(Veldrid.Key.Enter, Veldrid.ModifierKeys.None);
                Draw();
                var drawn = typeof(ModSelectScreen).GetField("drawn", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(menu)!;
                var list = (KitControls.DropdownGeometry)drawn.GetType().GetProperty("DropdownList")!.GetValue(drawn)!;
                Assert.That((list.First, list.Visible), Is.EqualTo((0, 13)));
                var option = KitControls.DropdownOptionRect(list.List, wanted - 1);

                menu.PointerDown(new System.Numerics.Vector2(option.X + option.Width / 2f, option.Y + option.Height / 2f));

                Assert.That(level.Value, Is.EqualTo(wanted));
                menu.Close();
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void VsrgSongSelectOsuManiaOd0RendersExactDecimalCaptionsAndPassesUiAudits(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var view = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.OsuMania, overrideOd: 0);
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var (audit, texts) = sharedCanvas.DrawAndRecord($"vsrg-song-select-osu-od0-{mode}-{accent}", r =>
                    PreviewScreens.SongSelect(r, theme, view, sharedCanvas.Images, UiCapture.Width, UiCapture.Height));

                AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));
                var rendered = texts.Select(t => t.Text).ToList();
                Assert.That(rendered, Does.Contain(Texts.Sidebar.TopWindow("64.0")));
                Assert.That(rendered, Does.Contain(Texts.Sidebar.HoldEndWindow("96.0")));
                Assert.That(rendered.Any(t => t.Contains("641", StringComparison.Ordinal) || t.Contains("961", StringComparison.Ordinal)), Is.False);
            }
        }

        [TestCase(ThemeMode.Light, VsrgSkinEditorState.Playfield)]
        [TestCase(ThemeMode.Dark, VsrgSkinEditorState.Playfield)]
        [TestCase(ThemeMode.Light, VsrgSkinEditorState.Lanes)]
        [TestCase(ThemeMode.Dark, VsrgSkinEditorState.Lanes)]
        [TestCase(ThemeMode.Light, VsrgSkinEditorState.Notes)]
        [TestCase(ThemeMode.Dark, VsrgSkinEditorState.Notes)]
        public void VsrgSkinEditorPagesPassUiAudits(ThemeMode mode, VsrgSkinEditorState page)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            var skinManager = new SkinManager(Path.Combine(tempRoot, "Skins"));

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var audit = sharedCanvas.DrawAndAudit($"vsrg-skin-editor-{page}-{mode}-{accent}", r =>
                    PreviewSkinEditor.DrawVsrg(r, theme, chart, skinManager.CurrentVsrgSkin.Value, null, skinManager, page, sharedCanvas.Images, UiCapture.Width, UiCapture.Height));

                // A row that does not apply is dimmed by the same scrim as everywhere in the game, which takes its control's
                // text under the contrast the audit asks of inactive text: the 9K colors and the beat colors on their pages.
                if (page == VsrgSkinEditorState.Playfield) AssertAuditClean(audit);
                else AssertAuditClean(audit, finding => finding.Rule == UiAuditRules.InactiveTextRule);
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void RulesetManagerPassesUiAudits(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var audit = sharedCanvas.DrawAndAudit($"ruleset-manager-{mode}-{accent}", r =>
                    UiCapture.DrawRulesetManagerPreview(r, theme, sharedCanvas.Images, chart, tempRoot));

                AssertAuditClean(audit);
            }
        }

        [TestCase(ThemeMode.Light, RulesetEditorSpoke.Overview)]
        [TestCase(ThemeMode.Dark, RulesetEditorSpoke.Overview)]
        [TestCase(ThemeMode.Light, RulesetEditorSpoke.Judgments)]
        [TestCase(ThemeMode.Dark, RulesetEditorSpoke.Judgments)]
        [TestCase(ThemeMode.Light, RulesetEditorSpoke.TimingWindows)]
        [TestCase(ThemeMode.Dark, RulesetEditorSpoke.TimingWindows)]
        [TestCase(ThemeMode.Light, RulesetEditorSpoke.AccuracyAndMechanics)]
        [TestCase(ThemeMode.Dark, RulesetEditorSpoke.AccuracyAndMechanics)]
        [TestCase(ThemeMode.Light, RulesetEditorSpoke.GradesAndLamps)]
        [TestCase(ThemeMode.Dark, RulesetEditorSpoke.GradesAndLamps)]
        public void RulesetEditorSpokesPassUiAudits(ThemeMode mode, RulesetEditorSpoke spoke)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var audit = sharedCanvas.DrawAndAudit($"ruleset-editor-{spoke}-{mode}-{accent}", r =>
                    UiCapture.DrawRulesetEditorPreview(r, theme, sharedCanvas.Images, chart, tempRoot, spoke));

                AssertAuditClean(audit);
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void RulesetComparePassesUiAudits(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var audit = sharedCanvas.DrawAndAudit($"ruleset-compare-{mode}-{accent}", r =>
                    UiCapture.DrawRulesetComparePreview(r, theme, sharedCanvas.Images, chart, tempRoot));

                AssertAuditClean(audit);
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void ASettingsSearchThatMatchesTheFocusedRowPassesUiAudits(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                // "note" is in the focused row's label and in its description, so both match washes lie on the focus wash.
                var (audit, texts) = sharedCanvas.DrawAndRecord($"settings-search-{mode}-{accent}", r =>
                    PreviewSettings.DrawSearch(r, theme, chart, mode, "note", "Note fade in", sharedCanvas.Images, UiCapture.Width, UiCapture.Height));

                AssertAuditClean(audit);
                Assert.That(texts.Any(t => t.Text == "Time a note takes to appear."), Is.True, "the focused row is drawn");
            }
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void TheTypingBoxPassesUiAudits(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            // A skin may set text small enough that it is no longer large text.
            var colours = new SkinColors { TypingTextSize = 24f };

            foreach (var (accent, theme) in sharedCanvas.ThemesFor(mode))
            {
                var (audit, texts) = sharedCanvas.DrawAndRecord($"typing-box-{mode}-{accent}", r =>
                    UiCapture.DrawTypingBoxPreview(r, theme, chart, colours));

                AssertAuditClean(audit);
                Assert.That(string.Concat(texts.Select(t => t.Text)), Is.EqualTo("keepontyping"), "every character is audited, spaces aside");
            }
        }

        [Test]
        public void Stage3PreviewModelsContainNoInternalCodesAndExposeExpectedCopy()
        {
            var charts = UiCapture.BuildVsrgSampleCharts();
            var view = UiCapture.BuildVsrgSongSelectView(charts);

            Assert.That(view.Tabs, Is.EqualTo(new[] { Texts.Common.TypingMode(), Texts.Common.ModeKeys(4), Texts.Common.ModeKeys(7), Texts.Common.ModeKeysScratch(7, 1) }));
            Assert.That(view.ActiveTabIndex, Is.EqualTo(1));
            Assert.That(view.ShowPersistentHeader, Is.True);
            Assert.That(view.UserPill, Is.Not.Null);
            Assert.That(view.UserPill!.ModeAndRatingSubtitle, Is.EqualTo(Texts.Sidebar.PlayerRating(Texts.Common.ModeKeys(4), "14.82")));
            Assert.That(view.ScoringPopover, Is.Not.Null);
            Assert.That(view.ScoringPopover!.IsOpen, Is.True);
            Assert.That(view.ScoringPopover.ActivePillLabel, Is.EqualTo(Texts.Sidebar.RulesEtterna(Texts.Common.JudgeLevel(4))));
            Assert.That(view.ScoringPopover.ActiveRulesetForBar, Is.Not.Null);
            Assert.That(view.EmptyMessage, Does.Not.Contain("ERR_"));
            Assert.That(Enum.GetValues<RulesetEditorSpoke>().Length, Is.EqualTo(5));
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void SignedInUserPillTruncatesLongNamesWithoutHeaderOverlap(ThemeMode mode)
        {
            if (sharedCanvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var charts = UiCapture.BuildVsrgSampleCharts();
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var longPill = SongSelectUserPill.Build(
                "VeryLongLocalProfileName",
                KeymodeKey.Vsrg(4),
                14.82,
                accountState: new AccountState.SignedIn("VeryLongAccountUsernameExample"));
            var view = MenuRailScenes.Build(charts, MenuRailScenes.TwelveModes, activeMode: 1) with
            {
                UserPill = longPill,
                Mods = new[] { "MR", "HD", "1.50x" }
            };

            var (_, theme) = sharedCanvas.ThemesFor(mode).First();
            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            var (audit, texts) = sharedCanvas.DrawAndRecord($"header-long-signedin-{mode}", r =>
                hits = PreviewScreens.SongSelect(r, theme, view, sharedCanvas.Images, UiCapture.Width, UiCapture.Height));

            var header = hits.Where(h => h.Action is SongSelectHit.TabAction or SongSelectHit.ModeMoreAction
                or SongSelectHit.RulesetAction or SongSelectHit.ModsAction or SongSelectHit.UserPillAction
                or SongSelectHit.PreviousSongAction or SongSelectHit.PlayPauseAction or SongSelectHit.NextSongAction or SongSelectHit.SeekAction).ToList();
            var userPillHit = header.Single(h => h.Action == SongSelectHit.UserPillAction);

            var controls = header.Where(h => !h.Action.StartsWith("player-", StringComparison.Ordinal)).Select(h => h.Rect).ToList();
            var player = header.Where(h => h.Action.StartsWith("player-", StringComparison.Ordinal)).Select(h => h.Rect).ToList();
            if (player.Count > 0)
                controls.Add(new RectangleF(player.Min(r => r.X), player.Min(r => r.Y), player.Max(r => r.Right) - player.Min(r => r.X), player.Max(r => r.Bottom) - player.Min(r => r.Y)));
            controls = controls.OrderBy(r => r.X).ToList();

            var fails = audit.Findings
                .Where(f => f.Severity == UiSeverity.Fail && !(f.AuditId == "text-contrast" && ratingChips.Contains(f.Text)))
                .ToList();
            Assert.Multiple(() =>
            {
                Assert.That(audit.Unattributed, Is.Zero);
                Assert.That(fails, Is.Empty, string.Join("\n", fails.Select(f => $"{f.AuditId}: {f.Text} ({f.Detail})")));
                Assert.That(userPillHit.Rect.Right, Is.LessThanOrEqualTo(1920f));
                Assert.That(userPillHit.Rect.Width, Is.LessThanOrEqualTo(230f), "bounded pill width");
                Assert.That(texts.Any(t => t.Text.StartsWith("VeryLongAccount", StringComparison.Ordinal) && t.Text.EndsWith("…", StringComparison.Ordinal)), Is.True, "long signed-in name truncates cleanly");
                for (int i = 1; i < controls.Count; i++)
                    Assert.That(controls[i].X, Is.GreaterThanOrEqualTo(controls[i - 1].Right), $"header control {i} overlaps prior control");
            });
        }
    }
}
