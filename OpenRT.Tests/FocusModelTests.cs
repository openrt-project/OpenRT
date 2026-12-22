using System;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class FocusModelTests
    {
        [TestCase(Key.Tab, ModifierKeys.None, FocusCommand.NextStop)]
        [TestCase(Key.Tab, ModifierKeys.Shift, FocusCommand.PreviousStop)]
        [TestCase(Key.Tab, ModifierKeys.Control, FocusCommand.NextSection)]
        [TestCase(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift, FocusCommand.PreviousSection)]
        [TestCase(Key.Enter, ModifierKeys.None, FocusCommand.Activate)]
        [TestCase(Key.KeypadEnter, ModifierKeys.None, FocusCommand.Activate)]
        [TestCase(Key.Space, ModifierKeys.None, FocusCommand.Activate)]
        [TestCase(Key.Tab, ModifierKeys.Alt, FocusCommand.None)]
        [TestCase(Key.Enter, ModifierKeys.Alt, FocusCommand.None)]
        [TestCase(Key.Down, ModifierKeys.None, FocusCommand.None)]
        [TestCase(Key.A, ModifierKeys.None, FocusCommand.None)]
        public void KeysMapToTheSameCommandOnEveryScreen(Key key, ModifierKeys modifiers, FocusCommand expected)
        {
            Assert.That(FocusNavigator.Classify(key, modifiers), Is.EqualTo(expected));
        }

        [Test]
        public void NextWalksTheOrderForwardAndWrapsAtTheEnd()
        {
            var order = new[] { "search", "list", "mods" };

            Assert.That(FocusNavigator.Next(order, "search", 1), Is.EqualTo("list"));
            Assert.That(FocusNavigator.Next(order, "list", 1), Is.EqualTo("mods"));
            Assert.That(FocusNavigator.Next(order, "mods", 1), Is.EqualTo("search"));
        }

        [Test]
        public void NextWalksTheOrderBackwardAndWrapsAtTheStart()
        {
            var order = new[] { "search", "list", "mods" };

            Assert.That(FocusNavigator.Next(order, "mods", -1), Is.EqualTo("list"));
            Assert.That(FocusNavigator.Next(order, "list", -1), Is.EqualTo("search"));
            Assert.That(FocusNavigator.Next(order, "search", -1), Is.EqualTo("mods"));
        }

        [Test]
        public void AControlOutsideTheOrderEntersAtTheFirstGoingForwardAndAtTheLastGoingBack()
        {
            var order = new[] { "a", "b", "c" };

            Assert.That(FocusNavigator.Next(order, "gone", 1), Is.EqualTo("a"));
            Assert.That(FocusNavigator.Next(order, "gone", -1), Is.EqualTo("c"));
        }

        [Test]
        public void AnOrderWithOneControlStaysOnIt()
        {
            Assert.That(FocusNavigator.Next(new[] { "only" }, "only", 1), Is.EqualTo("only"));
            Assert.That(FocusNavigator.Next(new[] { "only" }, "only", -1), Is.EqualTo("only"));
        }

        [Test]
        public void AnEmptyOrderIsAnError()
        {
            var ex = Assert.Throws<ArgumentException>(() => FocusNavigator.Next(Array.Empty<string>(), "x", 1));

            Assert.That(ex!.Message, Does.StartWith("ERR_FOCUS_ORDER_EMPTY"));
        }

        [TestCase(Key.Tab)]
        [TestCase(Key.Up)]
        [TestCase(Key.Down)]
        [TestCase(Key.Left)]
        [TestCase(Key.Right)]
        [TestCase(Key.Enter)]
        [TestCase(Key.KeypadEnter)]
        [TestCase(Key.Home)]
        [TestCase(Key.End)]
        [TestCase(Key.PageUp)]
        [TestCase(Key.PageDown)]
        [TestCase(Key.Space)]
        public void NavigationKeysShowTheRing(Key key)
        {
            var visibility = new FocusVisibility();

            visibility.NoteKey(key);

            Assert.That(visibility.Visible, Is.True);
        }

        [TestCase(Key.A)]
        [TestCase(Key.Escape)]
        [TestCase(Key.F5)]
        [TestCase(Key.BackSpace)]
        [TestCase(Key.ShiftLeft)]
        public void TypingAndShortcutKeysLeaveTheRingAsItIs(Key key)
        {
            var visibility = new FocusVisibility();

            visibility.NoteKey(key);

            Assert.That(visibility.Visible, Is.False);
        }

        [Test]
        public void ANavigationKeyHeldWithAltIsAWindowShortcutAndLeavesTheRingAsItIs()
        {
            var visibility = new FocusVisibility();

            visibility.NoteKey(Key.Enter, ModifierKeys.Alt);
            visibility.NoteKey(Key.Tab, ModifierKeys.Alt | ModifierKeys.Shift);

            Assert.That(visibility.Visible, Is.False);
        }

        [Test]
        public void APressHidesTheRingAndTheNextNavigationKeyShowsItAgain()
        {
            var visibility = new FocusVisibility();
            visibility.NoteKey(Key.Tab);
            Assert.That(visibility.Visible, Is.True);

            visibility.NotePointerPress();
            Assert.That(visibility.Visible, Is.False);

            visibility.NoteKey(Key.Down);
            Assert.That(visibility.Visible, Is.True);
        }

        [Test]
        public void ATypingKeyDoesNotHideAVisibleRing()
        {
            var visibility = new FocusVisibility();
            visibility.NoteKey(Key.Tab);

            visibility.NoteKey(Key.A);

            Assert.That(visibility.Visible, Is.True);
        }
    }
}
