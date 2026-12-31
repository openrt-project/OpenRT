using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>
    /// The downloads left today where answers cross and where the server changes its mind. The stand-in makes an answer at one
    /// moment and a test hands it over at another, as a slow line does.
    /// </summary>
    [TestFixture]
    public class DownloadsLeftCrossingTests
    {
        private const string Friend = "Invented_Friend", FriendsPassword = "another invented passphrase";

        private static readonly DateTimeOffset Noon = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

        // Set on a thread while it fetches the stand-in's own answer from inside an intercepted question.
        [ThreadStatic]
        private static bool fetching;

        private GetMapsWorld maps = null!;

        [SetUp]
        public void SetUp() => Begin(signedIn: true);

        [TearDown]
        public void TearDown() => maps.Dispose();

        private FakeMapServer Server => maps.World.Server;
        private AccountService Account => maps.World.Account;
        private DownloadQueue Downloads => maps.World.Service.Downloads;

        private string? Line => maps.Model.DownloadLimit?.Left.Value;
        private string? Allowed => maps.Model.DownloadLimit?.Allowed.Value;
        private string? Taken => maps.Model.DownloadLimit?.Taken.Value;

        private static string Left(long left, long allowance = 2_000) => Texts.GetMaps.LeftOfAllowance(left, allowance);

        // What the line says when it is right.
        private string LeftOnTheServer => Left(Math.Max(0, Server.Allowance!.Value - Server.Taken()), Server.Allowance.Value);

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        private static bool IsAccount(HttpRequestMessage request) => request.RequestUri!.AbsolutePath == "/api/v1/me";

        private static bool IsFiles(HttpRequestMessage request) =>
            request.RequestUri!.AbsolutePath.StartsWith("/api/v1/maps/", StringComparison.Ordinal)
            && request.RequestUri.AbsolutePath.EndsWith("/files", StringComparison.Ordinal);

        private void Begin(bool signedIn)
        {
            maps = new GetMapsWorld(signedIn);
            maps.World.At = Noon;
            Server.Allowance = 2_000;
            Server.Take(150);
        }

        private void Open()
        {
            maps.OpenWith(Map(1), Map(2), Map(3));
            maps.Until(() => Line == Left(1_850), "the number of the server");
        }

        private void OpenAgain()
        {
            maps.Screen.Close();
            maps.Screen.Open();
        }

        private bool Ended(long number) => maps.World.State(number) is DownloadState.Done or DownloadState.Failed;

        private void Fetch(params long[] numbers)
        {
            foreach (long number in numbers) maps.World.Add(Map(number));
            maps.Until(() => numbers.All(Ended), "the downloads to end");
            maps.Step();
        }

        // Steps in which every question that is due is sent, and its answer taken.
        private void Settle()
        {
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < 20; i++) maps.Step();
                maps.Until(() => Account.Pending == null, "the open question");
            }
            maps.Step();
        }

        // The day is used up, and the server refuses these.
        private void RefuseAll(params long[] numbers)
        {
            Server.Take((int)(Server.Allowance!.Value - Server.Taken()));
            Fetch(numbers);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            Settle();
        }

        private void BeginTheNextDay()
        {
            maps.World.At = Noon.AddHours(12);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DownloadsAgain, "the line that offers the refused downloads");
        }

        private HttpResponseMessage AnswerNow(HttpRequestMessage request)
        {
            fetching = true;
            try
            {
                using var server = new HttpMessageInvoker(Server, disposeHandler: false);
                return server.SendAsync(request, CancellationToken.None).GetAwaiter().GetResult();
            }
            finally
            {
                fetching = false;
            }
        }

        /// <summary>One answer that is made when the question reaches the server and arrives when the test lets it.</summary>
        private sealed class SlowAnswer : IDisposable
        {
            private readonly ManualResetEventSlim made = new(), arrives = new();
            private int questions;

            public bool TakesOne() => Interlocked.Increment(ref questions) == 1;

            public void Hold()
            {
                made.Set();
                HangGuard.Wait(arrives, "the test to let an answer arrive");
            }

            public void UntilMade() => HangGuard.Wait(made, "the server to make its answer");

            public void Arrive() => arrives.Set();

            // A test that failed half way must not leave a worker waiting.
            public void Dispose() => arrives.Set();
        }

        // The first question of this kind from now on gets its answer late.
        private SlowAnswer Slow(Func<HttpRequestMessage, bool> which)
        {
            var slow = new SlowAnswer();
            maps.Intercept = request =>
            {
                if (fetching || !which(request) || !slow.TakesOne()) return null;
                var answer = AnswerNow(request);
                slow.Hold();
                return answer;
            };
            return slow;
        }

        // ---------------------------------------------------------------- the next day

        // The focus is on the warning when the day begins.
        [TestCase(true)]
        [TestCase(false, Description = "the server gives no answer")]
        public void AtMidnightTheWarningStaysUntilTheNumberOfTheNewDayIsThere(bool answers)
        {
            Open();
            RefuseAll(1, 2, 3);
            maps.Focus(GetMapsFocus.Banner);
            using var number = new SlowAnswer();
            maps.Intercept = request =>
            {
                if (fetching || !IsAccount(request)) return null;
                var answer = answers ? AnswerNow(request) : FakeMapServer.Status(HttpStatusCode.BadGateway);
                number.Hold();
                return answer;
            };

            maps.World.At = Noon.AddHours(12);
            maps.Step();
            number.UntilMade();
            maps.Step();
            Assert.That((maps.Model.Banner, maps.Screen.Focus), Is.EqualTo((GetMapsBanner.DailyLimit, GetMapsFocus.Banner)));

            number.Arrive();
            maps.Until(() => maps.Model.Banner != GetMapsBanner.DailyLimit, "the end of the warning");
            if (!answers)
            {
                Assert.That((maps.Model.Banner, maps.Model.Focus), Is.EqualTo((GetMapsBanner.None, (GetMapsFocus?)null)));
                maps.Intercept = null;
                maps.World.At = maps.World.Now.AddMinutes(1);
                maps.Until(() => maps.Model.Banner != GetMapsBanner.None, "the number a minute later");
            }
            Assert.That((maps.Model.Banner, maps.Model.Focus), Is.EqualTo((GetMapsBanner.DownloadsAgain, (GetMapsFocus?)GetMapsFocus.Banner)));

            maps.Press(Key.Enter);
            maps.Until(() => new[] { 1L, 2L, 3L }.All(n => maps.World.State(n) is DownloadState.Done), "the maps to arrive");
        }

        // One download of the new day is left, and the server counts none of what it does not answer.
        [Test]
        public void ALostListDoesNotSayThatTheDayIsUsedUp()
        {
            var never = new TaskCompletionSource();
            Open();
            RefuseAll(1);
            maps.World.At = Noon.AddHours(12);
            Server.Take(1_999);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DownloadsAgain && Line == Left(1), "the number of the new day");

            maps.World.Delay = (_, cancel) => never.Task.WaitAsync(cancel);
            maps.Intercept = request => IsFiles(request) || IsAccount(request) ? FakeMapServer.Status(HttpStatusCode.BadGateway) : null;
            maps.World.Add(Map(2));
            maps.Until(() => maps.World.State(2) is DownloadState.Waiting, "the download to wait for the server");
            Settle();

            Assert.That((maps.Model.Banner, Line), Is.EqualTo((GetMapsBanner.ConnectionLost, Left(0))));
        }

        // The refusal names no date, and the server does not tell the number after it.
        [TestCase(-2, 23, false, Description = "the clock here is still on the day before")]
        [TestCase(2, 1, false, Description = "it is on the next day already")]
        [TestCase(-2, 23, true, Description = "another account was signed in before")]
        public void ARefusalIsSaidUntilTheDayOfTheServerIsOverWhateverTheClockHere(int hoursAhead, int hoursLeft, bool anotherBefore)
        {
            maps.World.At = Noon.AddHours(12 + hoursAhead / 2);
            Server.Clock = () => maps.World.Now.AddHours(-hoursAhead);
            Server.Take(150 - (int)Server.Taken());
            Server.Accounts[Friend] = FriendsPassword;
            Open();
            maps.Intercept = request => IsAccount(request) ? FakeMapServer.Status(HttpStatusCode.BadGateway)
                : IsFiles(request) ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(hoursLeft), "ERR_DAILY_LIMIT")
                : null;
            if (anotherBefore)
            {
                Account.SignOut();
                maps.Step();
                Account.SignIn(Friend, FriendsPassword, staySignedIn: false);
                maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
                // Past the moment in which the card says that it worked.
                maps.Step(1_500.0);
            }

            Fetch(1);
            Settle();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit));

            maps.World.At = maps.World.Now.AddHours(hoursLeft / 2.0);
            Settle();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit), "half of the time is over");
            maps.World.At = maps.World.Now.AddHours(hoursLeft / 2.0);
            Settle();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
        }

        [Test]
        public void AServerThatTellsNoNumbersIsNotSaidToBeUsedUpOnTheNextDay()
        {
            bool usedUp = true;
            Server.Allowance = null;
            maps.Intercept = request => usedUp && IsFiles(request)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(12), "ERR_DAILY_LIMIT")
                : null;
            maps.OpenWith(Map(1), Map(2), Map(3));
            Settle();
            Fetch(1);
            Settle();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit), "it has refused one today");

            usedUp = false;
            maps.World.At = Noon.AddHours(12);
            Settle();

            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
            Assert.That(maps.World.State(1), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)), "the map says it itself");
            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.Enter);
            maps.Until(() => maps.World.State(1) is DownloadState.Done, "the map to arrive");
        }

        [Test]
        public void ThePageOpenedOnTheNextDayClaimsNothingBeforeTheServerHasAnswered()
        {
            Open();
            RefuseAll(1);
            maps.Screen.Close();
            maps.World.At = Noon.AddHours(20);
            maps.Step();
            using var number = Slow(IsAccount);

            maps.Screen.Open();
            maps.Step();
            number.UntilMade();
            maps.Step();

            Assert.That((maps.Model.Banner, Line), Is.EqualTo((GetMapsBanner.None, (string?)null)));
            number.Arrive();
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DownloadsAgain, "the line that offers the refused downloads");
        }

        [Test]
        public void TheLineThatDownloadsAreBackIsNoWarningAfterTheNextMidnight()
        {
            Open();
            RefuseAll(1, 2);
            BeginTheNextDay();

            maps.Intercept = request => IsAccount(request) ? throw new HttpRequestException(HttpRequestError.ConnectionError) : null;
            maps.World.At = Noon.AddHours(36);
            Settle();

            Assert.That((maps.Model.Banner, Line), Is.EqualTo((GetMapsBanner.None, (string?)null)));
        }

        [Test]
        public void ARefusalOfYesterdayThatArrivesTodayGivesWayToTheNumberOfToday()
        {
            Open();
            maps.World.At = Noon.AddHours(12).AddSeconds(-10);
            Server.Take(1_850);
            using var files = Slow(IsFiles);
            maps.World.Add(Map(1));
            files.UntilMade();

            maps.World.At = Noon.AddHours(12).AddSeconds(1);
            Settle();
            files.Arrive();
            maps.Until(() => Ended(1), "the refusal to arrive");
            Settle();

            Assert.That(maps.World.State(1), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)));
            Assert.That((maps.Model.Banner, Line), Is.EqualTo((GetMapsBanner.DownloadsAgain, Left(2_000))));
        }

        // The connection is lost while the day is used up. When the server is there again the next day has begun, and the further
        // maps of the list are still on their way.
        [Test]
        public void TheWarningOfAUsedUpDayDoesNotStayBesideDownloadsThatAreLeft()
        {
            bool lost = true;
            using var further = new SlowAnswer();
            maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath != "/api/v1/maps") return null;
                if (request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal))
                {
                    if (lost) throw new HttpRequestException("the connection was lost");
                    further.Hold();
                }
                return GetMapsWorld.Listing(100, request.RequestUri);
            };
            maps.Screen.Open();
            maps.Until(() => maps.Model.Page == GetMapsPage.Results && Line == Left(1_850), "the maps and the number");
            RefuseAll(1);
            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.End);
            maps.Until(() => maps.World.Service.Search.State.Phase == SearchPhase.Failed, "the further page to be lost");
            maps.Step();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit));

            lost = false;
            maps.World.At = Noon.AddHours(12);
            maps.Step(16_000.0);
            further.UntilMade();
            maps.Until(() => Line == Left(2_000), "the number of the new day");

            Assert.That(maps.World.Service.Search.State.Phase, Is.EqualTo(SearchPhase.LoadingMore));
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DownloadsAgain));
        }

        [Test]
        public void AServerThatAsksToWaitIsSaidBeforeTheDownloadsThatAreBack()
        {
            Open();
            RefuseAll(1);
            BeginTheNextDay();
            bool busy = true;
            maps.Intercept = request => busy && request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(1))
                : null;

            maps.Type("a");
            maps.Until(() => maps.World.Service.Search.State.RetryAt != null, "the server to ask for a wait");
            maps.Step();
            maps.Step(3_500.0);
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.ServerBusy));

            busy = false;
            maps.World.At = maps.World.Now.AddMinutes(2);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DownloadsAgain, "the good news after the wait");
        }

        [Test]
        public void TheUsedUpDayOfOneAccountIsNotSaidToTheNext()
        {
            Server.Accounts[Friend] = FriendsPassword;
            Open();
            Server.Take(1_850);
            Fetch(1);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            maps.Focus(GetMapsFocus.Banner);
            Account.SignOut();
            maps.Step();

            using var number = Slow(IsAccount);
            Account.SignIn(Friend, FriendsPassword, staySignedIn: false);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
            maps.Step();
            number.UntilMade();
            maps.Step();

            Assert.That(maps.Model.Page, Is.Not.EqualTo(GetMapsPage.SignIn));
            Assert.That((maps.Model.Banner, maps.Model.Focus), Is.EqualTo((GetMapsBanner.None, (GetMapsFocus?)GetMapsFocus.List)),
                "this account has had no download today");
            number.Arrive();
            maps.Until(() => Line == Left(2_000), "the number of this account");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DownloadsAgain), "which can bring the map");
        }

        [TestCase("{}", Description = "a server that tells no numbers")]
        [TestCase("{\"downloads\":null}")]
        [TestCase("{\"downloads\":{\"today\":0,\"allowance\":-5}}")]
        public void AnAccountWithoutNumbersIsNotToldOfTheUsedUpDayOfAnother(string downloads)
        {
            Server.Accounts[Friend] = FriendsPassword;
            Open();
            RefuseAll(1);
            Account.SignOut();
            maps.Step();
            int asked = 0;
            maps.Intercept = request =>
            {
                if (!IsAccount(request)) return null;
                Interlocked.Increment(ref asked);
                var account = JObject.Parse(downloads);
                account["name"] = Friend;
                account["state"] = "active";
                var answer = FakeMapServer.Json(account);
                answer.Headers.Date = Noon;
                return answer;
            };

            Account.SignIn(Friend, FriendsPassword, staySignedIn: false);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
            // Past the moment in which the card says that it worked.
            maps.Step(1_500.0);
            Settle();

            Assert.That(maps.Model.Page, Is.Not.EqualTo(GetMapsPage.SignIn));
            Assert.That(asked, Is.EqualTo(1), "it has said what it can");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
            Assert.That(maps.World.State(1), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)));
        }

        [Test]
        public void ARefusedMapCanBeChosenAgain()
        {
            Open();
            RefuseAll(1, 2);
            maps.World.At = Noon.AddHours(12);
            maps.Until(() => Line == Left(2_000), "the number of the new day");

            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.Enter, ModifierKeys.Shift);
            Assert.That(maps.Model.Chosen, Is.EquivalentTo(new[] { 1L }));
            maps.Focus(GetMapsFocus.DownloadChosen);
            maps.Press(Key.Enter);
            maps.Until(() => maps.World.State(1) is DownloadState.Done, "the chosen map to arrive");
            Assert.That(maps.World.State(2), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)), "the other one still waits");

            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.Right);
            maps.Press(Key.Enter, ModifierKeys.Shift);
            Assert.That(maps.Model.Chosen, Is.EquivalentTo(new[] { 2L }));
            // The button of the map itself, which leaves nothing to choose.
            maps.Press(Key.Enter);
            Assert.That(maps.Model.Chosen, Is.Empty);
            maps.Until(() => maps.World.State(2) is DownloadState.Done, "the other map to arrive");
        }

        // ---------------------------------------------------------------- the keyboard on the line above the list

        // The page with the focus on the line that offers two refused downloads. Pressed, it goes, and nothing arrives before
        // the task ends.
        private void OnTheLine(Task arrives)
        {
            Open();
            RefuseAll(1, 2);
            BeginTheNextDay();
            Server.Hold = (0, arrives);
            maps.Focus(GetMapsFocus.Banner);
        }

        // A press starts the refused downloads and takes the line away. The focus waits there, and no control looks focused.
        [TestCase(true, Key.Enter, Description = "the line that downloads are back")]
        [TestCase(false, Key.Enter, Description = "the warning")]
        [TestCase(true, Key.KeypadEnter)]
        [TestCase(true, Key.Space)]
        public void ASecondPressOnTheLineChangesNothingHoweverLate(bool nextDay, Key key)
        {
            var never = new TaskCompletionSource();
            Open();
            RefuseAll(1, 2, 3);
            if (nextDay) BeginTheNextDay();
            else Server.Allowance = null;
            Server.Hold = (0, never.Task);
            maps.Focus(GetMapsFocus.Banner);
            DownloadState[] States() => new[] { 1L, 2L, 3L }.Select(maps.World.State).ToArray();

            maps.Press(key);
            var gone = (maps.Model.Banner, maps.Model.Focus);
            maps.Press(key);
            maps.Step(2_000.0);
            maps.Press(key);
            var later = States();
            string? heard = maps.Preview.Number?.ToString();
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            var moved = States();
            never.SetResult();

            Assert.That(gone, Is.EqualTo((GetMapsBanner.None, (GetMapsFocus?)null)));
            Assert.That(later, Has.None.InstanceOf<DownloadState.Paused>());
            Assert.That(heard, Is.Null, "no preview plays");
            Assert.That(moved.Select(state => state is DownloadState.Paused), Is.EqualTo(new[] { false, true, false }), "the map beside the marked one");
        }

        // The searched words find nothing, and the button that clears them is all that is left to press.
        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void ASecondPressOnTheLineAboveAnEmptyListLeavesTheSearch(Key key)
        {
            Open();
            RefuseAll(1, 2);
            BeginTheNextDay();
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/maps"
                ? FakeMapServer.Json(new JObject { ["maps"] = new JArray(), ["next"] = null, ["close_matches"] = new JArray() })
                : null;
            maps.Type("zzz");
            maps.Until(() => maps.Model.Page == GetMapsPage.NothingFound, "the empty list");
            maps.Focus(GetMapsFocus.Banner);

            maps.Press(key);
            Assert.That((maps.Model.Banner, maps.Model.Focus), Is.EqualTo((GetMapsBanner.None, (GetMapsFocus?)null)));
            maps.Press(key);
            Assert.That(maps.Screen.Query, Is.EqualTo("zzz"));

            maps.Press(Key.Down);
            Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.State), "any other key takes the focus to it");
            maps.Press(key);
            Assert.That(maps.Screen.Query, Is.Empty);
        }

        // As from the list, where the focus is without the line.
        [TestCase(Key.Right, ModifierKeys.None, GetMapsFocus.List, 2L)]
        [TestCase(Key.End, ModifierKeys.None, GetMapsFocus.List, 3L)]
        [TestCase(Key.Up, ModifierKeys.None, GetMapsFocus.Search, 1L)]
        [TestCase(Key.Tab, ModifierKeys.None, GetMapsFocus.SideTabs, 1L)]
        [TestCase(Key.Enter, ModifierKeys.Shift, GetMapsFocus.List, 1L)]
        [TestCase(Key.ShiftLeft, ModifierKeys.Shift, null, 1L, Description = "a key without a use on the page")]
        public void AnyOtherKeyActsAtOnceWhereTheLineWas(Key key, ModifierKeys modifiers, GetMapsFocus? focus, long marked)
        {
            var never = new TaskCompletionSource();
            OnTheLine(never.Task);
            maps.Press(Key.Enter);
            maps.World.Service.Downloads.Cancel(1);
            maps.Until(() => maps.Model.JobOf(1) == null, "a map that can be chosen");

            maps.Press(key, modifiers);
            var after = (maps.Model.Focus, maps.Model.Current?.Number, maps.Model.Chosen.Count);
            never.SetResult();

            Assert.That(after, Is.EqualTo((focus, (long?)marked, key == Key.Enter ? 1 : 0)));
        }

        [Test]
        public void TypedTextActsAtOnceWhereTheLineWas()
        {
            var never = new TaskCompletionSource();
            OnTheLine(never.Task);
            maps.Press(Key.Enter);

            foreach (var (key, character) in new[] { (Key.Space, ' '), (Key.A, 'a'), (Key.Space, ' '), (Key.B, 'b') })
            {
                maps.Screen.HandleKey(key, ModifierKeys.None);
                maps.Screen.HandleText(character);
                maps.Step();
            }
            never.SetResult();

            Assert.That((maps.Screen.Query, maps.Model.Focus), Is.EqualTo(("a b", (GetMapsFocus?)GetMapsFocus.Search)));
        }

        // The line goes with the press and comes back when the try has failed. The marked map was never asked for.
        [TestCase(true, Description = "the day is still used up")]
        [TestCase(false, Description = "the connection is still lost")]
        public void ALineThatComesBackHasTheFocusForTheNextTry(bool usedUp)
        {
            int tries = 0;
            bool Fails(HttpRequestMessage request) => usedUp ? IsFiles(request)
                : request.RequestUri!.AbsolutePath == "/api/v1/maps" && request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal);
            var warning = usedUp ? GetMapsBanner.DailyLimit : GetMapsBanner.ServerUnreachable;
            SlowAnswer? answer = null;
            maps.Intercept = request =>
            {
                if (Fails(request))
                {
                    Interlocked.Increment(ref tries);
                    answer?.Hold();
                    return usedUp ? null : throw new HttpRequestException("the connection was lost");
                }
                return !usedUp && request.RequestUri!.AbsolutePath == "/api/v1/maps" ? GetMapsWorld.Listing(100, request.RequestUri) : null;
            };
            if (usedUp)
            {
                Open();
                RefuseAll(1);
            }
            else
            {
                maps.Screen.Open();
                maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");
            }
            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.End);
            maps.Until(() => maps.Model.Banner == warning, "the warning");
            maps.Focus(GetMapsFocus.Banner);
            int before = tries;

            for (int i = 1; i <= 2; i++)
            {
                using var slow = answer = new SlowAnswer();
                maps.Press(Key.Enter);
                slow.UntilMade();
                maps.Step();
                Assert.That((maps.Model.Banner, maps.Model.Focus), Is.EqualTo((GetMapsBanner.None, (GetMapsFocus?)null)), $"try {i}");
                slow.Arrive();
                maps.Until(() => maps.Model.Banner == warning, "the warning to come back");
                Assert.That(maps.Model.Focus, Is.EqualTo(GetMapsFocus.Banner), $"after try {i}");
                maps.Step(2_000.0);
            }

            Assert.That((tries - before, Downloads.Items.Count), Is.EqualTo((2, usedUp ? 1 : 0)));
        }

        [Test]
        public void TheFocusWaitsWhereTheLineWentByItself()
        {
            bool lost = true;
            maps.Intercept = request => request.RequestUri!.AbsolutePath != "/api/v1/maps" ? null
                : lost && request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal) ? throw new HttpRequestException("the connection was lost")
                : GetMapsWorld.Listing(100, request.RequestUri);
            maps.Screen.Open();
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");
            maps.Focus(GetMapsFocus.List);
            maps.Press(Key.End);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.ServerUnreachable, "the warning that the further maps did not come");
            maps.Focus(GetMapsFocus.Banner);

            lost = false;
            maps.Step(16_000.0);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.None, "the further maps");
            maps.Press(Key.Enter);
            Assert.That((maps.Model.Focus, Downloads.Items.Count), Is.EqualTo(((GetMapsFocus?)null, 0)));
            maps.Press(Key.Left);
            maps.Press(Key.Enter);

            Assert.That(Downloads.Items, Has.Count.EqualTo(1), "the marked map");
        }

        [Test]
        public void AltAndSpaceOnTheListPlayNoPreview()
        {
            Open();
            maps.Focus(GetMapsFocus.List);

            Assert.That(maps.Screen.HandleKey(Key.Space, ModifierKeys.Alt), Is.False, "it opens the menu of the window");
            maps.Step();

            Assert.That(maps.Preview.Number, Is.Null);
        }

        // ---------------------------------------------------------------- answers that cross

        [Test]
        public void DownloadsThatWaitedForTheSignInCountOnce()
        {
            maps.Dispose();
            Begin(signedIn: false);
            Server.RequiresSession = true;
            foreach (long number in new[] { 1L, 2L, 3L }) maps.World.Add(Map(number));
            maps.Until(() => Downloads.NeedsSignIn && Downloads.Items.All(i => i.State is DownloadState.Queued), "the downloads to wait for a sign-in");
            maps.Screen.Open();
            // After the sign-in the game asks for the number and for the files of three maps at the same moment, and the server
            // comes to the files first.
            var numberAsked = new ManualResetEventSlim();
            var filesGiven = new ManualResetEventSlim();
            int given = 0;
            maps.Intercept = request =>
            {
                if (fetching || request.Headers.Authorization == null) return null;
                if (IsAccount(request))
                {
                    numberAsked.Set();
                    HangGuard.Wait(filesGiven, "the files of the three maps");
                    return AnswerNow(request);
                }
                if (!IsFiles(request)) return null;
                HangGuard.Wait(numberAsked, "the question for the number");
                var answer = AnswerNow(request);
                if (Interlocked.Increment(ref given) == 3) filesGiven.Set();
                return answer;
            };

            Account.SignIn("Invented_Player", "an invented passphrase", staySignedIn: false);
            maps.Until(() => new[] { 1L, 2L, 3L }.All(n => maps.World.State(n) is DownloadState.Done), "the maps to arrive");
            Settle();

            Assert.That(Server.Taken(), Is.EqualTo(153));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        [Test]
        public void ADownloadWhoseFilesAreOnTheirWayWhileThePageOpensCountsOnce()
        {
            Open();
            using var files = Slow(IsFiles);
            maps.World.Add(Map(1));
            files.UntilMade();

            OpenAgain();
            Settle();
            Assert.That(Line, Is.EqualTo(LeftOnTheServer), "the server has counted it already");
            files.Arrive();
            maps.Until(() => Ended(1), "the map to arrive");
            Settle();

            Assert.That(Server.Taken(), Is.EqualTo(151));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        [Test]
        public void ADownloadGrantedAfterTheNumberWasMadeIsTakenOffIt()
        {
            Open();
            // Another computer of the account.
            Server.Take(20);
            using var number = Slow(IsAccount);
            OpenAgain();
            number.UntilMade();

            Fetch(1);
            number.Arrive();
            Settle();

            Assert.That(Server.Taken(), Is.EqualTo(171));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        [Test]
        public void AListOfFilesThatWasLostOnItsWayIsTakenOffToo()
        {
            Open();
            int lists = 0;
            maps.Intercept = request =>
            {
                if (fetching || !IsFiles(request) || Interlocked.Increment(ref lists) > 1) return null;
                // The server has counted it when the connection breaks, and counts the next try as well.
                AnswerNow(request).Dispose();
                throw new HttpRequestException("the connection was lost");
            };

            Fetch(1);
            Settle();

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Done>());
            Assert.That(Server.Taken(), Is.EqualTo(152));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        // Before the server counted the download or after it, which the answer does not tell.
        [TestCase(HttpStatusCode.ServiceUnavailable, "ERR_REQUEST_TIMEOUT", true)]
        [TestCase(HttpStatusCode.ServiceUnavailable, "ERR_REQUEST_TIMEOUT", false)]
        [TestCase(HttpStatusCode.ServiceUnavailable, "ERR_INVENTED", true)]
        [TestCase(HttpStatusCode.ServiceUnavailable, null, true)]
        [TestCase(HttpStatusCode.ServiceUnavailable, null, false)]
        [TestCase(HttpStatusCode.InternalServerError, null, true)]
        [TestCase(HttpStatusCode.BadGateway, null, true)]
        [TestCase(HttpStatusCode.GatewayTimeout, null, true)]
        public void ARequestThatFailedOnTheServersSideEndsRightEitherWay(HttpStatusCode status, string? code, bool counted)
        {
            Open();
            int lists = 0;
            maps.Intercept = request =>
            {
                if (fetching || !IsFiles(request) || Interlocked.Increment(ref lists) > 1) return null;
                if (counted) AnswerNow(request).Dispose();
                return FakeMapServer.Status(status, TimeSpan.FromSeconds(1), code);
            };

            Fetch(1);
            Settle();

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Done>());
            Assert.That(Server.Taken(), Is.EqualTo(counted ? 152 : 151));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        // Three downloads go on trying after the waits they make, and each try can have been counted.
        [TestCase(HttpStatusCode.BadGateway, null)]
        [TestCase(HttpStatusCode.ServiceUnavailable, "ERR_REQUEST_TIMEOUT")]
        public void AServerThatFailsAtEverythingIsAskedForTheNumberOnceAMinute(HttpStatusCode status, string? code)
        {
            Open();
            Settle();
            var waits = new ConcurrentQueue<(TimeSpan Time, TaskCompletionSource Over)>();
            maps.World.Delay = (time, cancel) =>
            {
                var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                waits.Enqueue((time, over));
                return over.Task.WaitAsync(cancel);
            };
            int asked = 0, lists = 0;
            maps.Intercept = request =>
            {
                if (IsAccount(request)) Interlocked.Increment(ref asked);
                else if (IsFiles(request)) Interlocked.Increment(ref lists);
                else return null;
                return FakeMapServer.Status(status, TimeSpan.FromSeconds(1), code);
            };

            long[] numbers = { 1, 2, 3 };
            foreach (long number in numbers) maps.World.Add(Map(number));
            for (int round = 0; round < 5; round++)
            {
                maps.Until(() => waits.Count == numbers.Length, "every download to wait");
                Settle();
                var over = waits.ToArray();
                waits.Clear();
                maps.World.At = maps.World.Now + over.Max(wait => wait.Time);
                foreach (var wait in over) wait.Over.SetResult();
            }
            var took = maps.World.Now - Noon;
            HangGuard.Until(() => Volatile.Read(ref lists) == 18, "the sixth try of each");
            Settle();
            Assert.That(took, Is.LessThan(TimeSpan.FromMinutes(1)));
            Assert.That(asked, Is.EqualTo(1), $"in {took.TotalSeconds} s");

            foreach (long number in numbers) Downloads.Cancel(number);
            maps.Intercept = null;
            Settle();
            maps.World.At = Noon.AddSeconds(61);
            Settle();
            Assert.That(Line, Is.EqualTo(LeftOnTheServer), "once it answers again");
        }

        [Test]
        public void ACancelledDownloadWhoseFilesWereOnTheirWayCounts()
        {
            Open();
            using var files = Slow(IsFiles);
            maps.World.Add(Map(1));
            files.UntilMade();

            Downloads.Cancel(1);
            files.Arrive();
            maps.Until(() => Line == LeftOnTheServer, "the number of the server");

            Assert.That(Server.Taken(), Is.EqualTo(151));
        }

        [Test]
        public void WithoutAConnectionNothingIsCounted()
        {
            Open();
            int lists = 0;
            maps.Intercept = request => IsFiles(request) && Interlocked.Increment(ref lists) == 1
                ? throw new HttpRequestException(HttpRequestError.ConnectionError)
                : null;

            Fetch(1);

            Assert.That((lists, Server.Taken()), Is.EqualTo((2, 151L)));
            Assert.That(Line, Is.EqualTo(Left(1_849)));
        }

        [Test]
        public void ManyDownloadsWithThePageOpenedInBetweenEndRight()
        {
            Open();
            var random = new Random(7);
            long[] numbers = Enumerable.Range(1, 40).Select(n => (long)n).ToArray();
            foreach (long number in numbers) maps.World.Add(Map(number));
            maps.Until(() =>
            {
                if (random.Next(3) == 0) OpenAgain();
                return numbers.All(Ended);
            }, "the maps to arrive");
            Settle();

            Assert.That(numbers.Select(n => maps.World.State(n)), Is.All.InstanceOf<DownloadState.Done>());
            Assert.That(Server.Taken(), Is.EqualTo(190));
            Assert.That(Line, Is.EqualTo(LeftOnTheServer));
        }

        [TestCase(false, Description = "another computer has had the last ones")]
        [TestCase(true, Description = "the limit was lowered")]
        public void ANumberMadeBeforeARefusalBringsNoDownloadsBack(bool lowered)
        {
            Open();
            if (!lowered) Server.Take(1_840);
            using var number = Slow(IsAccount);
            OpenAgain();
            number.UntilMade();

            if (lowered) Server.Allowance = 100;
            else Server.Take(10);
            Fetch(1);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            number.Arrive();
            Settle();

            Assert.That((maps.Model.Banner, Line), Is.EqualTo((GetMapsBanner.DailyLimit, (string?)null)),
                "the last word of the server was that none are left");
        }

        // ---------------------------------------------------------------- a limit that changes

        [Test]
        public void ARefusalUnderALoweredLimitInventsNoNumbers()
        {
            Open();
            Server.Allowance = 100;
            Fetch(1);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");

            // The cross beside the refused download, after which nothing is left to warn about.
            Downloads.Cancel(1);
            Settle();

            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
            Assert.Multiple(() =>
            {
                Assert.That(Taken, Is.Null.Or.EqualTo(Texts.GetMaps.DownloadsTakenTip(150, "7:00 PM")), "150 were downloaded today");
                Assert.That(Allowed, Is.Null.Or.EqualTo(Texts.GetMaps.DownloadLimitTip(100)), "a day allows 100");
            });
        }

        // ---------------------------------------------------------------- whatever the server sends

        // The answer to who is signed in, with 150 of 2,000 downloads taken and this date.
        private static HttpResponseMessage Dated(string? date)
        {
            var answer = FakeMapServer.Json(new JObject
            {
                ["name"] = "Invented_Player", ["state"] = "active",
                ["downloads"] = new JObject { ["today"] = 150, ["allowance"] = 2_000 }
            });
            answer.Headers.Remove("Date");
            if (date != null) answer.Headers.TryAddWithoutValidation("Date", date);
            return answer;
        }

        [TestCase("Fri, 31 Dec 9999 23:59:59 GMT")]
        [TestCase("Mon, 01 Jan 0001 00:00:00 GMT")]
        [TestCase("Thu, 01 Jan 1970 00:00:00 GMT")]
        [TestCase("in the afternoon")]
        [TestCase(null)]
        public void NoDateOfAnAnswerStopsTheGame(string? date)
        {
            maps.Intercept = request => IsAccount(request) ? Dated(date) : null;

            Assert.DoesNotThrow(() =>
            {
                maps.OpenWith(Map(1));
                Settle();
            }, "nothing throws on the update thread");
            Assert.That(Line, Is.Null.Or.EqualTo(Left(1_850)));
        }

        [Test]
        public void TheLastDayOfTheCalendarDoesNotKeepTheGameFromStarting()
        {
            using var world = new DownloadWorld();
            world.Keyring.Kept[FakeMapServer.Address] = world.Server.OpenSession();
            world.Server.Intercept = request => IsAccount(request) ? Dated("Fri, 31 Dec 9999 23:59:59 GMT") : null;

            // The first steps of a game with a kept sign-in, on any screen.
            Assert.DoesNotThrow(() => world.Until(() => world.Account.State is AccountState.SignedIn, "the kept sign-in"),
                "nothing throws on the update thread");
        }
    }
}
