using System;
using OpenRT.Framework.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>Colour conversions for theming: HSL, a usable accent from any colour, and readable text on it.</summary>
    public static class UiColourMath
    {
        /// <summary>Hue in degrees [0, 360), saturation and lightness in [0, 1].</summary>
        public static (float H, float S, float L) ToHsl(Colour4 c)
        {
            float max = Math.Max(c.R, Math.Max(c.G, c.B));
            float min = Math.Min(c.R, Math.Min(c.G, c.B));
            float l = (max + min) / 2f;
            if (max - min < 1e-6f) return (0f, 0f, l);

            float d = max - min;
            float s = l > 0.5f ? d / (2f - max - min) : d / (max + min);
            float h;
            if (max == c.R) h = (c.G - c.B) / d + (c.G < c.B ? 6f : 0f);
            else if (max == c.G) h = (c.B - c.R) / d + 2f;
            else h = (c.R - c.G) / d + 4f;
            return (h * 60f % 360f, s, l);
        }

        public static Colour4 FromHsl(float h, float s, float l, float alpha = 1f)
        {
            h = ((h % 360f) + 360f) % 360f / 360f;
            s = Math.Clamp(s, 0f, 1f);
            l = Math.Clamp(l, 0f, 1f);
            if (s < 1e-6f) return new Colour4(l, l, l, alpha);

            float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
            float p = 2f * l - q;
            return new Colour4(Channel(p, q, h + 1f / 3f), Channel(p, q, h), Channel(p, q, h - 1f / 3f), alpha);
        }

        private static float Channel(float p, float q, float t)
        {
            if (t < 0f) t += 1f;
            if (t > 1f) t -= 1f;
            if (t < 1f / 6f) return p + (q - p) * 6f * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3f) return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }

        /// <summary>
        /// Hue in degrees [0, 360), saturation and value in [0, 1]. A gray or black colour has no hue of its own, so it takes
        /// <paramref name="keptHue"/>: the hue a picker keeps while the colour passes through the gray axis.
        /// </summary>
        public static (float H, float S, float V) ToHsv(Colour4 c, float keptHue = 0f)
        {
            float max = Math.Max(c.R, Math.Max(c.G, c.B));
            float min = Math.Min(c.R, Math.Min(c.G, c.B));
            float spread = max - min;
            if (spread < 1e-6f) return (keptHue, 0f, max);

            float sector;
            if (max == c.R) sector = (c.G - c.B) / spread + (c.G < c.B ? 6f : 0f);
            else if (max == c.G) sector = (c.B - c.R) / spread + 2f;
            else sector = (c.R - c.G) / spread + 4f;
            return (sector * 60f % 360f, spread / max, max);
        }

        /// <summary>The colour of hue <paramref name="h"/> degrees (any value; 360 is 0), saturation <paramref name="s"/> and value <paramref name="v"/> in [0, 1].</summary>
        public static Colour4 FromHsv(float h, float s, float v, float alpha = 1f)
        {
            s = Math.Clamp(s, 0f, 1f);
            v = Math.Clamp(v, 0f, 1f);
            float sector = (h % 360f + 360f) % 360f / 60f;
            float chroma = v * s;
            float x = chroma * (1f - MathF.Abs(sector % 2f - 1f));
            float m = v - chroma;
            var (r, g, b) = (int)sector switch
            {
                0 => (chroma, x, 0f),
                1 => (x, chroma, 0f),
                2 => (0f, chroma, x),
                3 => (0f, x, chroma),
                4 => (x, 0f, chroma),
                _ => (chroma, 0f, x)
            };
            return new Colour4(r + m, g + m, b + m, alpha);
        }

        /// <summary>
        /// The HSL form of an HSV colour: the hue is the same, and a lightness of 0 or 1 (which has no saturation of its own)
        /// gives a saturation of 0.
        /// </summary>
        public static (float H, float S, float L) HsvToHsl(float h, float s, float v)
        {
            float l = v * (1f - s / 2f);
            float spread = Math.Min(l, 1f - l);
            return (h, spread <= 0f ? 0f : (v - l) / spread, l);
        }

        /// <summary>The HSV form of an HSL colour: the hue is the same, and a value of 0 gives a saturation of 0.</summary>
        public static (float H, float S, float V) HslToHsv(float h, float s, float l)
        {
            float v = l + s * Math.Min(l, 1f - l);
            return (h, v <= 0f ? 0f : 2f * (1f - l / v), v);
        }

        /// <summary>
        /// A channel as 0 to 255, rounded exactly as <c>HexColour.Format</c> rounds it, so a hex text, the red, green and blue
        /// numbers of a picker and an 8-bit colour all agree on the value of a channel.
        /// </summary>
        public static int ToByte(float channel) => (int)Math.Round(Math.Clamp(channel, 0f, 1f) * 255f);

        /// <summary>The nearest colour whose channels are whole 8-bit values, opaque.</summary>
        public static Colour4 ToEightBit(Colour4 c) => new((byte)ToByte(c.R), (byte)ToByte(c.G), (byte)ToByte(c.B));

        /// <summary>
        /// A colour pulled into the range that works as an accent on light and dark surfaces: saturation at
        /// least 0.45 and lightness between 0.42 and 0.58, keeping the hue. A grey stays grey-blue, since a
        /// hueless accent reads as disabled.
        /// </summary>
        public static Colour4 AsAccent(Colour4 c)
        {
            var (h, s, l) = ToHsl(c);
            if (s < 0.08f) return FromHsl(220f, 0.25f, 0.5f);
            return FromHsl(h, Math.Max(s, 0.45f), Math.Clamp(l, 0.42f, 0.58f));
        }

        /// <summary>Relative luminance (WCAG 2.x) of an sRGB colour.</summary>
        public static float Luminance(Colour4 c)
        {
            static float Linear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Linear(c.R) + 0.7152f * Linear(c.G) + 0.0722f * Linear(c.B);
        }

        /// <summary>
        /// The WCAG 2.x contrast ratio (1 to 21) of <paramref name="foreground"/> drawn on an opaque
        /// <paramref name="background"/>; a translucent foreground is composited over the background first.
        /// </summary>
        public static float ContrastRatio(Colour4 foreground, Colour4 background)
        {
            var shown = new Colour4(
                background.R + (foreground.R - background.R) * foreground.A,
                background.G + (foreground.G - background.G) * foreground.A,
                background.B + (foreground.B - background.B) * foreground.A, 1f);
            float a = Luminance(shown), b = Luminance(background);
            return (Math.Max(a, b) + 0.05f) / (Math.Min(a, b) + 0.05f);
        }

        /// <summary>
        /// Text colour for an accent background: white or black, whichever has the higher WCAG 2.x contrast
        /// ratio, white on a tie (the rule of CSS Color 5 contrast-color()). The better of the two is at
        /// least 4.58:1 on any opaque background, so accent text meets AA for every preset and song accent.
        /// Pure black is deliberate: a near-black such as #141210 drops mid-luminance accents (violet)
        /// below 4.5:1.
        /// </summary>
        public static Colour4 ContrastText(Colour4 background)
        {
            float luminance = Luminance(background);
            float withWhite = 1.05f / (luminance + 0.05f);
            float withBlack = (luminance + 0.05f) / 0.05f;
            return withWhite >= withBlack ? Colour4.White : Colour4.Black;
        }

        /// <summary>
        /// <paramref name="colour"/> when its contrast with every one of <paramref name="surfaces"/> reaches
        /// <paramref name="minimum"/>; otherwise the nearest step of the same hue and saturation that does, darker on a light
        /// surface and lighter on a dark one. The surfaces are opaque and close to one another in lightness.
        /// </summary>
        public static Colour4 ReadableOn(Colour4 colour, double minimum, params ReadOnlySpan<Colour4> surfaces)
        {
            static bool Reads(Colour4 c, double minimum, ReadOnlySpan<Colour4> surfaces)
            {
                foreach (var surface in surfaces)
                {
                    if (ContrastRatio(c, surface) < minimum) return false;
                }
                return true;
            }

            if (Reads(colour, minimum, surfaces)) return colour;

            var (h, s, l) = ToHsl(colour);
            Colour4 end = ContrastText(surfaces[0]);
            float direction = end == Colour4.Black ? -0.01f : 0.01f;
            // A hundred steps of 0.01 reach black or white from any lightness.
            for (int step = 1; step <= 100; step++)
            {
                var candidate = ToEightBit(FromHsl(h, s, l + direction * step));
                if (Reads(candidate, minimum, surfaces)) return candidate;
            }
            return end;
        }

        /// <summary>
        /// <paramref name="text"/> at the opacity <paramref name="alpha"/> over <paramref name="surface"/>, made less faint
        /// as far as it takes to reach the contrast body text needs. Secondary text uses it where no fixed opacity is right
        /// for every surface colour a player can choose.
        /// </summary>
        public static Colour4 Faded(Colour4 text, Colour4 surface, float alpha)
        {
            for (float a = alpha; a < 1f; a += 0.01f)
            {
                var faded = text.MultiplyAlpha(a);
                if (Reaches(faded, surface, UiContrastCheck.NormalText)) return faded;
            }
            return text;
        }

        /// <summary>
        /// <paramref name="accent"/> at the opacity <paramref name="alpha"/>, to be washed over <paramref name="face"/> behind
        /// <paramref name="text"/>: thinner where that opacity would leave the text under the contrast body text needs.
        /// </summary>
        public static Colour4 Wash(Colour4 accent, Colour4 face, float alpha, Colour4 text)
        {
            for (float a = alpha; a > 0f; a -= 0.01f)
            {
                var wash = accent.MultiplyAlpha(a);
                if (Reaches(text, UiPainter.Over(wash, face), UiContrastCheck.NormalText)) return wash;
            }
            return accent.MultiplyAlpha(0f);
        }

        // Both as computed and as the screen holds it, in whole 8-bit channels, so a colour on the line does not fall under it.
        private static bool Reaches(Colour4 foreground, Colour4 background, double minimum) =>
            ContrastRatio(foreground, background) >= minimum
            && ContrastRatio(ToEightBit(UiPainter.Over(foreground, background)), ToEightBit(background)) >= minimum;

        /// <summary>
        /// The distance between two colours in Oklab (https://www.w3.org/TR/css-color-4/#ok-lab), where equal distances
        /// look about equally different: 0 for the same colour, 1 from black to white.
        /// </summary>
        public static float PerceptualDistance(Colour4 a, Colour4 b)
        {
            var (al, aa, ab) = ToOklab(a);
            var (bl, ba, bb) = ToOklab(b);
            return MathF.Sqrt((al - bl) * (al - bl) + (aa - ba) * (aa - ba) + (ab - bb) * (ab - bb));
        }

        private static (float L, float A, float B) ToOklab(Colour4 c)
        {
            static float Linear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
            float r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
            float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
            float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
            float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
            return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
        }

        /// <summary>Hermite smoothstep of <paramref name="t"/> clamped to [0, 1]: eases in and out.</summary>
        public static float SmoothStep(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }
    }
}
