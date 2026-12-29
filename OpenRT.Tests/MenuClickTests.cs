using System;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Input;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>When the input stack plays the menus' click, against a layer that only asks for it.</summary>
    [TestFixture]
    public class MenuClickTests
    {
        private sealed class Menu : InputLayer
        {
            /// <summary>How often each event asks for the click.</summary>
            public int OnKey, OnPress, OnRelease, OnSecondary;
            public bool Closable, Dismisses;
            public bool Open = true;
            /// <summary>What a key press does before it asks.</summary>
            public Action? Acts;

            public override bool IsOpen => Open;
            public override bool IsClosable => Closable;
            public override bool LightDismiss => Dismisses;
            public override void Close() => Open = false;

            private static bool Ask(int times)
            {
                for (int i = 0; i < times; i++) MenuClick.Ask();
                return times > 0;
            }

            public override bool HandleKeyDown(in TimestampedKeyEvent e)
            {
                Acts?.Invoke();
                return Ask(OnKey);
            }

            public override bool HandlePointerDown(Vector2 point, double timestampMs) => Ask(OnPress);
            public override void HandlePointerUp(Vector2 point, double timestampMs) => Ask(OnRelease);
            public override bool HandleSecondaryPointerDown(Vector2 point, double timestampMs) => Ask(OnSecondary);
        }

        private Menu menu = null!;
        private InputStack stack = null!;
        private int clicks;
        private bool playing;

        [SetUp]
        public void SetUp()
        {
            clicks = 0;
            playing = false;
            menu = new Menu();
            stack = new InputStack(new Menu(), menuClick: () => clicks++, playRunning: () => playing);
            stack.Push(menu);
        }

        private static TimestampedKeyEvent Down(Key key, bool repeat = false) => new(key, true, ModifierKeys.None, 0.0, repeat);

        private void PressAndRelease()
        {
            stack.PointerDown(Vector2.Zero);
            stack.PointerUp(Vector2.Zero);
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(3, 1)]
        public void AKeyPressClicksOnceHoweverOftenItIsAsked(int asked, int heard)
        {
            menu.OnKey = asked;

            stack.KeyDown(Down(Key.Enter));

            Assert.That(clicks, Is.EqualTo(heard));
        }

        [Test]
        public void TheRepeatsOfAHeldKeyGiveNoClicks()
        {
            menu.OnKey = 1;

            stack.KeyDown(Down(Key.Enter, repeat: true));

            Assert.That(clicks, Is.Zero);
        }

        [TestCase(1, 0)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        public void APointerPressAndItsReleaseClickOnce(int onPress, int onRelease)
        {
            menu.OnPress = onPress;
            menu.OnRelease = onRelease;

            PressAndRelease();
            PressAndRelease();

            Assert.That(clicks, Is.EqualTo(2), "one click for each press");
        }

        [Test]
        public void ARightPressClicksToo()
        {
            menu.OnSecondary = 1;

            stack.SecondaryPointerDown(Vector2.Zero);

            Assert.That(clicks, Is.EqualTo(1));
        }

        [Test]
        public void ARequestMadeOutsideAPressIsDropped()
        {
            MenuClick.Ask();

            stack.KeyDown(Down(Key.Enter));
            PressAndRelease();

            Assert.That(clicks, Is.Zero);
        }

        [Test]
        public void NothingClicksWhileAPlayRuns()
        {
            playing = true;
            menu.OnKey = menu.OnPress = menu.OnRelease = 1;

            stack.KeyDown(Down(Key.Enter));
            PressAndRelease();

            Assert.That(clicks, Is.Zero);
        }

        [Test]
        public void ThePressThatResumesAPlayClicks()
        {
            menu.OnKey = 1;
            menu.Acts = () => playing = true;

            stack.KeyDown(Down(Key.Enter));
            stack.KeyDown(Down(Key.Enter));

            Assert.That(clicks, Is.EqualTo(1), "the press that resumed it, and not the one after it");
        }

        [Test]
        public void APressThatFailsLeavesNoClickForWhatFollows()
        {
            menu.Acts = () => throw new InvalidOperationException("a screen that fails");

            Assert.That(() => stack.KeyDown(Down(Key.Enter)), Throws.InvalidOperationException);
            MenuClick.Ask();

            Assert.That(clicks, Is.Zero);
        }

        [Test, NonParallelizable]
        public void ClickingAllocatesNothing()
        {
            menu.OnKey = 1;
            var press = Down(Key.Enter);
            // The first press compiles what the others run.
            for (int i = 0; i < 100; i++) stack.KeyDown(press);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) stack.KeyDown(press);

            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
            Assert.That(clicks, Is.EqualTo(200));
        }

        [Test]
        public void ClosingALayerClicks([Values] bool byEsc)
        {
            menu.Closable = byEsc;
            menu.Dismisses = !byEsc;

            if (byEsc) stack.KeyDown(Down(Key.Escape));
            else PressAndRelease();

            Assert.That((menu.Open, clicks), Is.EqualTo((false, 1)));
        }
    }
}
