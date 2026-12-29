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

        private void Files(FilesAnswer answer, TimeSpan? wait = null)
        {
            session.FilesAsked(Token);
            session.FilesAnswered(Token, answer, wait);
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

        [TestCase(-10 * 60, Description = "the clock here is behind, on the day before")]
        [TestCase(0)]
        [TestCase(10 * 60, Description = "it is ahead")]
        [TestCase(14 * 60, Description = "it is ahead, on the next day")]
        public void ARefusalHoldsAsLongAsItSaysWhateverTheClockHere(int minutesAhead)
        {
            now = Noon.AddMinutes(minutesAhead);
            var over = now.AddHours(12);
            AskAndTell(150);

            Files(FilesAnswer.UsedUp, TimeSpan.FromHours(12));
            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(over));
            // Without a date the answer cannot say when the day of the server ends.
            AskAndTell(2_000);
            Assert.That((session.DownloadsUsedUpUntil, session.DownloadsDue), Is.EqualTo(((DateTimeOffset?)over, false)));

            now = over;
            Assert.That(session.DownloadsDue, Is.True, "the number of the new day");
        }

        [Test]
        public void ANumberOfTheServerSaysWhenItsDayIsOverAfterASlowRefusal()
        {
            var before = Noon.AddHours(12).AddSeconds(-1);
            now = before;
            AskAndTell(150);

            Files(FilesAnswer.UsedUp, TimeSpan.FromSeconds(15));
            session.DownloadsAsked();
            session.DownloadsTold(Token, DailyDownloads.Of(2_000, 2_000), before);

            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(Noon.AddHours(12)));
        }

        [TestCase(true, Description = "the day is over at midnight")]
        [TestCase(false, Description = "no day is known")]
        public void ARefusalThatSaysNoTimeHoldsUntilTheEndOfTheKnownDay(bool known)
        {
            if (known) AskAndTell(150);

            Files(FilesAnswer.UsedUp);

            Assert.That((session.DownloadsUsedUpUntil, session.DownloadsDue), Is.EqualTo((known ? Noon.AddHours(12) : (DateTimeOffset?)null, true)));
        }

        [TestCase(true)]
        [TestCase(false, Description = "the answer was lost")]
        public void TheCountOfTheGameAloneDoesNotUseUpTheDay(bool given)
        {
            var last = given ? FilesAnswer.Given : FilesAnswer.Lost;
            AskAndTell(1_999);

            Files(last);
            Assert.That((session.Downloads?.Left, session.DownloadsUsedUpUntil), Is.EqualTo((0L, (DateTimeOffset?)null)));
            session.DownloadsAsked();
            Files(last);
            Tell(1_999);
            Assert.That((session.Downloads?.Left, session.DownloadsUsedUpUntil), Is.EqualTo((0L, (DateTimeOffset?)null)), "one was left");

            AskAndTell(2_000);
            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(Noon.AddHours(12)), "the server's own number");
        }

        [Test]
        public void ANumberWithDownloadsLeftEndsAUsedUpDay()
        {
            AskAndTell(2_000);
            Files(FilesAnswer.UsedUp);
            Files(FilesAnswer.Lost);
            Files(FilesAnswer.Given);
            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(Noon.AddHours(12)), "whatever comes of other downloads");

            AskAndTell(2_000, 3_000);

            Assert.That(session.DownloadsUsedUpUntil, Is.Null);
        }

        // Without a date in the answer the end of the day is a guess by the clock here, which lies ten hours later.
        [TestCase(true, Description = "the number came after the refusal")]
        [TestCase(false, Description = "it came before")]
        public void TheNumberOfAUsedUpDayGoesWithTheDayAlsoWhenTheNextQuestionFails(bool refusedFirst)
        {
            now = Noon.AddHours(-10);
            var over = now.AddHours(12);
            if (refusedFirst) Files(FilesAnswer.UsedUp, TimeSpan.FromHours(12));
            AskAndTell(2_000);
            if (!refusedFirst) Files(FilesAnswer.UsedUp, TimeSpan.FromHours(12));
            Assert.That((session.Downloads?.Left, session.DownloadsUsedUpUntil), Is.EqualTo((0L, (DateTimeOffset?)over)));

            now = over;
            Assert.That((session.Downloads, session.DownloadsDue), Is.EqualTo(((DailyDownloads?)null, true)), "the day is over");
            session.DownloadsAsked();
            session.DownloadsUnanswered(Token);
            Assert.That((session.Downloads, session.DownloadsUsedUpUntil, session.DownloadsDue),
                Is.EqualTo(((DailyDownloads?)null, (DateTimeOffset?)null, false)));

            now = over.AddMinutes(1);
            Assert.That(session.DownloadsDue, Is.True, "as for any number that is not known");
        }

        // The refusal is of the last moment of the day before and arrives beside the question for the new day's number.
        [TestCase(true)]
        [TestCase(false, Description = "the second answer is lost")]
        public void AUsedUpDayThatIsOverIsNotEndedByAnAnswerThatDoesNotCount(bool answers)
        {
            session.DownloadsAsked();
            Files(FilesAnswer.UsedUp, TimeSpan.FromSeconds(1));
            now = Noon.AddSeconds(2);

            Tell(0);

            Assert.That((session.Downloads, session.DownloadsUsedUpUntil, session.DownloadsDue),
                Is.EqualTo(((DailyDownloads?)null, (DateTimeOffset?)Noon.AddSeconds(1), true)), "until the next answer");
            session.DownloadsAsked();
            if (answers) Tell(0);
            else session.DownloadsUnanswered(Token);
            Assert.That((session.Downloads?.Left, session.DownloadsUsedUpUntil), Is.EqualTo((answers ? 2_000L : (long?)null, (DateTimeOffset?)null)));
        }

        [TestCase(true, 0L, Description = "all are left")]
        [TestCase(true, 2_000L, Description = "none are left again")]
        [TestCase(true, null, Description = "the server tells no numbers")]
        [TestCase(false, null, Description = "no answer")]
        public void AUsedUpDayThatIsOverWaitsForTheNextNumber(bool answers, long? used)
        {
            var midnight = Noon.AddHours(12);
            AskAndTell(2_000);
            now = midnight.AddSeconds(1);
            Assert.That(session.DownloadsDue, Is.True);

            session.DownloadsAsked();
            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(midnight));
            if (!answers) session.DownloadsUnanswered(Token);
            else if (used is { } number) Tell(number);
            else session.DownloadsTold(Token, null, null);

            Assert.That(session.DownloadsUsedUpUntil, Is.EqualTo(used == 2_000 ? midnight.AddDays(1) : (DateTimeOffset?)null));
        }

        [Test]
        public void ANewSessionKnowsNothingOfTheDayOfTheOneBefore()
        {
            var next = SessionToken.From("another-invented-token")!;
            AskAndTell(2_000);

            session.Begin(next);
            Assert.That((session.Downloads, session.DownloadsUsedUpUntil, session.DownloadsDue),
                Is.EqualTo(((DailyDownloads?)null, (DateTimeOffset?)null, true)));
            session.FilesAsked(next);
            session.FilesAnswered(next, FilesAnswer.UsedUp);

            Assert.That(session.DownloadsUsedUpUntil, Is.Null, "no day of this account is known");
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
            Files(FilesAnswer.UsedUp, TimeSpan.FromHours(12));

            Tell(150);

            Assert.That((session.Downloads, session.DownloadsUsedUpUntil, session.DownloadsDue),
                Is.EqualTo(((DailyDownloads?)null, (DateTimeOffset?)Noon.AddHours(12), true)), "the answer still has some left");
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
            session.Begin(next);
            session.DownloadsAsked();
            session.DownloadsTold(next, DailyDownloads.Of(5, 2_000), null);

            Tell(150);
            session.FilesAnswered(Token, FilesAnswer.Given);
            session.FilesAnswered(Token, FilesAnswer.UsedUp, TimeSpan.FromHours(12));
            session.FilesAsked(null);
            session.FilesAnswered(null, FilesAnswer.Given);

            Assert.That((session.Downloads?.Used, session.DownloadsDue, session.DownloadsUsedUpUntil), Is.EqualTo((5L, false, (DateTimeOffset?)null)));
        }
    }
}
