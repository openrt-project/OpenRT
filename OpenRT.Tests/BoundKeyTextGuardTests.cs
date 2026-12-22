using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The character a bound key types is not text, and no other character is lost with it.</summary>
    [TestFixture]
    public class BoundKeyTextGuardTests
    {
        private BoundKeyTextGuard guard = null!;

        [SetUp]
        public void SetUp() => guard = new BoundKeyTextGuard();

        // The input loop gives the guard every key press as it routes it, and a binding that takes a key says so while the press is routed.
        private void Press(Key key, double stamp, bool taken = false, ModifierKeys modifiers = ModifierKeys.None)
        {
            guard.KeyPressed(key, modifiers, stamp);
            if (taken) guard.Taken(key, modifiers, stamp);
        }

        [TestCase(Key.Minus)]
        [TestCase(Key.Number5)]
        [TestCase(Key.Space)]
        [TestCase(Key.Keypad3)]
        public void ATakenKeyThatTypesACharacterTakesThatCharacterOnce(Key key)
        {
            Press(key, 10, taken: true);

            Assert.That(guard.TakesCharacter(10), Is.True);
            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [TestCase(Key.F2)]
        [TestCase(Key.Enter)]
        [TestCase(Key.Tab)]
        public void ATakenKeyThatTypesNothingTakesNothing(Key key)
        {
            Press(key, 10, taken: true);

            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void AKeyHeldWithControlTypesNothingSoItTakesNothing()
        {
            Press(Key.Minus, 10, taken: true, modifiers: ModifierKeys.Control);

            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void ACharacterTypedBeforeTheTakenKeyInTheSamePumpIsDroppedWithIt()
        {
            Press(Key.A, 10);
            Press(Key.Minus, 10, taken: true);

            Assert.That(guard.TakesCharacter(10), Is.True, "the A's character");
            Assert.That(guard.TakesCharacter(10), Is.True, "the dash's character");
            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void ACharacterTypedAfterTheTakenKeyInTheSamePumpIsKept()
        {
            Press(Key.Minus, 10, taken: true);
            Press(Key.B, 10);

            Assert.That(guard.TakesCharacter(10), Is.True, "the dash's character");
            Assert.That(guard.TakesCharacter(10), Is.False, "the B's character");
        }

        [Test]
        public void ATakenKeyThatTypesNothingLeavesTheNoteKeysCharacterOfTheSamePump()
        {
            Press(Key.F2, 10, taken: true);
            Press(Key.A, 10);

            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void ACharacterThatArrivesATickAfterItsKeyIsStillTheKeys()
        {
            Press(Key.Minus, 10, taken: true);
            // Other keys and characters of later pumps are routed in between; the dash's own character is stamped 10 whenever it comes.
            Press(Key.X, 20);

            Assert.That(guard.TakesCharacter(10), Is.True);
            Assert.That(guard.TakesCharacter(20), Is.False, "a later pump's character is the player's own");
        }

        [Test]
        public void ACharacterOfAnEarlierPumpRoutedInTheSameTickAsTheTakenKeyIsKept()
        {
            // The A was pressed in pump 5 and its character comes in the tick that also routes the dash of pump 10.
            Press(Key.A, 5);
            Press(Key.Minus, 10, taken: true);

            Assert.That(guard.TakesCharacter(5), Is.False, "the A's own character");
            Assert.That(guard.TakesCharacter(10), Is.True, "the dash's character");
            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void TheRepeatedCharactersOfATakenKeyAreDroppedWhileItIsHeld()
        {
            Press(Key.Minus, 10, taken: true);
            guard.TakesCharacter(10);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.True);
            Assert.That(guard.TakesCharacter(90, repeat: true), Is.True);
            Assert.That(guard.TakesCharacter(120, repeat: false), Is.False, "a character that is not a repeat is the player's own");
        }

        [Test]
        public void ARepeatedKeyDownOfTheTakenKeyDoesNotEndItsRepeats()
        {
            Press(Key.Minus, 10, taken: true);
            guard.TakesCharacter(10);

            guard.KeyPressed(Key.Minus, ModifierKeys.None, 60, repeat: true);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.True);
        }

        [Test]
        public void ReleasingTheTakenKeyEndsItsRepeats()
        {
            Press(Key.Minus, 10, taken: true);
            guard.TakesCharacter(10);

            guard.KeyReleased(Key.Minus);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.False);
        }

        [Test]
        public void ReleasingAnotherKeyKeepsTheRepeats()
        {
            Press(Key.Minus, 10, taken: true);
            guard.TakesCharacter(10);

            guard.KeyReleased(Key.X);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.True);
        }

        [Test]
        public void TheFirstPressOfAnotherKeyEndsTheTakenKeysRepeats()
        {
            Press(Key.Minus, 10, taken: true);
            guard.TakesCharacter(10);

            Press(Key.X, 40);

            Assert.That(guard.TakesCharacter(70, repeat: true), Is.False, "the repeats now are the X's");
        }

        [Test]
        public void ARepeatedCharacterIsNotTakenWhenNoKeyWasTaken()
        {
            Press(Key.A, 10);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.False);
        }

        [Test]
        public void AKeyThatTypesNothingTakesNoRepeats()
        {
            Press(Key.F2, 10, taken: true);

            Assert.That(guard.TakesCharacter(60, repeat: true), Is.False);
        }

        [Test]
        public void ACharacterOfALaterPumpIsNeverTaken()
        {
            Press(Key.Minus, 10, taken: true);

            Assert.That(guard.TakesCharacter(11), Is.False);
            Assert.That(guard.TakesCharacter(10), Is.True, "the dash's character still comes");
        }

        [Test]
        public void ACharacterThatNeverComesDoesNotTakeALaterOne()
        {
            Press(Key.Minus, 10, taken: true);

            Assert.That(guard.TakesCharacter(30), Is.False);
            Assert.That(guard.TakesCharacter(31), Is.False);
        }

        [Test]
        public void TwoTakenKeysInOnePumpTakeTwoCharacters()
        {
            Press(Key.Minus, 10, taken: true);
            Press(Key.Minus, 10, taken: true);

            Assert.That(guard.TakesCharacter(10), Is.True);
            Assert.That(guard.TakesCharacter(10), Is.True);
            Assert.That(guard.TakesCharacter(10), Is.False);
        }

        [Test]
        public void NothingIsTakenWithoutATakenKey()
        {
            Press(Key.A, 10);

            Assert.That(guard.TakesCharacter(10), Is.False);
            Assert.That(new BoundKeyTextGuard().TakesCharacter(0), Is.False);
        }
    }
}
