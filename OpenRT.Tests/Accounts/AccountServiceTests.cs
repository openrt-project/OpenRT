using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Accounts;
using OpenRT.MapDownloads;
using OpenRT.Tests.MapDownloads;

namespace OpenRT.Tests.Accounts
{
    [TestFixture]
    public class AccountServiceTests
    {
        private const string Name = "Invented_Player";
        private const string Password = "an invented passphrase";

        private DownloadWorld world = null!;

        private FakeMapServer Server => world.Server;
        private AccountService Account => world.Account;

        [SetUp]
        public void SetUp() => world = new DownloadWorld();

        [TearDown]
        public void TearDown() => world.Dispose();

        private void Await<T>() where T : AccountState => world.Until(() => Account.State is T, typeof(T).Name);

        private void SignIn(bool stay = false)
        {
            Account.SignIn(Name, Password, stay);
            Await<AccountState.SignedIn>();
        }

        private Asked[] Ended() => Server.Requests.Where(a => a.Method == HttpMethod.Delete).ToArray();

        private string Token() => Server.Sessions.Keys.Single();

        [Test]
        public void ASignInSendsNameDeviceAndPasswordAndNothingThatNamesASession()
        {
            Account.SignIn("  " + Name + " ", Password, staySignedIn: false);
            Assert.That(Account.State, Is.InstanceOf<AccountState.SigningIn>());
            Await<AccountState.SignedIn>();

            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedIn(Name)));
            var sent = Server.Requests.Single();
            Assert.That((sent.Method, sent.Address.AbsoluteUri), Is.EqualTo((HttpMethod.Post, FakeMapServer.Address + "api/v1/game/sessions")));
            Assert.That((sent.Authorization, sent.Origin, sent.ContentType), Is.EqualTo(((string?)null, (string?)null, "application/json")));
            var body = JObject.Parse(sent.Body!);
            Assert.That(body.Properties().Select(p => p.Name), Is.EquivalentTo(new[] { "name", "password", "device" }));
            Assert.That(((string)body["name"]!, (string)body["password"]!, (string)body["device"]!),
                Is.EqualTo((Name, Password, "OpenRT on Linux")));
        }

        [Test]
        public void AWrongPasswordIsSaidToBeSoAndNothingIsKept()
        {
            Account.SignIn(Name, "not the passphrase at all", staySignedIn: true);
            Await<AccountState.Refused>();

            Assert.That(Account.State, Is.EqualTo(new AccountState.Refused(SignInRefusal.NameOrPassword, null)));
            Assert.That(world.Keyring.Kept, Is.Empty);
            Assert.That(Account.StaysSignedIn, Is.False);
        }

        [Test]
        public void TooManyTriesGiveTheTimeOfTheNextOne()
        {
            Server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(90), "ERR_TOO_MANY_TRIES");
            var before = DateTimeOffset.UtcNow;

            Account.SignIn(Name, Password, false);
            Await<AccountState.Refused>();

            var refused = (AccountState.Refused)Account.State;
            Assert.That(refused.Reason, Is.EqualTo(SignInRefusal.TooManyTries));
            Assert.That(refused.RetryAt, Is.InRange(before.AddSeconds(90), DateTimeOffset.UtcNow.AddSeconds(90)));
        }

        [TestCase(HttpStatusCode.Forbidden, "ERR_ACCOUNT_SUSPENDED", SignInRefusal.Suspended)]
        [TestCase(HttpStatusCode.Forbidden, "ERR_ACCOUNT_CLOSING", SignInRefusal.Closing)]
        [TestCase(HttpStatusCode.BadRequest, "ERR_FIELD_INVALID", SignInRefusal.Other)]
        public void EveryRefusalHasItsCase(HttpStatusCode status, string code, SignInRefusal reason)
        {
            Server.Intercept = _ => FakeMapServer.Status(status, code: code);

            Account.SignIn(Name, Password, false);
            Await<AccountState.Refused>();

            Assert.That(Account.State, Is.EqualTo(new AccountState.Refused(reason, null)));
        }

        [TestCase(HttpStatusCode.ServiceUnavailable, "ERR_DATABASE_UNAVAILABLE", MapFault.Closed)]
        [TestCase(HttpStatusCode.TooManyRequests, "ERR_SERVER_BUSY", MapFault.TooManyRequests)]
        [TestCase(HttpStatusCode.InternalServerError, null, MapFault.Unreachable)]
        [TestCase(HttpStatusCode.Created, null, MapFault.Unreadable)]
        [TestCase(HttpStatusCode.BadRequest, "ERR_API_VERSION_TOO_OLD", MapFault.GameTooOld)]
        public void AServerThatCannotAnswerIsAway(HttpStatusCode status, string? code, MapFault fault)
        {
            Server.Intercept = _ => FakeMapServer.Status(status, code: code);

            Account.SignIn(Name, Password, false);
            Await<AccountState.ServerAway>();

            Assert.That(Account.State, Is.EqualTo(new AccountState.ServerAway(fault, false)));
        }

        [Test]
        public void ASignInNeverHoldsTheGameUpAndASecondOneIsNotSent()
        {
            var answer = new ManualResetEventSlim();
            Server.Intercept = _ =>
            {
                answer.Wait();
                return null;
            };

            Account.SignIn(Name, Password, false);
            Account.SignIn(Name, Password, false);
            world.Step();
            Assert.That(Account.State, Is.InstanceOf<AccountState.SigningIn>());

            answer.Set();
            Await<AccountState.SignedIn>();
            Assert.That(Server.Requests, Has.Count.EqualTo(1));
        }

        [Test]
        public void ASessionThatIsNotKeptEndsWhenTheGameCloses()
        {
            SignIn(stay: false);
            string token = Token();

            world.Service.Dispose();

            Assert.That(world.Keyring.Kept, Is.Empty);
            Assert.That(Ended().Select(a => (a.Address.AbsolutePath, a.Authorization)), Is.EqualTo(new[] { ("/api/v1/session", (string?)("Bearer " + token)) }));
            Assert.That(Server.Sessions, Is.Empty);
        }

        [Test]
        public void AKeptSessionIsTakenUpByTheNextStart()
        {
            SignIn(stay: true);
            string token = Token();
            world.Until(() => Account.StaysSignedIn, "the token to be kept");
            Assert.That(world.Keyring.Kept[FakeMapServer.Address], Is.EqualTo(token));

            world.Restart();
            Await<AccountState.SignedIn>();

            Assert.That(Ended(), Is.Empty);
            var asked = Server.Requests[^1];
            Assert.That((asked.Address.AbsolutePath, asked.Authorization), Is.EqualTo(("/api/v1/me", "Bearer " + token)));
        }

        [Test]
        public void ATokenKeptForAnotherServerIsNotUsed()
        {
            world.Keyring.Kept["https://other.example.test/"] = Server.OpenSession();

            world.Restart();
            SignIn();

            Assert.That(Server.Requests.Select(a => a.Address.AbsolutePath), Is.EqualTo(new[] { "/api/v1/game/sessions" }));
        }

        [Test]
        public void WithoutAKeyringTheSessionStaysInMemoryAndEndsAtClose()
        {
            world.Keyring.Available = false;

            SignIn(stay: true);
            Assert.That((Account.CanStaySignedIn, Account.StaysSignedIn), Is.EqualTo((false, false)));
            world.Service.Dispose();

            Assert.That(Ended(), Has.Length.EqualTo(1));
        }

        [Test]
        public void WhetherTheSignInCanBeKeptIsKnownOnceTheKeyringHasAnswered()
        {
            var locked = new TaskCompletionSource();
            world.Keyring.Locked = locked.Task;
            world.Step();
            Assert.That(Account.CanStaySignedIn, Is.False);

            locked.SetResult();

            world.Until(() => Account.CanStaySignedIn, "the keyring's answer");
        }

        [Test]
        public void ClosingWaitsNeitherForAServerNorForALockedKeyring()
        {
            // Long enough that one limit and two can be told apart.
            var limit = TimeSpan.FromSeconds(8);
            var enough = limit * 1.75;

            Assert.That(Fastest.Of(3, enough, () => TimeToClose(limit)), Is.LessThan(enough), "the keyring and the server share one limit");
        }

        // How long closing takes while the keyring is locked and the server says nothing about the end of the session.
        private static TimeSpan TimeToClose(TimeSpan limit)
        {
            var locked = new TaskCompletionSource();
            var silent = new TaskCompletionSource();
            using var closed = new DownloadWorld();
            // Locked from the start, so that the keyring is still busy at the close and the session is not kept.
            closed.Keyring.Locked = locked.Task;
            closed.Account.SignIn(Name, Password, staySignedIn: true);
            closed.Until(() => closed.Account.State is AccountState.SignedIn, "the sign-in");
            closed.Account.CloseLimit = limit;
            closed.Server.Intercept = _ =>
            {
                silent.Task.Wait();
                return null;
            };
            try
            {
                var closing = Stopwatch.StartNew();
                HangGuard.Wait("the game to close", Task.Run(closed.Account.Dispose));
                var taken = closing.Elapsed;

                Assert.That(closed.Server.Requests.Count(a => a.Method == HttpMethod.Delete), Is.EqualTo(1));
                return taken;
            }
            finally
            {
                locked.SetResult();
                silent.SetResult();
            }
        }

        [Test]
        public void AnotherWindowsNewerSignInStaysInTheKeyring([Values] bool endedByServer)
        {
            SignIn(stay: true);
            world.Until(() => Account.StaysSignedIn, "the token to be kept");
            // Another window of the game has signed out and in again, which replaced the kept token.
            string newer = Server.OpenSession();
            world.Keyring.Kept[FakeMapServer.Address] = newer;

            if (endedByServer)
            {
                Server.Sessions.TryRemove(Account.Session.Token!.Value, out _);
                Account.Check();
                world.Until(() => Account.State is AccountState.SignedOut { Cause: SignOutCause.ByServer }, "the server's sign-out");
            }
            else Account.SignOut();
            // Closing waits for the keyring's work.
            world.Restart();

            Assert.That(world.Keyring.Kept.GetValueOrDefault(FakeMapServer.Address), Is.EqualTo(newer));
        }

        [Test]
        public void SigningOutForgetsTheTokenAtOnceAndTellsTheServer()
        {
            SignIn(stay: true);
            // Before it is kept, an empty keyring would say nothing about its removal.
            world.Until(() => Account.StaysSignedIn, "the token to be kept");
            string token = Token();

            Account.SignOut();

            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedOut(SignOutCause.ByPlayer)));
            Assert.That(Account.Session.Token, Is.Null);
            world.Until(() => Server.Sessions.IsEmpty && world.Keyring.Kept.IsEmpty, "the session to end");
            Assert.That(Ended().Single().Authorization, Is.EqualTo("Bearer " + token));
        }

        [Test]
        public void SigningOutEverywhereEndsEverySessionOfTheAccount()
        {
            string elsewhere = Server.OpenSession();
            SignIn(stay: true);
            world.Until(() => Account.StaysSignedIn, "the token to be kept");

            Account.SignOutEverywhere();
            Assert.That(Account.State, Is.InstanceOf<AccountState.SigningOut>());
            Await<AccountState.SignedOut>();

            Assert.That(Server.Sessions.ContainsKey(elsewhere), Is.False);
            Assert.That(Server.Sessions, Is.Empty);
            var sent = Ended().Single();
            Assert.That((sent.Address.AbsolutePath, sent.Address.Query), Is.EqualTo(("/api/v1/me/sessions", "")));
            world.Until(() => world.Keyring.Kept.IsEmpty, "the token to be removed");
        }

        [Test]
        public void SigningOutEverywhereWithoutTheServerKeepsThePlayerSignedIn()
        {
            SignIn(stay: true);
            Server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.ServiceUnavailable);

            Account.SignOutEverywhere();
            Await<AccountState.ServerAway>();
            Assert.That(Account.State, Is.EqualTo(new AccountState.ServerAway(MapFault.Closed, true)));
            Assert.That(Account.Session.Token, Is.Not.Null);

            Server.Intercept = null;
            Account.Check();
            Await<AccountState.SignedIn>();
        }

        [Test]
        public void AKeptSessionIsKeptWhileTheServerIsAway()
        {
            string token = Server.OpenSession();
            world.Keyring.Kept[FakeMapServer.Address] = token;
            world.Network = false;
            Server.Intercept = _ => throw new HttpRequestException("no connection");

            Await<AccountState.ServerAway>();
            Assert.That(Account.State, Is.EqualTo(new AccountState.ServerAway(MapFault.Offline, true)));
            Assert.That(world.Keyring.Kept[FakeMapServer.Address], Is.EqualTo(token));

            world.Network = true;
            Server.Intercept = null;
            Account.Check();
            Await<AccountState.SignedIn>();
        }

        [Test]
        public void AKeptSessionTheServerHasEndedIsForgotten()
        {
            world.Keyring.Kept[FakeMapServer.Address] = "ortg_ended";

            world.Until(() => Account.State is AccountState.SignedOut { Cause: SignOutCause.ByServer }, "the server's sign-out");

            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedOut(SignOutCause.ByServer)));
            Assert.That(Account.Session.Token, Is.Null);
            world.Until(() => world.Keyring.Kept.IsEmpty, "the token to be removed");
        }

        [TestCase("suspended", SignInRefusal.Suspended)]
        [TestCase("closing", SignInRefusal.Closing)]
        public void AKeptSessionOfALimitedAccountIsNotKept(string standing, SignInRefusal reason)
        {
            world.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            Server.Standing = standing;

            Await<AccountState.Refused>();

            Assert.That(Account.State, Is.EqualTo(new AccountState.Refused(reason, null)));
            Assert.That(Account.Session.Token, Is.Null);
        }

        [Test]
        public void AnAccountInAStateFromLaterStaysSignedInAndIsNotTakenForAnActiveOne()
        {
            world.Keyring.Kept[FakeMapServer.Address] = Server.OpenSession();
            Server.Standing = "resting";

            Await<AccountState.SignedIn>();
            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedIn(Name, StandingUnknown: true)));
            Assert.That((Account.Session.Token != null, Account.StaysSignedIn), Is.EqualTo((true, true)));

            // A question behind the page tells of a change too.
            Server.Standing = "active";
            Account.AskDownloads();
            world.Until(() => Account.State == new AccountState.SignedIn(Name), "the state the game knows");
        }

        [Test]
        public void SigningInBeforeTheKeyringAnswersReplacesTheKeptSession()
        {
            var locked = new TaskCompletionSource();
            string earlier = Server.OpenSession();
            world.Keyring.Kept[FakeMapServer.Address] = earlier;
            world.Keyring.Locked = locked.Task;
            world.Step();

            SignIn(stay: true);
            locked.SetResult();

            world.Until(() => !Server.Sessions.ContainsKey(earlier) && Account.StaysSignedIn, "the earlier session to end");
            Assert.That(world.Keyring.Kept[FakeMapServer.Address], Is.EqualTo(Token()));
            Assert.That(Account.State, Is.EqualTo(new AccountState.SignedIn(Name)));
        }

        [Test]
        public void NeitherALogLineNorAStateHoldsThePasswordOrTheToken()
        {
            SignIn(stay: true);
            string token = Token();
            var seen = new System.Collections.Generic.List<string> { Account.State.ToString(), Account.Session.Token!.ToString() };
            Server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.ServiceUnavailable);
            Account.SignOutEverywhere();
            Await<AccountState.ServerAway>();
            Server.Intercept = _ =>
            {
                var broken = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"name\": " + token) };
                return broken;
            };
            Account.Check();
            world.Until(() => Account.State is AccountState.ServerAway { Fault: MapFault.Unreadable }, "the unreadable answer");

            Assert.That(world.Log, Is.Not.Empty);
            Assert.That(world.Log.Concat(seen).Where(line => line.Contains(token) || line.Contains(Password)), Is.Empty);
        }

        [TestCase("ortg_abc def")]
        [TestCase("ortg_abc\r\nX: y")]
        [TestCase("")]
        public void WhatNoHeaderMayCarryIsNotAToken(string text) => Assert.That(SessionToken.From(text), Is.Null);
    }
}
