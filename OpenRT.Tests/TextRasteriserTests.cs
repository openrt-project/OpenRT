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
    public class TextRasteriserTests
    {
        private static readonly TextLayout Layout = new();
        private static readonly TextRasteriser Rasteriser = new(Layout);

        private static readonly TextLineSpec[] Specs =
        {
            new("Freedom Dive", 19f, FontFace.Text, FontWeight.SemiBold, false),
            new("Artist  ·  Mapper", 15f, FontFace.Text, FontWeight.Regular, false),
            new("5.43", 15f, FontFace.Mono, FontWeight.Bold, true),
            new("夜に駆ける  ·  YOASOBI", 17f, FontFace.Text, FontWeight.Medium, false),
            new(" ", 14f, FontFace.Text, FontWeight.Regular, false),
        };

        public static IEnumerable<TestCaseData> Lines() =>
            Specs.Select(s => new TestCaseData(s).SetName($"{{m}}({s.Text.Trim()}, {s.PixelSize})"));

        // The reference: the options, padding and image size of the textures FontAtlas.GetText makes.
        private static byte[] Reference(TextLineSpec spec)
        {
            var line = Layout.Line(spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            float advance = Layout.Advance(spec.Text, spec.PixelSize, spec.Face, spec.Weight, spec.Tabular);
            int width = Math.Max(1, (int)MathF.Ceiling(advance + TextLayout.LinePadding * 2));
            int height = Math.Max(1, (int)MathF.Ceiling(line.LineHeight + TextLayout.LinePadding * 2));
            using var image = new Image<Rgba32>(width, height);
            image.Mutate(ctx => ctx.DrawText(line.NewOptions(spec.Text), spec.Text, Color.White));
            var pixels = new byte[width * height * 4];
            image.CopyPixelDataTo(pixels);
            return pixels;
        }

        [TestCaseSource(nameof(Lines))]
        public void ALineHasTheSamePixelsAsDrawingItDirectly(TextLineSpec spec)
        {
            var drawn = Rasteriser.Rasterise(spec);

            Assert.That(drawn.Pixels, Is.EqualTo(Reference(spec)));
            Assert.That(drawn.Pixels.Length, Is.EqualTo(drawn.PixelWidth * drawn.PixelHeight * 4));
            Assert.That(drawn.Pixels.Any(b => b != 0), Is.EqualTo(!string.IsNullOrWhiteSpace(spec.Text)), "a line has ink unless it is blank");
        }

        [TestCaseSource(nameof(Lines))]
        public void ALineDrawnOnWorkerThreadsHasTheSamePixelsAsOnTheCallingThread(TextLineSpec spec)
        {
            var here = Rasteriser.Rasterise(spec);

            var there = Enumerable.Range(0, 4)
                .Select(_ => Task.Run(() => Rasteriser.Rasterise(spec)))
                .ToArray();
            HangGuard.Wait("the lines drawn on worker threads", there);

            foreach (var task in there)
            {
                Assert.That(task.Result.Pixels, Is.EqualTo(here.Pixels));
                Assert.That(task.Result.Metrics, Is.EqualTo(here.Metrics));
            }
        }

        [Test]
        public void ManyLinesDrawnTogetherOnWorkerThreadsAreEachIntact()
        {
            var expected = Specs.ToDictionary(s => s, s => Rasteriser.Rasterise(s).Pixels);

            var tasks = Enumerable.Range(0, 64)
                .Select(i => Task.Run(() => (Spec: Specs[i % Specs.Length], Drawn: Rasteriser.Rasterise(Specs[i % Specs.Length]))))
                .ToArray();
            HangGuard.Wait("the lines drawn together on worker threads", tasks);

            foreach (var task in tasks)
                Assert.That(task.Result.Drawn.Pixels, Is.EqualTo(expected[task.Result.Spec]));
        }

        [TestCaseSource(nameof(Lines))]
        public void MetricsOfMatchesTheMeasuresOfTheDrawnLine(TextLineSpec spec)
        {
            var drawn = Rasteriser.Rasterise(spec);

            Assert.That(Rasteriser.MetricsOf(spec), Is.EqualTo(drawn.Metrics));
            Assert.That(drawn.Metrics.Width, Is.EqualTo(Layout.Advance(spec.Text, spec.PixelSize, spec.Face, spec.Weight, spec.Tabular)));
        }

        // Text as the HUD and the key labels use it, including lines that need several fallbacks, none, or the control-character rule.
        private static readonly (string Text, float Size, bool Bold)[] HudTexts =
        {
            ("00012345", 28f, true),
            ("97.31%", 18f, true),
            ("128x", 38f, true),
            ("Marv: 12   Perf: 3   Great: 1   Good: 0   Bad: 0   Miss: 2", 13f, false),
            ("★ AUTOPLAY ACTIVE", 13f, true),
            ("[Hard]", 15f, false),
            ("夜に駆ける  ·  YOASOBI", 20f, true),
            ("한국어 노래 / 中文歌曲", 20f, true),
            ("(╯°□°)╯︵ ┻━┻", 20f, false),
            ("Song 🎵 with emoji ❤️", 20f, true),
            ("Ελληνικά и кириллица", 16f, false),
            ("夜\tに駆ける", 16f, true),
            ("1️⃣ keycap and 葛\U000E0100城 with a variation selector", 16f, true),
            ("Q", 24f, true),
            (" ", 20f, false),
        };

        public static IEnumerable<TestCaseData> Huds() =>
            HudTexts.Select(h => new TestCaseData(h.Text, h.Size, h.Bold).SetName($"{{m}}({h.Text.Replace('\t', ' ').Trim()}, {h.Size}, {h.Bold})"));

        // The reference: a new font and every fallback family for each text, which the per-text choice of font and fallbacks must match.
        private static (byte[] Pixels, int Width, int Height, FontRectangle Ink, FontRectangle Capital) HudReference(string text, float size, bool bold)
        {
            var style = bold ? FontStyle.Bold : FontStyle.Regular;
            var options = new RichTextOptions(Layout.PrimaryFamily.CreateFont(size, style))
            {
                Origin = new PointF(2, 2),
                Dpi = 96,
                KerningMode = KerningMode.Standard,
                FallbackFontFamilies = Layout.FallbacksFor(Layout.PrimaryFamily)
            };
            var ink = TextMeasurer.MeasureBounds(text, options);
            var capital = TextMeasurer.MeasureBounds("H", options);
            int width = Math.Max(8, (int)MathF.Ceiling(ink.Right + 4));
            int height = Math.Max(8, (int)MathF.Ceiling(ink.Bottom + 4));
            using var image = new Image<Rgba32>(width, height);
            image.Mutate(ctx => ctx.DrawText(options, text, Color.White));
            var pixels = new byte[width * height * 4];
            image.CopyPixelDataTo(pixels);
            return (pixels, width, height, ink, capital);
        }

        [TestCaseSource(nameof(Huds))]
        public void HudTextHasTheSamePixelsAndInkAsWithEveryFallbackAndANewFont(string text, float size, bool bold)
        {
            var drawn = Rasteriser.RasteriseGlyph(text, size, bold);
            var reference = HudReference(text, size, bold);

            Assert.That(drawn.PixelWidth, Is.EqualTo(reference.Width));
            Assert.That(drawn.PixelHeight, Is.EqualTo(reference.Height));
            Assert.That(drawn.Ink, Is.EqualTo(new InkBox(reference.Ink.Left, reference.Ink.Top, reference.Ink.Right, reference.Ink.Bottom)));
            Assert.That(drawn.Capital, Is.EqualTo((reference.Capital.Top, reference.Capital.Bottom)));
            Assert.That(drawn.Pixels, Is.EqualTo(reference.Pixels));
        }

        [Test]
        public void TheMainFontIsMadeOncePerSizeAndStyle()
        {
            var first = Layout.PrimaryFont(23.5f, FontStyle.Bold);

            Assert.That(Layout.PrimaryFont(23.5f, FontStyle.Bold), Is.SameAs(first));
            Assert.That(Layout.PrimaryFont(23.5f, FontStyle.Regular), Is.Not.SameAs(first));
            Assert.That(Layout.PrimaryFont(24f, FontStyle.Bold), Is.Not.SameAs(first));
        }

        [Test]
        public void TextTheMainFaceCoversNeedsNoFallbackAndOtherTextOnlyTheOnesItUses()
        {
            Assert.That(Layout.PrimaryFallbacksFor(20f, FontStyle.Bold, "00012345 97.31%"), Is.Empty);
            Assert.That(Layout.PrimaryFallbacksFor(20f, FontStyle.Bold, "a\tb").Count, Is.EqualTo(Layout.FallbacksFor(Layout.PrimaryFamily).Count), "a control character keeps every fallback");
        }

        [Test]
        public void TextOnlyAFallbackCoversNeedsThatFallbackAndNotEveryOne()
        {
            var all = Layout.FallbacksFor(Layout.PrimaryFamily);
            Assume.That(all.Count, Is.GreaterThan(1), "needs more than one installed fallback to tell a subset from the whole");

            var needed = Layout.PrimaryFallbacksFor(20f, FontStyle.Bold, "夜に駆ける");

            Assume.That(needed, Is.Not.Empty, "no installed font covers Japanese on this machine");
            Assert.That(needed.Count, Is.LessThan(all.Count), "the font library sets up fewer faces than with every fallback");
            Assert.That(needed.Select(f => f.Name), Is.SubsetOf(all.Select(f => f.Name)));
        }

        [Test]
        public void LinesRasterisedFromColdOnManyThreadsEachEqualOneRasterisedAlone()
        {
            // Fresh layouts load the bundled faces anew, so their first use happens on the workers. System fallbacks are shared by
            // the whole process and may already be warm from other tests.
            var cold = new TextRasteriser(new TextLayout());
            var tasks = Enumerable.Range(0, 64)
                .Select(i => Task.Run(() => (Spec: Specs[i % Specs.Length], Drawn: cold.Rasterise(Specs[i % Specs.Length]))))
                .ToArray();
            HangGuard.Wait("the cold rasteriser's lines", tasks);

            var alone = new TextRasteriser(new TextLayout());
            foreach (var task in tasks)
                Assert.That(task.Result.Drawn.Pixels, Is.EqualTo(alone.Rasterise(task.Result.Spec).Pixels));
        }

        [Test]
        public void TheRasterisationCountCountsEveryTextDrawnOnAnyThread()
        {
            var counting = new TextRasteriser(Layout);
            Assert.That(counting.Rasterisations, Is.Zero);

            counting.Rasterise(Specs[0]);
            counting.RasteriseGlyph("00012345", 28f, true);
            Assert.That(counting.Rasterisations, Is.EqualTo(2));

            var tasks = Enumerable.Range(0, 16).Select(_ => Task.Run(() => counting.Rasterise(Specs[1]))).ToArray();
            HangGuard.Wait("the sixteen counted rasterisations", tasks);
            Assert.That(counting.Rasterisations, Is.EqualTo(18));
        }

        [Test]
        public void MeasuringAndReadingMetricsDrawNothing()
        {
            var counting = new TextRasteriser(Layout);

            counting.MetricsOf(Specs[0]);
            counting.CharacterAdvances("00012345", 28f, true);

            Assert.That(counting.Rasterisations, Is.Zero);
        }

        [Test]
        public void ALineHasPaddingOnEverySide()
        {
            var drawn = Rasteriser.Rasterise(Specs[0]);

            Assert.That(drawn.PixelWidth, Is.EqualTo((int)MathF.Ceiling(drawn.Metrics.Width + TextLayout.LinePadding * 2)));
            Assert.That(drawn.PixelHeight, Is.EqualTo((int)MathF.Ceiling(drawn.Metrics.LineHeight + TextLayout.LinePadding * 2)));
        }

        [Test]
        public void TheKeyNamesEveryPartOfTheLine()
        {
            var keys = new[]
            {
                Specs[0].Key,
                (Specs[0] with { Text = "other" }).Key,
                (Specs[0] with { PixelSize = 20f }).Key,
                (Specs[0] with { Face = FontFace.Display }).Key,
                (Specs[0] with { Weight = FontWeight.Bold }).Key,
                (Specs[0] with { Tabular = true }).Key,
            };

            Assert.That(keys.Distinct().Count(), Is.EqualTo(keys.Length));
        }

        [Test]
        public void RasteriseBoundsGiantAndCombiningMarkStringsWithinMaxTextureDimension()
        {
            string giant = new string('W', 150_000);
            string zalgo = "°" + new string('\u034C', 120_000);

            var watch = Stopwatch.StartNew();
            var giantLine = Rasteriser.Rasterise(new TextLineSpec(giant, 64f, FontFace.Display, FontWeight.Bold, false));
            var zalgoLine = Rasteriser.Rasterise(new TextLineSpec(zalgo, 17f, FontFace.Text, FontWeight.Regular, false));
            watch.Stop();

            Assert.That(giantLine.PixelWidth, Is.EqualTo(TextRasteriser.MaxTextureDimension));
            Assert.That(giantLine.PixelHeight, Is.InRange(1, TextRasteriser.MaxTextureDimension));
            Assert.That(zalgoLine.PixelWidth, Is.InRange(1, TextRasteriser.MaxTextureDimension));
            Assert.That(zalgoLine.PixelHeight, Is.InRange(1, TextRasteriser.MaxTextureDimension));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(5000));
        }

        [Test]
        public void RasteriseGlyphClampsOversizedStringsAndFontSizes()
        {
            string giant = new string('W', 150_000);
            string zalgo = "°" + new string('\u034C', 120_000);

            var watch = Stopwatch.StartNew();
            var giantGlyph = Rasteriser.RasteriseGlyph(giant, 64f, isBold: true);
            var zalgoGlyph = Rasteriser.RasteriseGlyph(zalgo, 20f, isBold: false);
            watch.Stop();

            Assert.That(giantGlyph.PixelWidth, Is.EqualTo(TextRasteriser.MaxTextureDimension));
            Assert.That(giantGlyph.PixelHeight, Is.InRange(8, TextRasteriser.MaxTextureDimension));
            Assert.That(zalgoGlyph.PixelWidth, Is.InRange(8, TextRasteriser.MaxTextureDimension));
            Assert.That(zalgoGlyph.PixelHeight, Is.InRange(8, TextRasteriser.MaxTextureDimension));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(5000));
        }

        [Test]
        public void CharacterAdvancesBoundsGiantAndCombiningMarkStringsAndPreservesIndices()
        {
            string zalgo = "A" + new string('\u034C', 120_000) + "B";
            string giant = new string('A', 150_000);

            var watch = Stopwatch.StartNew();
            float[] zalgoAdvances = Rasteriser.CharacterAdvances(zalgo, 16f, isBold: false);
            float[] giantAdvances = Rasteriser.CharacterAdvances(giant, 16f, isBold: false);
            watch.Stop();

            Assert.That(zalgoAdvances.Length, Is.EqualTo(zalgo.Length));
            Assert.That(zalgoAdvances[0], Is.GreaterThan(0f));
            Assert.That(zalgoAdvances[^1], Is.GreaterThan(0f));
            Assert.That(giantAdvances.Length, Is.EqualTo(giant.Length));
            Assert.That(giantAdvances[0], Is.GreaterThan(0f));
            Assert.That(giantAdvances[^1], Is.EqualTo(0f));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(5000));
        }

        [Test]
        public void WideFitTruncatedStringsKeepTheirEllipsisAndEndCharacterThroughLayoutAndRasterisation()
        {
            string source = "A" + new string('x', 600) + "Z";
            Func<string, float> measure = s => Layout.Advance(s, 14f);

            string endFit = OpenRT.UI.Kit.TextFit.End(source, 100_000f, measure);
            string startFit = OpenRT.UI.Kit.TextFit.Start(source, 100_000f, measure);

            Assert.That(endFit.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(startFit.Length, Is.LessThanOrEqualTo(TextSanitiser.MaxDisplayLength));
            Assert.That(endFit, Does.EndWith(OpenRT.UI.Kit.TextFit.Ellipsis));
            Assert.That(startFit, Does.StartWith(OpenRT.UI.Kit.TextFit.Ellipsis).And.EndWith("Z"));

            Assert.That(TextSanitiser.Sanitise(endFit), Is.EqualTo(endFit));
            Assert.That(TextSanitiser.Sanitise(startFit), Is.EqualTo(startFit));

            var endLine = Rasteriser.Rasterise(new TextLineSpec(endFit, 14f, FontFace.Text, FontWeight.Regular, false));
            var startLine = Rasteriser.Rasterise(new TextLineSpec(startFit, 14f, FontFace.Text, FontWeight.Regular, false));
            Assert.That(endLine.Metrics.Width, Is.EqualTo(Layout.Advance(endFit, 14f)));
            Assert.That(startLine.Metrics.Width, Is.EqualTo(Layout.Advance(startFit, 14f)));
            Assert.That(endLine.PixelWidth, Is.InRange(1, TextRasteriser.MaxTextureDimension));
            Assert.That(startLine.PixelWidth, Is.InRange(1, TextRasteriser.MaxTextureDimension));
        }
    }
}
