using OpenRT.Input;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>A typed line and what a field takes from the clipboard.</summary>
    [TestFixture]
    public class LineEntryTests
    {
        private static LineEntry Typed(string text, int length = 16)
        {
            var entry = new LineEntry(length);
            foreach (char character in text) entry.Insert(character);
            return entry;
        }

        [Test]
        public void ControlCharactersAndWhatHasNoRoomAreLeftOut()
        {
            var entry = Typed("a\tb\ncdefg", length: 4);

            Assert.That(entry.Text, Is.EqualTo("abcd"));
            Assert.That(entry.Insert('x'), Is.False);
        }

        [Test]
        public void APairIsKeptWholeAndErasedWhole()
        {
            var entry = Typed("a\U0001F3B5", length: 4);
            Assert.That(entry.Length, Is.EqualTo(3));
            entry.Backspace();
            Assert.That(entry.Text, Is.EqualTo("a"));

            var full = Typed("abc\U0001F3B5", length: 4);
            Assert.That(full.Text, Is.EqualTo("abc"), "no room for both halves");
        }

        [Test]
        public void TakingWipesWhatWasTyped()
        {
            var entry = Typed("secret");

            Assert.That(entry.Take(), Is.EqualTo("secret"));
            Assert.That(entry.Length, Is.Zero);
            for (int i = 0; i < 6; i++) Assert.That(entry[i], Is.EqualTo('\0'));
        }

        [Test]
        public void ItsTextIsNotWhatALogWouldWriteOfIt()
        {
            Assert.That(Typed("secret").ToString(), Does.Not.Contain("secret"));
        }

        [Test]
        public void PastingAddsTheFirstLineAsFarAsThereIsRoom()
        {
            var entry = Typed("ab", length: 5);

            entry.Paste("cdef\nghij");

            Assert.That(entry.Text, Is.EqualTo("abcde"));
        }

        [Test]
        public void PastingStopsAtWhatHasNoRoom()
        {
            var entry = Typed("abc", length: 4);

            // The pair does not fit, so what follows it is not pasted either: the field would hold a text with a gap.
            entry.Paste("\U0001F3B5x");

            Assert.That(entry.Text, Is.EqualTo("abc"));
        }

        [Test]
        public void AReadThatWasDroppedWhileItRanGivesNothing()
        {
            ClipboardText? clipboard = null;
            clipboard = new ClipboardText(() =>
            {
                clipboard!.Forget();
                return "copied";
            });

            clipboard.Ask();
            clipboard.Serve();

            Assert.That(clipboard.Take(), Is.Null, "a dropped question was still answered");
        }

        [Test]
        public void AQuestionAskedAgainWhileItIsReadIsAnsweredByTheNextRead()
        {
            ClipboardText? clipboard = null;
            int reads = 0;
            clipboard = new ClipboardText(() =>
            {
                if (++reads == 1) clipboard!.Ask();
                return "read " + reads;
            });

            clipboard.Ask();
            clipboard.Serve();
            Assert.That(clipboard.Take(), Is.Null, "the earlier question's answer was taken for the later one");
            clipboard.Serve();

            Assert.That(clipboard.Take(), Is.EqualTo("read 2"));
        }

        [Test]
        public void TheClipboardIsReadOnceForEachQuestionAndOnlyWhenServed()
        {
            int reads = 0;
            var clipboard = new ClipboardText(() =>
            {
                reads++;
                return "copied";
            });

            clipboard.Serve();
            clipboard.Ask();
            Assert.That(clipboard.Take(), Is.Null, "nothing before the window's thread has read");
            clipboard.Serve();
            clipboard.Serve();

            Assert.That(reads, Is.EqualTo(1));
            Assert.That(clipboard.Take(), Is.EqualTo("copied"));
            Assert.That(clipboard.Take(), Is.Null);
        }

        [Test]
        public void AForgottenQuestionIsNotAnswered()
        {
            var clipboard = new ClipboardText(() => "copied");

            clipboard.Ask();
            clipboard.Forget();
            clipboard.Serve();

            Assert.That(clipboard.Take(), Is.Null);
        }
    }
}
