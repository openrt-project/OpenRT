using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>
    /// How the free typing box lays its text out: long words are broken, the size never shrinks, a change costs a line or two, and
    /// only the last lines that fit the band are shown.
    /// </summary>
    [TestFixture]
    public class FreeTypingLayoutTests
    {
        private const float PointsPerPixel = 72f / 96f;

        /// <summary>Every character is half an em wide, so a 36 px character is 18 px, and the length of each request is recorded.</summary>
        private sealed class HalfEmAdvances : IGlyphSource
        {
            public int LastLength { get; private set; }

            public int TotalLength { get; private set; }

            public float[] CharacterAdvances(string text, float fontSize, bool isBold)
            {
                LastLength = text.Length;
                TotalLength += text.Length;
                return Enumerable.Repeat(fontSize / PointsPerPixel * 0.5f, text.Length).ToArray();
            }

            public FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false) => throw new NotSupportedException();

            public FontGlyph GetPinnedText(string text, float fontSize, bool isBold) => throw new NotSupportedException();

            public int PinnedGeneration => 0;
        }

        private static readonly TypingBoxMetrics Metrics = new(Padding: 18f, LineSpacing: 1.2f, MaxTextWidth: 900f);

        private static readonly float Band = TypingBoxLayout.MaxHeightFor(TypingStyle.BoxBottomLimit(TypingBoxLayout.DefaultKeyboardTop));

        private readonly HalfEmAdvances glyphs = new();

        // 900 px of 18 px characters is 50 characters to a line.
        private const int PerLine = 50;

        private static string Sentence(int length) => string.Concat(Enumerable.Range(0, length).Select(i => i % 7 == 6 ? ' ' : (char)('a' + i % 26))).Substring(0, length);

        // ---------------------------------------------------------------- breaking long words

        [Test]
        public void AWordWiderThanTheBoxKeepsItsOwnLineWithoutTheMode()
        {
            var layout = TypingBoxLayout.At(glyphs, new string('x', 200), Metrics, 36f);

            Assert.That(layout.Lines, Has.Count.EqualTo(1));
            Assert.That(layout.Lines[0].Width, Is.GreaterThan(Metrics.MaxTextWidth));
        }

        [Test]
        public void ARunWithNoSpacesIsBrokenToTheWrapWidthWithTheMode()
        {
            string text = new('x', 200);

            var layout = TypingBoxLayout.At(glyphs, text, Metrics, 36f, breakLongWords: true);

            Assert.That(layout.Lines, Has.Count.EqualTo(4));
            Assert.That(layout.Lines.All(l => l.Width <= Metrics.MaxTextWidth), Is.True);
            Assert.That(layout.Lines.Select(l => l.End - l.Start), Is.EqualTo(new[] { PerLine, PerLine, PerLine, PerLine }));
            Assert.That(layout.Lines[0].Start, Is.EqualTo(0));
            Assert.That(layout.Lines[^1].End, Is.EqualTo(200));
        }

        [Test]
        public void ALongWordAfterShortOnesStartsItsOwnLineAndThenBreaks()
        {
            var layout = TypingBoxLayout.At(glyphs, "hi " + new string('y', 120), Metrics, 36f, breakLongWords: true);

            Assert.That(layout.Lines.Select(l => l.Start), Is.EqualTo(new[] { 0, 3, 53, 103 }));
            Assert.That(layout.Lines.All(l => l.Width <= Metrics.MaxTextWidth), Is.True);
        }

        [Test]
        public void EveryLineHoldsAtLeastOneCharacterEvenWhenOneIsWiderThanTheBox()
        {
            var narrow = new TypingBoxMetrics(0f, 1.2f, 5f);

            var layout = TypingBoxLayout.At(glyphs, "abcd", narrow, 36f, breakLongWords: true);

            Assert.That(layout.Lines.Select(l => l.End - l.Start), Is.EqualTo(new[] { 1, 1, 1, 1 }));
        }

        [Test]
        public void TheModeChangesNothingForTextWhoseWordsFit()
        {
            string text = Sentence(300);

            var plain = TypingBoxLayout.At(glyphs, text, Metrics, 36f);
            var broken = TypingBoxLayout.At(glyphs, text, Metrics, 36f, breakLongWords: true);

            Assert.That(broken.Lines, Is.EqualTo(plain.Lines));
        }

        // ---------------------------------------------------------------- the incremental layout

        private static void AssertSameLines(FreeTypingLayout layout, string text)
        {
            var whole = TypingBoxLayout.At(new HalfEmAdvances(), text, Metrics, 36f, breakLongWords: true);
            Assert.That(layout.Lines.Select(l => (l.Start, l.End)), Is.EqualTo(whole.Lines.Select(l => (l.Start, l.End))), $"for {text.Length} characters");
            Assert.That(layout.Lines.Select(l => l.Width), Is.EqualTo(whole.Lines.Select(l => l.Width)));
        }

        [Test]
        public void TypingCharacterByCharacterGivesTheLinesOfLayingTheWholeTextOut()
        {
            var layout = new FreeTypingLayout();
            string text = Sentence(400) + new string('z', 130) + " end of it";

            for (int i = 1; i <= text.Length; i++)
            {
                layout.Update(glyphs, text[..i], Metrics, 36f);
                AssertSameLines(layout, text[..i]);
            }
        }

        [Test]
        public void BackspacingGivesTheLinesOfLayingTheShorterTextOutIncludingAWordMovingBackUp()
        {
            var layout = new FreeTypingLayout();
            string text = new string('a', 46) + " bbbbbbbb";
            layout.Update(glyphs, text, Metrics, 36f);
            Assert.That(layout.Lines, Has.Count.EqualTo(2), "the long word does not fit after the first");

            for (int i = text.Length - 1; i >= 0; i--)
            {
                layout.Update(glyphs, text[..i], Metrics, 36f);
                AssertSameLines(layout, text[..i]);
            }
            Assert.That(layout.Lines, Is.Empty);
        }

        [Test]
        public void ReplacingTheTextFromTheMiddleGivesTheLinesOfTheNewText()
        {
            var layout = new FreeTypingLayout();
            string first = Sentence(500);
            string second = first[..260] + "!!" + Sentence(300);

            layout.Update(glyphs, first, Metrics, 36f);
            layout.Update(glyphs, second, Metrics, 36f);

            AssertSameLines(layout, second);
        }

        [Test]
        public void ASecondUpdateWithTheSameTextDoesNothing()
        {
            var layout = new FreeTypingLayout();
            layout.Update(glyphs, "hello there", Metrics, 36f);
            int asked = glyphs.TotalLength;

            layout.Update(glyphs, new string("hello there".ToCharArray()), Metrics, 36f);

            Assert.That(glyphs.TotalLength, Is.EqualTo(asked));
        }

        [Test]
        public void AKeystrokeLaysOutOnlyTheLastLinesHoweverLongTheTextIs()
        {
            var layout = new FreeTypingLayout();
            string text = Sentence(5000);
            layout.Update(glyphs, text, Metrics, 36f);

            layout.Update(glyphs, text + "x", Metrics, 36f);
            Assert.That(glyphs.LastLength, Is.LessThanOrEqualTo(3 * PerLine + 2));

            layout.Update(glyphs, text, Metrics, 36f);
            Assert.That(glyphs.LastLength, Is.LessThanOrEqualTo(3 * PerLine + 2));
        }

        [Test]
        public void AnotherSizeOrWrapLaysTheWholeTextOutAgain()
        {
            var layout = new FreeTypingLayout();
            string text = Sentence(300);
            layout.Update(glyphs, text, Metrics, 36f);

            layout.Update(glyphs, text, Metrics, 20f);
            Assert.That(layout.TextSize, Is.EqualTo(20f));
            Assert.That(glyphs.LastLength, Is.EqualTo(300));

            layout.Update(glyphs, text, Metrics with { MaxTextWidth = 400f }, 20f);
            Assert.That(layout.Lines.All(l => l.Width <= 400f), Is.True);
        }

        // ---------------------------------------------------------------- the visible tail

        [Test]
        public void ATwoThousandCharacterTextKeepsItsSizeAndShowsOnlyLinesThatFitTheBand()
        {
            var layout = new FreeTypingLayout();
            layout.Update(glyphs, Sentence(2000), Metrics, 36f);

            int first = layout.FirstVisibleLine(Band, Metrics.Padding);
            int shown = layout.Lines.Count - first;
            float height = shown * layout.LineHeight + Metrics.Padding * 2f;

            Assert.That(layout.TextSize, Is.EqualTo(36f));
            Assert.That(layout.Lines.Count, Is.GreaterThan(shown), "older lines scrolled out");
            Assert.That(first, Is.GreaterThan(0));
            Assert.That(height, Is.LessThanOrEqualTo(Band));
            Assert.That(height + layout.LineHeight, Is.GreaterThan(Band), "as many lines as fit");
            Assert.That(layout.Lines[^1].End, Is.EqualTo(2000), "the last line, which holds the caret, is shown");
        }

        [Test]
        public void TheBoxGrowsLineByLineUntilTheBandThenScrolls()
        {
            var layout = new FreeTypingLayout();
            int previousShown = 0;
            bool scrolled = false;
            for (int length = PerLine; length <= 3000; length += PerLine)
            {
                layout.Update(glyphs, new string('x', length), Metrics, 36f);
                int first = layout.FirstVisibleLine(Band, Metrics.Padding);
                int shown = layout.Lines.Count - first;

                Assert.That(shown, Is.GreaterThanOrEqualTo(previousShown));
                Assert.That(shown * layout.LineHeight + Metrics.Padding * 2f, Is.LessThanOrEqualTo(Band));
                if (first > 0) scrolled = true;
                else Assert.That(shown, Is.EqualTo(layout.Lines.Count), "nothing scrolls while every line fits");
                previousShown = shown;
            }
            Assert.That(scrolled, Is.True);
        }

        [Test]
        public void AtLeastOneLineIsShownWhateverTheBand()
        {
            var layout = new FreeTypingLayout();
            layout.Update(glyphs, Sentence(500), Metrics, 36f);

            Assert.That(layout.Lines.Count - layout.FirstVisibleLine(10f, Metrics.Padding), Is.EqualTo(1));
        }

        [Test]
        public void AShortTextShowsEveryLine()
        {
            var layout = new FreeTypingLayout();
            layout.Update(glyphs, "hello there", Metrics, 36f);

            Assert.That(layout.FirstVisibleLine(Band, Metrics.Padding), Is.EqualTo(0));
            Assert.That(layout.WidestFrom(0), Is.EqualTo(11 * 18f).Within(0.01f));
        }

        // ---------------------------------------------------------------- unequal widths

        /// <summary>A space is a quarter of an em (9 px at 36 px) and any other character 17/36 of an em (17 px), all exact in a float.</summary>
        private sealed class UnequalAdvances : IGlyphSource
        {
            public float[] CharacterAdvances(string text, float fontSize, bool isBold)
            {
                float em = fontSize / PointsPerPixel;
                var advances = new float[text.Length];
                for (int i = 0; i < text.Length; i++) advances[i] = text[i] == ' ' ? em * 0.25f : em * 17f / 36f;
                return advances;
            }

            public FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false) => throw new NotSupportedException();

            public FontGlyph GetPinnedText(string text, float fontSize, bool isBold) => throw new NotSupportedException();

            public int PinnedGeneration => 0;
        }

        private static void AssertSameLinesAsWhole(FreeTypingLayout layout, string text, string context)
        {
            var whole = TypingBoxLayout.At(new UnequalAdvances(), text, Metrics, 36f, breakLongWords: true);
            Assert.That(layout.Lines.Select(l => (l.Start, l.End, l.Width)), Is.EqualTo(whole.Lines.Select(l => (l.Start, l.End, l.Width))), context);
        }

        [Test]
        public void ABackspaceThatPullsABrokenWordsFirstCharacterBackOntoASpaceOnlyLineIsLaidOutFromFarEnoughBack()
        {
            var unequal = new UnequalAdvances();
            var layout = new FreeTypingLayout();
            string text = " " + new string('x', 53);

            layout.Update(unequal, text, Metrics, 36f);
            Assert.That(layout.Lines.Select(l => (l.Start, l.End)), Is.EqualTo(new[] { (0, 1), (1, 53), (53, 54) }));

            layout.Update(unequal, text[..^1], Metrics, 36f);

            AssertSameLinesAsWhole(layout, text[..^1], "after the Backspace");
            Assert.That(layout.Lines, Has.Count.EqualTo(1), "the space and 52 characters are 893 px, one line");
        }

        [Test]
        public void RandomEditsOfTextWithSpacesRunsOfSpacesAndLongWordsAlwaysGiveTheLinesOfLayingTheWholeTextOut()
        {
            var unequal = new UnequalAdvances();
            var random = new Random(20261022);
            string RandomPiece()
            {
                return random.Next(6) switch
                {
                    0 => new string(' ', random.Next(1, 12)),
                    1 => new string('w', random.Next(20, 140)),
                    2 => "the quick brown fox",
                    3 => "a",
                    4 => " ",
                    _ => new string((char)('a' + random.Next(26)), random.Next(1, 8))
                };
            }

            for (int sequence = 0; sequence < 150; sequence++)
            {
                var layout = new FreeTypingLayout();
                string text = "";
                for (int edit = 0; edit < 60; edit++)
                {
                    switch (random.Next(5))
                    {
                        case 0 or 1:
                            text += RandomPiece()[..1];
                            break;
                        case 2 when text.Length > 0:
                            text = text[..^1];
                            break;
                        case 3:
                            int at = random.Next(text.Length + 1);
                            text = text.Insert(at, RandomPiece());
                            break;
                        default:
                            if (text.Length == 0) break;
                            int from = random.Next(text.Length);
                            text = text.Remove(from, Math.Min(random.Next(1, 30), text.Length - from));
                            break;
                    }
                    layout.Update(unequal, text, Metrics, 36f);
                    AssertSameLinesAsWhole(layout, text, $"sequence {sequence}, edit {edit}, {text.Length} characters");
                }
            }
        }

        [Test]
        public void AnEmptyTextHasNoLines()
        {
            var layout = new FreeTypingLayout();
            layout.Update(glyphs, "abc", Metrics, 36f);

            layout.Update(glyphs, "", Metrics, 36f);

            Assert.That(layout.Lines, Is.Empty);
            Assert.That(layout.FirstVisibleLine(Band, Metrics.Padding), Is.EqualTo(0));
        }
    }
}
