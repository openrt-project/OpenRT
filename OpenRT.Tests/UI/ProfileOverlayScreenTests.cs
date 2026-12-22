using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ProfileOverlayScreenTests
    {
        [Test]
        public async Task LifecycleCoversAllFourStatesAndRetryRecoversFromError()
        {
            int attempt = 0;
            var gate = new TaskCompletionSource<ProfileModeSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
            var screen = new ProfileOverlayScreen(
                async (km, ct) =>
                {
                    int current = Interlocked.Increment(ref attempt);
                    if (current == 1)
                        return await gate.Task.WaitAsync(ct);
                    if (current == 2)
                        throw new InvalidOperationException("ERR_SIMULATED_DB_FAILURE: database locked");
                    return BuildPopulatedSummary(km, playCount: 3);
                });

            // 1. Idle before Open.
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Idle));
            Assert.That(screen.Summary, Is.Null);

            // 2. Loading immediately on Open.
            screen.Open(KeymodeKey.Vsrg(4));
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Loading));
            Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));

            // 3. Success once async load completes.
            gate.SetResult(BuildPopulatedSummary(KeymodeKey.Vsrg(4), playCount: 2));
            await screen.ActiveLoadTask;
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Success));
            Assert.That(screen.Summary, Is.Not.Null);
            Assert.That(screen.Summary!.TotalPlays, Is.EqualTo(2));

            // 4. Error on failure (switching tab triggers attempt #2).
            Assert.That(screen.SelectKeymode(KeymodeKey.Vsrg(7)), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Error));
            Assert.That(screen.Summary, Is.Null);
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusRetry));

            // R key retries and transitions back to Success.
            Assert.That(screen.HandleKey(Key.R, ModifierKeys.None), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Success));
            Assert.That(screen.Summary!.Keymode, Is.EqualTo(KeymodeKey.Vsrg(7)));
        }

        [Test]
        public async Task RapidTabSwitchesCancelPriorLoadsAndDiscardStaleResults()
        {
            var tcsByMode = new Dictionary<KeymodeKey, TaskCompletionSource<ProfileModeSummary>>();
            var tokensByMode = new Dictionary<KeymodeKey, CancellationToken>();

            var screen = new ProfileOverlayScreen(
                (km, ct) =>
                {
                    var tcs = new TaskCompletionSource<ProfileModeSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
                    tcsByMode[km] = tcs;
                    tokensByMode[km] = ct;
                    return tcs.Task;
                });

            var fourK = KeymodeKey.Vsrg(4);
            var sevenK = KeymodeKey.Vsrg(7);
            var sevenPlusOne = KeymodeKey.Vsrg(8, 1UL);

            screen.Open(fourK);
            Assert.That(screen.SelectKeymode(sevenK), Is.True);
            Assert.That(screen.SelectKeymode(sevenPlusOne), Is.True);

            Assert.That(tokensByMode[fourK].IsCancellationRequested, Is.True);
            Assert.That(tokensByMode[sevenK].IsCancellationRequested, Is.True);
            Assert.That(tokensByMode[sevenPlusOne].IsCancellationRequested, Is.False);

            // Resolve the latest tab first, then resolve stale earlier tabs out of order.
            tcsByMode[sevenPlusOne].SetResult(BuildPopulatedSummary(sevenPlusOne, playCount: 5));
            await screen.ActiveLoadTask;
            tcsByMode[fourK].SetResult(BuildPopulatedSummary(fourK, playCount: 99));
            tcsByMode[sevenK].SetResult(BuildPopulatedSummary(sevenK, playCount: 88));
            await Task.Yield();

            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Success));
            Assert.That(screen.ActiveKeymode, Is.EqualTo(sevenPlusOne));
            Assert.That(screen.Summary!.Keymode, Is.EqualTo(sevenPlusOne));
            Assert.That(screen.Summary.TotalPlays, Is.EqualTo(5));
        }

        [Test]
        public async Task DisposeCancelsInFlightLoadWithoutObjectDisposedExceptionAndBlocksReopen()
        {
            int closedCount = 0;
            bool sawObjectDisposed = false;
            bool registrationFired = false;
            var enteredLoad = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseBeforeRegister = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var screen = new ProfileOverlayScreen(
                async (km, ct) =>
                {
                    enteredLoad.TrySetResult();
                    await releaseBeforeRegister.Task;
                    try
                    {
                        using var reg = ct.Register(() => registrationFired = true);
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (ObjectDisposedException)
                    {
                        sawObjectDisposed = true;
                        throw;
                    }
                    return BuildPopulatedSummary(km, playCount: 1);
                },
                onClose: () => closedCount++);

            screen.Open(KeymodeKey.Vsrg(4));
            var loadTask = screen.ActiveLoadTask;
            await enteredLoad.Task;

            // Dispose cancels while the loader is still mid-flight and about to call ct.Register/WaitAsync.
            screen.Dispose();
            releaseBeforeRegister.SetResult();
            await loadTask;

            Assert.That(sawObjectDisposed, Is.False);
            Assert.That(registrationFired, Is.True);
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(closedCount, Is.EqualTo(0));
            Assert.Throws<ObjectDisposedException>(() => screen.Open(KeymodeKey.Vsrg(4)));
        }

        [Test]
        public async Task ForeignOperationCanceledExceptionTransitionsToErrorAndNaNWheelIsIgnored()
        {
            int calls = 0;
            using var screen = new ProfileOverlayScreen(
                (km, ct) =>
                {
                    if (Interlocked.Increment(ref calls) == 1)
                        return Task.FromException<ProfileModeSummary>(new OperationCanceledException("external timeout"));
                    return Task.FromResult(BuildPopulatedSummary(km, playCount: 15));
                });

            screen.Open(KeymodeKey.Vsrg(4));
            await screen.ActiveLoadTask;

            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Error));
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusRetry));

            Assert.That(screen.Retry(), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Success));

            screen.Wheel(-2f);
            float before = screen.ScrollOffset;
            Assert.That(before, Is.GreaterThan(0f));
            screen.Wheel(float.NaN);
            screen.Wheel(float.PositiveInfinity);
            Assert.That(screen.ScrollOffset, Is.EqualTo(before));
        }

        [Test]
        public async Task KeyboardNavigationSwitchesModesScrollsTopPlaysAndCyclesFocus()
        {
            int closedCount = 0;
            var screen = new ProfileOverlayScreen(
                (km, _) => Task.FromResult(BuildPopulatedSummary(km, playCount: 20)),
                onClose: () => closedCount++);

            screen.Open(KeymodeKey.Typing);
            await screen.ActiveLoadTask;

            // Right and Ctrl+Tab cycle forward through core tabs; Left wraps backward.
            Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Typing));
            Assert.That(screen.HandleKey(Key.Right, ModifierKeys.None), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));

            Assert.That(screen.HandleKey(Key.Tab, ModifierKeys.Control), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(7)));

            Assert.That(screen.HandleKey(Key.Left, ModifierKeys.None), Is.True);
            await screen.ActiveLoadTask;
            Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(4)));

            // Tab cycles focus stops: @tabs -> @plays -> @close -> @tabs.
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusTabs));
            screen.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusPlays));
            screen.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusClose));
            screen.HandleKey(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusedControl, Is.EqualTo(ProfileOverlayScreen.FocusPlays));

            // Down/PageDown/End/Home move selection and scroll Top Plays; wheel scrolls and clamps >= 0.
            screen.HandleKey(Key.Down, ModifierKeys.None);
            Assert.That(screen.SelectedPlayIndex, Is.EqualTo(1));
            screen.HandleKey(Key.End, ModifierKeys.None);
            Assert.That(screen.SelectedPlayIndex, Is.EqualTo(19));
            Assert.That(screen.ScrollOffset, Is.GreaterThan(0f));
            screen.HandleKey(Key.Home, ModifierKeys.None);
            Assert.That(screen.SelectedPlayIndex, Is.EqualTo(0));
            Assert.That(screen.ScrollOffset, Is.EqualTo(0f));

            screen.Wheel(-2f);
            Assert.That(screen.ScrollOffset, Is.GreaterThan(0f));
            screen.Wheel(10f);
            Assert.That(screen.ScrollOffset, Is.EqualTo(0f));

            // Esc closes once.
            screen.HandleKey(Key.Escape, ModifierKeys.None);
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(closedCount, Is.EqualTo(1));
        }

        [Test]
        public async Task ModalInputLayerCapturesAllEventsAndClosesOnEscapeCtrlPOrOutsideClick()
        {
            var spy = new SpyUnderLayer();
            var screen = new ProfileOverlayScreen(
                (km, _) => Task.FromResult(BuildPopulatedSummary(km, playCount: 15)));
            var layer = new ProfileOverlayInputLayer((pt, _, _) => pt, screen);

            var stack = new InputStack(new NoOpRootLayer());
            stack.Push(spy);
            stack.Push(layer);

            Assert.That(layer.IsModal, Is.True);
            Assert.That(layer.IsClosable, Is.True);
            Assert.That(layer.LightDismiss, Is.True);

            screen.Open(KeymodeKey.Vsrg(4));
            await screen.ActiveLoadTask;

            // Keys, text, pointer inside sheet, and wheel are all captured; spy receives nothing.
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, down: true, ModifierKeys.None, timestampMs: 1.0));
            stack.Text('a');
            stack.PointerMove(new Vector2(960f, 540f));
            stack.PointerDown(new Vector2(960f, 540f));
            stack.Wheel(-1f, new Vector2(960f, 540f));
            Assert.That(spy.KeyCount, Is.EqualTo(0));
            Assert.That(spy.TextCount, Is.EqualTo(0));
            Assert.That(spy.PointerCount, Is.EqualTo(0));
            Assert.That(spy.WheelCount, Is.EqualTo(0));

            // Esc closes via IsClosable.
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 2.0));
            Assert.That(screen.IsOpen, Is.False);

            // Reopen and close via Ctrl+P.
            screen.Open(KeymodeKey.Vsrg(4));
            await screen.ActiveLoadTask;
            stack.KeyDown(new TimestampedKeyEvent(Key.P, down: true, ModifierKeys.Control, timestampMs: 3.0));
            Assert.That(screen.IsOpen, Is.False);

            // Reopen and close via click outside sheet (light dismiss); spy still receives nothing.
            screen.Open(KeymodeKey.Vsrg(4));
            await screen.ActiveLoadTask;
            stack.PointerDown(new Vector2(5f, 5f));
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(spy.PointerCount, Is.EqualTo(0));

            // Once closed, spy receives input again.
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, down: true, ModifierKeys.None, timestampMs: 4.0));
            Assert.That(spy.KeyCount, Is.EqualTo(1));
        }

        [TestCase(ThemeMode.Light, 1920, 1080)]
        [TestCase(ThemeMode.Dark, 1920, 1080)]
        [TestCase(ThemeMode.Light, 1280, 720)]
        [TestCase(ThemeMode.Dark, 1280, 720)]
        public void RenderedOverlayPassesWcagAaAuditsAndPointerHitTestsAcrossStates(ThemeMode mode, int width, int height)
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice())
                Assert.Ignore("Headless Vulkan device unavailable.");

            GraphicsDevice? device = null;
            try
            {
                device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
            }
            catch (Exception ex) when (ex is VeldridException or DllNotFoundException or TypeInitializationException)
            {
                Assert.Ignore("Headless Vulkan device unavailable.");
            }

            using (device!)
            using (var target = new OffscreenTarget(device, (uint)width, (uint)height))
            using (var renderer = new VeldridRenderer(device, width, height, target.Framebuffer.OutputDescription))
            using (var images = new UiImageCache(renderer.TextureManager))
            {
                var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory);
                var shipped = skins.TryGetValue(UiSkinLoader.DefaultName, out var found) ? found : UiSkin.CreateDefault();
                var chart = UiCapture.BuildVsrgSampleCharts()[0];

                var coreTabs = SongSelectKeymodeTabs.CoreKeymodes.Select(k => new ProfileModeTab(k, 10)).ToList();
                var scenes = new (string Name, ProfileOverlayScene Scene)[]
                {
                    ("loading", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 1, ProfileLoadState.Loading, null, 0f, 0)),
                    ("success-4k", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 1, ProfileLoadState.Success, BuildPopulatedSummary(KeymodeKey.Vsrg(4), 20), 0f, 0)),
                    ("success-7k1", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 3, ProfileLoadState.Success, BuildPopulatedSummary(KeymodeKey.Vsrg(8, 1UL), 8), 0f, 0)),
                    ("empty-7k", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 2, ProfileLoadState.Success, BuildEmptySummary(KeymodeKey.Vsrg(7)), 0f, 0)),
                    ("typing", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 0, ProfileLoadState.Success, BuildTypingSummary(), 0f, 0)),
                    ("error", new ProfileOverlayScene(new ProfilePlayerIdentity("Aria"), coreTabs, 1, ProfileLoadState.Error, null, 0f, 0))
                };

                foreach (var (accent, preferences) in AuditAccents.In(shipped, mode))
                {
                    var skin = PreviewTheme.For(shipped, preferences)(chart);
                    foreach (var (name, scene) in scenes)
                    {
                        var hits = new ProfileOverlayHits();
                        var recorder = new UiTextRecorder();
                        recorder.Begin();
                        UiPainter.Audit = recorder;
                        UiPainter.ResetTextSizeTracking();
                        try
                        {
                            renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                            renderer.SetVirtualViewport(width, height);
                            images.BeginFrame();
                            var painter = new UiPainter(renderer, skin, images);
                            ProfileOverlayView.Draw(painter, scene, width, height, hits);
                            renderer.End(present: false);
                        }
                        finally
                        {
                            UiPainter.Audit = null;
                        }

                        var texts = recorder.End();
                        var audit = UiAudits.Run($"profile-{name}-{mode}-{width}x{height}-{accent}", texts, UiAuditRules.Default, recorder.Unattributed);
                        AssertAuditClean(audit, texts);
                        Assert.That(UiPainter.SmallestTextSize, Is.GreaterThanOrEqualTo(UiPainter.MinimumReadableTextSize));

                        if (name == "success-4k")
                        {
                            Assert.That(hits.ModeTabs, Has.Count.EqualTo(4));
                            Assert.That(hits.PlayRows, Is.Not.Empty);
                            Assert.That(hits.CloseButton.Width, Is.GreaterThan(0f));
                        }
                        else if (name == "error")
                        {
                            Assert.That(hits.RetryButton.Width, Is.GreaterThan(0f));
                            Assert.That(texts.Any(t => t.Text.Contains("Retry", StringComparison.Ordinal)), Is.True);
                        }
                    }
                }
            }
        }

        [Test]
        public async Task PointerClicksOnRenderedFrameSwitchTabsSelectRowsRetryAndClose()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice())
                Assert.Ignore("Headless Vulkan device unavailable.");

            GraphicsDevice? device = null;
            try
            {
                device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
            }
            catch (Exception ex) when (ex is VeldridException or DllNotFoundException or TypeInitializationException)
            {
                Assert.Ignore("Headless Vulkan device unavailable.");
            }

            using (device!)
            using (var target = new OffscreenTarget(device, 1920, 1080))
            using (var renderer = new VeldridRenderer(device, 1920, 1080, target.Framebuffer.OutputDescription))
            using (var images = new UiImageCache(renderer.TextureManager))
            {
                var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory);
                var shipped = skins.TryGetValue(UiSkinLoader.DefaultName, out var found) ? found : UiSkin.CreateDefault();
                var theme = PreviewTheme.For(shipped, new UiPreferences { Mode = ThemeMode.Dark, Accent = AccentSource.Preset, Preset = "orange" });
                var sampleSong = UiCapture.BuildVsrgSampleCharts()[0];

                bool failNext = false;
                var screen = new ProfileOverlayScreen(
                    (km, _) =>
                    {
                        if (failNext)
                        {
                            failNext = false;
                            return Task.FromException<ProfileModeSummary>(new InvalidOperationException("ERR_BOOM"));
                        }
                        return Task.FromResult(BuildPopulatedSummary(km, playCount: 12));
                    });

                screen.Open(KeymodeKey.Vsrg(4));
                await screen.ActiveLoadTask;

                var hits = DrawAndCaptureHits(renderer, target, theme, images, sampleSong, screen);
                Assert.That(hits.ModeTabs, Has.Count.EqualTo(4));
                Assert.That(hits.PlayRows, Has.Count.GreaterThan(2));

                // Click 2nd top play row.
                var secondRow = hits.PlayRows[1].Rect;
                screen.PointerDown(new Vector2(secondRow.X + 20f, secondRow.Y + 20f));
                Assert.That(screen.SelectedPlayIndex, Is.EqualTo(1));

                // Click 7K tab (index 2) while simulating an error, then click Retry button.
                failNext = true;
                var tab7k = hits.ModeTabs[2];
                screen.PointerDown(new Vector2(tab7k.X + tab7k.Width / 2f, tab7k.Y + tab7k.Height / 2f));
                await screen.ActiveLoadTask;
                Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Error));

                var errorHits = DrawAndCaptureHits(renderer, target, theme, images, sampleSong, screen);
                Assert.That(errorHits.RetryButton.Width, Is.GreaterThan(0f));
                screen.PointerDown(new Vector2(errorHits.RetryButton.X + 20f, errorHits.RetryButton.Y + 20f));
                await screen.ActiveLoadTask;
                Assert.That(screen.LoadState, Is.EqualTo(ProfileLoadState.Success));
                Assert.That(screen.ActiveKeymode, Is.EqualTo(KeymodeKey.Vsrg(7)));

                // Click Close button.
                var closeRect = errorHits.CloseButton;
                screen.PointerDown(new Vector2(closeRect.X + 20f, closeRect.Y + 20f));
                Assert.That(screen.IsOpen, Is.False);
            }
        }

        private static ProfileOverlayHits DrawAndCaptureHits(
            VeldridRenderer renderer,
            OffscreenTarget target,
            Func<PreviewChart, UiSkin> theme,
            UiImageCache images,
            PreviewChart song,
            ProfileOverlayScreen screen)
        {
            renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
            screen.Draw(renderer, theme, images, song);
            renderer.End(present: false);

            var hits = new ProfileOverlayHits();
            var scene = new ProfileOverlayScene(
                ProfilePlayerIdentity.Default,
                screen.Tabs,
                screen.ActiveTabIndex,
                screen.LoadState,
                screen.Summary,
                screen.ScrollOffset,
                screen.SelectedPlayIndex);
            renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
            renderer.SetVirtualViewport(ProfileOverlayScreen.CanvasWidth, ProfileOverlayScreen.CanvasHeight);
            ProfileOverlayView.Draw(new UiPainter(renderer, theme(song), images), scene, ProfileOverlayScreen.CanvasWidth, ProfileOverlayScreen.CanvasHeight, hits);
            renderer.End(present: false);
            return hits;
        }

        private static void AssertAuditClean(UiShotAudit audit, IReadOnlyList<UiTextRecord> texts)
        {
            Assert.That(audit.TextCount, Is.GreaterThan(0), $"{audit.Shot}: expected rendered UI text");
            Assert.That(audit.Unattributed, Is.EqualTo(0), $"{audit.Shot}: unattributed glyphs found");

            var sizeFails = audit.Findings.Where(f => f.AuditId == "text-size" && f.Severity == UiSeverity.Fail).ToList();
            var contrastFails = audit.Findings.Where(f => f.AuditId == "text-contrast" && f.Severity == UiSeverity.Fail).ToList();
            var cutWarns = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn).ToList();
            var leakedCodes = texts.Where(t => t.Text.Contains("ERR_", StringComparison.Ordinal)).ToList();

            Assert.That(sizeFails, Is.Empty, $"{audit.Shot}: text-size failures: {string.Join("; ", sizeFails.Select(f => $"{f.Text} ({f.Measured})"))}");
            Assert.That(contrastFails, Is.Empty, $"{audit.Shot}: text-contrast failures: {string.Join("; ", contrastFails.Select(f => $"{f.Text} ({f.Measured:0.##})"))}");
            Assert.That(cutWarns, Is.Empty, $"{audit.Shot}: cut-text warnings: {string.Join("; ", cutWarns.Select(f => f.Text))}");
            Assert.That(leakedCodes, Is.Empty, $"{audit.Shot}: internal error code leaked in UI");
        }

        private static ProfileModeSummary BuildPopulatedSummary(KeymodeKey keymode, int playCount)
        {
            var labels = keymode.Mode == GameMode.Vsrg
                ? (keymode.HasScratch ? ProfileSkillsetLabels.VsrgScratch : ProfileSkillsetLabels.VsrgNonScratch)
                : Array.Empty<string>();
            var skillsets = labels
                .Select((lbl, idx) => new ProfileSkillsetBar(lbl, 18.0 - idx * 1.1, Math.Clamp((18.0 - idx * 1.1) / 18.0, 0.0, 1.0)))
                .ToList();

            var plays = Enumerable.Range(1, playCount)
                .Select(i => new ProfileTopPlayRow(
                    Rank: i,
                    ChartHash: $"hash-{i:D2}",
                    ChartTitle: $"Sample Rhythm Chart {i:D2} [Hyper]",
                    Grade: i <= 2 ? "SS" : i <= 6 ? "S" : "A",
                    Accuracy: 99.2 - i * 0.25,
                    PerformanceRating: 20.5 - i * 0.4,
                    PlaybackRate: i % 3 == 0 ? 1.20 : 1.00,
                    Mods: i % 4 == 0 ? "MR" : "",
                    PlayedAtUtc: "2026-12-21T10:00:00Z",
                    PlayedAgo: $"{i}h ago",
                    Score: 980_000 - i * 5_000,
                    MaxCombo: 600 - i * 10,
                    ReplayPath: $"play-{i:D2}.ortr"))
                .ToList();

            return new ProfileModeSummary(keymode, playCount, 16.45, 97.12, 99.20, skillsets, plays);
        }

        private static ProfileModeSummary BuildEmptySummary(KeymodeKey keymode) =>
            new(keymode, 0, null, null, null,
                ProfileSkillsetLabels.VsrgNonScratch.Select(l => new ProfileSkillsetBar(l, 0.0, 0.0)).ToList(),
                Array.Empty<ProfileTopPlayRow>());

        private static ProfileModeSummary BuildTypingSummary() =>
            BuildPopulatedSummary(KeymodeKey.Typing, 4);

        private sealed class NoOpRootLayer : InputLayer
        {
        }

        private sealed class SpyUnderLayer : InputLayer
        {
            public int KeyCount { get; private set; }
            public int TextCount { get; private set; }
            public int PointerCount { get; private set; }
            public int WheelCount { get; private set; }

            public override bool HandleKeyDown(in TimestampedKeyEvent e) { KeyCount++; return true; }
            public override bool HandleText(char character) { TextCount++; return true; }
            public override bool HandlePointerDown(Vector2 point, double timestampMs) { PointerCount++; return true; }
            public override bool HandleWheel(float notches, Vector2 point) { WheelCount++; return true; }
        }
    }
}
