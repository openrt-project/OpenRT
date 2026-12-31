using System;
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
    /// <summary>Which request carries the token of a session, and what an answer does to it.</summary>
    [TestFixture]
    public class SessionRequestTests
    {
        private FakeMapServer server = null!;
        private ServerSession session = null!;
        private MapServerClient client = null!;
        private string token = null!;

        [SetUp]
        public void SetUp()
        {
            server = new FakeMapServer { RequiresSession = true };
            session = new ServerSession();
            client = new MapServerClient(new Uri(FakeMapServer.Address), "1.2.3", allowHttp: false, () => server,
                networkAvailable: () => true) { Session = session };
            token = server.OpenSession();
            session.Begin(SessionToken.From(token)!);
        }

        [TearDown]
        public void TearDown()
        {
            client.Dispose();
            server.Dispose();
        }

        private static MapFailure Failure<T>(MapAnswer<T> answer) => ((MapAnswer<T>.Failed)answer).Failure;

        private static T Value<T>(MapAnswer<T> answer) => ((MapAnswer<T>.Ok)answer).Value;

        [Test]
        public async Task EveryQuestionToTheServerCarriesTheTokenAndNoStorageAddressReceivesIt()
        {
            byte[] picture = { 1, 2, 3, 4 };
            var map = DownloadWorld.RhythmTyper();
            map.Cover = picture;
            server.Maps[map.Number] = map;

            Value(await client.ListAsync(new MapQuery(), null, default));
            Value(await client.CountsAsync(default));
            Value(await client.MapAsync(map.Number, default));
            var files = Value(await client.FilesAsync(map.Number, 1, default));
            Value(await client.PictureAsync(FakeMapServer.Hash(picture), default));
            using (Value(await client.OpenFileAsync(files.Files[0].Address!, 0, null, default)))
            {
            }

            var (toFiles, toServer) = (server.FileRequests, server.Requests.Where(a => !a.ForFile).ToList());
            Assert.That(toServer.Select(a => a.Authorization).ToList(), Has.Count.EqualTo(5).And.All.EqualTo("Bearer " + token));
            Assert.That(toFiles.Select(a => a.Authorization).ToList(), Has.Count.EqualTo(2).And.All.Null);
        }

        [Test]
        public async Task AFileOnTheServersOwnHostReceivesNoTokenEither()
        {
            server.Intercept = _ => new HttpResponseMessage { Content = new ByteArrayContent(new byte[] { 1 }) };

            using (Value(await client.OpenFileAsync(new Uri(FakeMapServer.Address + "files/" + new string('a', 64)), 0, null, default)))
            {
            }

            Assert.That(server.Requests.Single().Authorization, Is.Null);
        }

        [Test]
        public async Task ARedirectToAnotherHostIsNotFollowedWithTheToken()
        {
            server.Intercept = request =>
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                redirect.Headers.Location = new Uri("https://elsewhere.example.test/api/v1/maps/counts");
                return request.RequestUri!.Host == "elsewhere.example.test" ? null : redirect;
            };

            Failure(await client.CountsAsync(default));
            Failure(await client.MapAsync(1, default));

            Assert.That(server.Requests.Select(a => a.Address.Host).Distinct(), Is.EqualTo(new[] { "maps.example.test" }));
        }

        [TestCase("https://elsewhere.example.test/api/v1/me")]
        [TestCase("//elsewhere.example.test/api/v1/me")]
        [TestCase("/outside")]
        public void APathCannotLeadAwayFromTheServer(string path)
        {
            var requests = new MapServerRequests(new Uri("https://maps.example.test/base/"), "1.2.3");

            Assert.That(() => requests.ToServer(HttpMethod.Get, path, session.Token), Throws.ArgumentException);
        }

        [Test]
        public async Task AnEndedSessionForgetsTheTokenAndSaysWhy()
        {
            server.EndSessions();

            var failure = Failure(await client.CountsAsync(default));

            Assert.That(failure.Fault, Is.EqualTo(MapFault.SessionEnded));
            Assert.That((session.Token, session.TakeEnd()?.Why, session.TakeEnd()?.Why), Is.EqualTo(((SessionToken?)null, (SessionEnd?)SessionEnd.Ended, (SessionEnd?)null)));
            Assert.That(Failure(await client.CountsAsync(default)).Fault, Is.EqualTo(MapFault.SignInNeeded));
            Assert.That(server.Requests[^1].Authorization, Is.Null);
        }

        [Test]
        public async Task ALateAnswerAboutAnEarlierTokenLeavesTheNewOne()
        {
            var next = SessionToken.From(server.OpenSession())!;
            server.Intercept = _ =>
            {
                session.Begin(next);
                return FakeMapServer.Status(HttpStatusCode.Unauthorized, code: "ERR_SESSION_ENDED");
            };

            Failure(await client.CountsAsync(default));

            Assert.That((session.Token, session.TakeEnd()?.Why), Is.EqualTo((next, (SessionEnd?)null)));
        }

        [TestCase(HttpStatusCode.Forbidden, "ERR_ACCOUNT_SUSPENDED", MapFault.Suspended, false)]
        [TestCase(HttpStatusCode.Forbidden, "ERR_ACCOUNT_CLOSING", MapFault.Closing, false)]
        [TestCase(HttpStatusCode.Forbidden, "ERR_NOT_ALLOWED", MapFault.Refused, true)]
        [TestCase(HttpStatusCode.TooManyRequests, "ERR_DAILY_LIMIT", MapFault.DailyLimit, true)]
        [TestCase(HttpStatusCode.TooManyRequests, "ERR_TOO_MANY_REQUESTS", MapFault.TooManyRequests, true)]
        [TestCase(HttpStatusCode.Unauthorized, "ERR_SIGN_IN_REQUIRED", MapFault.SignInNeeded, true)]
        [TestCase(HttpStatusCode.BadRequest, "ERR_API_VERSION_TOO_OLD", MapFault.GameTooOld, true)]
        public async Task OnlyAnEndedSessionOrALimitedAccountForgetsTheToken(HttpStatusCode status, string code, MapFault fault, bool held)
        {
            server.Intercept = _ => FakeMapServer.Status(status, TimeSpan.FromHours(20), code);

            var failure = Failure(await client.CountsAsync(default));

            Assert.That((failure.Fault, session.Token != null), Is.EqualTo((fault, held)));
            if (fault == MapFault.DailyLimit) Assert.That(failure.RetryAfter, Is.EqualTo(TimeSpan.FromHours(20)));
        }

        [Test]
        public async Task WhatThePlaceOfAFileAnswersNeverEndsTheSession()
        {
            server.Intercept = _ => FakeMapServer.Status(HttpStatusCode.Unauthorized, code: "ERR_SESSION_ENDED");

            var failure = Failure(await client.OpenFileAsync(new Uri("https://files.example.test/f"), 0, null, default));

            Assert.That((failure.Fault, session.Token != null), Is.EqualTo((MapFault.Refused, true)));
        }
    }
}
