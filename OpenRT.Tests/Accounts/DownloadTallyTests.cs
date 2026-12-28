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

        [SetUp]
        public void SetUp()
        {
            session = new ServerSession(() => Noon);
            session.Begin(Token);
        }

        private void Tell(long used, long asked) => session.DownloadsTold(Token, DailyDownloads.Of(used, 2_000), null, asked);

        [TestCase(150, 151, Description = "asked before the server counted the download")]
        [TestCase(151, 151, Description = "asked after it")]
        [TestCase(170, 170, Description = "another computer has had some too")]
        public void ADownloadGrantedWhileTheServerIsAskedCountsOnce(long told, long used)
        {
            Tell(150, session.DownloadsAsked());

            long asked = session.DownloadsAsked();
            session.DownloadGranted(Token);
            Tell(told, asked);

            Assert.That(session.Downloads?.Used, Is.EqualTo(used));
        }

        [Test]
        public void ALowerCountOfTheServerIsTaken()
        {
            Tell(150, session.DownloadsAsked());
            session.DownloadGranted(Token);

            Tell(20, session.DownloadsAsked());

            Assert.That(session.Downloads?.Used, Is.EqualTo(20));
        }

        [Test]
        public void ADownloadGrantedWhileTheAllowanceIsLoweredLeavesNone()
        {
            Tell(150, session.DownloadsAsked());
            long asked = session.DownloadsAsked();
            session.DownloadGranted(Token);

            session.DownloadsTold(Token, DailyDownloads.Of(151, 100), null, asked);

            Assert.That((session.Downloads?.Left, session.Downloads?.Allowance), Is.EqualTo((0L, 100L)));
        }

        [TestCase(true, Description = "some seemed left")]
        [TestCase(false, Description = "nothing was known")]
        public void AnAnswerOlderThanARefusalHasTheServerAskedAgain(bool known)
        {
            if (known) Tell(150, session.DownloadsAsked());
            long asked = session.DownloadsAsked();
            session.DownloadsUsedUp(Token, TimeSpan.FromHours(12));
            Tell(150, asked);
            Assert.That((session.Downloads, session.DownloadsDue), Is.EqualTo(((DailyDownloads?)null, true)), "the answer still has some left");

            Tell(2_000, session.DownloadsAsked());

            Assert.That(session.DownloadsDue, Is.False, "this one agrees");
        }

        [Test]
        public void AnAnswerThatAgreesWithARefusalIsEnough()
        {
            long asked = session.DownloadsAsked();
            session.DownloadsUsedUp(Token, TimeSpan.FromHours(12));

            Tell(2_000, asked);

            Assert.That(session.DownloadsDue, Is.False);
        }

        [Test]
        public void TheLastDayOfTheCalendarIsNoTimeOfAServer()
        {
            long asked = session.DownloadsAsked();

            session.DownloadsTold(Token, DailyDownloads.Of(150, 2_000), DateTimeOffset.MaxValue, asked);

            Assert.That(session.Downloads?.NextDay, Is.EqualTo(new DateTimeOffset(2027, 3, 2, 0, 0, 0, TimeSpan.Zero)));
        }

        [Test]
        public void ALateAnswerOfAnEarlierSessionChangesNothing()
        {
            var next = SessionToken.From("another-invented-token")!;
            long asked = session.DownloadsAsked();
            session.Begin(next);
            session.DownloadsTold(next, DailyDownloads.Of(5, 2_000), null, session.DownloadsAsked());

            Tell(150, asked);
            session.DownloadGranted(Token);
            session.DownloadsUsedUp(Token, null);
            session.DownloadGranted(null);

            Assert.That(session.Downloads?.Used, Is.EqualTo(5));
        }
    }
}
