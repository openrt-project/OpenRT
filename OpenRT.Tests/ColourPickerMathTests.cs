using System;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>The hue, saturation and value conversions a colour picker is built on.</summary>
    [TestFixture]
    public class ColourPickerMathTests
    {
        private const float Tolerance = 0.01f;

        [Test]
        public void OrangeIsTheSameColourInEveryModel()
        {
            var orange = Colour4.FromHex("#FF6A3D");

            var (h, s, v) = UiColourMath.ToHsv(orange);
            Assert.That(h, Is.EqualTo(14f).Within(0.5f));
            Assert.That(s * 100f, Is.EqualTo(76f).Within(0.5f));
            Assert.That(v * 100f, Is.EqualTo(100f).Within(0.5f));

            var (hueHsl, saturationHsl, lightness) = UiColourMath.HsvToHsl(h, s, v);
            Assert.That(hueHsl, Is.EqualTo(14f).Within(0.5f));
            Assert.That(saturationHsl * 100f, Is.EqualTo(100f).Within(0.5f));
            Assert.That(lightness * 100f, Is.EqualTo(62f).Within(0.5f));
        }

        [Test]
        public void AGrayTakesTheKeptHue()
        {
            var gray = Colour4.FromHex("#808080");

            var (h, s, v) = UiColourMath.ToHsv(gray, keptHue: 200f);

            Assert.That(h, Is.EqualTo(200f));
            Assert.That(s, Is.EqualTo(0f));
            Assert.That(v * 100f, Is.EqualTo(50f).Within(0.5f));
        }

        [Test]
        public void BlackTakesTheKeptHue()
        {
            var (h, s, v) = UiColourMath.ToHsv(Colour4.FromHex("#000000"), keptHue: 123f);

            Assert.That((h, s, v), Is.EqualTo((123f, 0f, 0f)));
        }

        [Test]
        public void AColourWithASpreadIgnoresTheKeptHue()
        {
            var (h, _, _) = UiColourMath.ToHsv(Colour4.FromHex("#00FF00"), keptHue: 200f);

            Assert.That(h, Is.EqualTo(120f));
        }

        [TestCase("#FF0000")]
        [TestCase("#FFFF00")]
        [TestCase("#00FF00")]
        [TestCase("#00FFFF")]
        [TestCase("#0000FF")]
        [TestCase("#FF00FF")]
        [TestCase("#FF6A3D")]
        [TestCase("#1F9E8E")]
        [TestCase("#808080")]
        [TestCase("#000000")]
        [TestCase("#FFFFFF")]
        [TestCase("#010203")]
        public void HsvAndBackGivesTheSameHex(string hex)
        {
            var colour = Colour4.FromHex(hex);
            var (h, s, v) = UiColourMath.ToHsv(colour);

            Assert.That(HexColour.Format(UiColourMath.FromHsv(h, s, v)), Is.EqualTo(hex));
        }

        [Test]
        public void EveryFifthLevelOfEachChannelSurvivesAHueSaturationValueRoundTrip()
        {
            for (int r = 0; r < 256; r += 5)
            {
                for (int g = 0; g < 256; g += 5)
                {
                    for (int b = 0; b < 256; b += 5)
                    {
                        var colour = new Colour4((byte)r, (byte)g, (byte)b);
                        var (h, s, v) = UiColourMath.ToHsv(colour);
                        var back = UiColourMath.FromHsv(h, s, v);
                        Assert.That(HexColour.Format(back), Is.EqualTo(HexColour.Format(colour)));
                    }
                }
            }
        }

        [Test]
        public void ARoundTripThroughHslKeepsTheColour()
        {
            var colour = Colour4.FromHex("#FF6A3D");
            var (h, s, v) = UiColourMath.ToHsv(colour);
            var (hh, hs, hl) = UiColourMath.HsvToHsl(h, s, v);
            var (bh, bs, bv) = UiColourMath.HslToHsv(hh, hs, hl);

            Assert.That(bh, Is.EqualTo(h));
            Assert.That(bs, Is.EqualTo(s).Within(Tolerance));
            Assert.That(bv, Is.EqualTo(v).Within(Tolerance));
            Assert.That(HexColour.Format(UiColourMath.FromHsv(bh, bs, bv)), Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void HsvAgreesWithTheExistingHslConversion()
        {
            var colour = Colour4.FromHex("#1F9E8E");
            var (h, s, v) = UiColourMath.ToHsv(colour);
            var (_, hslS, hslL) = UiColourMath.ToHsl(colour);

            var (_, convertedS, convertedL) = UiColourMath.HsvToHsl(h, s, v);

            Assert.That(convertedS, Is.EqualTo(hslS).Within(0.001f));
            Assert.That(convertedL, Is.EqualTo(hslL).Within(0.001f));
        }

        [Test]
        public void WhiteAndBlackHaveNoHslSaturation()
        {
            Assert.That(UiColourMath.HsvToHsl(90f, 0f, 1f).S, Is.EqualTo(0f));
            Assert.That(UiColourMath.HsvToHsl(90f, 1f, 0f).S, Is.EqualTo(0f));
            Assert.That(UiColourMath.HslToHsv(90f, 1f, 0f).S, Is.EqualTo(0f));
        }

        [Test]
        public void ATurnOf360DegreesIsTheSameColourAsZero()
        {
            Assert.That(UiColourMath.FromHsv(360f, 1f, 1f), Is.EqualTo(UiColourMath.FromHsv(0f, 1f, 1f)));
            Assert.That(UiColourMath.FromHsv(-60f, 1f, 1f), Is.EqualTo(UiColourMath.FromHsv(300f, 1f, 1f)));
        }

        [Test]
        public void TheEightBitRoundingIsTheOneHexTextUses()
        {
            for (int i = 0; i <= 1000; i++)
            {
                float channel = i / 1000f;
                var colour = new Colour4(channel, channel, channel);
                string hex = HexColour.Format(colour);

                Assert.That(UiColourMath.ToByte(channel), Is.EqualTo(Convert.ToInt32(hex.Substring(1, 2), 16)), hex);
                Assert.That(HexColour.Format(UiColourMath.ToEightBit(colour)), Is.EqualTo(hex));
            }
        }

        [Test]
        public void ToEightBitDropsTheAlpha()
        {
            Assert.That(UiColourMath.ToEightBit(new Colour4(1f, 0f, 0f, 0.25f)).A, Is.EqualTo(1f));
        }
    }
}
