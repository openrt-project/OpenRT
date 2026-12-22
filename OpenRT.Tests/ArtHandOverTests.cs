using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ArtHandOverTests
    {
        private const string Key = "art.jpg|90|50|0";

        [Test]
        public void ArtThatWasReadyWhenTheAreaFirstAppearedIsDrawnDirectly()
        {
            var handOver = new ArtHandOver();

            Assert.That(handOver.Arrived(Key, 10.0, 1), Is.EqualTo(0f));
            Assert.That(handOver.Count, Is.EqualTo(0));
        }

        [Test]
        public void TheFadeStartsWhenTheArtFirstShowsReadyNotWhenThePlaceholderFirstShowed()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting(Key, 1);
            handOver.Waiting(Key, 2);

            Assert.That(handOver.Arrived(Key, 5.0, 3), Is.EqualTo(1f), "the placeholder still covers the art on the arrival frame");
            Assert.That(handOver.Arrived(Key, 5.075, 4), Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void ThePlaceholderIsGoneAfter150MillisecondsAndTheAreaIsForgotten()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting(Key, 1);
            handOver.Arrived(Key, 5.0, 2);

            Assert.That(handOver.Arrived(Key, 5.15, 3), Is.EqualTo(0f));
            Assert.That(handOver.Count, Is.EqualTo(0));
            Assert.That(handOver.Arrived(Key, 9.0, 4), Is.EqualTo(0f), "later frames draw the art directly");
        }

        [Test]
        public void EachAreaFadesOnItsOwnClock()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting("a", 1);
            handOver.Waiting("b", 1);
            handOver.Arrived("a", 5.0, 2);

            Assert.That(handOver.Arrived("a", 5.075, 3), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(handOver.Arrived("b", 5.075, 3), Is.EqualTo(1f), "b's art arrived only now");
        }

        [Test]
        public void ArtThatLeavesTheCacheMidFadeFadesAfreshWhenItReturns()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting(Key, 1);
            handOver.Arrived(Key, 5.0, 2);
            handOver.Waiting(Key, 3);

            Assert.That(handOver.Arrived(Key, 6.0, 4), Is.EqualTo(1f));
        }

        [Test]
        public void ArtFoundMissingHasNothingToHandOverTo()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting(Key, 1);
            handOver.Forget(Key);

            Assert.That(handOver.Count, Is.EqualTo(0));
            Assert.That(handOver.Arrived(Key, 5.0, 2), Is.EqualTo(0f));
        }

        [Test]
        public void AnAreaThatScrolledAwayIsForgottenAndShowsItsArtDirectlyOnReturn()
        {
            var handOver = new ArtHandOver();
            handOver.Waiting(Key, 10);
            handOver.Waiting("kept", 10);

            handOver.Prune(11);
            Assert.That(handOver.Count, Is.EqualTo(2), "drawn in the previous frame");

            handOver.Waiting("kept", 11);
            handOver.Prune(12);
            Assert.That(handOver.Count, Is.EqualTo(1), "the area not drawn in frame 11 is dropped");
            Assert.That(handOver.Arrived(Key, 5.0, 12), Is.EqualTo(0f));
        }
    }
}
