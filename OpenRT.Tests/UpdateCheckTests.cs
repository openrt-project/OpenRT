using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.UI.Notifications;
using OpenRT.Updates;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UpdateRulesTests
    {
        private static SemanticVersion Version(string text)
        {
            Assert.That(SemanticVersion.TryParse(text, out var version), Is.True, text);
            return version;
        }

        // Lowest first; the middle run is the example of section 11 of the specification.
        private static readonly string[] Ascending =
        {
            "0.1.0-alpha.0.dev", "0.1.0-alpha.1", "0.1.0-alpha.1.dev", "0.1.0-alpha.2", "0.1.0-alpha.9", "0.1.0-alpha.10",
            "0.1.0-beta.1", "0.1.0", "0.1.1", "0.2.0-alpha.1", "0.9.0", "0.10.0",
            "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0",
            "99999999999999999999.0.0"
        };

        [Test]
        public void VersionsAreOrderedByPrecedence()
        {
            for (int i = 0; i < Ascending.Length; i++)
            {
                for (int j = 0; j < Ascending.Length; j++)
                {
                    Assert.That(Math.Sign(Version(Ascending[i]).CompareTo(Version(Ascending[j]))), Is.EqualTo(Math.Sign(i - j)),
                        $"{Ascending[i]} against {Ascending[j]}");
                }
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("1.0")]
        [TestCase("v1.0.0")]
        [TestCase("01.0.0")]
        [TestCase("1.0.0-01")]
        [TestCase("1.0.0-alpha..1")]
        [TestCase("1.0.0+build")]
        [TestCase("1.0.0\n")]
        [TestCase("1.0.0-a/../../x")]
        [TestCase("1.0.0-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
        public void WhatIsNoVersionIsNotRead(string? text) => Assert.That(SemanticVersion.TryParse(text, out _), Is.False);

        [TestCase("0.1.0-alpha.1", "0.1.0-alpha.2", null, "0.1.0-alpha.2")]
        [TestCase("0.1.0-alpha.2", "0.1.0-alpha.2", null, null)]
        [TestCase("0.1.0-alpha.3", "0.1.0-alpha.2", null, null)]
        [TestCase("0.1.0-alpha.9", "0.1.0-alpha.10", null, "0.1.0-alpha.10")]
        [TestCase("0.1.0-alpha.10", "0.1.0-alpha.9", null, null)]
        [TestCase("0.1.0-alpha.4", "0.1.0-beta.1", null, "0.1.0-beta.1")]
        [TestCase("0.1.0-beta.1", "0.1.0", null, "0.1.0")]
        [TestCase("0.1.0", "0.1.0-beta.1", null, null)]
        [TestCase("0.1.0-alpha.1.dev", "0.1.0-alpha.1", null, null)]
        [TestCase("0.1.0-alpha.1.dev", "0.1.0-alpha.2", null, "0.1.0-alpha.2")]
        [TestCase("0.1.0-alpha.1", "0.1.0-alpha.2", "0.1.0-alpha.2", null)]
        [TestCase("0.1.0-alpha.1", "0.1.0-alpha.3", "0.1.0-alpha.2", "0.1.0-alpha.3")]
        [TestCase("0.1.0-alpha.1", "0.1.0-alpha.2", "0.1.0-alpha.3", null)]
        [TestCase("0.1.0-alpha.1", "0.1.0-alpha.2", "damaged", "0.1.0-alpha.2")]
        [TestCase("0.1.0-alpha.1", "damaged", null, null)]
        [TestCase("0.1.0-alpha.1", "", "", null)]
        public void TheVersionToAnnounceIsNewerThanTheGameAndThanWhatWasDismissed(string running, string newest, string? dismissed, string? expected) =>
            Assert.That(UpdateRules.VersionToAnnounce(running, newest, dismissed)?.ToString(), Is.EqualTo(expected));

        [TestCase(UpdateCheckChoice.Default, "0.1.0-alpha.1", true)]
        [TestCase(UpdateCheckChoice.Default, "0.1.0-alpha.1.dev", false)]
        [TestCase(UpdateCheckChoice.On, "0.1.0-alpha.1.dev", true)]
        [TestCase(UpdateCheckChoice.Off, "0.1.0-alpha.1", false)]
        public void AReleaseAsksUnlessToldNotTo(UpdateCheckChoice choice, string running, bool asks) =>
            Assert.That(UpdateRules.Asks(choice, running), Is.EqualTo(asks));

        [Test]
        public void ACheckIsDueOnceADay()
        {
            var now = new DateTimeOffset(2030, 5, 2, 12, 0, 0, TimeSpan.Zero);

            Assert.That(UpdateRules.IsCheckDue(null, now), Is.True);
            Assert.That(UpdateRules.IsCheckDue(now, now), Is.False);
            Assert.That(UpdateRules.IsCheckDue(now.AddHours(-24).AddSeconds(1), now), Is.False);
            Assert.That(UpdateRules.IsCheckDue(now.AddHours(-24), now), Is.True);
            Assert.That(UpdateRules.IsCheckDue(now.AddHours(1), now), Is.False);
            Assert.That(UpdateRules.IsCheckDue(now.AddDays(400), now), Is.True, "a clock once set far ahead does not stop the checks");
        }

        [Test]
        public void TheReleasePageIsBuiltFromTheVersion() =>
            Assert.That(UpdateRules.ReleasePage(Version("0.1.0-alpha.2")),
                Is.EqualTo("https://github.com/openrt-project/OpenRT/releases/tag/v0.1.0-alpha.2"));
    }

    /// <summary>The question to GitHub, answered by a stand-in: no test uses the network.</summary>
    [TestFixture]
    public class GitHubReleaseFeedTests
    {
        private sealed class StandIn(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => answer(request, cancel);
        }

        // A stream that cannot say how long it is, and fails where asked to.
        private sealed class Unsized(byte[] bytes, bool breaks = false) : Stream
        {
            private int position;
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (breaks) throw new IOException("the connection was lost");
                int read = Math.Min(count, bytes.Length - position);
                Array.Copy(bytes, position, buffer, offset, read);
                position += read;
                return read;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private static GitHubReleaseFeed Feed(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer, TimeSpan? limit = null) =>
            new("0.1.0-alpha.1", () => new StandIn(answer), limit ?? HangGuard.Limit);

        private static Task<ReleaseAnswer> Ask(HttpContent content, HttpStatusCode status = HttpStatusCode.OK) =>
            Feed((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = content })).AskAsync(CancellationToken.None);

        private static Task<ReleaseAnswer> Ask(string body, HttpStatusCode status = HttpStatusCode.OK) =>
            Ask(new StringContent(body, Encoding.UTF8, "application/json"), status);

        private static string Code(ReleaseAnswer answer) => ((ReleaseAnswer.Failed)answer).Code;

        [Test]
        public async Task TheNewestIsTheHighestVersionAmongTheTagsOfReleasesThatAreNoDrafts()
        {
            var answer = await Ask("""
                [
                  { "tag_name": "v0.1.0-alpha.9", "draft": false, "prerelease": true },
                  { "tag_name": "sounds-1", "draft": false },
                  { "tag_name": "v0.1.0-alpha.10", "draft": false, "published_at": "2030-01-01T00:00:00Z" },
                  { "tag_name": "v0.2.0", "draft": true },
                  { "tag_name": "0.3.0" },
                  { "tag_name": "v1.0.0/../x" },
                  { "name": "no tag" }
                ]
                """);

            var listed = (ReleaseAnswer.Listed)answer;
            Assert.That((listed.Newest!.ToString(), listed.Ignored), Is.EqualTo(("0.1.0-alpha.10", 4)));
        }

        [TestCase("[]", 0)]
        [TestCase("""[ { "tag_name": "nightly" } ]""", 1)]
        public async Task AListWithoutAVersionNamesNone(string body, int ignored)
        {
            var listed = (ReleaseAnswer.Listed)await Ask(body);

            Assert.That((listed.Newest, listed.Ignored), Is.EqualTo(((SemanticVersion?)null, ignored)));
        }

        [Test]
        public async Task TheQuestionNamesTheGameAndItsVersionAndNothingElse()
        {
            HttpRequestMessage? sent = null;
            var feed = Feed((request, _) =>
            {
                sent = request;
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent("[]") });
            });

            await feed.AskAsync(CancellationToken.None);

            Assert.That((sent!.Method, sent.RequestUri!.AbsoluteUri, sent.Content), Is.EqualTo((HttpMethod.Get, GitHubReleaseFeed.ListAddress, (HttpContent?)null)));
            Assert.That(sent.Headers.Select(h => h.Key), Is.EquivalentTo(new[] { "User-Agent", "Accept" }));
            Assert.That(sent.Headers.UserAgent.ToString(), Is.EqualTo("OpenRT/0.1.0-alpha.1"));
        }

        [Test]
        public void TheConnectionFollowsNoRedirectAndKeepsNoCookie()
        {
            using var handler = GitHubReleaseFeed.CreateHandler();

            Assert.That((handler.AllowAutoRedirect, handler.UseCookies, handler.Credentials, handler.ActivityHeadersPropagator),
                Is.EqualTo((false, false, (ICredentials?)null, (System.Diagnostics.DistributedContextPropagator?)null)));
        }

        [TestCase(HttpStatusCode.Forbidden, "ERR_UPDATE_LIMITED")]
        [TestCase(HttpStatusCode.TooManyRequests, "ERR_UPDATE_LIMITED")]
        [TestCase(HttpStatusCode.NotFound, "ERR_UPDATE_STATUS")]
        [TestCase(HttpStatusCode.InternalServerError, "ERR_UPDATE_STATUS")]
        [TestCase(HttpStatusCode.MovedPermanently, "ERR_UPDATE_REDIRECT")]
        [TestCase(HttpStatusCode.Found, "ERR_UPDATE_REDIRECT")]
        [TestCase(HttpStatusCode.TemporaryRedirect, "ERR_UPDATE_REDIRECT")]
        public async Task AnyOtherStatusIsAFailureAndTheBodyIsNotBelieved(HttpStatusCode status, string code) =>
            Assert.That(Code(await Ask("""[ { "tag_name": "v9.0.0" } ]""", status)), Is.EqualTo(code));

        [TestCase("[ {")]
        [TestCase("<html></html>")]
        [TestCase("")]
        [TestCase("{ \"message\": \"no\" }")]
        [TestCase("[ 1 ]")]
        [TestCase("[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]")]
        public async Task ABrokenAnswerIsAFailure(string body) => Assert.That(Code(await Ask(body)), Is.EqualTo("ERR_UPDATE_ANSWER_INVALID"));

        [Test]
        public async Task AHugeAnswerIsNotRead()
        {
            var huge = Encoding.UTF8.GetBytes("[" + new string(' ', GitHubReleaseFeed.MaxAnswerBytes) + "]");

            Assert.That(Code(await Ask(new ByteArrayContent(huge))), Is.EqualTo("ERR_UPDATE_TOO_LARGE"), "its length is told");
            Assert.That(Code(await Ask(new StreamContent(new Unsized(huge)))), Is.EqualTo("ERR_UPDATE_TOO_LARGE"), "its length is not told");
        }

        [Test]
        public async Task AnAnswerAtTheLimitIsRead()
        {
            var full = Encoding.UTF8.GetBytes("[" + new string(' ', GitHubReleaseFeed.MaxAnswerBytes - 2) + "]");

            Assert.That(await Ask(new StreamContent(new Unsized(full))), Is.InstanceOf<ReleaseAnswer.Listed>());
        }

        [Test]
        public async Task ALostConnectionIsAFailure()
        {
            var offline = Feed((_, _) => throw new HttpRequestException("no route to the host"));

            Assert.That(Code(await offline.AskAsync(CancellationToken.None)), Is.EqualTo("ERR_UPDATE_UNREACHABLE"));
            Assert.That(Code(await Ask(new StreamContent(new Unsized(new byte[8], breaks: true)))), Is.EqualTo("ERR_UPDATE_UNREACHABLE"));
        }

        [Test]
        public async Task ASlowAnswerIsGivenUp()
        {
            var slow = Feed(async (_, cancel) =>
            {
                await Task.Delay(Timeout.Infinite, cancel);
                return new HttpResponseMessage();
            }, TimeSpan.FromMilliseconds(20));
            var question = slow.AskAsync(CancellationToken.None);

            await HangGuard.Within(question, "the time limit of the question");

            Assert.That(Code(await question), Is.EqualTo("ERR_UPDATE_TIMEOUT"));
        }

        [Test]
        public void ACancelledQuestionThrows()
        {
            using var cancel = new CancellationTokenSource();
            var feed = Feed(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage();
            });
            var question = feed.AskAsync(cancel.Token);

            cancel.Cancel();

            Assert.That(async () => await question, Throws.InstanceOf<OperationCanceledException>());
        }
    }

    [TestFixture]
    public class UpdateCheckerTests
    {
        private sealed class Releases : IReleaseFeed
        {
            private int asked;
            public int Asked => Volatile.Read(ref asked);
            public Func<CancellationToken, Task<ReleaseAnswer>> Answer = null!;

            public Task<ReleaseAnswer> AskAsync(CancellationToken cancel)
            {
                Interlocked.Increment(ref asked);
                return Answer(cancel);
            }

            public void Has(string? version, int ignored = 0)
            {
                SemanticVersion? newest = SemanticVersion.TryParse(version, out var parsed) ? parsed : null;
                Answer = _ => Task.FromResult<ReleaseAnswer>(new ReleaseAnswer.Listed(newest, ignored));
            }

            public void Hangs() => Answer = async cancel =>
            {
                await Task.Delay(Timeout.Infinite, cancel);
                throw new InvalidOperationException("unreachable");
            };
        }

        private Releases releases = null!;
        private UpdateSettings settings = null!;
        private NotificationOverlay toasts = null!;
        private UpdateChecker checker = null!;
        private DateTimeOffset now;
        private List<string> opened = null!;
        private List<string> log = null!;

        [SetUp]
        public void SetUp()
        {
            releases = new Releases();
            releases.Has("0.1.0-alpha.2");
            settings = new UpdateSettings();
            toasts = new NotificationOverlay(_ => null!);
            now = new DateTimeOffset(2030, 5, 2, 12, 0, 0, TimeSpan.Zero);
            opened = new List<string>();
            log = new List<string>();
            checker = Start();
        }

        [TearDown]
        public void TearDown()
        {
            checker.Dispose();
            toasts.Dispose();
        }

        // A checker as one start of the game makes it.
        private UpdateChecker Start(string running = "0.1.0-alpha.1") =>
            new(releases, settings, toasts, running, () => now, opened.Add, log.Add);

        private void Restart(string running = "0.1.0-alpha.1")
        {
            checker.Dispose();
            toasts.DismissAll();
            checker = Start(running);
        }

        private void Answered()
        {
            if (checker.Pending is not { } question) return;
            HangGuard.Until(() => question.IsCompleted, "the answer");
        }

        // A step on a menu, and one more once a question it started has its answer.
        private void OnMenu()
        {
            checker.Update(playing: false, menuInView: true);
            Answered();
            checker.Update(playing: false, menuInView: true);
        }

        [Test]
        public void ANewerVersionIsAskedForAndShown()
        {
            OnMenu();

            Assert.That((releases.Asked, toasts.HasNotice, settings.Newest.Value), Is.EqualTo((1, true, "0.1.0-alpha.2")));
            Assert.That(log, Has.Count.EqualTo(1));
        }

        [TestCase("0.1.0-alpha.1")]
        [TestCase("0.1.0-alpha.0")]
        [TestCase(null)]
        public void NothingNewerShowsNothing(string? newest)
        {
            releases.Has(newest);

            OnMenu();

            Assert.That(toasts.HasNotice, Is.False);
        }

        [Test]
        public void ItAsksAtMostOnceADayAlsoAcrossStarts()
        {
            OnMenu();
            now = now.AddHours(23);
            OnMenu();
            Restart();
            OnMenu();
            Assert.That(releases.Asked, Is.EqualTo(1));
            Assert.That(toasts.HasNotice, Is.True, "the next start still knows the newer version");

            now = now.AddHours(1);
            OnMenu();
            Assert.That(releases.Asked, Is.EqualTo(2));
        }

        [Test]
        public void AClockBeforeNineteenSeventyStillAsksOnceADay()
        {
            now = new DateTimeOffset(1969, 5, 2, 12, 0, 0, TimeSpan.Zero);
            OnMenu();
            now = now.AddHours(1);
            OnMenu();
            Assert.That(releases.Asked, Is.EqualTo(1));

            now = now.AddHours(23);
            OnMenu();

            Assert.That(releases.Asked, Is.EqualTo(2));
        }

        [Test]
        public void WhatItRemembersIsSavedWithTheSettings()
        {
            string folder = Path.Combine(Path.GetTempPath(), "openrt-updates-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var store = new SettingsStore(folder))
                {
                    settings.Bind(store);
                    OnMenu();
                    toasts.DismissNotice();
                }

                var loaded = new UpdateSettings();
                using var again = new SettingsStore(folder);
                loaded.Bind(again);

                Assert.That((loaded.Check.Value, loaded.LastAsked.Value, loaded.Newest.Value, loaded.Dismissed.Value),
                    Is.EqualTo((UpdateCheckChoice.Default, now.ToUnixTimeSeconds(), "0.1.0-alpha.2", "0.1.0-alpha.2")));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }

        [Test]
        public void SwitchedOffItAsksNothingAndShowsNothing()
        {
            settings.Check.Value = UpdateCheckChoice.Off;
            settings.Newest.Value = "0.1.0-alpha.2";

            OnMenu();

            Assert.That((releases.Asked, checker.Pending, toasts.HasNotice, settings.LastAsked.Value), Is.EqualTo((0, (Task?)null, false, 0L)));
        }

        [Test]
        public void SwitchingItOffTakesTheNoticeAwayAndStopsAQuestion()
        {
            releases.Hangs();
            settings.Newest.Value = "0.1.0-alpha.2";
            checker.Update(false, true);
            var question = checker.Pending!;
            Assert.That(toasts.HasNotice, Is.True);

            settings.Check.Value = UpdateCheckChoice.Off;
            checker.Update(false, true);

            HangGuard.Until(() => question.IsCompleted, "the stopped question");
            Assert.That((question.IsCanceled, checker.Pending, toasts.HasNotice), Is.EqualTo((true, (Task?)null, false)));
        }

        [Test]
        public void ADevelopmentBuildAsksNobodyUntilSwitchedOn()
        {
            Restart("0.1.0-alpha.1.dev");
            OnMenu();
            Assert.That(releases.Asked, Is.Zero);

            settings.Check.Value = UpdateCheckChoice.On;
            OnMenu();

            Assert.That((releases.Asked, toasts.HasNotice), Is.EqualTo((1, true)));
        }

        [Test]
        public void DuringAPlayItNeitherAsksNorShows()
        {
            settings.Newest.Value = "0.1.0-alpha.2";

            checker.Update(playing: true, menuInView: false);

            Assert.That((releases.Asked, checker.Pending, toasts.HasNotice), Is.EqualTo((0, (Task?)null, false)));
        }

        [Test]
        public void APlayThatStartsStopsTheQuestion()
        {
            releases.Hangs();
            checker.Update(false, true);
            var question = checker.Pending!;
            HangGuard.Until(() => releases.Asked == 1, "the question to start");

            checker.Update(true, false);
            HangGuard.Until(() => question.IsCompleted, "the stopped question");
            checker.Update(true, false);
            OnMenu();

            Assert.That((question.IsCanceled, releases.Asked, toasts.HasNotice), Is.EqualTo((true, 1, false)));
            Assert.That(log, Is.EqualTo(new[] { "[INFO] updates: the check was stopped because a play started" }));
        }

        [Test]
        public void TheNoticeLeavesForAPlayOrADialogAndComesBack()
        {
            OnMenu();

            checker.Update(playing: true, menuInView: false);
            Assert.That(toasts.HasNotice, Is.False);
            OnMenu();
            Assert.That(toasts.HasNotice, Is.True);

            checker.Update(playing: false, menuInView: false);
            Assert.That(toasts.HasNotice, Is.False);
            OnMenu();
            Assert.That(toasts.HasNotice, Is.True);
        }

        [Test]
        public void ADismissedVersionStaysAwayAndTheNextOneShows()
        {
            OnMenu();
            toasts.DismissNotice();
            OnMenu();
            Assert.That(toasts.HasNotice, Is.False);
            Restart();
            OnMenu();
            Assert.That(toasts.HasNotice, Is.False);

            releases.Has("0.1.0-alpha.3");
            now = now.AddDays(1);
            OnMenu();

            Assert.That(toasts.HasNotice, Is.True);
        }

        [Test]
        public void ANoticeThatHadItsTimeWaitsForTheNextStart()
        {
            OnMenu();
            toasts.Update(0.0, 16.0);
            toasts.Update(9000.0, 16.0);
            OnMenu();
            Assert.That(toasts.HasNotice, Is.False);

            Restart();
            OnMenu();

            Assert.That(toasts.HasNotice, Is.True);
        }

        [Test]
        public void TheButtonOpensThePageOfThatReleaseAndTheNoticeIsDoneForThisStart()
        {
            OnMenu();

            toasts.InvokeNotice();
            OnMenu();

            Assert.That(opened, Is.EqualTo(new[] { "https://github.com/openrt-project/OpenRT/releases/tag/v0.1.0-alpha.2" }));
            Assert.That((toasts.HasNotice, settings.Dismissed.Value), Is.EqualTo((false, "")));
        }

        [Test]
        public void AFailureIsOneLineInTheLogAndNothingOnScreen()
        {
            releases.Answer = _ => Task.FromResult<ReleaseAnswer>(new ReleaseAnswer.Failed("ERR_UPDATE_LIMITED", "status 403;\nlater"));

            OnMenu();
            OnMenu();

            Assert.That(log, Is.EqualTo(new[] { "[WARN] ERR_UPDATE_LIMITED: status 403; later" }));
            Assert.That((releases.Asked, toasts.HasNotice), Is.EqualTo((1, false)));
        }

        [Test]
        public void AnUnforeseenFaultAndAListWithoutVersionsAreLoggedToo()
        {
            releases.Answer = _ => throw new FormatException("odd");
            OnMenu();
            now = now.AddDays(1);
            releases.Has(null, ignored: 2);
            OnMenu();

            Assert.That(log, Is.EqualTo(new[]
            {
                "[WARN] ERR_UPDATE_FAILED: odd",
                "[WARN] ERR_UPDATE_NO_VERSION: no release has a version tag (2 ignored)"
            }));
            Assert.That(toasts.HasNotice, Is.False);
        }

        [Test]
        public void AFailureKeepsWhatAnEarlierCheckFound()
        {
            OnMenu();
            now = now.AddDays(1);
            releases.Answer = _ => Task.FromResult<ReleaseAnswer>(new ReleaseAnswer.Failed("ERR_UPDATE_UNREACHABLE", "offline"));
            Restart();

            OnMenu();

            Assert.That((settings.Newest.Value, toasts.HasNotice), Is.EqualTo(("0.1.0-alpha.2", true)));
        }

        [Test]
        public void TheNoticeSaysTheVersionAndNamesBothKeys()
        {
            SemanticVersion.TryParse("0.1.0-alpha.2", out var version);

            var notice = UpdateChecker.Notice(version, () => { }, () => { }, () => { });

            Assert.That(notice.Description, Is.EqualTo(Texts.Messages.NewVersionAvailable("0.1.0-alpha.2")));
            Assert.That((notice.KeyHint, notice.DismissKeyHint), Is.EqualTo(("Ctrl+U", "Ctrl+D")));
        }
    }
}
