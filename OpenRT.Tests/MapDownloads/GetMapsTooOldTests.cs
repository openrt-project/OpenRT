using System.Net.Http;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.UI.Notifications;
using OpenRT.UI.Screens;
using OpenRT.Updates;
using Veldrid;

namespace OpenRT.Tests.MapDownloads
{
    /// <summary>What the page of maps says and does when the server takes only a newer version of the game.</summary>
    [TestFixture]
    public class GetMapsTooOldTests
    {
        private const string List = "/api/v1/maps", Me = "/api/v1/me", Sessions = "/api/v1/game/sessions";

        private GetMapsWorld maps = null!;

        [TearDown]
        public void TearDown() => maps.Dispose();

        private FakeMapServer Server => maps.World.Server;
        private AccountService Account => maps.World.Account;

        private static FakeMap Map(long number) => DownloadWorld.RhythmTyper(number, mapsetId: "set-" + number, noteAt: 1000 + (int)number);

        private void TooOldFor(Func<HttpRequestMessage, bool> which) =>
            maps.Intercept = request => which(request) ? FakeMapServer.TooOld() : null;

        private void TooOldFor(string path) => TooOldFor(request => request.RequestUri!.AbsolutePath == path);

        private void AssertThePageOfTheReleasesOpened() =>
            Assert.That(maps.OpenedPages, Is.EqualTo(new[] { UpdateRules.AllReleasesPage }));

        [Test]
        public void AListIsReplacedByWhereTheUpdateIsAndByTheWayToThePlayersOwnMaps()
        {
            maps = new GetMapsWorld();
            TooOldFor(List);
            maps.OpenWith(Map(1));
            Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.GameTooOld));

            maps.Focus(GetMapsFocus.State);
            maps.Press(Key.Enter);
            AssertThePageOfTheReleasesOpened();
            maps.Press(Key.Right);
            maps.Press(Key.Enter);
            Assert.That(maps.PlayedOwn, Is.EqualTo(1));

            for (int i = 0; i < 10; i++)
            {
                maps.Step(20_000.0);
                Assert.That(maps.World.Service.Search.State.Phase, Is.EqualTo(SearchPhase.Failed), "nothing is asked again by itself");
            }

            // A server that takes the game again is met when the page is opened the next time.
            maps.Intercept = null;
            maps.Screen.Close();
            maps.Screen.Open();
            maps.Until(() => maps.Model.Page == GetMapsPage.Results, "the maps");
        }

        [Test]
        public void AFurtherPageLeavesTheListAndSaysItAbove()
        {
            maps = new GetMapsWorld();
            maps.Intercept = request => request.RequestUri!.AbsolutePath != List ? null
                : request.RequestUri.Query.Contains("cursor=", StringComparison.Ordinal) ? FakeMapServer.TooOld()
                : GetMapsWorld.Listing(100, request.RequestUri);
            maps.OpenWith();

            maps.Press(Key.End);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.GameTooOld, "the warning");
            Assert.That((maps.Model.Page, maps.Model.Cards.Count), Is.EqualTo((GetMapsPage.Results, 50)));

            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            AssertThePageOfTheReleasesOpened();
        }

        [Test]
        public void ADownloadSaysItAboveTheListAndOnTheMap()
        {
            maps = new GetMapsWorld();
            TooOldFor(request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal));
            maps.OpenWith(Map(1));

            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.Banner == GetMapsBanner.GameTooOld, "the warning");
            Assert.That(maps.Model.Queue[0].Detail.Value, Is.EqualTo(Texts.GetMaps.DownloadTooNew()));

            maps.Focus(GetMapsFocus.Banner);
            maps.Press(Key.Enter);
            AssertThePageOfTheReleasesOpened();
        }

        [Test]
        public void ASignInIsAnsweredWithTheUpdateAndAnotherTryStaysPossible()
        {
            maps = new GetMapsWorld(signedIn: false);
            TooOldFor(Sessions);
            maps.Screen.Open();
            maps.Step();
            Write(GetMapsFocus.SignInName, "Invented_Player");
            Write(GetMapsFocus.SignInPassword, "an invented passphrase");
            maps.Press(Key.Enter);
            maps.Until(() => maps.Model.SignIn!.Notice == SignInNotice.GameTooOld, "the refusal");
            Assert.That(maps.Screen.Focus, Is.EqualTo(GetMapsFocus.SignInSubmit));

            maps.Press(Key.Enter);
            AssertThePageOfTheReleasesOpened();
            Assert.That(Account.State, Is.EqualTo(new AccountState.ServerAway(MapFault.GameTooOld, false)), "nothing was sent again");

            maps.Intercept = null;
            Write(GetMapsFocus.SignInPassword, "an invented passphrase");
            maps.Press(Key.Enter);
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        private void Write(GetMapsFocus field, string text)
        {
            maps.Focus(field);
            foreach (char character in text) maps.Screen.HandleText(character);
            maps.Step();
        }

        [Test]
        public void AKeptSignInStaysAndIsAskedAboutOnceEachTimeThePageOpens()
        {
            maps = new GetMapsWorld(signedIn: false);
            maps.World.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            TooOldFor(Me);
            var still = new AccountState.ServerAway(MapFault.GameTooOld, true);
            maps.World.Until(() => Account.State == still, "the refusal, before the page was ever opened");

            maps.OpenWith(Map(1));
            maps.Until(() => Account.State == still && maps.Model.Page == GetMapsPage.Results, "the refusal of the page's own question");
            for (int i = 0; i < 10; i++)
            {
                maps.Step(20_000.0);
                Assert.That(Account.State, Is.EqualTo(still), "nothing is asked again by itself");
            }
            Assert.That(maps.World.Keyring.Kept, Is.Not.Empty);

            maps.Intercept = null;
            maps.Screen.Close();
            maps.Screen.Open();
            maps.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        [Test]
        public void SigningOutEverywhereSaysWhyItDidNotWork()
        {
            maps = new GetMapsWorld();
            TooOldFor("/api/v1/me/sessions");
            maps.OpenWith(Map(1));
            maps.Focus(GetMapsFocus.Account);
            maps.Press(Key.Enter);
            maps.Press(Key.Down);
            maps.Press(Key.Down);
            maps.Press(Key.Enter);
            maps.Press(Key.Up);
            maps.Press(Key.Enter);

            maps.Until(() => maps.Notices.Count > 0, "the notice");

            Assert.That(maps.Notices, Is.EqualTo(new[] { (Texts.Common.GameTooOldNotice(), ToastType.Warning) }));
        }

        [Test]
        public void AStateOfTheAccountFromLaterIsShownAsUnknown()
        {
            maps = new GetMapsWorld(signedIn: false);
            maps.World.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            Server.Standing = "resting";
            maps.OpenWith(Map(1));
            maps.Until(() => Account.State is AccountState.SignedIn, "the answer about the account");
            maps.Until(() => maps.Model.Account != null, "the panel of the account");

            Assert.That(maps.Model.Page, Is.EqualTo(GetMapsPage.Results));
            Assert.That(maps.Model.Account, Is.EqualTo(new AccountPanel("Invented_Player", Asking: false, Busy: false, StandingUnknown: true)));
        }
    }
}
