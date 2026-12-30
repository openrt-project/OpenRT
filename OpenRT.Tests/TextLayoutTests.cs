using System.Diagnostics;
using NUnit.Framework;
using OpenRT.Graphics.Fonts;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class TextLayoutTests
    {
        private static readonly TextLayout Layout = new();

        private static float Uncached(string text, float size, FontFace face, FontWeight weight, bool tabular) =>
            TextMeasurer.MeasureAdvance(text, Layout.Line(size, face, weight, tabular).NewOptions(text)).Width;

        // Lines that need no fallback, one fallback, or several; which fallbacks exist depends on the machine's fonts.
        private static readonly string[] MixedLines =
        {
            "Freedom Dive",
            "Ünïcödé façade — naïve",
            "夜に駆ける  ·  YOASOBI",
            "한국어 노래 / 中文歌曲",
            "★ AUTOPLAY ACTIVE",
            "(╯°□°)╯︵ ┻━┻",
            "Song 🎵 with emoji ❤️",
            "Ελληνικά и кириллица",
            "夜\tに駆ける",
            "1️⃣ keycap and 葛\U000E0100城 with a variation selector",
        };

        private static RichTextOptions WithEveryFallback(string text, LineFont line)
        {
            var options = line.NewOptions(text);
            options.FallbackFontFamilies = Layout.FallbacksFor(options.Font.Family);
            return options;
        }

        [Test]
        public void TextTheMainFontCoversNeedsNoFallback()
        {
            var line = Layout.Line(20f, FontFace.Text, FontWeight.SemiBold);

            Assert.That(line.FallbacksFor("Freedom Dive (Extended Mix) · 1.1 …"), Is.Empty);
        }

        [Test]
        public void ALineWithAControlCharacterOrVariationSelectorKeepsEveryFallback()
        {
            var line = Layout.Line(20f, FontFace.Text, FontWeight.SemiBold);
            var every = Layout.FallbacksFor(line.NewOptions("x").Font.Family);

            Assert.That(line.FallbacksFor("夜\tX"), Is.EqualTo(every));
            Assert.That(line.FallbacksFor("❤️"), Is.EqualTo(every));
        }

        [Test]
        public void OnlyTheFallbacksALineUsesKeepItsWidth([Values(FontWeight.Regular, FontWeight.Bold)] FontWeight weight)
        {
            var line = Layout.Line(17f, FontFace.Text, weight);
            foreach (string text in MixedLines)
            {
                float chosen = TextMeasurer.MeasureAdvance(text, line.NewOptions(text)).Width;
                float every = TextMeasurer.MeasureAdvance(text, WithEveryFallback(text, line)).Width;
                Assert.That(chosen, Is.EqualTo(every), text);
            }
        }

        [Test]
        public void OnlyTheFallbacksALineUsesDrawTheSamePixels()
        {
            var line = Layout.Line(20f, FontFace.Text, FontWeight.Medium);
            foreach (string text in MixedLines)
            {
                using var chosen = Draw(text, line.NewOptions(text));
                using var every = Draw(text, WithEveryFallback(text, line));
                Assert.That(Pixels(chosen), Is.EqualTo(Pixels(every)), text);
            }
        }

        private static Image<Rgba32> Draw(string text, RichTextOptions options)
        {
            var image = new Image<Rgba32>(600, 40);
            image.Mutate(ctx => ctx.DrawText(options, text, Color.White));
            return image;
        }

        private static byte[] Pixels(Image<Rgba32> image)
        {
            var bytes = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(bytes);
            return bytes;
        }

        [TestCase("Song title", 20f, FontFace.Text, FontWeight.SemiBold, false)]
        [TestCase("Artist  ·  Mapper", 15f, FontFace.Text, FontWeight.Regular, false)]
        [TestCase("1,234,567", 28f, FontFace.Mono, FontWeight.Bold, true)]
        [TestCase("Grade", 64f, FontFace.Display, FontWeight.Bold, false)]
        [TestCase("夜に駆ける — 1.1", 17f, FontFace.Text, FontWeight.Medium, false)]
        public void ACachedWidthIsTheWidthOfALayoutPass(string text, float size, FontFace face, FontWeight weight, bool tabular)
        {
            float first = Layout.Advance(text, size, face, weight, tabular);
            float again = Layout.Advance(text, size, face, weight, tabular);

            Assert.That(first, Is.EqualTo(Uncached(text, size, face, weight, tabular)));
            Assert.That(again, Is.EqualTo(first));
        }

        [Test]
        public void EveryLineSettingHasItsOwnCachedWidth()
        {
            float regular = Layout.Advance("Hello there", 20f, FontFace.Text, FontWeight.Regular);
            float bold = Layout.Advance("Hello there", 20f, FontFace.Text, FontWeight.Bold);
            float larger = Layout.Advance("Hello there", 21f, FontFace.Text, FontWeight.Regular);
            float display = Layout.Advance("Hello there", 20f, FontFace.Display, FontWeight.Bold);
            float proportional = Layout.Advance("1111", 20f, FontFace.Text, FontWeight.Regular);
            float tabular = Layout.Advance("1111", 20f, FontFace.Text, FontWeight.Regular, true);

            Assert.That(bold, Is.Not.EqualTo(regular));
            Assert.That(larger, Is.Not.EqualTo(regular));
            Assert.That(display, Is.Not.EqualTo(bold));
            Assert.That(tabular, Is.Not.EqualTo(proportional), "Inter's tabular ones are wider than its proportional ones");
        }

        [Test]
        public void EmptyTextMeasuresAsTheSpaceDrawnForIt()
        {
            Assert.That(Layout.Advance("", 17f), Is.EqualTo(Layout.Advance(" ", 17f)));
            Assert.That(Layout.Advance(null!, 17f), Is.EqualTo(Layout.Advance(" ", 17f)));
        }

        [Test]
        public void LinesOfOneSizeShareTheirMetrics()
        {
            var line = Layout.Line(20f, FontFace.Text, FontWeight.SemiBold);

            Assert.That(Layout.Line(20f, FontFace.Text, FontWeight.SemiBold), Is.SameAs(line));
            Assert.That(line.CapHeight, Is.GreaterThan(0f).And.LessThan(line.Ascender));
            Assert.That(line.Ascender, Is.LessThan(line.LineHeight));
        }

        [Test]
        public void AdvanceBoundsGiantStringsAndCombiningMarkRunsQuickly()
        {
            string giant = new string('W', 150_000);
            string zalgo = "°" + new string('\u034C', 120_000);

            var watch = Stopwatch.StartNew();
            float giantWidth = Layout.Advance(giant, 17f);
            float zalgoWidth = Layout.Advance(zalgo, 17f);
            watch.Stop();

            Assert.That(giantWidth, Is.EqualTo(Layout.Advance(new string('W', TextSanitiser.MaxDisplayLength), 17f)));
            Assert.That(zalgoWidth, Is.EqualTo(Layout.Advance("°" + new string('\u034C', TextSanitiser.MaxCombiningMarksPerBase), 17f)));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(2000));
        }
    }
}
