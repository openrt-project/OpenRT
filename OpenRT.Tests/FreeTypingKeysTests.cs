using System.Linq;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Which keys the free typing key may be, what a bound key is called, and how the game's key names map.</summary>
    [TestFixture]
    public class FreeTypingKeysTests
    {
        [Test]
        public void TheThirtyNoteKeysAreRefused()
        {
            var noteKeys = new[]
            {
                Key.Q, Key.W, Key.E, Key.R, Key.T, Key.Y, Key.U, Key.I, Key.O, Key.P,
                Key.A, Key.S, Key.D, Key.F, Key.G, Key.H, Key.J, Key.K, Key.L, Key.Semicolon,
                Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma, Key.Period, Key.Slash
            };

            Assert.That(noteKeys, Has.Length.EqualTo(30));
            Assert.That(noteKeys.All(FreeTypingKeys.IsRefused), Is.True);
            Assert.That(noteKeys.All(FreeTypingKeys.IsBindable), Is.False);
            // Every letter is among them, so the 30 are exactly the letter rows.
            Assert.That(Enumerable.Range((int)Key.A, 26).Select(i => (Key)i).All(FreeTypingKeys.IsNoteKey), Is.True);
        }

        [TestCase(Key.Escape)]
        [TestCase(Key.Tilde)]
        [TestCase(Key.AltLeft)]
        [TestCase(Key.AltRight)]
        [TestCase(Key.F11)]
        [TestCase(Key.F12)]
        public void EscTheRetryKeyAltAndTheRootsWindowModeAndScreenshotKeysAreRefused(Key key)
        {
            Assert.That(FreeTypingKeys.IsRefused(key), Is.True);
            Assert.That(FreeTypingKeys.IsBindable(key), Is.False);
        }

        [TestCase(Key.BackSpace)]
        [TestCase(Key.Delete)]
        public void BackspaceAndDeleteClearTheBindingInsteadOfBeingBound(Key key)
        {
            Assert.That(FreeTypingKeys.IsClearKey(key), Is.True);
            Assert.That(FreeTypingKeys.IsRefused(key), Is.False);
            Assert.That(FreeTypingKeys.IsBindable(key), Is.False);
        }

        [TestCase(Key.F2)]
        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        [TestCase(Key.Tab)]
        [TestCase(Key.Number1)]
        [TestCase(Key.ShiftLeft)]
        [TestCase(Key.Up)]
        [TestCase(Key.Minus)]
        public void AnyOtherKeyMayBeBound(Key key)
        {
            Assert.That(FreeTypingKeys.IsBindable(key), Is.True);
        }

        [Test]
        public void NoKeyIsNotBindable()
        {
            Assert.That(FreeTypingKeys.IsBindable(Key.Unknown), Is.False);
        }

        [TestCase(9999)]
        [TestCase(-3)]
        public void ANumberThatIsNoKeyIsNotBindable(int number)
        {
            Assert.That(FreeTypingKeys.IsBindable((Key)number), Is.False);
        }

        [Test]
        public void F10AndF13StillMayBeBound()
        {
            Assert.That(FreeTypingKeys.IsBindable(Key.F10), Is.True);
            Assert.That(FreeTypingKeys.IsBindable(Key.F13), Is.True);
        }

        [TestCase(Key.F2, "F2")]
        [TestCase(Key.F12, "F12")]
        [TestCase(Key.Enter, "Enter")]
        [TestCase(Key.Space, "Space")]
        [TestCase(Key.Tab, "Tab")]
        [TestCase(Key.Number7, "7")]
        [TestCase(Key.Keypad3, "Num 3")]
        [TestCase(Key.Minus, "-")]
        [TestCase(Key.Plus, "=")]
        [TestCase(Key.BracketLeft, "[")]
        [TestCase(Key.ShiftLeft, "Left Shift")]
        [TestCase(Key.ControlRight, "Right Ctrl")]
        [TestCase(Key.PageUp, "Page Up")]
        [TestCase(Key.Up, "Up")]
        [TestCase(Key.CapsLock, "Caps Lock")]
        [TestCase(Key.KeypadEnter, "Num Enter")]
        public void ABoundKeyIsNamedAsItIsPrintedOnTheKeyboard(Key key, string name)
        {
            Assert.That(FreeTypingKeys.NameOf(key), Is.EqualTo(name));
        }

        [TestCase("Enter", Key.Enter)]
        [TestCase("F2", Key.F2)]
        [TestCase("F12", Key.F12)]
        [TestCase("Tab", Key.Tab)]
        [TestCase(" ", Key.Space)]
        [TestCase("a", Key.A)]
        [TestCase("Z", Key.Z)]
        [TestCase("5", Key.Number5)]
        [TestCase("-", Key.Minus)]
        [TestCase("=", Key.Plus)]
        [TestCase(";", Key.Semicolon)]
        [TestCase("`", Key.Tilde)]
        [TestCase("Escape", Key.Escape)]
        [TestCase("Backspace", Key.BackSpace)]
        [TestCase("ArrowLeft", Key.Left)]
        [TestCase("PageDown", Key.PageDown)]
        public void TheGamesKeyNamesMapToOpenRTKeys(string name, Key expected)
        {
            Assert.That(FreeTypingKeys.TryParseGameKey(name, out var key), Is.True);
            Assert.That(key, Is.EqualTo(expected));
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("Shift")]
        [TestCase("Control")]
        [TestCase("Dead")]
        [TestCase("Unidentified")]
        [TestCase("!")]
        [TestCase("é")]
        [TestCase("F0")]
        [TestCase("F99")]
        [TestCase("Fx")]
        public void AKeyNameOpenRTCannotTellIsNotMapped(string? name)
        {
            Assert.That(FreeTypingKeys.TryParseGameKey(name, out var key), Is.False);
            Assert.That(key, Is.EqualTo(Key.Unknown));
        }
    }
}
