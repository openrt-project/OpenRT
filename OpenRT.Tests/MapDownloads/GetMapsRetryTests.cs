using System.Net;
using System.Net.Http;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>What the page of maps says of a used up day, and what it asks the server again by itself.</summary>
    [TestFixture]
    public class GetMapsRetryTests
    {
        private GetMapsWorld maps = null!;

        [TearDown]
        public void TearDown() => maps.Dispose();

        private FakeMapServer Server => maps.World.Server;
        private AccountService Account => maps.World.Account;

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        private void UntilTheMaps() => maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");

        private int Asked(string path) => Server.Requests.Count(a => a.Address.AbsolutePath == path);

        [Test]
        public void UsedUpDownloadsOfADayAreSaidAndTriedAgainAtAPress()
        {
            maps = new GetMapsWorld();
            maps.World.At = new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
            bool used = true;
            maps.Intercept = request => used && request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, code: "ERR_DAILY_LIMIT")
                : null;
            maps.OpenWith(Map(1));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.DailyLimit, "the warning");
            Assert.That(maps.Model.Queue[0].Detail.Value, Is.EqualTo(Texts.GetMaps.DownloadDailyLimit()));

            used = false;
            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            maps.Until(() => maps.World.Service.Downloads.Items.Any(i => i.State is DownloadState.Done), "the map to arrive");
        }

        [Test]
        public void AKeptSignInTheServerDidNotAnswerForIsAskedAboutAgain()
        {
            maps = new GetMapsWorld(signedIn: false);
            maps.World.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            maps.Intercept = request => request.RequestUri!.AbsolutePath == "/api/v1/me"
                ? throw new HttpRequestException("the connection was refused")
                : null;
            maps.OpenWith(Map(1));
            maps.Until(() => Account.State is AccountState.ServerAway { StillSignedIn: true }, "the lack of an answer");
            UntilTheMaps();
            int asked = Asked("/api/v1/me");

            maps.Intercept = null;
            maps.Step(16_000.0);

            maps.Until(() => Account.State is AccountState.SignedIn, "the next question");
            Assert.That(Asked("/api/v1/me"), Is.GreaterThan(asked));
        }

        [Test]
        public void AFurtherPageLostWithTheConnectionIsAskedForAgain()
        {
            maps = new GetMapsWorld();
            bool lost = true;
            maps.Intercept = request =>
            {
                if (request.RequestUri!.AbsolutePath != "/api/v1/maps") return null;
                if (lost && request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal))
                    throw new HttpRequestException("the connection was lost");
                return GetMapsWorld.Listing(100, request.RequestUri);
            };
            maps.Screen.Open();
            UntilTheMaps();
            maps.Press(Key.End);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.ServerUnreachable, "the page not to come");

            maps.Step(1000.0);
            // A page that had been asked for would not be here yet; the search knows of the question at once.
            Assert.That(maps.World.Service.Search.State.Phase, Is.EqualTo(SearchPhase.Failed), "not before its time");
            lost = false;
            maps.Step(16_000.0);

            maps.Until(() => maps.Model.Cards.Count == 100, "the further page");
            Assert.That(maps.Model.Banner, Is.EqualTo(GetMapsBanner.None));
        }
    }
}
