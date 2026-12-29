using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>The system's message box over the window of a game that starts.</summary>
    [TestFixture]
    [NonParallelizable]
    public class StartMessageTests
    {
        private const string X11 = "libX11.so.6";

        private delegate int ErrorHandler(IntPtr display, IntPtr error);

        [DllImport(X11)]
        private static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport(X11)]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport(X11)]
        private static extern IntPtr XSetErrorHandler(IntPtr handler);

        [DllImport(X11)]
        private static extern UIntPtr XDefaultRootWindow(IntPtr display);

        [DllImport(X11)]
        private static extern int XQueryTree(IntPtr display, UIntPtr window, out UIntPtr root, out UIntPtr parent, out IntPtr children, out uint count);

        [DllImport(X11)]
        private static extern int XGetWMName(IntPtr display, UIntPtr window, out TextProperty name);

        [DllImport(X11)]
        private static extern int XGetTransientForHint(IntPtr display, UIntPtr window, out UIntPtr owner);

        [DllImport(X11)]
        private static extern int XFree(IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        private struct TextProperty
        {
            public IntPtr Value;
            public UIntPtr Encoding;
            public int Format;
            public UIntPtr Length;
        }

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        // The window is open by then and fills the screen for whoever has chosen nothing else. A desktop keeps a box above it only
        // when the box says that it belongs to it.
        [Test]
        public void TheMessageThatScoresStartAgainBelongsToTheWindowOfTheGame() => WhileItIsShown((display, box, _, _) =>
        {
            Assert.That(XGetTransientForHint(display, box, out UIntPtr owner), Is.Not.Zero, "the message belongs to no window");
            Assert.That(TitleOf(display, owner), Is.EqualTo("OpenRT"));
        });

        // The message names the folder, and whoever looks there finds an empty file of the new version.
        [Test]
        public void TheGameGoesOnWithoutTheNewFileThatWentWhileTheMessageWasShown([Values] bool withItsFolder) => WhileItIsShown((display, box, game, data) =>
        {
            string moved = data + "-moved";
            if (withItsFolder) Directory.Move(data, moved);
            else File.Delete(OpenRtDatabase.PathIn(data));
            X11CloseButton.PressOn(box);

            // The log stays open, so it goes with the folder.
            string log = Path.Combine(withItsFolder ? moved : data, "Logs", "openrt.log");
            HangGuard.Until(() => game.HasExited || Find(display, XDefaultRootWindow(display), Texts.Messages.StartFailedTitle(), out _)
                || ReadOpenFile(log).Contains("first frame drawn"), "the first frame");
            Assert.That(ReadOpenFile(log), Does.Contain("first frame drawn"), "the player was kept out");
            Assert.That(new FileInfo(OpenRtDatabase.PathIn(data)), Has.Length.GreaterThan(0), "the new database is where the next start looks for it");
        });

        private static void WhileItIsShown(Action<IntPtr, UIntPtr, Process, string> then)
        {
            if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("OPENRT_TESTS_DRAW") != "1"
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
                Assert.Ignore("Needs a Linux display and OPENRT_TESTS_DRAW=1.");

            string root = Directory.CreateTempSubdirectory("openrt-start-message-").FullName;
            string data = Directory.CreateDirectory(Path.Combine(root, "data")).FullName;
            File.WriteAllText(Path.Combine(data, "openrt.db"), "scores of an earlier version");
            // A window can go between two questions about it, and Xlib ends the process for that unless told otherwise.
            ErrorHandler ignore = (_, _) => 0;
            IntPtr handlerBefore = XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(ignore));
            IntPtr display = XOpenDisplay(IntPtr.Zero);
            var start = new ProcessStartInfo("dotnet", [typeof(Game).Assembly.Location]);
            start.Environment["OPENRT_DATA_DIR"] = data;
            using var game = Process.Start(start)!;
            try
            {
                Assert.That(display, Is.Not.EqualTo(IntPtr.Zero), "no X11 display");
                UIntPtr box = default;
                string log = Path.Combine(data, "Logs", "openrt.log");
                HangGuard.Until(() => game.HasExited || Find(display, XDefaultRootWindow(display), Texts.Messages.ScoresStartAgainTitle(), out box)
                    || (File.Exists(log) && ReadOpenFile(log).Contains("first frame drawn")), "the message");
                Assert.That(box, Is.Not.EqualTo(default(UIntPtr)), "the game went on or ended without the message");

                then(display, box, game, data);
            }
            finally
            {
                // SDL shows the box from a copy of the process, which would stay after the game alone.
                if (!game.HasExited) game.Kill(entireProcessTree: true);
                game.WaitForExit();
                if (display != IntPtr.Zero) XCloseDisplay(display);
                XSetErrorHandler(handlerBefore);
                GC.KeepAlive(ignore);
                Directory.Delete(root, recursive: true);
            }
        }

        private static string ReadOpenFile(string path)
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd();
        }

        private static string? TitleOf(IntPtr display, UIntPtr window)
        {
            if (XGetWMName(display, window, out TextProperty name) == 0 || name.Value == IntPtr.Zero) return null;
            string? title = Marshal.PtrToStringUTF8(name.Value);
            XFree(name.Value);
            return title;
        }

        // A window manager puts windows into frames of its own, so this looks at every depth.
        private static bool Find(IntPtr display, UIntPtr within, string title, out UIntPtr found)
        {
            found = default;
            if (XQueryTree(display, within, out _, out _, out IntPtr children, out uint count) == 0 || children == IntPtr.Zero) return false;
            for (int i = 0; i < count && found == default; i++)
            {
                var window = (UIntPtr)(nuint)(nint)Marshal.ReadIntPtr(children, i * IntPtr.Size);
                if (TitleOf(display, window) == title) found = window;
                else Find(display, window, title, out found);
            }
            XFree(children);
            return found != default;
        }
    }
}
