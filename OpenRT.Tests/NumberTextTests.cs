using NUnit.Framework;
using OpenRT.Graphics.Fonts;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class NumberTextTests
    {
        // The readouts of the gameplay HUD: size in the units of FontAtlas.GetOrCreateText, weight, and values across their range.
        public static IEnumerable<TestCaseData> Readouts()
        {
            var rng = new Random(11);
            var values = new List<(float Size, bool Bold, string Text)>();
            foreach (int score in new[] { 0, 1, 11, 111, 11111111, 99999999, 12345678, 8008135, 40960000 })
                values.Add((28f, true, score.ToString("D8")));
            for (int i = 0; i < 40; i++) values.Add((28f, true, rng.Next(0, 99999999).ToString("D8")));
            foreach (double accuracy in new[] { 0.0, 7.07, 97.31, 99.99, 100.0, 11.11 })
                values.Add((18f, true, $"{accuracy:F2}%"));
            for (int i = 0; i < 30; i++) values.Add((18f, true, $"{rng.NextDouble() * 100:F2}%"));
            foreach (int combo in new[] { 1, 7, 11, 111, 1000, 1234 })
                values.Add((38f, true, $"{combo}x"));
            for (int i = 0; i < 20; i++) values.Add((38f, true, $"{rng.Next(1, 3000)}x"));
            values.Add((13f, false, "Marv: 0   Perf: 0   Great: 0   Good: 0   Bad: 0   Miss: 0"));
            for (int i = 0; i < 30; i++)
                values.Add((13f, false, $"Marv: {rng.Next(0, 900)}   Perf: {rng.Next(0, 99)}   Great: {rng.Next(0, 99)}   Good: {rng.Next(0, 99)}   Bad: {rng.Next(0, 9)}   Miss: {rng.Next(0, 99)}"));

            foreach (var (size, bold, text) in values)
                yield return new TestCaseData(size, bold, text).SetName($"{{m}}({size}, {text})");
        }

        [TestCaseSource(nameof(Readouts))]
        public void AComposedNumberIsAsWideAsTheWholeTextWithinAPixel(float size, bool bold, string text)
        {
            var glyphs = new RecordingGlyphSource();
            var number = new NumberText(size, bold);

            number.Set(glyphs, text);

            Assert.That(number.Width, Is.EqualTo(RecordingGlyphSource.WholeTextureWidth(text, size, bold)).Within(1.0));
        }

        [TestCaseSource(nameof(Readouts))]
        public void EveryPieceStartsWhereTheWholeTextPutsItsFirstCharacter(float size, bool bold, string text)
        {
            var glyphs = new RecordingGlyphSource();
            var number = new NumberText(size, bold);

            number.Set(glyphs, text);

            float[] advances = glyphs.CharacterAdvances(text, size, bold);
            int at = 0;
            float pen = 0f;
            foreach (var piece in number.Pieces)
            {
                Assert.That(text.AsSpan(at, piece.Text.Length).ToString(), Is.EqualTo(piece.Text));
                Assert.That(piece.Left, Is.EqualTo(pen).Within(1e-3));
                for (int i = 0; i < piece.Text.Length; i++) pen += advances[at + i];
                at += piece.Text.Length;
            }
            Assert.That(at, Is.EqualTo(text.Length), "the pieces cover the whole text");
        }

        [TestCaseSource(nameof(Readouts))]
        public void EveryPieceInksWhereTheWholeTextInksTheSameCharacter(float size, bool bold, string text)
        {
            var layout = new TextLayout();
            var style = bold ? FontStyle.Bold : FontStyle.Regular;
            RichTextOptions Options(string s) => new(layout.PrimaryFont(size, style))
            {
                Origin = new PointF(2, 2), Dpi = 96, KerningMode = KerningMode.Standard,
                FallbackFontFamilies = layout.PrimaryFallbacksFor(size, style, s)
            };
            var number = new NumberText(size, bold);
            number.Set(new RecordingGlyphSource(), text);
            Assert.That(TextMeasurer.TryMeasureCharacterBounds(text, Options(text), out var wholeSpan), Is.True);
            var whole = wholeSpan.ToArray();
            int at = 0;
            foreach (var piece in number.Pieces)
            {
                int first = piece.Text.TakeWhile(char.IsWhiteSpace).Count();
                if (first < piece.Text.Length)
                {
                    Assert.That(TextMeasurer.TryMeasureCharacterBounds(piece.Text, Options(piece.Text), out var aloneSpan), Is.True);
                    float alone = aloneSpan.ToArray().First(b => b.StringIndex == first).Bounds.Left;
                    float inWhole = whole.First(b => b.StringIndex == at + first).Bounds.Left;
                    Assert.That(piece.Left + alone, Is.EqualTo(inWhole).Within(0.01), piece.Text);
                }
                at += piece.Text.Length;
            }
        }

        [Test]
        public void GlyphsReleasedWhilePiecesAreBeingTakenAreTakenAgain()
        {
            var glyphs = new RecordingGlyphSource { ReleaseOnPinnedCall = 2 };
            var number = new NumberText(28f, true);

            number.Set(glyphs, "0123");

            foreach (var piece in number.Pieces)
                Assert.That(piece.Glyph, Is.SameAs(glyphs.GetPinnedText(piece.Text, 28f, true)), "every piece holds a glyph of the current generation");
            var held = number.Pieces.ToArray().Select(p => p.Glyph).ToArray();
            number.Refresh();
            Assert.That(number.Pieces.ToArray().Select(p => p.Glyph), Is.EqualTo(held), "the generation held still, so nothing is taken again");
        }

        [Test]
        public void DigitsArePiecesOfTheirOwnAndTheWordsBetweenThemAreWhole()
        {
            var number = new NumberText(13f, false);

            number.Set(new RecordingGlyphSource(), "Marv: 12   Perf: 3");

            Assert.That(number.Pieces.ToArray().Select(p => p.Text), Is.EqualTo(new[] { "Marv: ", "1", "2", "   Perf: ", "3" }));
        }

        [Test]
        public void AnySpacesOnlyPieceHasNothingToDraw()
        {
            var number = new NumberText(13f, false);

            number.Set(new RecordingGlyphSource(), "1   2");

            var pieces = number.Pieces.ToArray();
            Assert.That(pieces.Select(p => p.Text), Is.EqualTo(new[] { "1", "   ", "2" }));
            Assert.That(pieces.Select(p => p.Glyph is null), Is.EqualTo(new[] { false, true, false }));
        }

        [Test]
        public void ANewValueDrawsNothingOnceItsDigitsHaveBeenDrawn()
        {
            var glyphs = new RecordingGlyphSource();
            var score = new NumberText(28f, true);
            score.Set(glyphs, "01234567");
            score.Set(glyphs, "89012345");
            int drawn = glyphs.PinnedDrawnEver;

            var rng = new Random(3);
            for (int i = 0; i < 200; i++) score.Set(glyphs, rng.Next(0, 99999999).ToString("D8"));

            Assert.That(glyphs.PinnedDrawnEver, Is.EqualTo(drawn));
            Assert.That(drawn, Is.EqualTo(10), "ten digits are all a score is made of");
        }

        [Test]
        public void TheCounterLineNeedsOnlyItsDigitsAndItsFixedWordsDrawn()
        {
            var glyphs = new RecordingGlyphSource();
            var counts = new NumberText(13f, false);
            string Line(int a, int b, int c, int d, int e, int f) => $"Marv: {a}   Perf: {b}   Great: {c}   Good: {d}   Bad: {e}   Miss: {f}";

            counts.Set(glyphs, Line(0, 1, 2, 3, 4, 5));
            counts.Set(glyphs, Line(67, 89, 0, 1, 2, 3));
            int drawn = glyphs.PinnedDrawnEver;
            counts.Set(glyphs, Line(401, 76, 9, 85, 21, 34));

            Assert.That(glyphs.PinnedDrawnEver, Is.EqualTo(drawn));
            Assert.That(drawn, Is.EqualTo(10 + 6), "ten digits and the six words");
        }

        [Test]
        public void AnEqualTextIsNotMeasuredAgain()
        {
            var glyphs = new RecordingGlyphSource();
            var number = new NumberText(28f, true);

            number.Set(glyphs, "00001234");
            number.Set(glyphs, "00001234");
            number.Set(glyphs, new string("00001234".ToCharArray()));

            Assert.That(glyphs.CharacterAdvanceCalls, Is.EqualTo(1));
        }

        [Test]
        public void GlyphsTheSourceReleasedAreTakenAgainBeforeTheyAreDrawn()
        {
            var glyphs = new RecordingGlyphSource();
            var number = new NumberText(28f, true);
            number.Set(glyphs, "0102");
            var before = number.Pieces.ToArray().Select(p => p.Glyph).ToArray();

            number.Refresh();
            Assert.That(number.Pieces.ToArray().Select(p => p.Glyph), Is.EqualTo(before), "nothing was released, so nothing is taken again");

            glyphs.ReleasePinned();
            number.Refresh();

            var after = number.Pieces.ToArray().Select(p => p.Glyph).ToArray();
            Assert.That(after, Has.None.SameAs(before[0]));
            Assert.That(after, Is.All.Not.Null);
            Assert.That(glyphs.PinnedDrawn, Is.EqualTo(3), "0, 1 and 2 were drawn again for the new generation");
        }

        [Test]
        public void AnEmptyTextHasNoPiecesAndNoWidth()
        {
            var number = new NumberText(28f, true);

            number.Set(new RecordingGlyphSource(), "");

            Assert.That(number.Pieces.Length, Is.Zero);
            Assert.That(number.Width, Is.Zero);
        }
    }
}
