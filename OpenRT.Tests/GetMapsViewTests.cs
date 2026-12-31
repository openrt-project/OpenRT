using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.MapDownloads;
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
        private static List<(string Text, RectangleF Box)> TextsOf(string name, GetMapsViewModel model, List<GetMapsHit>? hits = null,
            bool keyboard = false)
        {
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var view = new GetMapsView();
            var (_, texts) = canvas.DrawAndRecord(name, r =>
            {
                r.SetVirtualViewport(GetMapsView.Width, GetMapsView.Height);
                view.Draw(new UiPainter(r, theme(Chart), canvas.Images), model, hits, showFocus: keyboard);
            });
            return texts.Select(t => (t.Text, t.Box)).ToList();
        }

        [TestCase("results")]
        [TestCase("queue")]
        [TestCase("no-free-space-yet")]
        public void TheDailyLimitMovesNothingWhenItIsKnown(string state)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var known = GetMapsScenes.All().Single(s => s.Name == state).Model;
            // With more difficulties than fit, the facts about the map say how much room the box leaves them.
            var map = known.Current!.Map;
            var many = Enumerable.Range(0, 40).Select(i => map.Difficulties[0] with { Name = "Hard " + i }).ToArray();
            known = known with { Current = MapCard.Of(map with { Difficulties = many }) };
            var before = TextsOf($"get-maps-{state}-limit-unknown", known with { DownloadLimit = null });

            var after = TextsOf($"get-maps-{state}-limit-known", known);

            Assert.That(after.Where(t => !before.Contains(t)).Select(t => t.Text),
                Is.EquivalentTo(new[] { Texts.GetMaps.DownloadLimit(), known.DownloadLimit!.Left.Value }));
            Assert.That(before.Where(t => !after.Contains(t)).Select(t => t.Text), Is.Empty);
        }

        [TestCase("results")]
        [TestCase("queue")]
        [TestCase("many-left-today")]
        public void TheDailyLimitStandsWholeInItsBox(string state)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = GetMapsScenes.All().Single(s => s.Name == state).Model;
            var box = GetMapsView.FootPanel;

            var texts = TextsOf($"get-maps-{state}-limit", model);

            var label = texts.Single(t => t.Text == Texts.GetMaps.DownloadLimit()).Box;
            var value = texts.Single(t => t.Text == model.DownloadLimit!.Left.Value).Box;
            var space = texts.Single(t => t.Text == Texts.GetMaps.FreeSpace()).Box;
            Assert.Multiple(() =>
            {
                Assert.That(label.X, Is.EqualTo(space.X), "under the free space");
                Assert.That(label.Y, Is.GreaterThanOrEqualTo(space.Bottom), "not over it");
                Assert.That(value.X, Is.GreaterThan(label.Right + 7f + 15f + 8f), "clear of the label and its mark");
                Assert.That(value.Right, Is.LessThan(box.Right));
                Assert.That(Math.Max(label.Bottom, value.Bottom), Is.LessThan(box.Bottom));
            });
        }

        private static string[] WordsOfTheTip(GetMapsViewModel model) => new[] { model.DownloadLimit!.Allowed.Value, model.DownloadLimit.Taken.Value };

        private static IEnumerable<GetMapsViewModel> PagesWithALimit()
        {
            foreach (var page in new[] { GetMapsScenes.Results(), GetMapsScenes.Choosing(), GetMapsScenes.Downloading(), GetMapsScenes.NoSpace() })
            foreach (var limit in new[] { GetMapsScenes.Limit(150, 2_000), GetMapsScenes.Limit(250, 200), GetMapsScenes.Limit(999_999_999, 999_999_999) })
                yield return page with { DownloadLimit = limit };
        }

        [TestCase("daily-limit", true, true)]
        [TestCase("daily-limit", false, true)]
        [TestCase("cannot-save", true, false)]
        [TestCase("cannot-save", false, false)]
        public void OnlyAMapRefusedForTheDayKeepsTheBoxThatChoosesIt(string state, bool grid, bool offered)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            // The first map is the one whose download failed.
            var model = GetMapsScenes.All().Single(s => s.Name == state).Model;
            var hits = new List<GetMapsHit>();

            TextsOf($"get-maps-{state}-choosing", model with { Grid = grid, Chosen = new HashSet<long> { model.Cards[1].Number } }, hits);

            Assert.That(hits.Any(h => h.Kind == GetMapsHitKind.Pick && h.Index == 1), "beside a chosen map every other shows it");
            Assert.That(hits.Any(h => h.Kind == GetMapsHitKind.Pick && h.Index == 0), Is.EqualTo(offered));
        }

        [Test]
        public void PointingAtTheDailyLimitExplainsItAndMovesNothing()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            foreach (var page in PagesWithALimit())
            {
                var hits = new List<GetMapsHit>();
                var before = TextsOf("get-maps-limit-closed", page, hits);

                var after = TextsOf("get-maps-limit-open", GetMapsScenes.LimitExplained(page));

                var tip = after.Where(t => !before.Contains(t)).ToList();
                // The second text may take several lines.
                Assert.That(string.Join(' ', tip.Select(t => t.Text)), Is.EqualTo(string.Join(' ', WordsOfTheTip(page))));
                float left = tip.Min(t => t.Box.X) - 13f, top = tip.Min(t => t.Box.Y) - 13f;
                float right = tip.Max(t => t.Box.Right) + 13f, bottom = tip.Max(t => t.Box.Bottom) + 13f;
                // Text that a box covers is not recorded.
                Assert.That(before.Where(t => !after.Contains(t)
                    && !(t.Box.X >= left && t.Box.Right <= right && t.Box.Bottom > top && t.Box.Y < bottom)).Select(t => t.Text), Is.Empty);
                var row = hits.Single(h => h.Kind == GetMapsHitKind.DownloadLimit).Rect;
                Assert.That(bottom, Is.LessThan(row.Y), "over its line");
                Assert.That(left >= 0f && right <= GetMapsView.Width && top >= 0f, $"on the canvas: {left} to {right}");
                foreach (var button in hits.Where(h => h.Kind == GetMapsHitKind.DetailAction
                             || (h.Kind == GetMapsHitKind.Button && h.Index == (int)GetMapsButton.DownloadChosen)))
                {
                    bool apart = button.Rect.Right <= left || button.Rect.X >= right || button.Rect.Bottom <= top || button.Rect.Y >= bottom;
                    Assert.That(apart, $"{button.Kind} stays free");
                }
            }
        }

        [Test]
        public void TheDailyLimitIsExplainedOnlyWhereItIsPointedAtAndKnown()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var page = GetMapsScenes.LimitExplained(GetMapsScenes.Results());
            var row = GetMapsView.LimitRow;
            string heading = page.DownloadLimit!.Allowed.Value;
            bool Explains(GetMapsViewModel model, bool keyboard = false) =>
                TextsOf("get-maps-limit", model, keyboard: keyboard).Any(t => t.Text == heading);

            Assert.Multiple(() =>
            {
                Assert.That(Explains(page), "on the line");
                Assert.That(Explains(page with { Hover = new Vector2(row.X + 1f, row.Bottom - 1f) }), "on its corner");
                Assert.That(Explains(page with { Hover = new Vector2(row.X + 40f, row.Y - 2f) }), Is.False, "on the free space");
                Assert.That(Explains(page with { Hover = null }), Is.False);
                Assert.That(TextsOf("get-maps-limit", page with { DownloadLimit = null }),
                    Is.EqualTo(TextsOf("get-maps-limit", page with { DownloadLimit = null, Hover = null })), "nothing is known");

                var focused = page with { Hover = null, Focus = GetMapsFocus.DownloadLimit };
                Assert.That(Explains(focused, keyboard: true), "with the keyboard on it");
                Assert.That(Explains(focused), Is.False, "the pointer is in use again");
            });
        }

        [Test]
        public void ALatePressToPauseOrCancelStartsNoSong()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var model = GetMapsScenes.Downloading();
            var before = new List<GetMapsHit>();
            TextsOf("get-maps-running", model, before);

            // The same list a moment later, while the pointer is on it: everything has arrived.
            var jobs = model.Queue.Select(j => MapJob.Of(j.Item with { State = new DownloadState.Done(DownloadOutcome.Installed) }, null)).ToList();
            var after = new List<GetMapsHit>();
            TextsOf("get-maps-arrived", model with { Queue = jobs, Downloads = model.Downloads.Kept(jobs, model.JobPlaces), Summary = DownloadSummary.Of(jobs) }, after);

            var plays = after.Where(h => h.Kind == GetMapsHitKind.QueuePlay).ToList();
            Assert.That(plays.Count, Is.EqualTo(model.Downloads.Open.Count(r => !r.IsHeading)));
            foreach (var old in before.Where(h => h.Kind is GetMapsHitKind.QueuePause or GetMapsHitKind.QueueCancel))
            {
                Assert.That(plays.Any(h => h.Rect.X < old.Rect.Right && old.Rect.X < h.Rect.Right && h.Rect.Y < old.Rect.Bottom && old.Rect.Y < h.Rect.Bottom),
                    Is.False, $"{old.Kind} {old.Index}");
            }
        }

        [Test]
        public void TheHeadingOfAGroupStaysAtTheTopAndCoversNoButton()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var jobs = Enumerable.Range(1, 60).Select(i => MapJob.Of(new MapDownload(i, 1, "Song " + i, "Artist",
                i <= 40 ? new DownloadState.Queued() : new DownloadState.Failed(DownloadFailure.Connection), 0, 1), null)).ToList();
            var places = jobs.Select((job, at) => (job.Item.Number, at)).ToDictionary(p => p.Number, p => p.at);
            var list = DownloadList.Sorted(jobs, places);
            var model = GetMapsScenes.Results() with
            {
                Side = GetMapsSide.Downloads, Queue = jobs, JobPlaces = places, Downloads = list, Summary = DownloadSummary.Of(jobs)
            };
            var area = GetMapsView.LayoutOf(list, false, false).Open;
            float failedTop = list.Headings[1].Row.Top;

            foreach (var (scroll, heading) in new[]
                     {
                         (0f, Texts.GetMaps.DownloadWaiting()), (100f, Texts.GetMaps.DownloadWaiting()), (failedTop, Texts.GetMaps.FailedHeading()),
                         (failedTop + 200f, Texts.GetMaps.FailedHeading())
                     })
            {
                var hits = new List<GetMapsHit>();
                var texts = TextsOf($"get-maps-heading-{scroll}", model with { QueueScroll = scroll }, hits);
                var top = texts.Where(t => t.Text == heading).Select(t => t.Box).OrderBy(b => b.Y).First();
                Assert.That(top.Y, Is.InRange(area.Y, area.Y + DownloadList.HeadingHeight), $"scrolled by {scroll}");
                foreach (var hit in hits.Where(h => h.Kind is GetMapsHitKind.QueuePause or GetMapsHitKind.QueueCancel or GetMapsHitKind.QueueRetry))
                    Assert.That(hit.Rect.Y, Is.GreaterThanOrEqualTo(area.Y + DownloadList.HeadingHeight), $"{hit.Kind} {hit.Index} at {scroll}");
            }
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
