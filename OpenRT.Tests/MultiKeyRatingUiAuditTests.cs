using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Headless Vulkan UI audits (text size, WCAG AA contrast, truncation, and zero leaked error codes)
    /// for the VSRG Song Select hero skillset strip
    /// in Light and Dark themes at 1920x1080 and 1280x720.
    /// </summary>
    [TestFixture]
    public class MultiKeyRatingUiAuditTests
    {
        private static GraphicsDevice? sharedDevice;
        private static UiSkin? shippedSkin;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice())
                return;

            try
            {
                sharedDevice = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
                var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory);
                shippedSkin = skins.TryGetValue(UiSkinLoader.DefaultName, out var found) ? found : UiSkin.CreateDefault();
            }
            catch (Exception ex) when (ex is VeldridException or DllNotFoundException or TypeInitializationException)
            {
                sharedDevice = null;
            }
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            sharedDevice?.Dispose();
            sharedDevice = null;
        }

        [SetUp]
        public void SetUp() => UiPainter.Audit = null;

        [TearDown]
        public void TearDown() => UiPainter.Audit = null;

        [TestCase(ThemeMode.Light, 1920, 1080, false)]
        [TestCase(ThemeMode.Dark, 1920, 1080, false)]
        [TestCase(ThemeMode.Light, 1280, 720, false)]
        [TestCase(ThemeMode.Dark, 1280, 720, false)]
        [TestCase(ThemeMode.Light, 1920, 1080, true)]
        [TestCase(ThemeMode.Dark, 1920, 1080, true)]
        [TestCase(ThemeMode.Light, 1280, 720, true)]
        [TestCase(ThemeMode.Dark, 1280, 720, true)]
        public void SongSelectVsrgHeroWithSkillsetsPassesUiAudits(ThemeMode mode, int width, int height, bool scratchMode)
        {
            if (sharedDevice == null || shippedSkin == null)
                Assert.Ignore("Headless Vulkan device unavailable.");

            var allCharts = UiCapture.BuildVsrgSampleCharts();
            var targetKeymode = scratchMode ? KeymodeKey.Vsrg(8, 1UL << 0) : KeymodeKey.Vsrg(4);
            var selected = allCharts.First(c => c.Keymode == targetKeymode);
            var modeCharts = allCharts.Where(c => c.Keymode == targetKeymode).ToList();
            var baseView = UiCapture.BuildVsrgSongSelectView(allCharts);
            var view = baseView with
            {
                Selected = selected,
                Theme = selected,
                SetCharts = modeCharts,
                Rows = modeCharts,
                TotalRows = modeCharts.Count,
                ActiveTabIndex = scratchMode ? 3 : 1,
                UserPill = SongSelectUserPill.Build("Player", targetKeymode, 16.42),
                ScoringPopover = baseView.ScoringPopover! with { IsOpen = false }
            };

            var ratingChips = new HashSet<string>(allCharts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);

            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(sharedDevice, (uint)width, (uint)height);
            using var renderer = new VeldridRenderer(sharedDevice, (uint)width, (uint)height, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);

            foreach (var (accent, preferences) in AuditAccents.In(shippedSkin, mode))
            {
                var theme = PreviewTheme.For(shippedSkin, preferences);
                var (audit, texts) = DrawAndRecord(
                    renderer,
                    target,
                    $"songselect-vsrg-hero-{(scratchMode ? "7k1" : "4k")}-{mode}-{width}x{height}-{accent}",
                    r =>
                    {
                        r.SetVirtualViewport(SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                        PreviewScreens.SongSelect(r, theme, view, images, SongSelectScreen.CanvasWidth, SongSelectScreen.CanvasHeight);
                    });

                AssertAuditClean(audit, texts, ignoreContrast: f => ratingChips.Contains(f.Text));

                string expectedStrip = PreviewScreens.FormatTopSkillsetsStrip(targetKeymode, selected.Skillsets!.Value);
                Assert.That(texts.Any(t => string.Equals(t.Text, expectedStrip, StringComparison.Ordinal)), Is.True,
                    $"Expected VSRG hero skillset strip \"{expectedStrip}\" to render.");
                if (scratchMode)
                    Assert.That(expectedStrip, Does.Contain("Scratch"));
            }
        }

        private static (UiShotAudit Audit, IReadOnlyList<UiTextRecord> Texts) DrawAndRecord(
            VeldridRenderer renderer,
            OffscreenTarget target,
            string shotName,
            Action<VeldridRenderer> draw)
        {
            var recorder = new UiTextRecorder();
            recorder.Begin();
            UiPainter.Audit = recorder;
            UiPainter.ResetTextSizeTracking();
            try
            {
                renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                draw(renderer);
                renderer.End(present: false);
            }
            finally
            {
                UiPainter.Audit = null;
            }
            var texts = recorder.End();
            return (UiAudits.Run(shotName, texts, UiAuditRules.Default, recorder.Unattributed), texts);
        }

        private static void AssertAuditClean(
            UiShotAudit audit,
            IReadOnlyList<UiTextRecord> texts,
            Func<UiFinding, bool>? ignoreContrast = null)
        {
            Assert.That(audit.TextCount, Is.GreaterThan(0), $"{audit.Shot}: expected rendered UI text");
            Assert.That(audit.Unattributed, Is.EqualTo(0), $"{audit.Shot}: unattributed glyphs found");

            var sizeFails = audit.Findings.Where(f => f.AuditId == "text-size" && f.Severity == UiSeverity.Fail).ToList();
            var contrastFails = audit.Findings
                .Where(f => f.AuditId == "text-contrast" && f.Severity == UiSeverity.Fail && (ignoreContrast == null || !ignoreContrast(f)))
                .ToList();
            var cutWarns = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn).ToList();
            var leakedCodes = texts.Where(t => t.Text.Contains("ERR_", StringComparison.Ordinal)).ToList();

            string Format(IEnumerable<UiFinding> items) =>
                string.Join("\n", items.Select(f => $"  [{f.AuditId}/{f.Severity}] \"{f.Text}\" ({f.Group}; {f.Detail}; measured={f.Measured:0.##}, threshold={f.Threshold:0.##})"));

            Assert.That(sizeFails, Is.Empty, $"{audit.Shot}: text-size failures:\n{Format(sizeFails)}");
            Assert.That(contrastFails, Is.Empty, $"{audit.Shot}: text-contrast failures:\n{Format(contrastFails)}");
            Assert.That(cutWarns, Is.Empty, $"{audit.Shot}: cut-text warnings:\n{Format(cutWarns)}");
            Assert.That(leakedCodes, Is.Empty, $"{audit.Shot}: internal error code leaked in UI");
        }
    }
}
