using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>How a typing box wraps its text, sizes itself, caps its height and keeps clear of the keyboard.</summary>
    [TestFixture]
    public class TypingBoxLayoutTests
    {
        private static readonly TypingBoxMetrics Metrics = new(Padding: 24f, LineSpacing: 1.2f, MaxTextWidth: 1400f);

        /// <summary>The height cap with the keyboard where it sits by default.</summary>
        private static readonly float Cap = TypingBoxLayout.MaxHeightFor(TypingStyle.BoxBottomLimit(TypingBoxLayout.DefaultKeyboardTop));

        /// <summary>Every character is half an em wide, so widths are exact: a 54 px character is 27 px.</summary>
        private sealed class HalfEmAdvances : IGlyphSource
        {
            public int Calls { get; private set; }

            public float[] CharacterAdvances(string text, float fontSize, bool isBold)
            {
                Calls++;
                float em = fontSize / JudgmentIndicatorPointsPerPixel;
                return Enumerable.Repeat(em * 0.5f, text.Length).ToArray();
            }

            public FontGlyph GetOrCreateText(string text, float fontSize = 20f, bool isBold = false) => throw new NotSupportedException();

            public FontGlyph GetPinnedText(string text, float fontSize, bool isBold) => throw new NotSupportedException();

            public int PinnedGeneration => 0;
        }

        private const float JudgmentIndicatorPointsPerPixel = 72f / 96f;

        private static string Words(int count) => string.Join(" ", Enumerable.Range(0, count).Select(i => "word" + (i % 10)));

        [Test]
        public void ShortTextIsOneLineWithItsWidthAndPadding()
        {
            var layout = TypingBoxLayout.Fit(new HalfEmAdvances(), "shmoving...", Metrics, 54f, Cap);

            Assert.That(layout.TextSize, Is.EqualTo(54f));
            Assert.That(layout.Lines, Has.Count.EqualTo(1));
            Assert.That(layout.Width, Is.EqualTo(11 * 27f + 48f).Within(0.01f));
            Assert.That(layout.Height, Is.EqualTo(54f * 1.2f + 48f).Within(0.01f));
        }

        [Test]
        public void PenPositionsAddUpTheCharactersAdvances()
        {
            var layout = TypingBoxLayout.At(new HalfEmAdvances(), "abc", Metrics, 54f);

            Assert.That(layout.Pen, Is.EqualTo(new[] { 0f, 27f, 54f, 81f }).Within(0.01f));
        }

        [Test]
        public void ALongTextWrapsAtASpaceAndNoLineIsWiderThanTheLimit()
        {
            var layout = TypingBoxLayout.At(new HalfEmAdvances(), Words(30), Metrics, 54f);

            Assert.That(layout.Lines.Count, Is.GreaterThan(1));
            Assert.That(layout.Lines.All(l => l.Width <= 1400f + 0.01f), Is.True);
            foreach (var line in layout.Lines.Take(layout.Lines.Count - 1))
                Assert.That(layout.Text[line.End - 1], Is.EqualTo(' '), "a wrapped line keeps the space it ends with");
        }

        [Test]
        public void TheLinesCoverTheTextExactlyOnceInOrder()
        {
            string text = Words(40);
            var layout = TypingBoxLayout.At(new HalfEmAdvances(), text, Metrics, 54f);

            Assert.That(layout.Lines[0].Start, Is.EqualTo(0));
            for (int i = 1; i < layout.Lines.Count; i++) Assert.That(layout.Lines[i].Start, Is.EqualTo(layout.Lines[i - 1].End));
            Assert.That(layout.Lines[^1].End, Is.EqualTo(text.Length));
        }

        [Test]
        public void ALineTakesAWordThatFitsExactlyAtTheLimit()
        {
            // 1400 px holds 51 characters of 27 px with room to spare (1377), and not a 52nd (1404).
            string fits = new string('a', 51);
            Assert.That(TypingBoxLayout.At(new HalfEmAdvances(), fits, Metrics, 54f).Lines, Has.Count.EqualTo(1));

            string tooWide = new string('a', 25) + " " + new string('b', 26);
            Assert.That(TypingBoxLayout.At(new HalfEmAdvances(), tooWide, Metrics, 54f).Lines, Has.Count.EqualTo(2));
        }

        [Test]
        public void AWordWiderThanTheBoxGetsItsOwnLine()
        {
            string text = "hi " + new string('x', 80) + " end";

            var layout = TypingBoxLayout.At(new HalfEmAdvances(), text, Metrics, 54f);

            Assert.That(layout.Lines.Select(l => text[l.Start..l.End]), Is.EqualTo(new[] { "hi ", new string('x', 80) + " ", "end" }));
        }

        [Test]
        public void ATextThatNeedsTooManyLinesShrinksUntilTheBoxFitsTheCap()
        {
            var layout = TypingBoxLayout.Fit(new HalfEmAdvances(), Words(60), Metrics, 54f, Cap);

            Assert.That(layout.TextSize, Is.LessThan(54f));
            Assert.That(layout.Height, Is.LessThanOrEqualTo(Cap));
            Assert.That(TypingBoxLayout.At(new HalfEmAdvances(), Words(60), Metrics, 54f).Height, Is.GreaterThan(Cap), "the full size did not fit");
        }

        [Test]
        public void AShortTextKeepsTheFullSizeWithOnePass()
        {
            var source = new HalfEmAdvances();

            var layout = TypingBoxLayout.Fit(source, Words(8), Metrics, 54f, Cap);

            Assert.That(layout.TextSize, Is.EqualTo(54f));
            Assert.That(source.Calls, Is.EqualTo(1), "one layout pass of the whole text");
        }

        [Test]
        public void AVeryLongTextKeepsShrinkingPastTheStepsSoTheBoxStaysWithinTheCap()
        {
            var layout = TypingBoxLayout.Fit(new HalfEmAdvances(), Words(2000), Metrics, 54f, Cap);

            Assert.That(layout.TextSize, Is.LessThan(24f));
            Assert.That(layout.Height, Is.LessThanOrEqualTo(Cap));
        }

        // About one, two, three and six lines of text at 54 px.
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(24)]
        [TestCase(48)]
        public void ABoxKeepsTheJudgmentRoomAboveItAndItsTimeBarClearOfTheKeyboard(int words)
        {
            foreach (float keyboardTop in new[] { TypingBoxLayout.DefaultKeyboardTop, 334.4f, 900f })
            {
                float bottomLimit = TypingStyle.BoxBottomLimit(keyboardTop);
                var layout = TypingBoxLayout.Fit(new HalfEmAdvances(), Words(words), Metrics, 54f, TypingBoxLayout.MaxHeightFor(bottomLimit));
                float top = TypingBoxLayout.BoxTop(layout.Height, bottomLimit);

                Assert.That(top, Is.GreaterThanOrEqualTo(TypingBoxLayout.TopReserve), $"{words} words, keyboard at {keyboardTop}");
                Assert.That(top + layout.Height + TypingStyle.TimeBarGap + TypingStyle.TimeBarHeight + TypingStyle.KeyboardClearance,
                    Is.LessThanOrEqualTo(keyboardTop + 0.001f), $"{words} words, keyboard at {keyboardTop}");
            }
        }

        [Test]
        public void AOneLineBoxStaysCenteredWhileItFits()
        {
            float bottomLimit = TypingStyle.BoxBottomLimit(900f);
            var layout = TypingBoxLayout.Fit(new HalfEmAdvances(), "shmoving...", Metrics, 54f, TypingBoxLayout.MaxHeightFor(bottomLimit));

            Assert.That(TypingBoxLayout.BoxTop(layout.Height, bottomLimit) + layout.Height / 2f, Is.EqualTo(TypingBoxLayout.BoxCenterY).Within(0.001f));
        }

        [Test]
        public void ATallBoxRisesInsteadOfCrossingTheLimitAndNeverPassesTheTopReserve()
        {
            float bottomLimit = TypingStyle.BoxBottomLimit(TypingBoxLayout.DefaultKeyboardTop);

            Assert.That(TypingBoxLayout.BoxTop(Cap, bottomLimit), Is.EqualTo(TypingBoxLayout.TopReserve).Within(0.001f));
            Assert.That(TypingBoxLayout.BoxTop(200f, bottomLimit), Is.EqualTo(bottomLimit - 200f).Within(0.001f), "a box too low for the center rises until its bottom meets the limit");
            Assert.That(TypingBoxLayout.BoxTop(1000f, bottomLimit), Is.EqualTo(TypingBoxLayout.TopReserve), "a box taller than the band is held at the top reserve");
        }

        [Test]
        public void AKeyboardThatSitsHigherLeavesLessRoomSoTheSameTextIsSmaller()
        {
            var roomy = TypingBoxLayout.Fit(new HalfEmAdvances(), Words(40), Metrics, 54f, TypingBoxLayout.MaxHeightFor(TypingStyle.BoxBottomLimit(TypingBoxLayout.DefaultKeyboardTop)));
            var cramped = TypingBoxLayout.Fit(new HalfEmAdvances(), Words(40), Metrics, 54f, TypingBoxLayout.MaxHeightFor(TypingStyle.BoxBottomLimit(334.4f)));

            Assert.That(cramped.TextSize, Is.LessThan(roomy.TextSize));
        }

        [Test]
        public void TheBandNeverGetsShorterThanTheMinimumHeight()
        {
            Assert.That(TypingBoxLayout.MaxHeightFor(TypingStyle.BoxBottomLimit(150f)), Is.EqualTo(TypingBoxLayout.MinMaxHeight));
        }

        [Test]
        public void TheDefaultKeyboardTopLeavesTheOldCenteredBoxItsRoom()
        {
            Assert.That(Cap, Is.EqualTo(250.4f).Within(0.001f));
            Assert.That(TypingBoxLayout.BoxTop(Cap, TypingStyle.BoxBottomLimit(TypingBoxLayout.DefaultKeyboardTop)), Is.EqualTo(TypingBoxLayout.TopReserve).Within(0.001f));
        }

        [Test]
        public void AWrongCharacterInsertedKeepsTheTextSize()
        {
            var source = new HalfEmAdvances();
            var plain = TypingBoxLayout.Fit(source, Words(60), Metrics, 54f, Cap);

            var withWrong = TypingBoxLayout.At(source, plain.Text.Insert(5, "x"), Metrics, plain.TextSize);

            Assert.That(withWrong.TextSize, Is.EqualTo(plain.TextSize));
            Assert.That(withWrong.Text.Length, Is.EqualTo(plain.Text.Length + 1));
        }

        [Test]
        public void TheRealFontLaysOutASectionTextInOneLine()
        {
            var layout = TypingBoxLayout.Fit(new RecordingGlyphSource(), "shmoving...", Metrics, 54f, Cap);

            Assert.That(layout.Lines, Has.Count.EqualTo(1));
            Assert.That(layout.Width, Is.GreaterThan(48f + 11f * 10f));
            Assert.That(layout.Pen[^1], Is.EqualTo(layout.Width - 48f).Within(0.01f), "the box is as wide as the text and its padding");
        }
    }
}
