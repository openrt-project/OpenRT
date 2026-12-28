using System;
using NUnit.Framework;
using OpenRT.Accounts;

namespace OpenRT.Tests.Accounts
{
    /// <summary>The count of the day's downloads where answers cross, which no stand-in brings about in a set order.</summary>
    [TestFixture]
    public class DownloadTallyTests
    {
        private static readonly DateTimeOffset Noon = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

        private static readonly SessionToken Token = SessionToken.From("an-invented-token")!;

        private ServerSession session = null!;
        private DateTimeOffset now;

        [SetUp]
        public void SetUp()
        {
            now = Noon;
            session = new ServerSession(() => now);
            session.Begin(Token);
        }

        private void Tell(long used, long allowance = 2_000) => session.DownloadsTold(Token, DailyDownloads.Of(used, allowance), null);

        private void AskAndTell(long used, long allowance = 2_000)
        {
            session.DownloadsAsked();
            Tell(used, allowance);
        }

        private void Files(FilesAnswer answer)
        {
            session.FilesAsked(Token);
            session.FilesAnswered(Token, answer);
        }

        // An answer of 151 can hold the download or one of another computer, and the server alone knows which.
        [TestCase(150, 151, Description = "made before the server counted the download")]
        [TestCase(151, 152, Description = "made after it, or another computer has had one")]
        [TestCase(170, 171, Description = "another computer has had some")]
        public void ADownloadBesideTheQuestionHasTheServerAskedOnceMore(long told, long most)
        {
            AskAndTell(150);

            session.DownloadsAsked();
            Files(FilesAnswer.Given);
            Tell(told);

            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((most, true)), "never more left than there are");
            AskAndTell(171);
            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((171L, false)));
        }

        [Test]
        public void TheServerIsNotAskedAgainWhileFilesAreOnTheirWay()
        {
            session.FilesAsked(Token);
            Assert.That(session.DownloadsDue, Is.True, "the first number does not wait");
            AskAndTell(151);

            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((151L, false)));

            session.FilesAnswered(Token, FilesAnswer.Given);
            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((152L, true)));
        }

        [TestCase(150, 151, Description = "some left")]
        [TestCase(2_000, 2_000, Description = "none left")]
        public void ALostAnswerCountsUntilTheServerHasSaidWhetherItDoes(long used, long shown)
        {
            AskAndTell(used);

            Files(FilesAnswer.Lost);

            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((shown, true)));
            AskAndTell(used);
            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((used, false)));
        }

        [TestCase(true, 150L, Description = "the number was right")]
        [TestCase(false, 151L, Description = "a list of files was lost")]
        public void AQuestionWithoutAnAnswerIsRepeatedOnlyForAnUnsureNumber(bool sure, long shown)
        {
            AskAndTell(150);
            if (!sure) Files(FilesAnswer.Lost);

            session.DownloadsAsked();
            session.DownloadsUnanswered(Token);

            now = Noon.AddSeconds(59);
            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((shown, false)));
            now = Noon.AddSeconds(60);
            Assert.That(session.DownloadsDue, Is.EqualTo(!sure));
        }

        [TestCase(true, Description = "the number was right before")]
        [TestCase(false, Description = "it was unsure already")]
        public void ListsLostWhileTheServerGivesNoAnswerBringTheNextQuestionNoNearer(bool sure)
        {
            AskAndTell(150);
            if (!sure) Files(FilesAnswer.Lost);
            session.DownloadsAsked();
            session.DownloadsUnanswered(Token);

            for (int second = 0; second < 60; second += 10)
            {
                now = Noon.AddSeconds(second);
                Files(FilesAnswer.Lost);
                Assert.That(session.DownloadsDue, Is.False, $"after {second} s");
            }

            now = Noon.AddSeconds(60);
            Assert.That(session.DownloadsDue, Is.True);
            AskAndTell(156);
            Files(FilesAnswer.Lost);
            Assert.That(session.DownloadsDue, Is.True, "a server that answers is asked at once");
        }

        [Test]
        public void ADownloadThatTheLastNumberHoldsAlreadyIsNotBeyondTheAllowance()
        {
            AskAndTell(1_999);
            session.FilesAsked(Token);
            session.DownloadsAsked();
            session.FilesAnswered(Token, FilesAnswer.Given);

            Tell(2_000);

            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((2_000L, true)), "of 2,000");
        }

        [TestCase(0, Description = "the clocks agree")]
        [TestCase(90, Description = "the clock here is ahead")]
        [TestCase(-90)]
        public void ARefusalIsOfTodayUntilTheDayOfTheServerIsOver(int minutesAhead)
        {
            now = Noon.AddMinutes(minutesAhead);
            var over = now.AddHours(12);

            session.FilesAsked(Token);
            session.FilesAnswered(Token, FilesAnswer.UsedUp, Noon);

            Assert.That(session.DownloadsRefused, Is.True);
            now = over.AddSeconds(-1);
            Assert.That(session.DownloadsRefused, Is.True);
            now = over;
            Assert.That(session.DownloadsRefused, Is.False);
        }

        [TestCase(true, Description = "the number of today is there")]
        [TestCase(false, Description = "it is not")]
        public void ARefusalOfYesterdayThatArrivesTodayIsNoneOfToday(bool known)
        {
            var before = Noon.AddHours(12).AddSeconds(-10);
            now = before;
            session.DownloadsAsked();
            session.DownloadsTold(Token, DailyDownloads.Of(2_000, 2_000), before);
            session.FilesAsked(Token);
            now = before.AddSeconds(20);
            if (known)
            {
                session.DownloadsAsked();
                session.DownloadsTold(Token, DailyDownloads.Of(0, 2_000), now);
            }

            session.FilesAnswered(Token, FilesAnswer.UsedUp, before.AddSeconds(1));

            Assert.That(session.DownloadsRefused, Is.False);
            session.FilesAsked(Token);
            session.FilesAnswered(Token, FilesAnswer.UsedUp, now);
            Assert.That(session.DownloadsRefused, Is.True, "one of today");
        }

        [Test]
        public void ANumberWithDownloadsLeftEndsARefusal()
        {
            AskAndTell(2_000);
            Files(FilesAnswer.UsedUp);
            AskAndTell(2_000);
            Assert.That(session.DownloadsRefused, Is.True);

            AskAndTell(2_000, 3_000);

            Assert.That(session.DownloadsRefused, Is.False);
        }

        [Test]
        public void ALowerCountOfTheServerIsTaken()
        {
            AskAndTell(150);
            Files(FilesAnswer.Given);

            AskAndTell(20);

            Assert.That((session.Downloads?.Used, session.DownloadsDue), Is.EqualTo((20L, false)));
        }

        [Test]
        public void ADownloadBesideALoweredAllowanceLeavesNone()
        {
            AskAndTell(150);
            session.DownloadsAsked();
            Files(FilesAnswer.Given);

            Tell(151, 100);

            Assert.That((session.Downloads?.Left, session.Downloads?.Used, session.Downloads?.Allowance), Is.EqualTo((0L, 151L, 100L)));
        }

        [TestCase(true, Description = "some seemed left")]
        [TestCase(false, Description = "nothing was known")]
        public void AnAnswerOlderThanARefusalBringsNothingBack(bool known)
        {
            if (known) AskAndTell(150);
            session.DownloadsAsked();
            Files(FilesAnswer.UsedUp);

            Tell(150);

            Assert.That((session.Downloads, session.DownloadsDue), Is.EqualTo(((DailyDownloads?)null, true)), "the answer still has some left");
            AskAndTell(2_000);
            Assert.That((session.Downloads?.Left, session.DownloadsDue), Is.EqualTo((0L, false)));
        }

        [Test]
        public void ARefusalWithNoneLeftAsksNothing()
        {
            AskAndTell(150, 100);

            Files(FilesAnswer.UsedUp);

            Assert.That((session.Downloads?.Used, session.Downloads?.Allowance, session.DownloadsDue), Is.EqualTo((150L, 100L, false)));
        }

        [Test]
        public void AServerThatTellsNoNumbersIsNotAskedForThemAtEachDownload()
        {
            session.DownloadsAsked();
            Files(FilesAnswer.Given);
            session.DownloadsTold(Token, null, null);

            foreach (var answer in Enum.GetValues<FilesAnswer>()) Files(answer);

            Assert.That((session.Downloads, session.DownloadsDue), Is.EqualTo(((DailyDownloads?)null, false)));
        }

        [Test]
        public void TheLastDayOfTheCalendarIsNoTimeOfAServer()
        {
            session.DownloadsAsked();

            session.DownloadsTold(Token, DailyDownloads.Of(150, 2_000), DateTimeOffset.MaxValue);

            Assert.That(session.Downloads?.NextDay, Is.EqualTo(new DateTimeOffset(2027, 3, 2, 0, 0, 0, TimeSpan.Zero)));
        }

        [Test]
        public void ALateAnswerOfAnEarlierSessionChangesNothing()
        {
            var next = SessionToken.From("another-invented-token")!;
            session.DownloadsAsked();
            session.FilesAsked(Token);
            session.FilesAsked(Token);
            Files(FilesAnswer.UsedUp);
            Assert.That(session.DownloadsRefused, Is.True);
            session.Begin(next);
            Assert.That(session.DownloadsRefused, Is.False, "the refusal was another account's");
            session.DownloadsAsked();
            session.DownloadsTold(next, DailyDownloads.Of(5, 2_000), null);

            Tell(150);
            session.FilesAnswered(Token, FilesAnswer.Given);
            session.FilesAnswered(Token, FilesAnswer.UsedUp);
            session.FilesAsked(null);
            session.FilesAnswered(null, FilesAnswer.Given);

            Assert.That((session.Downloads?.Used, session.DownloadsDue, session.DownloadsRefused), Is.EqualTo((5L, false, false)));
        }
    }
}
