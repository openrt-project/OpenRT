using System.Linq;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ToastTextTests
    {
        // Every character is 10 wide, so a line of n characters is 10n.
        private static float Measure(string text) => text.Length * 10f;

        [Test]
        public void ShortTextStaysOnOneLine()
        {
            var lines = ToastText.Wrap("Switched to Fullscreen", 400f, Measure);

            Assert.That(lines, Is.EqualTo(new[] { "Switched to Fullscreen" }));
        }

        [Test]
        public void EmptyTextHasNoLines()
        {
            Assert.That(ToastText.Wrap("", 400f, Measure), Is.Empty);
            Assert.That(ToastText.Wrap("   ", 400f, Measure), Is.Empty);
        }

        [Test]
        public void LinesBreakAtSpaces()
        {
            var lines = ToastText.Wrap("aaa bbb ccc ddd", 70f, Measure);

            Assert.That(lines, Is.EqualTo(new[] { "aaa bbb", "ccc ddd" }));
        }

        [Test]
        public void ALineMayFillTheWidthExactly()
        {
            var lines = ToastText.Wrap("aaa bbb ccc", 70f, Measure);

            Assert.That(lines[0], Is.EqualTo("aaa bbb"));
        }

        [Test]
        public void AWordLongerThanALineIsCutInside()
        {
            string word = new('x', 45);

            var lines = ToastText.Wrap(word, 200f, Measure);

            Assert.That(lines, Has.Count.EqualTo(3));
            Assert.That(lines.All(line => Measure(line) <= 200f));
            Assert.That(string.Concat(lines), Is.EqualTo(word));
        }

        [Test]
        public void ALongPathWrapsWithoutLosingACharacter()
        {
            const string path = "/home/player/.local/share/OpenRT/Screenshots/2026/October/openrt-20261020-153012-123.png";

            var lines = ToastText.Wrap(path, 300f, Measure);

            Assert.That(lines, Has.Count.GreaterThan(1));
            Assert.That(lines.All(line => Measure(line) <= 300f));
            Assert.That(string.Concat(lines), Is.EqualTo(path));
        }

        [Test]
        public void APathBreaksAfterASeparatorWhenOneFallsInTheSecondHalf()
        {
            var lines = ToastText.Wrap("/home/player/Screenshots/openrt.png", 180f, Measure);

            Assert.That(lines[0], Is.EqualTo("/home/player/"));
        }

        [Test]
        public void AWordCutStartsOnAFreshLineAfterShortWords()
        {
            string word = new('y', 30);

            var lines = ToastText.Wrap("ab " + word, 100f, Measure);

            Assert.That(lines[0], Is.EqualTo("ab"));
            Assert.That(lines.Skip(1).All(line => Measure(line) <= 100f));
            Assert.That(string.Concat(lines.Skip(1)), Is.EqualTo(word));
        }

        [Test]
        public void ANewlineStartsANewLine()
        {
            var lines = ToastText.Wrap("one\ntwo three", 400f, Measure);

            Assert.That(lines, Is.EqualTo(new[] { "one", "two three" }));
        }

        [Test]
        public void AWidthBelowOneCharacterStillTerminates()
        {
            var lines = ToastText.Wrap("abc def", 1f, Measure);

            Assert.That(string.Concat(lines), Is.EqualTo("abcdef"));
            Assert.That(lines.All(line => line.Length == 1));
        }

        [Test]
        public void ACutDoesNotSplitASurrogatePair()
        {
            string word = string.Concat(Enumerable.Repeat("\U0001F600", 6));

            var lines = ToastText.Wrap(word, 50f, Measure);

            Assert.That(string.Concat(lines), Is.EqualTo(word));
            Assert.That(lines.All(line => !char.IsHighSurrogate(line[^1])));
        }

        [Test]
        public void WidthsOfMixedGlyphsAreRespected()
        {
            // Narrow letters make a line hold more characters than wide ones.
            static float Proportional(string text) => text.Sum(c => c is 'i' or 'l' or '.' ? 4f : c == ' ' ? 5f : 11f);
            const string text = "Importing illicit-skill.rts will fill the library with 3 skins and 12 charts from WWWWWWWWWWWWWWWWWWWWWWWWWWWWWW";

            var lines = ToastText.Wrap(text, 160f, Proportional);

            Assert.That(lines.All(line => Proportional(line) <= 160f));
            Assert.That(string.Concat(lines).Replace(" ", ""), Is.EqualTo(text.Replace(" ", "")));
        }

        [Test]
        public void ATallerToastGrowsByWholeLines()
        {
            float one = ToastMetrics.Height(1, 1);

            Assert.That(ToastMetrics.Height(1, 2) - one, Is.EqualTo(ToastMetrics.BodyLineHeight));
            Assert.That(ToastMetrics.Height(2, 1) - one, Is.EqualTo(ToastMetrics.TitleLineHeight));
            Assert.That(ToastMetrics.Height(1, 7), Is.GreaterThan(ToastMetrics.Height(1, 6)));
        }

        [Test]
        public void AToastWithoutABodyHasNoGapUnderItsTitle()
        {
            Assert.That(ToastMetrics.Height(1, 0), Is.EqualTo(ToastMetrics.PaddingVertical * 2f + ToastMetrics.TitleLineHeight));
            Assert.That(ToastMetrics.Height(1, 1), Is.EqualTo(ToastMetrics.Height(1, 0) + ToastMetrics.TitleBodyGap + ToastMetrics.BodyLineHeight));
        }

        [Test]
        public void ALongPathMakesAToastTallerThanAShortOne()
        {
            const string path = "/home/player/.local/share/OpenRT/Screenshots/2026/October/openrt-20261020-153012-123.png";
            int shortLines = ToastText.Wrap("openrt.png", ToastMetrics.TextWidth, Measure).Count;
            int longLines = ToastText.Wrap(path, ToastMetrics.TextWidth, Measure).Count;

            Assert.That(ToastMetrics.Height(1, longLines), Is.GreaterThan(ToastMetrics.Height(1, shortLines)));
        }
    }
}
