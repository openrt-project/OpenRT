using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Graphics;

namespace OpenRT.Tests
{
    /// <summary>
    /// Maximizing the window switches to fullscreen, and the window that leaving fullscreen gives back. Tests have no window,
    /// so they hand the rules what the window system would say.
    /// </summary>
    [TestFixture]
    public class MaximizeToFullscreenTests
    {
        // The clock of the window that is read: the tests move it on themselves.
        private double nowMs;

        [SetUp]
        public void SetUp() => nowMs = 0.0;

        // Reads the window a little later than the last time, by default long enough for a plain window to have settled.
        private bool Read(MaximizeWatch watch, bool maximized, bool minimized = false, WindowMode mode = WindowMode.Windowed, double afterMs = MaximizeWatch.SettleMs)
        {
            nowMs += afterMs;
            return watch.JustMaximized(mode, maximized, minimized, nowMs);
        }

        [Test]
        public void MaximizingAWindowCountsOnce()
        {
            var watch = new MaximizeWatch();

            Assert.That(Read(watch, maximized: false), Is.False);
            Assert.That(Read(watch, maximized: true), Is.True);
            Assert.That(Read(watch, maximized: true), Is.False, "the setting has not been applied yet");
        }

        [Test]
        public void LeavingFullscreenDoesNotGoBackWhileTheWindowIsStillMaximized()
        {
            var watch = new MaximizeWatch();
            Read(watch, maximized: false);
            Assert.That(Read(watch, maximized: true), Is.True);

            Assert.That(Read(watch, maximized: true, mode: WindowMode.Fullscreen), Is.False);
            Assert.That(Read(watch, maximized: false, mode: WindowMode.Fullscreen), Is.False);
            Assert.That(Read(watch, maximized: true), Is.False, "the window system has not un-maximized it yet");
            Assert.That(Read(watch, maximized: false), Is.False);
            Assert.That(Read(watch, maximized: true), Is.True, "the player maximizes it again");
        }

        [Test]
        public void AMaximizeReportedLateAfterLeavingFullscreenDoesNotGoBack()
        {
            var watch = new MaximizeWatch();
            Read(watch, maximized: false, mode: WindowMode.Fullscreen);

            Assert.That(Read(watch, maximized: false, afterMs: 1), Is.False);
            Assert.That(Read(watch, maximized: true, afterMs: 100), Is.False);
            Assert.That(Read(watch, maximized: true), Is.False, "it stays maximized, and still says nothing new");
        }

        [Test]
        public void AMaximizeByTheDesktopAsTheWindowOpensIsLeftAsItIs()
        {
            var watch = new MaximizeWatch();

            Assert.That(Read(watch, maximized: false), Is.False);
            Assert.That(Read(watch, maximized: true, afterMs: 200), Is.False);
            Assert.That(Read(watch, maximized: true), Is.False);
        }

        [TestCase(MaximizeWatch.SettleMs - 1, false)]
        [TestCase(MaximizeWatch.SettleMs, true)]
        public void AMaximizeCountsAfterTheWindowHasBeenPlainForHalfASecond(double plainMs, bool counts)
        {
            var watch = new MaximizeWatch();
            Read(watch, maximized: false);

            // Read every millisecond, as the game does, not once after the wait.
            for (int i = 1; i < plainMs; i++) Read(watch, maximized: false, afterMs: 1);

            Assert.That(Read(watch, maximized: true, afterMs: plainMs - Math.Ceiling(plainMs) + 1), Is.EqualTo(counts));
        }

        [Test]
        public void PressingF11TenTimesQuicklyNeverCountsAsMaximizing()
        {
            var watch = new MaximizeWatch();
            Read(watch, maximized: false);
            var counted = new List<bool>();

            for (int press = 1; press <= 10; press++)
            {
                var mode = press % 2 == 1 ? WindowMode.Fullscreen : WindowMode.Windowed;
                counted.Add(Read(watch, maximized: false, mode: mode, afterMs: 40));
                // The window system says "maximized" late, a moment after the window was asked for.
                counted.Add(Read(watch, maximized: true, mode: mode, afterMs: 40));
            }

            Assert.That(counted, Has.All.False);
        }

        [Test]
        public void MinimizingAndRestoringIsNotMaximizing()
        {
            var watch = new MaximizeWatch();
            Read(watch, maximized: false);

            Assert.That(Read(watch, maximized: false, minimized: true), Is.False);
            Assert.That(Read(watch, maximized: true, minimized: true), Is.False);
            Assert.That(Read(watch, maximized: false), Is.False);
        }

        [Test]
        public void AFullscreenGameRestoredFromTheTaskbarStaysAsItIs()
        {
            var watch = new MaximizeWatch();

            Assert.That(Read(watch, maximized: false, minimized: true, mode: WindowMode.Fullscreen), Is.False);
            Assert.That(Read(watch, maximized: true, mode: WindowMode.Fullscreen), Is.False);
        }

        [Test]
        public void AWindowTheDesktopOpensMaximizedIsLeftAsItIs()
        {
            var watch = new MaximizeWatch();

            Assert.That(Read(watch, maximized: true), Is.False);
            Assert.That(Read(watch, maximized: true), Is.False);
        }

        // A screen beside the first one, with a taskbar at the foot and the frame of a window as Windows reports it.
        [TestCase(0, 0, 1920, 1040, 320, 171)]
        [TestCase(1920, 0, 2560, 1400, 2560, 351)]
        public void TheWindowGoesToTheMiddleOfTheScreenItWasOn(int x, int y, int width, int height, int expectedX, int expectedY)
        {
            var area = DesktopWindow.WindowedArea(new DesktopRect(x, y, width, height), new WindowFrame(31, 8, 8, 8));

            Assert.That(area, Is.EqualTo(new DesktopRect(expectedX, expectedY, 1280, 720)));
        }

        [TestCase(1366, 728)]
        [TestCase(1280, 720)]
        [TestCase(1024, 600)]
        public void OnASmallScreenTheWindowAndItsTitleBarStayOnIt(int width, int height)
        {
            var frame = new WindowFrame(31, 8, 8, 8);

            var area = DesktopWindow.WindowedArea(new DesktopRect(0, 0, width, height), frame);

            Assert.Multiple(() =>
            {
                Assert.That(area.X - frame.Left, Is.GreaterThanOrEqualTo(0));
                Assert.That(area.Y - frame.Top, Is.GreaterThanOrEqualTo(0));
                Assert.That(area.X + area.Width + frame.Right, Is.LessThanOrEqualTo(width));
                Assert.That(area.Y + area.Height + frame.Bottom, Is.LessThanOrEqualTo(height));
                Assert.That(area.Width, Is.LessThanOrEqualTo(1280));
                Assert.That(area.Height, Is.LessThanOrEqualTo(720));
            });
        }
    }
}
