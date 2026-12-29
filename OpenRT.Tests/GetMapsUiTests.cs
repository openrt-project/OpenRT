using System.Net;
using System.Net.Http;
using System.Numerics;
using Newtonsoft.Json.Linq;
using OpenRT.Accounts;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.MapDownloads;
using OpenRT.Tests.MapDownloads;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The page of maps over the stand-in server, drawn by the real renderer: what the pointer does on it, and what a frame costs.</summary>
    [TestFixture]
    public class GetMapsUiTests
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

        /// <summary>The page over the stand-in server, drawn by the real renderer, with a pointer to use on it.</summary>
        private sealed class Drawn : IDisposable
        {
            private readonly Func<PreviewChart, UiSkin> theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Light });

            public Drawn(params FakeMap[] maps)
                : this(signedIn: true, maps)
            {
            }

            public Drawn(bool signedIn, params FakeMap[] maps)
            {
                Maps = new GetMapsWorld(signedIn);
                // Measured after the downloads of an earlier run are taken up. Each makes a new frame, so a test starts after both.
                Maps.World.Disk.Free = 1L << 40;
                Maps.OpenWith(maps);
                // The sign-in card's model has no free space, so the service is asked.
                Maps.Until(() => Maps.World.Service.FreeBytes != null, "the free space");
                // The page looks at it once a second of its own clock; this step reaches the next look.
                Maps.Step(1000.0);
                Draw();
            }

            public GetMapsWorld Maps { get; }
            public GetMapsScreen Screen => Maps.Screen;

            public IReadOnlyList<UiTextRecord> Draw()
            {
                Maps.Step();
                var (_, texts) = canvas!.DrawAndRecord("get-maps-pointer", r => Screen.Draw(r, theme, canvas.Images, Chart));
                return texts;
            }

            public bool Shows(GetMapsHitKind kind, int index = -1) => Screen.Hits.Any(h => h.Kind == kind && (index < 0 || h.Index == index));

            public Vector2 Centre(GetMapsHitKind kind, int index = -1)
            {
                var rect = Screen.Hits.First(h => h.Kind == kind && (index < 0 || h.Index == index)).Rect;
                return new Vector2(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
            }

            /// <summary>A press and release on what the last frame drew, then the next frame.</summary>
            public void Click(GetMapsHitKind kind, int index = -1)
            {
                var at = Centre(kind, index);
                Screen.PointerDown(at);
                Screen.PointerUp(at);
                Draw();
            }

            public void Until(Func<bool> condition, string what) => HangGuard.Until(() =>
            {
                Draw();
                return condition();
            }, what);

            public void Dispose() => Maps.Dispose();
        }

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        [Test]
        public void ThePointerMarksDownloadsPlaysAndWorksTheDownloads()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1), Map(2), Map(3));
            var never = new TaskCompletionSource();
            page.Maps.World.Server.Hold = (0, never.Task);

            page.Click(GetMapsHitKind.Card, 1);
            Assert.That(page.Maps.Model.Current?.Number, Is.EqualTo(2));
            page.Click(GetMapsHitKind.CardAction, 0);
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            page.Until(() => page.Shows(GetMapsHitKind.QueuePause, 0), "the download in the list");

            page.Click(GetMapsHitKind.QueuePause, 0);
            page.Until(() => page.Maps.Model.AllPaused, "it to be paused");
            page.Click(GetMapsHitKind.QueuePause, 0);
            page.Until(() => !page.Maps.Model.AllPaused, "it to go on");
            page.Click(GetMapsHitKind.CardCancel, 0);
            page.Until(() => page.Maps.Model.Queue.Count == 0, "it to be cancelled");

            never.SetResult();
            page.Maps.World.Server.Hold = null;
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Map);
            page.Until(() => page.Shows(GetMapsHitKind.DetailAction), "the button of the details");
            // The press on the first map's button marked it, so the details are of that map.
            page.Click(GetMapsHitKind.DetailAction);
            page.Until(() => page.Maps.Model.Owned.Contains(1), "the marked map to arrive");
            page.Click(GetMapsHitKind.DetailAction);
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            page.Until(() => page.Shows(GetMapsHitKind.QueuePlay, 0), "Play in the list of downloads");
            page.Click(GetMapsHitKind.QueuePlay, 0);
            Assert.That(page.Maps.Played.Select(m => m.Number), Is.EqualTo(new[] { 1L, 1L }));
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.ClearFinished);
            page.Until(() => page.Maps.Model.Queue.Count == 0, "the finished to leave the list");
        }

        [Test]
        public void ThePointerWorksEveryButtonOfTheDownloads()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Enumerable.Range(1, 40).Select(i => Map(i)).ToArray());
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var missing = new HashSet<long> { 1, 2 };
            page.Maps.Intercept = request => missing.Any(n => request.RequestUri!.AbsolutePath.EndsWith($"/{n}/versions/1/files", StringComparison.Ordinal))
                ? FakeMapServer.Status(HttpStatusCode.NotFound) : null;
            page.Maps.World.Server.Hold = (0, release.Task);
            var queue = page.Maps.World.Service.Downloads;
            for (int number = 1; number <= 40; number++) queue.Add(page.Maps.World.Listed(Map(number)));
            page.Until(() => page.Maps.Model.Summary.Failed == 2 && page.Maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == 3,
                "two to fail and three to run");
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            Assert.That(page.Shows(GetMapsHitKind.DetailAction), Is.False);

            // The seventh waits behind the sixth.
            page.Screen.PointerMoved(page.Centre(GetMapsHitKind.QueueFirst, 6));
            page.Draw();
            Assert.That(page.Draw().Select(t => t.Text), Does.Contain(Texts.GetMaps.DownloadNext()), "a box says what the arrow does");
            page.Click(GetMapsHitKind.QueueFirst, 6);
            Assert.That(queue.Items[5].Number, Is.EqualTo(7));
            page.Click(GetMapsHitKind.QueuePause, 5);
            Assert.That(queue.Items[5].State, Is.InstanceOf<DownloadState.Paused>());
            page.Click(GetMapsHitKind.QueuePause, 5);
            Assert.That(queue.Items[5].State, Is.InstanceOf<DownloadState.Queued>());
            page.Click(GetMapsHitKind.QueueCancel, 5);
            Assert.That(queue.Items.Any(i => i.Number == 7), Is.False);

            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.PauseAll);
            page.Until(() => page.Maps.Model.AllPaused, "all to stop");
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.PauseAll);
            page.Until(() => page.Maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == 3, "three to run again");

            // The failed ones stand under all that wait.
            Assert.That(page.Shows(GetMapsHitKind.QueueRetry), Is.False);
            var area = page.Screen.Hits.Single(h => h.Kind == GetMapsHitKind.QueueArea).Rect;
            float maps = page.Maps.Model.Scroll;
            page.Screen.Wheel(-100f, new Vector2(area.X + 50f, area.Y + 300f));
            page.Draw();
            Assert.That(page.Maps.Model.Scroll, Is.EqualTo(maps), "the maps stay");
            page.Click(GetMapsHitKind.QueueRetry, 0);
            Assert.That(queue.Items[0].State, Is.Not.InstanceOf<DownloadState.Failed>());
            page.Until(() => queue.Items[0].State is DownloadState.Failed or DownloadState.Queued, "it to fail again or to wait for a place");

            for (int number = 3; number <= 40; number++) queue.Cancel(number);
            page.Until(() => page.Maps.Model.Queue.Count == 2 && page.Maps.Model.Summary.Failed == 2, "only the failed ones to be left");
            missing.Clear();
            release.SetResult();
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.RetryAll);
            page.Until(() => page.Maps.Model.Queue.All(j => j.Finished), "both to arrive");

            // One more, held, keeps the finished ones folded.
            page.Maps.World.Server.Hold = (0, new TaskCompletionSource().Task);
            queue.Add(page.Maps.World.Listed(Map(3)));
            page.Screen.PointerMoved(new Vector2(300f, 300f));
            page.Draw();
            page.Maps.Step(1_000.0);
            page.Draw();
            Assert.That(page.Shows(GetMapsHitKind.QueuePlay), Is.False);
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.ShowFinished);
            page.Click(GetMapsHitKind.QueuePlay, 1);
            Assert.That(page.Maps.Played.Single().Number, Is.EqualTo(2));
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.ShowFinished);
            Assert.That(page.Shows(GetMapsHitKind.QueuePlay), Is.False, "folded again");
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.ClearFinished);
            Assert.That(page.Maps.Model.Queue.Single().Item.Number, Is.EqualTo(3));

            // A map that is pressed shows its facts.
            page.Click(GetMapsHitKind.Card, 1);
            Assert.That(page.Maps.Model.Side, Is.EqualTo(GetMapsSide.Map));
        }

        [Test]
        public void ThePointerAnswersTheQuestionBeforeAllAreCancelled()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Enumerable.Range(1, 5).Select(i => Map(i)).ToArray());
            page.Maps.World.Server.Hold = (0, new TaskCompletionSource().Task);
            var queue = page.Maps.World.Service.Downloads;
            for (int number = 1; number <= 5; number++) queue.Add(page.Maps.World.Listed(Map(number)));
            page.Until(() => page.Maps.Model.Queue.Count == 5, "the downloads");
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            var cancel = page.Centre(GetMapsHitKind.QueueCancel, 4);

            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.CancelAll);
            Assert.That(page.Draw().Select(t => t.Text), Does.Contain("Cancel 5 downloads?"));
            // On a download that the question dims.
            page.Screen.PointerDown(cancel);
            page.Screen.PointerUp(cancel);
            page.Draw();
            Assert.That((page.Maps.Model.Panel, queue.Items.Count), Is.EqualTo((GetMapsPanel.CancelAll, 5)));
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.KeepDownloads);
            Assert.That((page.Maps.Model.Panel, queue.Items.Count), Is.EqualTo((GetMapsPanel.None, 5)));

            // A press on something else takes the question back and does what it is aimed at.
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.CancelAll);
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Map);
            Assert.That((page.Maps.Model.Panel, page.Maps.Model.Side), Is.EqualTo((GetMapsPanel.None, GetMapsSide.Map)));

            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.CancelAll);
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.ConfirmCancelAll);
            Assert.That(queue.Items, Is.Empty);
            Assert.That(page.Draw().Select(t => t.Text), Does.Contain(Texts.GetMaps.NoDownloadsHeading()), "the tab stays, and is empty");
        }

        [Test]
        public void TheQuestionBeforeAllAreCancelledGoesWithItsPage()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Enumerable.Range(1, 3).Select(i => Map(i)).ToArray());
            page.Maps.World.Server.Hold = (0, new TaskCompletionSource().Task);
            var queue = page.Maps.World.Service.Downloads;
            for (int number = 1; number <= 3; number++) queue.Add(page.Maps.World.Listed(Map(number)));
            page.Until(() => page.Maps.Model.Queue.Count == 3, "the downloads");
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? FakeMapServer.Status(HttpStatusCode.ServiceUnavailable) : null;

            // The search waits for a pause in the typing, and is refused while the question is there.
            page.Screen.HandleText('i');
            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.CancelAll);
            Assert.That(page.Maps.Model.Panel, Is.EqualTo(GetMapsPanel.CancelAll));
            page.Until(() => page.Maps.Model.Page == GetMapsPage.Closed, "the page that says so");

            Assert.That(page.Maps.Model.Panel, Is.EqualTo(GetMapsPanel.None));
            page.Maps.Press(Key.Right);
            page.Maps.Press(Key.Enter);
            Assert.That((page.Maps.PlayedOwn, queue.Items.Count), Is.EqualTo((1, 3)), "the keys work the buttons of the page");
        }

        [Test]
        public void ThePanelOfTheAccountStaysWhenThePageCannotBeUsed()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Enumerable.Range(1, 3).Select(i => Map(i)).ToArray());
            page.Maps.World.Server.Hold = (0, new TaskCompletionSource().Task);
            var queue = page.Maps.World.Service.Downloads;
            for (int number = 1; number <= 3; number++) queue.Add(page.Maps.World.Listed(Map(number)));
            page.Until(() => page.Maps.Model.Queue.Count == 3, "the downloads");
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? FakeMapServer.Status(HttpStatusCode.ServiceUnavailable) : null;

            // The keys are on a download while the pointer opens the panel.
            page.Screen.HandleText('i');
            page.Maps.Press(Key.J, ModifierKeys.Control);
            Assert.That(page.Maps.Model.Focus, Is.EqualTo(GetMapsFocus.Queue));
            page.Click(GetMapsHitKind.UserPill);
            Assert.That(page.Maps.Model.Panel, Is.EqualTo(GetMapsPanel.Account));
            page.Until(() => page.Maps.Model.Page == GetMapsPage.Closed, "the page that says so");

            Assert.That(page.Maps.Model.Panel, Is.EqualTo(GetMapsPanel.Account));
            page.Maps.Press(Key.Escape);
            Assert.That(page.Maps.Model.Panel, Is.EqualTo(GetMapsPanel.None));
        }

        [Test]
        public void ADownloadThatHasJustFinishedOffersNothingToShow()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1), Map(2));
            page.Maps.World.Server.Hold = (1, new TaskCompletionSource().Task);
            var queue = page.Maps.World.Service.Downloads;
            queue.Add(page.Maps.World.Listed(Map(1)));
            // With a byte of it here, the first is held whatever holds the next one.
            page.Until(() => queue.Items[0].ReceivedBytes > 0, "the first to begin");
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            page.Maps.World.Server.Hold = (1, second.Task);
            queue.Add(page.Maps.World.Listed(Map(2)));
            page.Click(GetMapsHitKind.SideTab, (int)GetMapsSide.Downloads);
            var area = GetMapsView.DownloadsArea;
            page.Screen.PointerMoved(new Vector2(area.X + 40f, area.Y + 200f));
            page.Until(() => page.Maps.Model.Queue.Count(j => j.Item.State is DownloadState.Downloading) == 2, "both to run");

            second.SetResult();
            page.Until(() => page.Maps.Model.Queue.Any(j => j.Finished), "one to finish");
            Assert.That((page.Shows(GetMapsHitKind.Button, (int)GetMapsButton.ShowFinished), page.Shows(GetMapsHitKind.Button, (int)GetMapsButton.ClearFinished)),
                Is.EqualTo((false, true)));

            page.Screen.PointerMoved(new Vector2(300f, 300f));
            page.Draw();
            page.Maps.Step(1_000.0);
            page.Draw();
            Assert.That(page.Shows(GetMapsHitKind.Button, (int)GetMapsButton.ShowFinished), Is.True, "in its own list it can be folded");
        }

        [Test]
        public void ThePointerWorksTheSearchRowAndItsFilters()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1));

            page.Click(GetMapsHitKind.Sort, (int)MapSort.Rating);
            page.Until(() => page.Maps.Queries[^1].Contains("sort=rating&order=asc", StringComparison.Ordinal), "by difficulty");

            var track = page.Screen.Hits.First(h => h.Kind == GetMapsHitKind.Range).Rect;
            var low = page.Centre(GetMapsHitKind.Lowest);
            page.Screen.PointerDown(low);
            page.Screen.PointerMoved(new Vector2(track.X + track.Width / 2f, low.Y));
            int asked = page.Maps.Queries.Count;
            // Past the pause that typed words wait for.
            page.Maps.Step(400.0);
            page.Draw();
            Assert.That(page.Maps.Queries.Count, Is.EqualTo(asked), "nothing is asked while the handle is held");
            // A question reaches the server from a worker; the search knows of it at once.
            Assert.That(page.Maps.World.Service.Search.State.Query!.MinRating, Is.Null, "nothing is asked while the handle is held");
            page.Screen.PointerUp(new Vector2(track.X + track.Width / 2f, low.Y));
            page.Until(() => page.Maps.Queries[^1].Contains("min_rating=30", StringComparison.Ordinal), "the range");

            page.Click(GetMapsHitKind.Unowned);
            Assert.That(page.Maps.Model.UnownedOnly, Is.True);
            page.Click(GetMapsHitKind.FiltersButton);
            page.Click(GetMapsHitKind.FilterRow, (int)GetMapsFilter.Explicit);
            Assert.That(page.Screen.Panel, Is.EqualTo(GetMapsPanel.Filters), "a press inside keeps it open");
            Assert.That(page.Maps.Model.Explicit, Is.False);
            page.Click(GetMapsHitKind.Layout, 1);
            Assert.That(page.Screen.Panel, Is.EqualTo(GetMapsPanel.None), "a press beside it closes it and still counts");
            Assert.That(page.Maps.Model.Grid, Is.False);
            page.Click(GetMapsHitKind.Clear);
            Assert.That(page.Maps.Model.FiltersOn, Is.False);
            Assert.That(page.Maps.Model.Explicit, Is.False, "the switch stays");
        }

        // The keyboard is on the warning when the pointer opens the filters, and the warning goes with its download.
        [Test]
        public void TheFirstEnterInTheFiltersActsAfterTheLineBehindThemWent()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1), Map(2));
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(12), "ERR_DAILY_LIMIT")
                : null;
            page.Maps.World.Add(Map(1));
            page.Until(() => page.Maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            page.Maps.Focus(GetMapsFocus.Banner);
            page.Draw();
            page.Click(GetMapsHitKind.FiltersButton);
            Assert.That((page.Screen.Panel, page.Screen.Focus), Is.EqualTo((GetMapsPanel.Filters, GetMapsFocus.Banner)));

            page.Maps.World.Service.Downloads.Cancel(1);
            page.Until(() => page.Maps.Model.Banner == GetMapsBanner.None, "the end of the warning");
            Assert.That(page.Maps.Model.Length, Is.Zero);
            page.Maps.Press(Key.Enter);

            Assert.That(page.Maps.Model.Length, Is.EqualTo(1), "the first row of the filters");
        }

        [Test]
        public void AClickTakesTheFocusFromWhereTheLineWas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1), Map(2));
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(12), "ERR_DAILY_LIMIT")
                : null;
            page.Maps.World.Add(Map(1));
            page.Until(() => page.Maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            page.Maps.Focus(GetMapsFocus.Banner);
            page.Maps.World.Service.Downloads.Cancel(1);
            page.Until(() => page.Maps.Model.Banner == GetMapsBanner.None, "the end of the warning");
            Assert.That(page.Maps.Model.Focus, Is.Null);

            page.Draw();
            page.Click(GetMapsHitKind.Layout, 1);

            Assert.That((page.Maps.Model.Grid, page.Maps.Model.Focus), Is.EqualTo((false, (GetMapsFocus?)GetMapsFocus.List)));
        }

        [Test]
        public void ThePointerWorksTheSignInCardAndNoDrawnTextHoldsThePassword()
        {
            const string Password = "an invented passphrase";
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(signedIn: false, Map(1));
            void Part(GetMapsSignInPart part) => page.Click(GetMapsHitKind.SignIn, (int)part);
            void Write(string text)
            {
                foreach (char character in text) page.Screen.HandleText(character);
                page.Draw();
            }

            Part(GetMapsSignInPart.Name);
            Write("Invented_Player");
            Part(GetMapsSignInPart.Password);
            Write(Password);
            var masked = page.Draw().Select(t => t.Text).ToList();
            Part(GetMapsSignInPart.Reveal);
            Assert.That(page.Maps.Model.SignIn!.ShowPassword, Is.True);
            var shown = page.Draw().Select(t => t.Text).ToList();
            Part(GetMapsSignInPart.Stay);
            Assert.That(page.Maps.Model.SignIn!.Stay, Is.False);
            Part(GetMapsSignInPart.Forgot);
            Part(GetMapsSignInPart.Register);

            Assert.Multiple(() =>
            {
                Assert.That(masked.Concat(shown), Has.None.Contains("invented").And.None.Contains("phrase"));
                Assert.That(shown.Count(t => t.Length == 1), Is.GreaterThanOrEqualTo(Password.Length - 2), "letter by letter");
                Assert.That(page.Maps.OpenedPages, Has.Count.EqualTo(2));
            });
            Part(GetMapsSignInPart.Submit);
            page.Until(() => page.Maps.World.Account.State is AccountState.SignedIn, "the sign-in");
        }

        [Test]
        public void ThePointerGivesUpASignInOnItsWay()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(signedIn: false, Map(1));
            using var answer = new ManualResetEventSlim();
            page.Maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/v1/game/sessions") answer.Wait(HangGuard.Limit);
                return null;
            };
            void Part(GetMapsSignInPart part) => page.Click(GetMapsHitKind.SignIn, (int)part);
            foreach (char character in "Invented_Player") page.Screen.HandleText(character);
            page.Draw();
            Part(GetMapsSignInPart.Password);
            foreach (char character in "an invented passphrase") page.Screen.HandleText(character);
            page.Draw();
            Part(GetMapsSignInPart.Submit);
            Assert.That(page.Maps.Model.SignIn!.Stage, Is.EqualTo(SignInStage.Checking));

            Part(GetMapsSignInPart.Submit);
            answer.Set();

            Assert.That(page.Maps.World.Account.State, Is.InstanceOf<AccountState.SignedOut>());
        }

        [Test]
        public void ThePlayerCardOpensTheAccountsPanelWhichThePointerWorks()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn(Map(1));
            void Row(GetMapsAccountRow row) => page.Click(GetMapsHitKind.AccountRow, (int)row);

            page.Click(GetMapsHitKind.UserPill);
            Assert.That(page.Screen.Panel, Is.EqualTo(GetMapsPanel.Account));
            page.Click(GetMapsHitKind.UserPill);
            Assert.That(page.Screen.Panel, Is.EqualTo(GetMapsPanel.None), "a second press closes it");

            page.Click(GetMapsHitKind.UserPill);
            Row(GetMapsAccountRow.SignOutEverywhere);
            Row(GetMapsAccountRow.KeepSignedIn);
            Row(GetMapsAccountRow.Profile);
            Assert.That(page.Maps.OpenedProfile, Is.EqualTo(1));

            page.Click(GetMapsHitKind.UserPill);
            Row(GetMapsAccountRow.SignOut);
            Assert.That(page.Maps.Model.Page, Is.EqualTo(GetMapsPage.SignIn));
            page.Click(GetMapsHitKind.UserPill);
            Assert.That(page.Maps.OpenedProfile, Is.EqualTo(2), "signed out, the card opens the profile as ever");
        }

        [Test]
        public void TheWheelScrollsAndAPageAtRestKeepsItsParts()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn();
            page.Maps.Screen.Close();
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? GetMapsWorld.Listing(200, request.RequestUri!) : null;
            page.Maps.Screen.Open();
            page.Screen.HandleText('a');
            page.Maps.Step(400.0);
            page.Until(() => page.Maps.Model.Cards.Count >= 50 && page.Shows(GetMapsHitKind.Card), "the list");
            // The counts and the free space come on their own, and each makes a new frame when it does.
            page.Until(() => page.Maps.World.Service.Search.Counts != null && page.Maps.Model.Free != null, "the counts and the free space");

            var parts = page.Screen.Hits;
            page.Draw();
            Assert.That(page.Screen.Hits, Is.SameAs(parts), "nothing changed, so no list is built");

            var over = page.Centre(GetMapsHitKind.ResultsArea);
            for (int i = 0; i < 4; i++) page.Screen.Wheel(-1f, over);
            page.Until(() => page.Maps.Model.Scroll >= 4 * 0.5f * GetMapsView.GridPitch - 1f, "the list to have scrolled");
            Assert.That(page.Screen.Hits.Where(h => h.Kind == GetMapsHitKind.Card).Min(h => h.Index), Is.GreaterThanOrEqualTo(4));
        }

        [Test]
        public void TheLinesOfANewListAndOfAScrollAreNotDrawnInTheDrawCall()
        {
            // The fixture's tests share one glyph atlas, so a title another test has drawn would be there at once.
            const string OwnTitle = "Deferred Song ";
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn();
            page.Maps.Screen.Close();
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? GetMapsWorld.Listing(200, request.RequestUri!, OwnTitle) : null;
            var atlas = canvas.Renderer.FontAtlas;
            atlas.DeferredRasterisation = true;
            // Nothing may wait for a frame's share, so that a line drawn in its call is one the page did not leave to the workers.
            atlas.SyncBudgetMs = 0.0;
            try
            {
                page.Screen.Open();
                // A list that was asked before is not asked again, so the question is another one.
                page.Screen.HandleText('a');
                page.Maps.Step(400.0);
                page.Maps.Until(() => page.Maps.Model.Cards.Count >= 50, "the list");

                var first = page.Draw().Select(t => t.Text).ToList();
                Assert.That(first, Does.Contain(Texts.GetMaps.ScreenName()), "what never changes is there at once");
                Assert.That(first.Where(t => t.StartsWith(OwnTitle, StringComparison.Ordinal)), Is.Empty);
                page.Until(() => page.Draw().Any(t => t.Text == OwnTitle + "2"), "the titles from the workers");

                var over = page.Centre(GetMapsHitKind.ResultsArea);
                for (int i = 0; i < 12; i++) page.Screen.Wheel(-1f, over);
                for (int i = 0; i < 40; i++) page.Maps.Step();
                var scrolled = page.Draw().Select(t => t.Text).ToList();
                Assert.That(scrolled.Where(t => t.StartsWith(OwnTitle + "3", StringComparison.Ordinal)), Is.Empty,
                    "the titles that have just scrolled into view");
                page.Until(() => page.Draw().Any(t => t.Text == OwnTitle + "30"), "them from the workers");
            }
            finally
            {
                atlas.DeferredRasterisation = false;
                atlas.SyncBudgetMs = OpenRT.Graphics.Fonts.FontAtlas.DefaultSyncBudgetMs;
            }
        }

        // One page of maps whose every line is its own for each search: the facts and ratings as well as the names.
        private static HttpResponseMessage OwnLines(HttpRequestMessage request)
        {
            int search = request.RequestUri!.Query.Contains("q=ab", StringComparison.Ordinal) ? 2
                : request.RequestUri.Query.Contains("q=a", StringComparison.Ordinal) ? 1 : 0;
            var listed = Enumerable.Range(0, 30).Select(i =>
            {
                var map = FakeMapServer.Listed(new FakeMap
                {
                    Number = search * 100 + i + 1,
                    Title = $"Invented Song {search} {i}",
                    Artist = $"Invented Artist {search} {i}",
                    ChartHashes = new() { (search * 100 + i).ToString("x64") }
                });
                map["author"] = $"Invented Mapper {search} {i}";
                map["length"] = 60 + search * 100 + i;
                map["total_bytes"] = (search * 100 + i + 1) * 1_048_576L;
                map["difficulties"]![0]!["rating"] = search * 30 + i + 0.5;
                return map;
            });
            return FakeMapServer.Json(new JObject { ["maps"] = new JArray(listed), ["next"] = null, ["close_matches"] = new JArray() });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheDrawCallOfANewListMeasuresNoNewLine(bool grid)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn();
            page.Maps.Screen.Close();
            // The second search is answered only once a frame has shown its words in the search box.
            using var second = new ManualResetEventSlim();
            page.Maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath != "/api/v1/maps") return null;
                if (request.RequestUri.Query.Contains("q=ab", StringComparison.Ordinal)) second.Wait();
                return OwnLines(request);
            };
            var atlas = canvas.Renderer.FontAtlas;
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            void Frame()
            {
                page.Maps.Step();
                canvas.Renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
                page.Screen.Draw(canvas.Renderer, theme, canvas.Images, Chart);
                canvas.Renderer.End(present: false);
            }
            void Type(char letter)
            {
                page.Screen.HandleText(letter);
                page.Maps.Step(400.0);
            }
            void Listed(string title) =>
                page.Maps.Until(() => page.Maps.Model.Cards.Count > 0 && page.Maps.Model.Cards[0].Title == title, "the list");
            atlas.DeferredRasterisation = true;
            atlas.SyncBudgetMs = 0.0;
            try
            {
                page.Screen.Open();
                if (!grid)
                {
                    page.Maps.Focus(GetMapsFocus.Layout);
                    page.Maps.Press(Veldrid.Key.Right);
                }
                // The words that stand on every list are measured once, with the first.
                Type('a');
                Listed("Invented Song 1 0");
                for (int i = 0; i < 20; i++) Frame();
                HangGuard.Until(() =>
                {
                    Frame();
                    return atlas.PendingRasterisations == 0;
                }, "the first list to be drawn");
                Type('b');
                Frame();
                second.Set();
                Listed("Invented Song 2 0");

                long before = TextLayout.WidthPassesOnThisThread;
                Frame();

                Assert.That(TextLayout.WidthPassesOnThisThread - before, Is.Zero);
            }
            finally
            {
                second.Set();
                atlas.DeferredRasterisation = false;
                atlas.SyncBudgetMs = OpenRT.Graphics.Fonts.FontAtlas.DefaultSyncBudgetMs;
            }
        }

        [Test]
        public void ThePointerLooksFurtherThanTheMapsThePlayerHas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn();
            page.Maps.Screen.Close();
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? GetMapsWorld.Listing(700, request.RequestUri!) : null;
            page.Maps.World.Library = Enumerable.Range(0, 699).Select(i => new OpenRT.Beatmaps.BeatmapSet
            {
                Difficulties = new() { new OpenRT.Beatmaps.BeatmapDifficulty { ChartHash = i.ToString("x64") } }
            }).ToList();
            page.Screen.Open();
            page.Screen.HandleText('a');
            page.Maps.Step(400.0);
            page.Until(() => page.Maps.Model.Owned.Count >= 50, "the library to be indexed");
            page.Click(GetMapsHitKind.Unowned);
            page.Until(() => page.Shows(GetMapsHitKind.Button, (int)GetMapsButton.LookFurther), "the offer to look further");

            page.Click(GetMapsHitKind.Button, (int)GetMapsButton.LookFurther);

            page.Until(() => page.Maps.Model.Cards.Count == 1, "the one map the player lacks");
        }

        [Test]
        public void ADrawnHostileMapStaysOnTheCanvas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var page = new Drawn();
            var listed = FakeMapServer.Listed(Map(1));
            listed["title"] = new string('W', 100_000);
            listed["artist"] = new string('漢', 100_000);
            listed["author"] = new string('한', 100_000);
            listed["credits"] = new JArray(Enumerable.Range(0, 2000).Select(i => new JObject { ["name"] = new string('c', 1000) }));
            var difficulty = (JObject)((JArray)listed["difficulties"]!)[0];
            listed["difficulties"] = new JArray(Enumerable.Range(0, 4000).Select(i =>
            {
                var one = (JObject)difficulty.DeepClone();
                one["mode"] = (i % 9 + 1) + "k";
                one["name"] = new string('d', 300);
                return one;
            }));
            page.Screen.Close();
            page.Maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? FakeMapServer.Json(new JObject { ["maps"] = new JArray(listed), ["next"] = null, ["close_matches"] = new JArray() })
                : null;
            page.Screen.Open();
            page.Screen.HandleText('a');
            page.Maps.Step(400.0);
            page.Until(() => page.Shows(GetMapsHitKind.Card), "the hostile map");

            page.Draw();
            foreach (var hit in page.Screen.Hits)
            {
                Assert.That(hit.Rect.Right <= GetMapsView.Width && hit.Rect.Bottom <= GetMapsView.Height, $"{hit.Kind} leaves the canvas");
            }
        }
    }
}
