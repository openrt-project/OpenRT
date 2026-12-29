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
    /// How many downloads the page of maps says are left today: what the server told, what it has granted since, and when it is
    /// asked again. The stand-in counts as the server does.
    /// </summary>
    [TestFixture]
    public class DownloadsLeftTests
    {
        private static readonly DateTimeOffset Noon = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

        private GetMapsWorld maps = null!;

        [SetUp]
        public void SetUp()
        {
            maps = new GetMapsWorld();
            maps.World.At = Noon;
            Server.Allowance = 2_000;
            Server.Take(150);
        }

        [TearDown]
        public void TearDown() => maps.Dispose();

        private FakeMapServer Server => maps.World.Server;
        private AccountService Account => maps.World.Account;
        private DownloadQueue Downloads => maps.World.Service.Downloads;

        private string? Line => maps.Model.DownloadLimit?.Left.Value;

        private string? Allowed => maps.Model.DownloadLimit?.Allowed.Value;
        private string? Taken => maps.Model.DownloadLimit?.Taken.Value;

        private static string Left(long left, long allowance = 2_000) => Texts.GetMaps.LeftOfAllowance(left, allowance);

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        private void Open()
        {
            maps.OpenWith(Map(1), Map(2), Map(3));
            maps.Until(() => Line == Left(1_850), "the number of the server");
        }

        private void Fetch(params long[] numbers)
        {
            foreach (long number in numbers) maps.World.Add(Map(number));
            maps.Until(() => numbers.All(n => maps.World.State(n) is DownloadState.Done or DownloadState.Failed), "the downloads to end");
            maps.Step();
        }

        // How often the server was asked about the account, once every question that a step may have sent is answered.
        private int Asked()
        {
            for (int i = 0; i < 20; i++) maps.Step();
            maps.Until(() => Account.Pending == null, "the open question");
            return Server.Requests.Count(a => a.Address.AbsolutePath == "/api/v1/me");
        }

        private static HttpResponseMessage? ForAccount(HttpRequestMessage request, Func<HttpResponseMessage> answer) =>
            request.RequestUri!.AbsolutePath == "/api/v1/me" ? answer() : null;

        private static HttpResponseMessage? ForFiles(HttpRequestMessage request, Func<HttpResponseMessage> answer) =>
            request.RequestUri!.AbsolutePath.StartsWith("/api/v1/maps/", StringComparison.Ordinal)
            && request.RequestUri.AbsolutePath.EndsWith("/files", StringComparison.Ordinal) ? answer() : null;

        // ---------------------------------------------------------------- what the server says

        [Test]
        public void TheNumberIsReadWhenThePageOpensAndTheServersCountWins()
        {
            Open();
            Assert.That(Line, Does.Contain("1,850").And.Contains("2,000"), "in the game's own number format");
            Assert.That(maps.Model.DownloadLimit?.Few, Is.False);
            maps.Screen.Close();
            // Another computer of the same player.
            Server.Take(40);
            Server.Allowance = 3_000;

            maps.Screen.Open();

            maps.Until(() => Line == Left(2_810, 3_000), "the number as it is now");
        }

        [TestCase("null")]
        [TestCase("\"many\"")]
        [TestCase("{}")]
        [TestCase("{\"today\":3}")]
        [TestCase("{\"today\":\"3\",\"allowance\":2000}")]
        [TestCase("{\"today\":1.5,\"allowance\":2000}")]
        [TestCase("{\"today\":-1,\"allowance\":2000}")]
        [TestCase("{\"today\":3,\"allowance\":-1}")]
        [TestCase("{\"allowance\":2000}")]
        [TestCase("{\"today\":1000000000,\"allowance\":2000}")]
        [TestCase("{\"today\":3,\"allowance\":1000000000}")]
        [TestCase("{\"today\":3,\"allowance\":99999999999999999999999}")]
        public void NumbersThatCannotBeRightShowNothingAndAreNoError(string downloads)
        {
            Open();
            maps.Screen.Close();
            maps.Intercept = request => ForAccount(request, () => FakeMapServer.Json(new JObject
            {
                ["name"] = "Invented_Player", ["state"] = "active", ["downloads"] = JToken.Parse(downloads)
            }));

            maps.Screen.Open();
            int asked = Asked();

            Assert.That(Account.DownloadsToday, Is.Null);
            Assert.That(Line, Is.Null);
            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedIn("Invented_Player")));
            Assert.That(maps.World.Log, Has.None.Contains("ERR_"));
            Assert.That(Asked(), Is.EqualTo(asked), "and the server is not asked again for it");
        }

        [Test]
        public void AServerThatSaysNothingOfItShowsNothing()
        {
            Server.Allowance = null;
            maps.OpenWith(Map(1));
            Asked();
            Fetch(1);

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Done>());
            Assert.That(Line, Is.Null);
        }

        [TestCase(200)]
        [TestCase(0)]
        public void AnAllowanceLoweredBelowWhatWasTakenLeavesNone(int allowance)
        {
            Open();
            maps.Screen.Close();
            Server.Take(100);
            Server.Allowance = allowance;

            maps.Screen.Open();

            maps.Until(() => Line == Left(0, allowance), "none left of the lowered number");
            Assert.That(Allowed, Is.EqualTo(Texts.GetMaps.DownloadLimitTip(allowance)));
            Assert.That(Taken, Is.EqualTo(Texts.GetMaps.DownloadsTakenTip(250, "7:00 PM")), "all that were taken");
            Assert.That(maps.Model.DownloadLimit?.Few, Is.True, "in the warning color");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None), "nothing has been refused");

            Fetch(1);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            Assert.That(Line, Is.Null, "not said twice");
        }

        [Test]
        public void TheLimitIsExplainedInFull()
        {
            Open();
            Assert.That((Allowed, Taken),
                Is.EqualTo((Texts.GetMaps.DownloadLimitTip(2_000), Texts.GetMaps.DownloadsTakenTip(150, "7:00 PM"))));

            Fetch(1);

            Assert.That(Taken, Is.EqualTo(Texts.GetMaps.DownloadsTakenTip(151, "7:00 PM")));
        }

        [Test]
        public void TheKeyboardReachesTheLimitOnlyWhileItIsShown()
        {
            Open();
            maps.Focus(GetMapsFocus.DownloadLimit);
            maps.Press(Key.Enter);
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.DownloadLimit), "nothing to press");

            // Another computer has had the rest, and the warning takes the place of the line.
            Server.Take(1_850);
            Fetch(1);
            maps.Until(() => Line == null, "the warning");

            Assert.That(maps.Screen.Focus, Is.Not.EqualTo(GetMapsFocus.DownloadLimit));
        }

        [TestCase(1_900, 100, false)]
        [TestCase(1_901, 99, true)]
        public void UnderFivePerCentStandsOut(int taken, long left, bool few)
        {
            Server.Take(taken - 150);
            maps.OpenWith(Map(1));

            maps.Until(() => Line == Left(left), "the number");

            Assert.That(maps.Model.DownloadLimit?.Few, Is.EqualTo(few));
        }

        // ---------------------------------------------------------------- what is counted here

        [Test]
        public void DownloadsAreCountedHereWithoutAQuestion()
        {
            Open();
            int asked = Asked();

            Fetch(1, 2, 3);

            Assert.That(Line, Is.EqualTo(Left(1_847)));
            Assert.That(2_000 - Server.Taken(), Is.EqualTo(1_847), "as the server counts");
            Assert.That(Asked(), Is.EqualTo(asked));
        }

        [Test]
        public void NewAddressesForTheSameMapCountAgain()
        {
            Open();
            bool expired = false;
            maps.Intercept = request =>
            {
                if (expired || request.RequestUri!.Host != FakeMapServer.FilesHost) return null;
                expired = true;
                Server.ExpireAddresses();
                return null;
            };

            Fetch(1);

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Done>());
            Assert.That(Server.Taken(), Is.EqualTo(152), "one map, two lists of its files");
            Assert.That(Line, Is.EqualTo(Left(1_848)));
        }

        [TestCase(HttpStatusCode.NotFound, "ERR_MAP_NOT_FOUND")]
        [TestCase(HttpStatusCode.Gone, "ERR_MAP_GONE")]
        public void ARefusedDownloadIsNotCounted(HttpStatusCode status, string code)
        {
            Open();
            maps.Intercept = request => ForFiles(request, () => FakeMapServer.Status(status, code: code));

            Fetch(1);

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Failed>());
            Assert.That(Line, Is.EqualTo(Left(1_850)));
        }

        [Test]
        public void AWaitTheServerAsksForIsNotCountedAndTheSecondTryIs()
        {
            Open();
            int waits = 0;
            maps.Intercept = request => ForFiles(request, () =>
                waits++ == 0 ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(1), "ERR_TOO_MANY_REQUESTS") : null!);

            Fetch(1);

            Assert.That(waits, Is.EqualTo(2));
            Assert.That(Line, Is.EqualTo(Left(1_849)));
        }

        [Test]
        public void AnAnswerWithTheFilesThatCannotBeReadIsCounted()
        {
            Open();
            maps.Intercept = request => ForFiles(request, () => new HttpResponseMessage { Content = new StringContent("{ broken") });

            Fetch(1);

            Assert.That(maps.World.State(1), Is.InstanceOf<DownloadState.Failed>());
            Assert.That(Line, Is.EqualTo(Left(1_849)));
        }

        // ---------------------------------------------------------------- none left

        [Test]
        public void AfterTheRefusalOfADownloadNothingIsLeftAndOnlyTheWarningSaysSo()
        {
            Open();
            // Another computer has had the rest, which this one learns by the refusal.
            Server.Take(1_850);

            Fetch(1);

            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            maps.Until(() => Account.DownloadsToday?.Left == 0, "the number of the server");
            Assert.That(Line, Is.Null, "not said twice");
        }

        [Test]
        public void ARefusalWhileSomeSeemedLeftHasTheServerAsked()
        {
            Open();
            int asked = Asked();
            Server.Allowance = 100;

            Fetch(1);

            maps.Until(() => Account.DownloadsToday is { Used: 150, Allowance: 100 }, "the numbers of the server");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit));
            Assert.That(Asked(), Is.EqualTo(asked + 1));
            Downloads.Cancel(1);
            maps.Until(() => Line == Left(0, 100), "the line once the warning is gone");
        }

        [Test]
        public void TheWarningOfAUsedUpDayOffersAnotherTryWhenTheNextOneBegins()
        {
            Open();
            Server.Take(1_850);
            Fetch(1);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            Asked();
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DailyLimit), "all day long");

            maps.World.At = Noon.AddHours(12);

            maps.Until(() => Line == Left(2_000), "the number of the new day");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.DownloadsAgain));
            Assert.That(maps.World.State(1), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)), "it waits for a press");
        }

        [Test]
        public void TheLastDownloadIsSaidBeforeAnythingIsRefused()
        {
            Server.Take(1_849);
            maps.OpenWith(Map(1));
            maps.Until(() => Line == Left(1), "the number");

            Fetch(1);

            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
            Assert.That(Line, Is.EqualTo(Left(0)));
            Assert.That(maps.Model.DownloadLimit?.Few, Is.True);
        }

        [Test]
        public void ARefusedPreviewTakesNoDownload()
        {
            Open();
            maps.Intercept = request => request.RequestUri!.AbsolutePath.StartsWith("/api/v1/files/", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(12), "ERR_DAILY_LIMIT")
                : null;

            maps.Press(Key.Space);
            maps.Until(() => maps.Failures.Contains(MapFault.DailyLimit), "the refusal of the preview");
            maps.Step();

            Assert.That(Line, Is.EqualTo(Left(1_850)));
        }

        [Test]
        public void ADownloadBeyondTheKnownAllowanceHasTheServerAskedOnce()
        {
            Server.Take(1_850);
            maps.OpenWith(Map(1));
            maps.Until(() => Line == Left(0), "the number");
            int asked = Asked();
            Server.Allowance = 5_000;

            Fetch(1);

            maps.Until(() => Line == Left(2_999, 5_000), "the raised allowance");
            Assert.That(Asked(), Is.EqualTo(asked + 1));
        }

        // ---------------------------------------------------------------- when it is asked

        [Test]
        public void ANewDayIsAskedForOnceWhenItBegins()
        {
            maps.World.At = new DateTimeOffset(2027, 3, 1, 23, 59, 40, TimeSpan.Zero);
            Open();
            int asked = Asked();

            maps.World.At = maps.World.At!.Value.AddSeconds(19);
            Assert.That(Asked(), Is.EqualTo(asked), "not before");
            Assert.That(Line, Is.EqualTo(Left(1_850)));

            maps.World.At = maps.World.At!.Value.AddSeconds(1);
            maps.Until(() => Line == Left(2_000), "the number of the new day");
            Assert.That(Asked(), Is.EqualTo(asked + 1), "and then no more");
        }

        [TestCase(90)]
        [TestCase(-90)]
        public void TheDayEndsByTheServersClock(int minutesAhead)
        {
            var before = new DateTimeOffset(2027, 3, 1, 23, 59, 40, TimeSpan.Zero);
            maps.World.At = before.AddMinutes(minutesAhead);
            Server.Clock = () => maps.World.Now.AddMinutes(-minutesAhead);
            Open();
            int asked = Asked();
            Assert.That(Taken, Is.EqualTo(Texts.GetMaps.DownloadsTakenTip(150, "7:00 PM")), "midnight UTC, and not what the clock here makes of it");

            maps.World.At = maps.World.At!.Value.AddSeconds(19);
            Assert.That(Asked(), Is.EqualTo(asked), "not before");
            maps.World.At = maps.World.At!.Value.AddSeconds(1);

            maps.Until(() => Line == Left(2_000), "the number of the new day");
            Assert.That(Asked(), Is.EqualTo(asked + 1));
        }

        [Test]
        public void AClosedPageAsksNothingWhenADayBegins()
        {
            Open();
            maps.Screen.Close();
            int asked = Asked();

            maps.World.At = Noon.AddDays(1);

            Assert.That(Asked(), Is.EqualTo(asked));
            Assert.That(Account.DownloadsToday, Is.Null, "the number was yesterday's");
        }

        [Test]
        public void ANewDayTheServerDidNotAnswerForIsAskedForAgainAMinuteLater()
        {
            Open();
            maps.Intercept = request => ForAccount(request, () => throw new HttpRequestException("the connection was refused"));
            maps.World.At = Noon.AddDays(1);
            int asked = Asked();
            Assert.That(Line, Is.Null);
            Assert.That(Account.State, Is.InstanceOf<AccountState.SignedIn>(), "the page stays as it is");

            maps.Intercept = null;
            maps.World.At = maps.World.At!.Value.AddSeconds(59);
            Assert.That(Asked(), Is.EqualTo(asked));
            maps.World.At = maps.World.At!.Value.AddSeconds(1);

            maps.Until(() => Line == Left(2_000), "the number of the new day");
        }

        [Test]
        public void ALostAnswerLeavesTheNumberOfTheDay()
        {
            Open();
            maps.Screen.Close();
            maps.Intercept = request => ForAccount(request, () => throw new HttpRequestException("the connection was refused"));

            maps.Screen.Open();
            Asked();

            Assert.That(Line, Is.EqualTo(Left(1_850)));
        }

        [Test]
        public void ASignInBringsTheNumberOfItsOwnAccount()
        {
            Server.Accounts["Invented_Friend"] = "another invented passphrase";
            Server.Take(1_000, "Invented_Friend");
            Open();
            int asked = Asked();
            Account.SignOut();
            maps.Step();
            Assert.That(Account.DownloadsToday, Is.Null);

            Account.SignIn("Invented_Friend", "another invented passphrase", staySignedIn: false);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");

            maps.Until(() => Line == Left(1_000), "the number of the other account");
            Assert.That(Asked(), Is.EqualTo(asked + 1));
        }
    }
}
