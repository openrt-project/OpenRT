using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The page of maps drawn by the real renderer from made-up states: every one readable, in every window shape.</summary>
    [TestFixture]
    public class GetMapsViewTests
    {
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
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp() => MenuRail.OffersMaps = true;

        [TearDown]
        public void TearDown() => MenuRail.OffersMaps = false;

        private static PreviewChart Chart => UiCapture.BuildVsrgSampleCharts()[0];

        private static readonly string[] States = GetMapsScenes.All().Select(s => s.Name).ToArray();

        private static IEnumerable<TestCaseData> Cases() =>
            from state in States
            from mode in new[] { ThemeMode.Light, ThemeMode.Dark }
            select new TestCaseData(state, mode);

        // The long sample title and artist are cut to their room by design.
        private static bool IsLongSample(string text) =>
            text.Contains("Very Long Voyage", StringComparison.Ordinal) || text.Contains("Lantern Club and", StringComparison.Ordinal);

        private static void AssertReadable(UiShotAudit audit)
        {
            var cut = audit.Findings.Where(f => f.AuditId == "cut-text" && f.Severity == UiSeverity.Warn && !IsLongSample(f.Text)).ToList();
            var other = audit.Findings.Where(f => f.Severity == UiSeverity.Fail && f.AuditId != "cut-text").ToList();
            var codes = audit.Findings.Where(f => f.Text.Contains("ERR_", StringComparison.Ordinal)).ToList();
            string Format(IEnumerable<UiFinding> items) =>
                string.Join("\n", items.Select(f => $"  [{f.AuditId}] \"{f.Text}\" ({f.Detail}; {f.Measured:0.##} of {f.Threshold:0.##})"));

            Assert.Multiple(() =>
            {
                Assert.That(audit.TextCount, Is.GreaterThan(0), audit.Shot);
                Assert.That(audit.Unattributed, Is.Zero, audit.Shot);
                Assert.That(other, Is.Empty, $"{audit.Shot}:\n{Format(other)}");
                Assert.That(cut, Is.Empty, $"{audit.Shot}: cut text:\n{Format(cut)}");
                Assert.That(codes, Is.Empty, audit.Shot);
            });
        }

        [TestCaseSource(nameof(Cases))]
        public void EveryStateIsReadableInEveryAccent(string state, ThemeMode mode)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = GetMapsScenes.All().Single(s => s.Name == state).Model;
            var view = new GetMapsView();

            foreach (var (accent, theme) in canvas.ThemesFor(mode))
            {
                var audit = canvas.DrawAndAudit($"get-maps-{state}-{mode}-{accent}", r =>
                {
                    r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                    view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, null, preview: 0.4);
                });
                AssertReadable(audit);
            }
        }

        // The window shapes of the players, and a screen of twice the pixels as a scaled desktop gives one.
        [TestCase(1280u, 720u)]
        [TestCase(1440u, 1080u)]
        [TestCase(2560u, 1080u)]
        [TestCase(3840u, 2160u)]
        public void EveryStateIsReadableInOtherWindows(uint width, uint height)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, width, height);
            using var renderer = new VeldridRenderer(canvas.Device, width, height, target.Framebuffer.OutputDescription);
            using var images = new UiImageCache(renderer.TextureManager);
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var view = new GetMapsView();

            foreach (var (state, model) in GetMapsScenes.All())
            {
                var recorder = new UiTextRecorder();
                recorder.Begin();
                UiPainter.Audit = recorder;
                try
                {
                    renderer.Begin(target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                    renderer.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                    view.Draw(new UiPainter(renderer, theme(Chart), images), model, null);
                    renderer.End(present: false);
                }
                finally
                {
                    UiPainter.Audit = null;
                }
                var texts = recorder.End();
                AssertReadable(UiAudits.Run($"get-maps-{state}-{width}x{height}", texts, UiAuditRules.Default, recorder.Unattributed));
            }
        }

        [Test]
        public void EveryControlLiesOnTheCanvas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var view = new GetMapsView();

            foreach (var (state, model) in GetMapsScenes.All())
            {
                var hits = new List<GetMapsHit>();
                canvas.DrawAndRecord($"get-maps-hits-{state}", r =>
                {
                    r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                    view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, hits);
                });
                Assert.That(hits, Is.Not.Empty, state);
                foreach (var hit in hits)
                {
                    Assert.That(hit.Rect.X >= 0f && hit.Rect.Right <= GetMapsView.Width && hit.Rect.Y >= 0f && hit.Rect.Bottom <= GetMapsView.Height,
                        $"{state}: {hit.Kind} {hit.Index} leaves the canvas");
                }
            }
        }
    }
}
