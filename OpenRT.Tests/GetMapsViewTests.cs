using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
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

        // Where each control of the sign-in card lies in a state of its capture.
        private static Dictionary<GetMapsSignInPart, RectangleF> CardOf(string state)
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var model = GetMapsScenes.All().Single(s => s.Name == state).Model;
            var hits = new List<GetMapsHit>();
            var view = new GetMapsView();
            canvas.DrawAndRecord($"get-maps-place-{state}", r =>
            {
                r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, hits);
            });
            return hits.Where(h => h.Kind == GetMapsHitKind.SignIn).ToDictionary(h => (GetMapsSignInPart)h.Index, h => h.Rect);
        }

        [Test]
        public void TheSignInCardKeepsItsPlaceAndItsButtonsShareARow()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var empty = CardOf("sign-in");
            var checking = CardOf("sign-in-checking");
            var wrong = CardOf("sign-in-wrong");

            Assert.Multiple(() =>
            {
                Assert.That(empty[GetMapsSignInPart.Submit].Y, Is.EqualTo(empty[GetMapsSignInPart.Register].Y), "two buttons, one row");
                Assert.That(empty[GetMapsSignInPart.Stay].Y, Is.EqualTo(empty[GetMapsSignInPart.Forgot].Y), "switch and link, one row");
                Assert.That(empty[GetMapsSignInPart.Stay].Right, Is.LessThan(empty[GetMapsSignInPart.Forgot].X));
                // While it checks, the button that gives up stands where "No account yet?" stood.
                Assert.That(checking[GetMapsSignInPart.Submit], Is.EqualTo(empty[GetMapsSignInPart.Register]));
                // A message pushes down what is under it by its own height, and moves nothing else.
                float message = wrong[GetMapsSignInPart.Name].Y - empty[GetMapsSignInPart.Name].Y;
                Assert.That(message, Is.GreaterThan(0f));
                Assert.That(wrong[GetMapsSignInPart.Submit].Y - empty[GetMapsSignInPart.Submit].Y, Is.EqualTo(message));
                Assert.That(wrong[GetMapsSignInPart.Submit].X, Is.EqualTo(empty[GetMapsSignInPart.Submit].X));
            });
        }

        // The texts of a page and where they stand.
        private static List<(string Text, RectangleF Box)> TextsOf(string name, GetMapsViewModel model)
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var view = new GetMapsView();
            var (_, texts) = canvas.DrawAndRecord(name, r =>
            {
                r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, null);
            });
            return texts.Select(t => (t.Text, t.Box)).ToList();
        }

        [TestCase("results")]
        [TestCase("queue")]
        [TestCase("no-free-space-yet")]
        public void TheDownloadsLeftTodayMoveNothingWhenTheyAreKnown(string state)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var known = GetMapsScenes.All().Single(s => s.Name == state).Model;
            // With more difficulties than fit, the facts about the map say how much room the box leaves them.
            var map = known.Current!.Map;
            var many = Enumerable.Range(0, 40).Select(i => map.Difficulties[0] with { Name = "Hard " + i }).ToArray();
            known = known with { Current = MapCard.Of(map with { Difficulties = many }) };
            var before = TextsOf($"get-maps-{state}-left-unknown", known with { TodayLine = null });

            var after = TextsOf($"get-maps-{state}-left-known", known);

            Assert.That(after.Where(t => !before.Contains(t)).Select(t => t.Text),
                Is.EquivalentTo(new[] { Texts.GetMaps.LeftToday(), known.TodayLine!.Value }));
            Assert.That(before.Where(t => !after.Contains(t)).Select(t => t.Text), Is.Empty);
        }

        [TestCase("results")]
        [TestCase("queue")]
        [TestCase("many-left-today")]
        public void TheDownloadsLeftTodayStandWholeInTheirBox(string state)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = GetMapsScenes.All().Single(s => s.Name == state).Model;
            var box = GetMapsView.QueuePanel(model.Queue.Count);

            var texts = TextsOf($"get-maps-{state}-left", model);

            var label = texts.Single(t => t.Text == Texts.GetMaps.LeftToday()).Box;
            var value = texts.Single(t => t.Text == model.TodayLine!.Value).Box;
            var space = texts.Single(t => t.Text == Texts.GetMaps.FreeSpace()).Box;
            Assert.Multiple(() =>
            {
                Assert.That(label.X, Is.EqualTo(space.X), "under the free space");
                Assert.That(label.Y, Is.GreaterThanOrEqualTo(space.Bottom), "not over it");
                Assert.That(value.X, Is.GreaterThan(label.Right + 8f), "beside each other");
                Assert.That(value.Right, Is.LessThan(box.Right));
                Assert.That(Math.Max(label.Bottom, value.Bottom), Is.LessThan(box.Bottom));
            });
        }

        [Test]
        public void TheAccountsPanelKeepsLongWordsInside()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            const string Long = "a sentence far too long for the narrow panel under the card of a player";
            using var folder = new TextFolder();
            folder.Write(TextSet.English, "account", string.Join("\n", new[]
            {
                "local-profile", "signed-in", "sign-out", "sign-out-all", "sign-out-all-question", "keep-signed-in"
            }.Select(key => $"account-{key} = {key} {Long}")) + "\n");
            using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var view = new GetMapsView();

            foreach (bool asking in new[] { false, true })
            {
                var hits = new List<GetMapsHit>();
                var (_, texts) = canvas.DrawAndRecord($"get-maps-account-long-{asking}", r =>
                {
                    r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                    view.Draw(new UiPainter(r, theme(Chart), canvas.Images), GetMapsScenes.AccountOpen(asking), hits);
                });
                var panel = hits.First(h => h.Kind == GetMapsHitKind.PanelArea).Rect;
                var inside = texts.Where(t => panel.Contains(new System.Numerics.Vector2(t.Box.X, t.Box.Y + t.Box.Height / 2f))).ToList();

                Assert.That(inside, Is.Not.Empty);
                Assert.That(inside.Where(t => t.Box.Right > panel.Right).Select(t => t.Text), Is.Empty, "words run out of the panel");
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
