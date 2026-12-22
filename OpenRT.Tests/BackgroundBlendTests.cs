using System;
using NUnit.Framework;
using OpenRT.Graphics;

namespace OpenRT.Tests
{
    /// <summary>The opacity of the map background image over the background colour, for every dim setting.</summary>
    [TestFixture]
    public class BackgroundBlendTests
    {
        [Test]
        public void NoDimShowsTheImageInFullAndFullDimShowsTheColourAlone()
        {
            Assert.That(BackgroundBlend.ImageAlpha(0.0), Is.EqualTo(1.0f));
            Assert.That(BackgroundBlend.ImageAlpha(100.0), Is.EqualTo(0.0f));
        }

        [Test]
        public void TheOpacityIsOneMinusTheDimAtTheDefaults()
        {
            Assert.That(BackgroundBlend.ImageAlpha(50.0), Is.EqualTo(0.5f), "the song select default");
            Assert.That(BackgroundBlend.ImageAlpha(80.0), Is.EqualTo(0.2f).Within(1e-6), "the play default");
        }

        [Test]
        public void EveryWholePercentHasItsOwnOpacityFallingAsTheDimRises()
        {
            float previous = float.MaxValue;
            for (int percent = 0; percent <= 100; percent++)
            {
                float alpha = BackgroundBlend.ImageAlpha(percent);
                Assert.That(alpha, Is.LessThan(previous), $"{percent} %");
                previous = alpha;
            }
        }

        [TestCase(-20.0, 1.0f)]
        [TestCase(250.0, 0.0f)]
        public void ADimOutsideTheRangeIsLimitedToIt(double dim, float expected)
        {
            Assert.That(BackgroundBlend.ImageAlpha(dim), Is.EqualTo(expected));
        }

        [Test]
        public void EqualStepsOfDimAreRoughlyEqualStepsOfPerceivedLightnessInTheStoredColourBlend()
        {
            // A white image over black, blended on stored (sRGB-encoded) values as the renderer does: the lightness of the
            // result, in CIE L*, falls in steps within a fifth of their mean for each quarter of the dim range.
            double[] lightness = new double[5];
            for (int i = 0; i < lightness.Length; i++)
                lightness[i] = LightnessOfEncodedGrey(BackgroundBlend.ImageAlpha(i * 25.0));

            double mean = (lightness[0] - lightness[4]) / 4.0;
            for (int i = 0; i < 4; i++)
                Assert.That(lightness[i] - lightness[i + 1], Is.EqualTo(mean).Within(mean * 0.2), $"step {i}");
        }

        /// <summary>CIE L* of an sRGB grey given as its stored value, 0 to 1.</summary>
        private static double LightnessOfEncodedGrey(double encoded)
        {
            double linear = encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);
            return linear <= 216.0 / 24389.0 ? linear * 24389.0 / 27.0 : 116.0 * Math.Cbrt(linear) - 16.0;
        }
    }
}
