using System.Globalization;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using static OpenRT.Tests.ColourPickerPropertyKit;

namespace OpenRT.Tests
{
    /// <summary>
    /// The colour picker's conversions as laws over seeded random inputs: an 8-bit colour survives RGB to HSV or HSL and back, HSV
    /// survives HSL and back, a gray takes the kept hue, and every 8-bit rounding is the one the hex text uses.
    /// </summary>
    [TestFixture]
    public class ColourPickerMathPropertyTests
    {
        private const float Tolerance = 1e-6f;

        // HSL saturation is (v - l) / (1 - l) above half lightness, and an 8-bit colour can bring 1 - l down to 1/510, where one
        // float rounding of l moves the quotient by about 1e-4.
        private const float HslSaturationTolerance = 5e-4f;

        [Test]
        [CancelAfter(TimeLimit)]
        public void AnEightBitColourSurvivesHsvAndBack()
        {
            CheckAll("RGB to HSV to RGB", "seed 1101 then every gray and the primaries", RoundTripColours(1101), hex =>
            {
                var colour = Colour4.FromHex(hex);
                var (h, s, v) = UiColourMath.ToHsv(colour);
                if (!(h >= 0f && h < 360f && s >= 0f && s <= 1f && v >= 0f && v <= 1f))
                    return new PropertyFailure("HSV out of range", $"{hex} gives h={F(h)} s={F(s)} v={F(v)}");
                string back = HexColour.Format(UiColourMath.ToEightBit(UiColourMath.FromHsv(h, s, v)));
                return back == hex ? null : new PropertyFailure("HSV round trip", $"{hex} gives h={F(h)} s={F(s)} v={F(v)}, which is {back}");
            }, SimplerHexes);
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void AnEightBitColourSurvivesHslAndBack()
        {
            CheckAll("RGB to HSL to RGB", "seed 1201 then every gray and the primaries", RoundTripColours(1201), hex =>
            {
                var colour = Colour4.FromHex(hex);
                var (h, s, l) = UiColourMath.ToHsl(colour);
                string direct = HexColour.Format(UiColourMath.ToEightBit(UiColourMath.FromHsl(h, s, l)));
                if (direct != hex) return new PropertyFailure("ToHsl and FromHsl round trip", $"{hex} gives h={F(h)} s={F(s)} l={F(l)}, which is {direct}");

                // The picker's own path: its canonical HSV, the HSL its fields show, and back.
                var (hh, hs, hv) = UiColourMath.ToHsv(colour);
                var (ph, ps, pl) = UiColourMath.HsvToHsl(hh, hs, hv);
                var (bh, bs, bv) = UiColourMath.HslToHsv(ph, ps, pl);
                string throughHsv = HexColour.Format(UiColourMath.ToEightBit(UiColourMath.FromHsv(bh, bs, bv)));
                if (throughHsv != hex)
                    return new PropertyFailure("HSV to HSL to HSV round trip", $"{hex} gives HSL s={F(ps)} l={F(pl)} and HSV s={F(bs)} v={F(bv)}, which is {throughHsv}");

                // The HSL the fields show is the HSL of the existing conversion.
                if (Math.Abs(pl - l) > Tolerance || Math.Abs(ps - s) > HslSaturationTolerance)
                    return new PropertyFailure("HSL from HSV disagrees with ToHsl", $"{hex}: s={F(ps)} l={F(pl)} against s={F(s)} l={F(l)}");
                return null;
            }, SimplerHexes);
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void HsvSurvivesHslAndBack()
        {
            ForAll("HSV to HSL to HSV", 1301, random => new Hsv(Hue(random), Unit(random), Unit(random)), c =>
            {
                var (hh, hs, hl) = UiColourMath.HsvToHsl(c.H, c.S, c.V);
                if (!hh.Equals(c.H)) return new PropertyFailure("HSL hue differs", $"{c} gives HSL h={F(hh)}");
                if (!(hs >= 0f && hs <= 1f && hl >= 0f && hl <= 1f)) return new PropertyFailure("HSL out of range", $"{c} gives HSL s={F(hs)} l={F(hl)}");

                var (h, s, v) = UiColourMath.HslToHsv(hh, hs, hl);
                if (!h.Equals(c.H)) return new PropertyFailure("hue changed", $"{c} comes back with h={F(h)}");
                if (Math.Abs(v - c.V) > Tolerance) return new PropertyFailure("value changed", $"{c} comes back with v={F(v)} through HSL s={F(hs)} l={F(hl)}");
                // A value of 0 is black, which has no saturation of its own.
                if (c.V > 0f && Math.Abs(s - c.S) > Tolerance)
                    return new PropertyFailure("saturation changed", $"{c} comes back with s={F(s)} through HSL s={F(hs)} l={F(hl)}");
                return null;
            }, SimplerHsv);
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void AGrayTakesTheKeptHueAndAColourIgnoresIt()
        {
            ForAll("kept hue", 1401, random => new KeptHue(KeptHueColour(random), Hue(random)), c =>
            {
                var colour = Colour4.FromHex(c.Hex);
                var (h, s, v) = UiColourMath.ToHsv(colour, c.Kept);
                if (colour.R == colour.G && colour.G == colour.B)
                {
                    return h.Equals(c.Kept) && s == 0f && v == colour.R
                        ? null
                        : new PropertyFailure("gray lost the kept hue", $"{c} gives h={F(h)} s={F(s)} v={F(v)}");
                }
                var free = UiColourMath.ToHsv(colour);
                return (h, s, v).Equals(free) ? null : new PropertyFailure("colour took the kept hue", $"{c} gives h={F(h)} instead of h={F(free.H)}");
            }, SimplerKeptHue);
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void EveryEightBitRoundingIsTheHexTextRounding()
        {
            ForAll("8-bit rounding", 1501, random => new Channels(Channel(random), Channel(random), Channel(random), (float)random.NextDouble()), c =>
            {
                var colour = new Colour4(c.R, c.G, c.B, c.A);
                string hex = HexColour.Format(colour);
                float[] channels = { c.R, c.G, c.B };
                for (int i = 0; i < 3; i++)
                {
                    int fromHex = int.Parse(hex.AsSpan(1 + 2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    if (UiColourMath.ToByte(channels[i]) != fromHex)
                        return new PropertyFailure("ToByte differs from the hex text", $"{F(channels[i])} gives {UiColourMath.ToByte(channels[i])}, the hex text {fromHex}");
                }
                var eightBit = UiColourMath.ToEightBit(colour);
                if (HexColour.Format(eightBit) != hex || eightBit.A != 1f)
                    return new PropertyFailure("ToEightBit differs from the hex text", $"{c} gives {Describe(eightBit)}, the hex text {hex}");
                return null;
            }, SimplerChannels);
        }

        [Test]
        public void AChannelHalfWayBetweenTwoBytesRoundsToTheEvenOneLikeTheHexText()
        {
            int halfWays = 0;
            for (int k = 0; k < 255; k++)
            {
                float channel = (k + 0.5f) / 255f;
                // Only a channel whose product with 255 is exactly half way tests the tie; float rounding moves the others off it.
                if (channel * 255f != k + 0.5f) continue;
                halfWays++;
                int even = k % 2 == 0 ? k : k + 1;
                int fromHex = int.Parse(HexColour.Format(new Colour4(channel, channel, channel)).AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                Assert.That(UiColourMath.ToByte(channel), Is.EqualTo(even), $"{F(channel)} is half way between {k} and {k + 1}");
                Assert.That(fromHex, Is.EqualTo(even), $"the hex text of {F(channel)}");
            }
            Assert.That(halfWays, Is.GreaterThan(0), "some channel lands exactly half way");
        }

        // ---------------------------------------------------------------- cases

        /// <summary>The seeded colours, then every gray and the primaries and secondaries at full and half value.</summary>
        private static IEnumerable<string> RoundTripColours(int seed)
        {
            var random = new Random(seed);
            for (int i = 0; i < Cases; i++) yield return HexColour.Format(EightBit(random));
            for (int gray = 0; gray < 256; gray++) yield return HexOf(gray, gray, gray);
            foreach (int level in new[] { 255, 128, 127 })
            {
                yield return HexOf(level, 0, 0);
                yield return HexOf(0, level, 0);
                yield return HexOf(0, 0, level);
                yield return HexOf(level, level, 0);
                yield return HexOf(0, level, level);
                yield return HexOf(level, 0, level);
            }
        }

        // A third of the cases are grays, which take the kept hue.
        private static string KeptHueColour(Random random)
        {
            if (random.Next(3) != 0) return HexColour.Format(EightBit(random));
            int gray = random.Next(256);
            return HexOf(gray, gray, gray);
        }

        // A channel value: anywhere in and a little past [0, 1], on a byte, or half way between two bytes.
        private static float Channel(Random random) => random.Next(4) switch
        {
            0 => random.Next(256) / 255f,
            1 => (random.Next(255) + 0.5f) / 255f,
            _ => (float)(random.NextDouble() * 1.5 - 0.25)
        };

        private sealed record Hsv(float H, float S, float V)
        {
            public override string ToString() => $"HSV(h {F(H)}, s {F(S)}, v {F(V)})";
        }

        private sealed record KeptHue(string Hex, float Kept)
        {
            public override string ToString() => $"ToHsv({Hex}, keptHue: {F(Kept)})";
        }

        private sealed record Channels(float R, float G, float B, float A)
        {
            public override string ToString() => $"new Colour4({F(R)}, {F(G)}, {F(B)}, {F(A)})";
        }

        private static IEnumerable<Hsv> SimplerHsv(Hsv c)
        {
            foreach (float h in SimplerFloats(c.H)) yield return c with { H = h };
            foreach (float s in SimplerFloats(c.S)) yield return c with { S = s };
            foreach (float v in SimplerFloats(c.V)) yield return c with { V = v };
        }

        private static IEnumerable<KeptHue> SimplerKeptHue(KeptHue c)
        {
            foreach (string hex in SimplerHexes(c.Hex)) yield return c with { Hex = hex };
            foreach (float kept in SimplerFloats(c.Kept)) yield return c with { Kept = kept };
        }

        private static IEnumerable<Channels> SimplerChannels(Channels c)
        {
            foreach (float r in SimplerFloats(c.R)) yield return c with { R = r };
            foreach (float g in SimplerFloats(c.G)) yield return c with { G = g };
            foreach (float b in SimplerFloats(c.B)) yield return c with { B = b };
            foreach (float a in SimplerFloats(c.A)) yield return c with { A = a };
        }
    }
}
