using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class LookTargetsTests
    {
        private static FocusTarget Box(float x, float y, float width, float height, float radius = 8f) =>
            new(new RectangleF(x, y, width, height), radius);

        [Test]
        public void HoverFindsTheControlUnderThePointer()
        {
            var targets = new LookTargets();
            targets.AddHover(Box(0f, 0f, 100f, 40f));
            targets.AddHover(Box(0f, 50f, 100f, 40f, radius: 12f));

            Assert.That(targets.HoverAt(new Vector2(50f, 70f))?.Radius, Is.EqualTo(12f));
            Assert.That(targets.HoverAt(new Vector2(50f, 20f))?.Radius, Is.EqualTo(8f));
        }

        [Test]
        public void HoverFindsNothingBetweenOrOutsideControls()
        {
            var targets = new LookTargets();
            targets.AddHover(Box(0f, 0f, 100f, 40f));
            targets.AddHover(Box(0f, 50f, 100f, 40f));

            Assert.That(targets.HoverAt(new Vector2(50f, 45f)), Is.Null);
            Assert.That(targets.HoverAt(new Vector2(150f, 20f)), Is.Null);
            Assert.That(targets.HoverAt(new Vector2(-1f, 20f)), Is.Null);
        }

        [Test]
        public void AControlDrawnLaterLiesAboveAnEarlierOne()
        {
            var targets = new LookTargets();
            targets.AddHover(Box(0f, 0f, 200f, 200f, radius: 4f));
            targets.AddHover(Box(50f, 50f, 40f, 40f, radius: 20f));

            Assert.That(targets.HoverAt(new Vector2(60f, 60f))?.Radius, Is.EqualTo(20f));
            Assert.That(targets.HoverAt(new Vector2(10f, 10f))?.Radius, Is.EqualTo(4f));
        }

        [Test]
        public void TheEdgesCountAsOverTheControl()
        {
            var targets = new LookTargets();
            targets.AddHover(Box(10f, 10f, 100f, 40f));

            Assert.That(targets.HoverAt(new Vector2(10f, 10f)), Is.Not.Null);
            Assert.That(targets.HoverAt(new Vector2(110f, 50f)), Is.Not.Null);
        }

        [Test]
        public void TheRingKeyNamesOneControlAndTheFirstOfferStands()
        {
            var targets = new LookTargets();
            targets.AddFocus("row", Box(0f, 0f, 100f, 40f, radius: 14f));
            targets.AddFocus("row", Box(0f, 0f, 300f, 40f, radius: 3f));

            Assert.That(targets.FocusOf("row")?.Radius, Is.EqualTo(14f));
            Assert.That(targets.FocusCount, Is.EqualTo(1));
        }

        [Test]
        public void ARingKeyWithoutAControlOnTheFrameFindsNothing()
        {
            var targets = new LookTargets();
            targets.AddFocus("row", Box(0f, 0f, 100f, 40f));

            Assert.That(targets.FocusOf("scrolled-away"), Is.Null);
            Assert.That(targets.FocusOf(null), Is.Null);
        }

        [Test]
        public void ARingControlIsNotAHoverControlUnlessOfferedAsOne()
        {
            var targets = new LookTargets();
            targets.AddFocus("search", Box(0f, 0f, 100f, 40f));

            Assert.That(targets.HoverCount, Is.EqualTo(0));
            Assert.That(targets.HoverAt(new Vector2(50f, 20f)), Is.Null);
        }
    }
}
