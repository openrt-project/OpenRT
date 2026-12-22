using NUnit.Framework;
using OpenRT.Gameplay.Typing;

namespace OpenRT.Tests
{
    /// <summary>When a typing box shows and how much of its time bar is left.</summary>
    [TestFixture]
    public class TypingFadeTests
    {
        [TestCase(799.0, 0f)]
        [TestCase(800.0, 0f)]
        [TestCase(900.0, 0.5f)]
        [TestCase(1000.0, 1f)]
        [TestCase(3000.0, 1f)]
        [TestCase(3100.0, 0.5f)]
        [TestCase(3200.0, 0f)]
        [TestCase(3300.0, 0f)]
        public void TheBoxRampsInBeforeItsStartAndOutAfterItEnds(double time, float expected)
        {
            Assert.That(TypingFade.BoxAlpha(time, 1000, 3000, 200), Is.EqualTo(expected).Within(1e-6f));
        }

        [TestCase(999.9, 0f)]
        [TestCase(1000.0, 1f)]
        [TestCase(2999.9, 1f)]
        [TestCase(3000.0, 0f)]
        public void AFadeOfZeroIsAHardCutAtTheStartAndTheEnd(double time, float expected)
        {
            Assert.That(TypingFade.BoxAlpha(time, 1000, 3000, 0), Is.EqualTo(expected));
        }

        [Test]
        public void ACompletedSectionFadesFromTheMomentItWasJudged()
        {
            Assert.That(TypingFade.BoxAlpha(1800, 1000, 1800, 200), Is.EqualTo(1f));
            Assert.That(TypingFade.BoxAlpha(1900, 1000, 1800, 200), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(TypingFade.BoxAlpha(2000, 1000, 1800, 200), Is.EqualTo(0f));
        }

        [Test]
        public void TheTimeBarRunsDownWithTheSectionAndStopsWhenItEnds()
        {
            Assert.That(TypingFade.TimeLeft(500, 1000, 3000, 3000), Is.EqualTo(1f), "before the start the bar is full");
            Assert.That(TypingFade.TimeLeft(1000, 1000, 3000, 3000), Is.EqualTo(1f));
            Assert.That(TypingFade.TimeLeft(2000, 1000, 3000, 3000), Is.EqualTo(0.5f));
            Assert.That(TypingFade.TimeLeft(3000, 1000, 3000, 3000), Is.EqualTo(0f));
            Assert.That(TypingFade.TimeLeft(2500, 1000, 3000, 2000), Is.EqualTo(0.5f), "frozen where the section was completed");
            Assert.That(TypingFade.TimeLeft(2500, 1000, 1000, 1000), Is.EqualTo(0f), "a section with no length has no time");
        }
    }
}
