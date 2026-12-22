using NUnit.Framework;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SelectionPaceTests
    {
        private static SelectionPace Pace() => new(120.0);

        [Test]
        public void ALoneMoveIsNotFast()
        {
            var pace = Pace();

            Assert.That(pace.IsFast(5, 1000.0), Is.False);
            Assert.That(pace.IsFast(5, 1016.0), Is.False);
        }

        [Test]
        public void TwoMovesThirtyMillisecondsApartAreFast()
        {
            var pace = Pace();
            pace.IsFast(5, 1000.0);

            Assert.That(pace.IsFast(6, 1030.0), Is.True);
            Assert.That(pace.IsFast(6, 1040.0), Is.True, "frames between key repeats stay fast");
        }

        [Test]
        public void ItIsNotFastAgainOnceTheMovesStopForTheWholeWindow()
        {
            var pace = Pace();
            pace.IsFast(5, 1000.0);
            pace.IsFast(6, 1030.0);

            Assert.That(pace.IsFast(6, 1149.0), Is.True);
            Assert.That(pace.IsFast(6, 1150.0), Is.False, "120 ms without a move");
        }

        [Test]
        public void AMoveAfterAPauseStartsAgainAsALoneMove()
        {
            var pace = Pace();
            pace.IsFast(5, 1000.0);
            pace.IsFast(6, 1030.0);

            Assert.That(pace.IsFast(7, 2000.0), Is.False);
            Assert.That(pace.IsFast(8, 2030.0), Is.True);
        }

        [Test]
        public void TheFirstFrameIsNotFast()
        {
            Assert.That(Pace().IsFast(0, 0.0), Is.False);
        }
    }
}
