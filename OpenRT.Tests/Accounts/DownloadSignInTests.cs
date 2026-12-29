using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.Tests.MapDownloads;

namespace OpenRT.Tests.Accounts
{
    /// <summary>Lists and downloads against a server that answers them to a session only.</summary>
    [TestFixture]
    public class DownloadSignInTests
    {
        private DownloadWorld world = null!;

        private FakeMapServer Server => world.Server;
        private AccountService Account => world.Account;

        [SetUp]
        public void SetUp()
        {
            world = new DownloadWorld();
            Server.RequiresSession = true;
        }

        [TearDown]
        public void TearDown() => world.Dispose();

        private void SignIn(bool stay = false)
        {
            Account.SignIn("Invented_Player", "an invented passphrase", stay);
            world.Until(() => Account.State is AccountState.SignedIn, "the sign-in");
        }

        private void UntilItNeedsSignIn() => world.Until(() => world.Service.Downloads.NeedsSignIn, "the download to wait for a sign-in");

        private int ListsOfFiles() => Server.Requests.Count(a => a.Address.AbsolutePath.EndsWith("/files", StringComparison.Ordinal));

        [Test]
        public void ADownloadOfAnEarlierStartWaitsForTheSignInAndThenGoesOn()
        {
            world.Add(DownloadWorld.RhythmTyper());
            UntilItNeedsSignIn();
            world.Restart();
            UntilItNeedsSignIn();

            Assert.That(world.State(), Is.EqualTo(new DownloadState.Queued()));
            int asked = ListsOfFiles();
            for (int i = 0; i < 20; i++) world.Step();
            Assert.That(ListsOfFiles(), Is.EqualTo(asked), "nothing is asked again before a sign-in");

            SignIn();

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)));
            Assert.That(world.Service.Downloads.NeedsSignIn, Is.False);
            Assert.That(Server.FileRequests.Select(a => a.Authorization), Is.All.Null);
        }

        [Test]
        public void ADownloadOfAnEarlierStartGoesOnWithAKeptSession()
        {
            world.Add(DownloadWorld.RhythmTyper());
            UntilItNeedsSignIn();
            world.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();

            world.Restart();

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void ASessionThatEndsDuringADownloadHasItWaitForTheNext()
        {
            SignIn(stay: true);
            // Before it is kept, an empty keyring would say nothing about its removal.
            world.Until(() => Account.StaysSignedIn, "the token to be kept");
            var held = new TaskCompletionSource();
            Server.Hold = (1024, held.Task);
            world.Add(DownloadWorld.RhythmTyper());
            world.Until(() => world.Service.Downloads.Items.Single().ReceivedBytes > 0, "the first bytes");

            Server.EndSessions();
            // The next file finds its address over, and asking for new ones finds the session over.
            Server.ExpireAddresses();
            held.SetResult();
            UntilItNeedsSignIn();
            // The download learns of the end from its own request; the account takes it at the next step.
            world.Step();

            Assert.That(world.State(), Is.EqualTo(new DownloadState.Queued()));
            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedOut(SignOutCause.ByServer)));
            world.Until(() => world.Keyring.Kept.IsEmpty, "the token to be removed");

            SignIn();

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void ASuspendedAccountsDownloadStaysWaiting()
        {
            SignIn();
            Server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.Forbidden, code: "ERR_ACCOUNT_SUSPENDED");

            world.Add(DownloadWorld.RhythmTyper());
            UntilItNeedsSignIn();
            // The download learns of the end from its own request; the account takes it at the next step.
            world.Step();

            Assert.That(world.State(), Is.EqualTo(new DownloadState.Queued()));
            Assert.That(Account.State, Is.EqualTo(new AccountState.Refused(SignInRefusal.Suspended, null)));
        }

        [Test]
        public void TheDailyLimitFailsADownloadInItsOwnWayAndAnotherTryCanFinishIt()
        {
            SignIn();
            Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(6), "ERR_DAILY_LIMIT")
                : null;
            world.Add(DownloadWorld.RhythmTyper());

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)));

            // The failure outlasts the game, as one that another try can mend.
            Server.Intercept = null;
            world.Restart();
            SignIn();
            world.Until(() => world.Service.Downloads.Items.Count == 1, "the download to be read again");
            Assert.That(world.State(), Is.EqualTo(new DownloadState.Failed(DownloadFailure.DailyLimit)));
            world.Service.Downloads.Retry(4821);
            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)));
        }

        [Test]
        public void ADownloadStoppedBecauseTheGameIsTooOldGoesOnAfterAnUpdate()
        {
            SignIn(stay: true);
            // Before it is kept, the next start would have no session.
            world.Until(() => Account.StaysSignedIn, "the token to be kept");
            var held = new TaskCompletionSource();
            Server.Hold = (1024, held.Task);
            world.Add(DownloadWorld.RhythmTyper());
            world.Until(() => world.Service.Downloads.Items.Single().ReceivedBytes > 0, "the first bytes");

            // The next file finds its address over, and asking for new ones finds the game too old.
            Server.Intercept = request => request.RequestUri!.AbsolutePath.EndsWith("/files", StringComparison.Ordinal)
                ? FakeMapServer.TooOld()
                : null;
            Server.ExpireAddresses();
            held.SetResult();

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Failed(DownloadFailure.GameTooOld)));
            Assert.That(world.Service.Downloads.Items.Single().ReceivedBytes, Is.GreaterThan(0), "what was brought stays");
            Assert.That(Account.State, Is.InstanceOf<AccountState.SignedIn>());
            var first = Server.FileRequests[0].Address.AbsolutePath;

            // As a newer game starts, on a server that takes it.
            Server.Intercept = null;
            int before = Server.FileRequests.Count;
            world.Restart();

            Assert.That(world.Finish(), Is.EqualTo(new DownloadState.Done(DownloadOutcome.Installed)), "without a press");
            Assert.That(Server.FileRequests.Skip(before).Select(a => a.Address.AbsolutePath), Has.None.EqualTo(first));
        }

        [Test]
        public void ACoverRefusedForWantOfASessionIsAskedAgainAfterTheSignIn()
        {
            byte[] picture = { 1, 2, 3 };
            var map = DownloadWorld.RhythmTyper();
            map.Cover = picture;
            Server.Maps[map.Number] = map;
            string hash = FakeMapServer.Hash(picture);
            using var covers = new CoverCache(world.Service.Server, Path.Combine(world.Root, "covers"), world.Log.Enqueue);
            void Look()
            {
                covers.Want(new[] { hash });
                covers.Update();
            }
            world.Until(() =>
            {
                Look();
                return !covers.IsPending(hash);
            }, "the refusal");
            Assert.That(covers.PathOf(hash), Is.Null);

            SignIn();
            covers.Update();

            Assert.That(covers.IsPending(hash), Is.True, "refused before the sign-in, so asked again");
            world.Until(() =>
            {
                Look();
                return covers.PathOf(hash) != null;
            }, "the picture");
        }

        [TestCase("ERR_ACCOUNT_SUSPENDED", MapFault.Suspended)]
        [TestCase("ERR_ACCOUNT_CLOSING", MapFault.Closing)]
        public void AListRefusedToALimitedAccountIsAskedAgainAfterTheNextSignIn(string code, MapFault fault)
        {
            Server.Maps[4821] = DownloadWorld.RhythmTyper();
            var search = world.Service.Search;
            SignIn();
            search.Show(new MapQuery());
            // The counts too: asked for late, they would be a request more while none is to be made.
            world.Until(() => search.State.Phase == SearchPhase.Ready && search.Counts != null, "the list and the counts");

            Server.Intercept = request => request.Method == HttpMethod.Get ? FakeMapServer.Status(HttpStatusCode.Forbidden, code: code) : null;
            search.Show(new MapQuery { Text = "invented" });
            world.Until(() => search.State.Phase == SearchPhase.Failed, "the refusal");
            int asked = Server.Requests.Count;
            for (int i = 0; i < 20; i++) world.Step();
            Assert.That((search.State.Failure!.Fault, Server.Requests.Count), Is.EqualTo((fault, asked)), "not before the next sign-in");

            Server.Intercept = null;
            SignIn();

            world.Until(() => search.State.Phase == SearchPhase.Ready, "the list");
        }

        [Test]
        public void AListRefusedForWantOfASessionIsAskedAgainAfterTheSignIn()
        {
            Server.Maps[4821] = DownloadWorld.RhythmTyper();
            world.Service.Search.Show(new MapQuery());
            world.Until(() => world.Service.Search.State.Phase == SearchPhase.Failed, "the refusal");
            Assert.That(world.Service.Search.State.Failure!.Fault, Is.EqualTo(MapFault.SignInNeeded));

            SignIn();

            world.Until(() => world.Service.Search.State.Phase == SearchPhase.Ready, "the list");
            Assert.That(world.Service.Search.State.Maps.Single().Number, Is.EqualTo(4821));
        }
    }
}
