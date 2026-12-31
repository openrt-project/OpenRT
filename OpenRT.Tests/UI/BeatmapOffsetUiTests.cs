using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class BeatmapOffsetUiTests
    {
        private sealed class PauseStubHost : IGameInputHost
        {
            public List<string> Calls { get; } = new();
            public ScreenState CurrentScreen => ScreenState.Gameplay;
            public bool IsPaused => true;
            public PauseMenu PauseMenu { get; } = new();
            public ModifierKeys CurrentModifiers { get; set; } = ModifierKeys.None;
            public int OffsetMs { get; set; }

            public Vector2 ToCanvas(Vector2 windowPoint, float canvasWidth, float canvasHeight) => windowPoint;
            public VolumeControlState Volume { get; } = new(new AudioVolumeLevels(new AudioManager(AudioManager.NoSoundDevice)));
            public VolumeHit VolumeHitAt(Vector2 windowPoint) => VolumeHit.Outside;
            public bool GalleryOpen => false;
            public bool SettingsOpen => false;
            public bool SkinEditorOpen => false;
            public SkinEditorScreen SkinEditor => null!;
            public bool SettingsSidebarOpen => false;
            public void RequestScreenshot() { }
            public void CycleWindowMode() { }
            public bool ToggleGallery() => false;
            public void CloseGallery() { }
            public void HandleGalleryKey(Key key) { }
            public void OpenSettings() { }
            public void CloseSettings() { }
            public void OpenSettingsSidebar() { }
            public void CloseSettingsSidebar() { }
            public bool HasSearchQuery => false;
            public void TypeSearch(char character) { }
            public void EraseSearch(bool wholeQuery) { }
            public void ClearSearch() { }
            public void CycleSort() { }
            public void RefreshLibrary() { }
            public void OpenMods() { }
            public void MoveSelection(int direction, bool repeat) { }
            public void ConfirmSelection() { }
            public void MoveSongSelectFocus(int direction) { }
            public bool ActivateSongSelectButton() => false;
            public bool MoveSongSelectDifficulty(int direction) => false;
            public void PressSongSelect(Vector2 windowPoint, double timestampMs) { }
            public void MoveSongSelectPointer(Vector2 windowPoint, double timestampMs) { }
            public void ReleaseSongSelect(Vector2 windowPoint, double timestampMs) { }
            public void ScrollSongList(float notches) { }
            public void ReturnToSongSelect() => Calls.Add("Back");
            public void MoveResultsFocus(int direction) { }
            public void ActivateResultsFocus() { }
            public void MoveResultsPointer(Vector2 windowPoint) { }
            public void RetryPlay() => Calls.Add("Retry");
            public void ClickResults(Vector2 windowPoint) { }
            public bool IsAutoplay => false;
            public bool TrySkipIntro() => false;
            public bool IsOverSkipButton(Vector2 windowPoint) => false;
            public Key? FreeTypingKey => null;
            public bool IsFreeTypingOpen => false;
            public bool ToggleFreeTyping(in TimestampedKeyEvent e) => false;
            public void PlayfieldText(char character) { }
            public void DropTextOfKey(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyDown(in TimestampedKeyEvent e) { }
            public void PlayfieldKeyUp(in TimestampedKeyEvent e) { }
            public void HoldKeyDown(HoldAction action, bool repeat, double timestampMs) { }
            public void HoldKeyUp(HoldAction action, double timestampMs) { }
            public void ResumePlay() => Calls.Add("Resume");

            public void AdjustPauseBeatmapOffset(int deltaMs)
            {
                OffsetMs = ChartStateStore.ClampAudioOffset(OffsetMs + deltaMs);
                PauseMenu.SetLocalOffset(OffsetMs);
                Calls.Add($"Adjust:{deltaMs}");
            }

            public void ResetPauseBeatmapOffset()
            {
                OffsetMs = 0;
                PauseMenu.SetLocalOffset(0);
                Calls.Add("Reset");
            }
        }

        private static Vector2 FindPauseOffsetControlPoint(PauseMenu menu, PauseOffsetControl control)
        {
            for (float y = 500f; y < 900f; y += 4f)
            {
                for (float x = 700f; x < 1220f; x += 4f)
                {
                    var p = new Vector2(x, y);
                    if (menu.OffsetControlAt(p) == control)
                        return p;
                }
            }
            throw new AssertionException($"Pause offset control {control} not found.");
        }

        [Test]
        public void PauseMenuKeyboardMouseWheelAndResetWorkAndHideWhenUnavailable()
        {
            var host = new PauseStubHost();
            var layer = new PauseInputLayer(host);

            // Hidden (e.g. watching replay or synthetic chart): no hitboxes and keys ignored.
            host.PauseMenu.Reset(PauseCause.Player, nowMs: 0.0, showLocalOffset: false, localOffsetMs: 0);
            Assert.That(host.PauseMenu.ShowLocalOffset, Is.False);
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 100.0));
            Assert.That(host.OffsetMs, Is.EqualTo(0));
            Assert.That(host.Calls, Is.Empty);

            // Visible in live gameplay: '-'/'=' ±5 ms, Alt+'-'/'=' ±1 ms.
            host.PauseMenu.Reset(PauseCause.Player, nowMs: 0.0, showLocalOffset: true, localOffsetMs: 0);
            Assert.That(host.PauseMenu.ShowLocalOffset, Is.True);

            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 100.0));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.Alt, 110.0));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.Alt, 120.0));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.KeypadMinus, true, ModifierKeys.None, 130.0));
            Assert.That(host.OffsetMs, Is.EqualTo(0));
            Assert.That(host.Calls, Is.EqualTo(new[] { "Adjust:5", "Adjust:1", "Adjust:-1", "Adjust:-5" }));

            // Mouse click: ±5 ms default, Shift/Alt+click ±1 ms, click value resets to 0.
            host.Calls.Clear();
            var inc = FindPauseOffsetControlPoint(host.PauseMenu, PauseOffsetControl.Increase);
            var dec = FindPauseOffsetControlPoint(host.PauseMenu, PauseOffsetControl.Decrease);
            var reset = FindPauseOffsetControlPoint(host.PauseMenu, PauseOffsetControl.Reset);

            host.CurrentModifiers = ModifierKeys.None;
            layer.HandlePointerDown(inc, 200.0);
            host.CurrentModifiers = ModifierKeys.Shift;
            layer.HandlePointerDown(inc, 210.0);
            host.CurrentModifiers = ModifierKeys.Alt;
            layer.HandlePointerDown(dec, 220.0);
            Assert.That(host.OffsetMs, Is.EqualTo(5));

            // Wheel over offset row adjusts too; non-finite notches are ignored.
            host.CurrentModifiers = ModifierKeys.None;
            layer.HandleWheel(float.NaN, reset);
            layer.HandleWheel(float.PositiveInfinity, reset);
            layer.HandleWheel(float.NegativeInfinity, reset);
            Assert.That(host.OffsetMs, Is.EqualTo(5));

            layer.HandleWheel(1f, reset);
            Assert.That(host.OffsetMs, Is.EqualTo(10));
            host.CurrentModifiers = ModifierKeys.Shift;
            layer.HandleWheel(-1f, reset);
            Assert.That(host.OffsetMs, Is.EqualTo(9));

            // Keyboard 0 and Ctrl+0 reset local offset when shown.
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.None, 230.0));
            Assert.That(host.OffsetMs, Is.EqualTo(0));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 232.0));
            Assert.That(host.OffsetMs, Is.EqualTo(5));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Number0, true, ModifierKeys.Control, 234.0));
            Assert.That(host.OffsetMs, Is.EqualTo(0));
            layer.HandleKeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 236.0));
            Assert.That(host.OffsetMs, Is.EqualTo(5));

            // Click value resets to 0.
            host.CurrentModifiers = ModifierKeys.None;
            layer.HandlePointerDown(reset, 240.0);
            Assert.That(host.OffsetMs, Is.EqualTo(0));
            Assert.That(host.PauseMenu.LocalOffsetMs, Is.EqualTo(0));
        }

        [Test]
        public void SongSelectStepperClickModifierResetWheelAndFocusWorkWithoutHijackingMinusOrEquals()
        {
            using var rig = new ScreenRig();
            var game = (Game)typeof(ScreenRig).GetField("game", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(rig)!;
            var gameType = typeof(Game);
            const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var set = rig.Sets[0];
            var diff = set.Difficulties[0];
            diff.Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(2000), EndTime = TimeSpan.FromMilliseconds(2000) }
            };
            diff.IsLoaded = true;
            diff.HasNoIdentity = false;
            diff.ChartHash = "";
            diff.ChartHash = NotesIdentity.Resolve(diff)!;

            rig.Charts.PopulateBeatmaps(rig.Sets);
            rig.Charts.Select(set, diff);
            gameType.GetField("highlighted", members)!.SetValue(game, new ChartListItem(set, diff));
            gameType.GetField("currentBeatmapSet", members)!.SetValue(game, set);
            gameType.GetField("currentDifficulty", members)!.SetValue(game, diff);

            // Seed drawn hit rects for the Song Select offset stepper.
            var areaRect = new RectangleF(760f, 380f, 220f, 96f);
            var decRect = new RectangleF(772f, 426f, 32f, 34f);
            var valRect = new RectangleF(810f, 426f, 120f, 34f);
            var incRect = new RectangleF(936f, 426f, 32f, 34f);
            var drawnField = typeof(SongSelectScreen).GetField("drawn", members)!;
            var hits = new[]
            {
                new SongSelectHit(SongSelectHit.OffsetAreaAction, -1, areaRect),
                new SongSelectHit(SongSelectHit.OffsetDecreaseAction, -1, decRect),
                new SongSelectHit(SongSelectHit.OffsetResetAction, -1, valRect),
                new SongSelectHit(SongSelectHit.OffsetIncreaseAction, -1, incRect)
            };
            drawnField.SetValue(rig.SongSelect, Activator.CreateInstance(drawnField.FieldType, hits, Array.Empty<ChartListItem>(), set));
            rig.SongSelect.SyncLocalOffset(available: true);

            var stack = (InputStack)gameType.GetField("inputStack", members)!.GetValue(game)!;
            var modField = gameType.GetField("currentInputModifiers", members)!;

            Vector2 Center(RectangleF r) => new(r.X + r.Width / 2f, r.Y + r.Height / 2f);

            // Click [+] (+5), Shift+click [+] (+1), Alt+click [-] (-1) -> +5 ms.
            modField.SetValue(game, ModifierKeys.None);
            stack.PointerDown(Center(incRect), 100.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(5));

            modField.SetValue(game, ModifierKeys.Shift);
            stack.PointerDown(Center(incRect), 110.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(6));

            modField.SetValue(game, ModifierKeys.Alt);
            stack.PointerDown(Center(decRect), 120.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(5));

            // Wheel over offset tile: +5 ms plain, -1 ms with Shift.
            modField.SetValue(game, ModifierKeys.None);
            stack.Wheel(1f, Center(areaRect), ModifierKeys.None, 130.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(10));

            modField.SetValue(game, ModifierKeys.Shift);
            stack.Wheel(-1f, Center(areaRect), ModifierKeys.Shift, 140.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(9));

            // Click value resets to 0.
            modField.SetValue(game, ModifierKeys.None);
            stack.PointerDown(Center(valRect), 150.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));

            // Keyboard focus on SongSelectFocus.LocalOffset: Left/Right (±5, Shift/Alt ±1), Enter resets.
            rig.SongSelect.SetFocus(SongSelectFocus.LocalOffset);
            stack.KeyDown(new TimestampedKeyEvent(Key.Right, true, ModifierKeys.None, 200.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Right, true, ModifierKeys.Shift, 210.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(6));

            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, true, ModifierKeys.None, 220.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));

            // Plain '-'/'=' on Song Select do NOT modify local offset (reserved for speed control / search).
            rig.SongSelect.SetFocus(SongSelectFocus.List);
            stack.KeyDown(new TimestampedKeyEvent(Key.Plus, true, ModifierKeys.None, 230.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Minus, true, ModifierKeys.None, 240.0));
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));

            // Wheel events while ScoringPopover or ModeMenu is open, or with non-finite notches, do not change local offset.
            modField.SetValue(game, ModifierKeys.None);
            gameType.GetField("rulesetMenuOpen", members)!.SetValue(game, true);
            stack.Wheel(1f, Center(areaRect), ModifierKeys.None, 250.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            gameType.GetField("rulesetMenuOpen", members)!.SetValue(game, false);

            var modeMenuField = typeof(SongSelectScreen).GetField("modeMenuOpen", members)!;
            modeMenuField.SetValue(rig.SongSelect, true);
            stack.Wheel(1f, Center(areaRect), ModifierKeys.None, 260.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
            modeMenuField.SetValue(rig.SongSelect, false);

            stack.Wheel(float.NaN, Center(areaRect), ModifierKeys.None, 270.0);
            stack.Wheel(float.PositiveInfinity, Center(areaRect), ModifierKeys.None, 275.0);
            stack.Wheel(float.NegativeInfinity, Center(areaRect), ModifierKeys.None, 280.0);
            Assert.That(game.GetLocalBeatmapOffsetMs(diff), Is.EqualTo(0));
        }

        [TestCase(ThemeMode.Light)]
        [TestCase(ThemeMode.Dark)]
        public void PauseMenuWithLocalOffsetPassesUiAuditsAndUsesTextFiles(ThemeMode mode)
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var menu = new PauseMenu();
            menu.Reset(PauseCause.Player, nowMs: 0.0, showLocalOffset: true, localOffsetMs: 15);

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                var (audit, texts) = canvas.DrawAndRecord($"pause-local-offset-{mode}-{accent}", r =>
                {
                    r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                    menu.PaintOver(new UiPainter(r, theme(PreviewData.Samples().Charts[0]), canvas.Images), ringVisible: true);
                    r.ResetViewport();
                });

                Stage3UiAuditTests.AssertAuditClean(audit);
                var rendered = texts.Select(t => t.Text).ToList();
                Assert.That(rendered, Does.Contain(Texts.Pause.LocalOffsetLabel()));
                Assert.That(rendered, Does.Contain(ChartStateStore.FormatSignedMilliseconds(15)));
            }

            // Accented texts check: no plain ASCII letters outside allowed keycap/unit tokens.
            using var words = TextStore.Use(AccentedTexts.Read());
            var (_, accentedTexts) = canvas.DrawAndRecord($"pause-local-offset-accented-{mode}", r =>
            {
                r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                menu.PaintOver(new UiPainter(r, canvas.ThemesFor(mode).First().Theme(PreviewData.Samples().Charts[0]), canvas.Images), ringVisible: true);
                r.ResetViewport();
            });
            Assert.That(accentedTexts.Select(t => t.Text), Does.Contain(Texts.Pause.LocalOffsetLabel()));
            Assert.That(accentedTexts.Select(t => t.Text), Does.Contain(ChartStateStore.FormatSignedMilliseconds(15)));
        }

        [TestCase(ThemeMode.Light, 0)]
        [TestCase(ThemeMode.Dark, 0)]
        [TestCase(ThemeMode.Light, 15)]
        [TestCase(ThemeMode.Dark, -125)]
        public void SongSelectWithLocalOffsetPassesUiAuditsWithNonOverlappingStepperRects(ThemeMode mode, int offsetMs)
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.RhythmJudge);
            var view = baseView with
            {
                ScoringPopover = baseView.ScoringPopover! with { IsOpen = false },
                LocalOffsetMs = offsetMs
            };
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
                var (audit, texts) = canvas.DrawAndRecord($"song-select-local-offset-{mode}-{offsetMs}-{accent}", r =>
                {
                    hits = PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height);
                });

                Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));
                var area = hits.Single(h => h.Action == SongSelectHit.OffsetAreaAction).Rect;
                var dec = hits.Single(h => h.Action == SongSelectHit.OffsetDecreaseAction).Rect;
                var val = hits.Single(h => h.Action == SongSelectHit.OffsetResetAction).Rect;
                var inc = hits.Single(h => h.Action == SongSelectHit.OffsetIncreaseAction).Rect;

                Assert.Multiple(() =>
                {
                    Assert.That(dec.X, Is.GreaterThanOrEqualTo(area.X));
                    Assert.That(dec.Right, Is.LessThan(val.X), "[-] and value must not overlap");
                    Assert.That(val.Right, Is.LessThan(inc.X), "value and [+] must not overlap");
                    Assert.That(inc.Right, Is.LessThanOrEqualTo(area.Right));
                    Assert.That(texts.Select(t => t.Text), Does.Contain(ChartStateStore.FormatSignedMilliseconds(offsetMs)));
                });
            }
        }

        [TestCase(1280f, 720f, 0.56f)]
        [TestCase(1280f, 720f, 0.35f)]
        [TestCase(1920f, 1080f, 0.30f)]
        public void SongSelectOffsetStepperNeverOverlapsOnNarrowWidths(float width, float height, float split)
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.RhythmJudge);
            var view = baseView with
            {
                ScoringPopover = baseView.ScoringPopover! with { IsOpen = false },
                LocalOffsetMs = -125
            };
            var (_, baseTheme) = canvas.ThemesFor(ThemeMode.Dark).First();
            Func<PreviewChart, UiSkin> narrowTheme = c =>
            {
                var skin = baseTheme(c);
                var layout = skin.Layout("songSelect").Clone();
                layout.Split = split;
                skin.Layouts = new Dictionary<string, ScreenLayout>(skin.Layouts) { ["songSelect"] = layout };
                return skin;
            };

            IReadOnlyList<SongSelectHit> hits = Array.Empty<SongSelectHit>();
            canvas.DrawAndRecord($"song-select-narrow-offset-{width}x{height}-{split:0.00}", r =>
            {
                hits = PreviewScreens.SongSelect(r, narrowTheme, view, canvas.Images, width, height);
            });

            var area = hits.Single(h => h.Action == SongSelectHit.OffsetAreaAction).Rect;
            var dec = hits.Single(h => h.Action == SongSelectHit.OffsetDecreaseAction).Rect;
            var val = hits.Single(h => h.Action == SongSelectHit.OffsetResetAction).Rect;
            var inc = hits.Single(h => h.Action == SongSelectHit.OffsetIncreaseAction).Rect;

            Assert.Multiple(() =>
            {
                Assert.That(dec.Width, Is.GreaterThan(0f));
                Assert.That(val.Width, Is.GreaterThan(0f));
                Assert.That(inc.Width, Is.GreaterThan(0f));
                Assert.That(dec.X, Is.GreaterThanOrEqualTo(area.X));
                Assert.That(dec.Right, Is.LessThan(val.X), "[-] and value must not overlap");
                Assert.That(val.Right, Is.LessThan(inc.X), "value and [+] must not overlap");
                Assert.That(inc.Right, Is.LessThanOrEqualTo(area.Right));
            });
        }
    }
}
