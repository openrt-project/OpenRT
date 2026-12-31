using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Which typed characters of a window pump come from a held key.</summary>
    [TestFixture]
    public class TextRepeatTests
    {
        private static TimestampedKeyEvent Down(Key key, bool repeat = false, ModifierKeys modifiers = ModifierKeys.None) =>
            new(key, true, modifiers, 0.0, repeat);

        private static TimestampedKeyEvent Up(Key key) => new(key, false, ModifierKeys.None, 0.0);

        [Test]
        public void AFreshPressIsNotARepeat()
        {
            Assert.That(TextRepeat.Of(new[] { Down(Key.A) }, 1), Is.EqualTo(new[] { false }));
        }

        [Test]
        public void ARepeatedPressMarksItsCharacter()
        {
            Assert.That(TextRepeat.Of(new[] { Down(Key.A, repeat: true) }, 1), Is.EqualTo(new[] { true }));
        }

        [Test]
        public void CharactersPairWithTextKeysInOrder()
        {
            var keys = new List<TimestampedKeyEvent> { Down(Key.A, repeat: true), Down(Key.B) };

            Assert.That(TextRepeat.Of(keys, 2), Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void KeysThatTypeNothingAreSkippedWhenPairing()
        {
            var keys = new List<TimestampedKeyEvent>
            {
                Down(Key.ShiftLeft, repeat: true), Down(Key.BackSpace, repeat: true), Up(Key.C), Down(Key.F1, repeat: true),
                Down(Key.D), Down(Key.A, modifiers: ModifierKeys.Control, repeat: true)
            };

            Assert.That(TextRepeat.Of(keys, 1), Is.EqualTo(new[] { false }), "only D types a character");
        }

        [Test]
        public void ACharacterWithNoKeyToPairWithCountsAsFresh()
        {
            Assert.That(TextRepeat.Of(new List<TimestampedKeyEvent>(), 2), Is.EqualTo(new[] { false, false }));
        }

        [Test]
        public void ShiftedAndPunctuationKeysTypeText()
        {
            Assert.That(TextRepeat.ProducesText(Key.A, ModifierKeys.Shift), Is.True);
            Assert.That(TextRepeat.ProducesText(Key.Space, ModifierKeys.None), Is.True);
            Assert.That(TextRepeat.ProducesText(Key.Comma, ModifierKeys.None), Is.True);
            Assert.That(TextRepeat.ProducesText(Key.Number1, ModifierKeys.Shift), Is.True);
            Assert.That(TextRepeat.ProducesText(Key.Enter, ModifierKeys.None), Is.False);
            Assert.That(TextRepeat.ProducesText(Key.A, ModifierKeys.Alt), Is.False);
        }

        [TestCase(Key.KeypadMinus)]
        [TestCase(Key.KeypadSubtract)]
        [TestCase(Key.KeypadPlus)]
        [TestCase(Key.KeypadAdd)]
        public void KeypadMinusAndPlusKeysProduceText(Key key)
        {
            Assert.That(TextRepeat.ProducesText(key, ModifierKeys.None), Is.True);
            Assert.That(TextKeys.ProducesText(key), Is.True);
        }

        [Test]
        public void TheQueueKeepsEachCharactersMomentAndRepeatFlagInOrder()
        {
            var queue = new InputEventQueue();
            queue.EnqueueText('a', 10.0, repeat: false);
            queue.EnqueueText('b', 12.5, repeat: true);
            var typed = new List<TimestampedTextEvent>();

            queue.DequeueText(typed);

            Assert.That(typed, Is.EqualTo(new[] { new TimestampedTextEvent('a', 10.0, false), new TimestampedTextEvent('b', 12.5, true) }));
            queue.DequeueText(typed);
            Assert.That(typed, Is.Empty);
        }
    }
}
