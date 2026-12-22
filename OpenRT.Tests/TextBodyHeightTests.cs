using OpenRT.Graphics.Fonts;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TextBodyHeightTests
    {
        private static readonly TextLayout Layout = new();

        [Test]
        public void InterIsAboutNinetyEightPercentOfItsSizeFromDescenderToAscender()
        {
            Assert.That(Layout.BodyHeight(1000f, FontFace.Text, FontWeight.Regular), Is.EqualTo(978f).Within(3f));
        }

        [Test]
        public void ABodyHeightScalesLinearlyWithTheSize()
        {
            float at14 = Layout.BodyHeight(14f);
            Assert.That(at14, Is.EqualTo(13.7f).Within(0.1f), "a 14 px Inter line is about 13.7 px tall");
            Assert.That(Layout.BodyHeight(28f), Is.EqualTo(at14 * 2f).Within(1e-3f));
        }

        [Test]
        public void ABodyIsTallerThanCapitalsAndShorterThanTheLine()
        {
            var line = Layout.Line(100f, FontFace.Text, FontWeight.Medium);
            float body = Layout.BodyHeight(100f, FontFace.Text, FontWeight.Medium);
            Assert.That(body, Is.GreaterThan(line.CapHeight));
            Assert.That(body, Is.LessThan(line.LineHeight));
        }

        [TestCase(FontFace.Text, FontWeight.Bold)]
        [TestCase(FontFace.Display, FontWeight.SemiBold)]
        [TestCase(FontFace.Mono, FontWeight.Medium)]
        public void EachBundledFaceHasABodyHeightOfItsOwn(FontFace face, FontWeight weight)
        {
            Assert.That(Layout.BodyHeight(100f, face, weight), Is.InRange(90f, 100f));
        }

        [Test]
        public void ThePixelSizeThatReachesTheXboxMinimumIsAboutEighteenPointFour()
        {
            float perPixel = Layout.BodyHeight(1f);
            Assert.That(18f / perPixel, Is.EqualTo(18.4f).Within(0.1f));
        }
    }
}
