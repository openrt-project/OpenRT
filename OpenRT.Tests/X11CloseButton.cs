using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Veldrid.Sdl2;

namespace OpenRT.Tests
{
    /// <summary>Presses the close button of a window as a window manager on X11 does: with a WM_DELETE_WINDOW message.</summary>
    internal static class X11CloseButton
    {
        private const string X11 = "libX11.so.6";
        private const int ClientMessage = 33;

        [DllImport(X11)]
        private static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport(X11)]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport(X11)]
        private static extern UIntPtr XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int onlyIfExists);

        [DllImport(X11)]
        private static extern int XSendEvent(IntPtr display, UIntPtr window, int propagate, IntPtr mask, ref Message message);

        // An XClientMessageEvent, as long as the XEvent it is sent as.
        [StructLayout(LayoutKind.Sequential, Size = 24 * 8)]
        private struct Message
        {
            public int Type;
            public UIntPtr Serial;
            public int SendEvent;
            public IntPtr Display;
            public UIntPtr Window;
            public UIntPtr MessageType;
            public int Format;
            public UIntPtr Protocol;
            public UIntPtr Time;
        }

        // SDL_SysWMinfo: the version it is asked for, the window system, and then the display and the window of X11.
        [StructLayout(LayoutKind.Sequential, Size = 128)]
        private struct WindowInfo
        {
            public byte Major, Minor, Patch;
            public int System;
            public IntPtr Display;
            public UIntPtr Window;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetWindowInfo(IntPtr window, ref WindowInfo info);

        public static void Press(IntPtr sdlWindow)
        {
            var info = new WindowInfo { Major = 2 };
            Assert.That(Sdl2Native.LoadFunction<GetWindowInfo>("SDL_GetWindowWMInfo")(sdlWindow, ref info), Is.EqualTo(1), "SDL names no window");
            const int x11 = 2;
            Assert.That(info.System, Is.EqualTo(x11), "the window is not one of X11");
            PressOn(info.Window);
        }

        /// <summary>The same for a window known by its X11 number, which may belong to another process.</summary>
        public static void PressOn(UIntPtr window)
        {
            IntPtr display = XOpenDisplay(IntPtr.Zero);
            Assert.That(display, Is.Not.EqualTo(IntPtr.Zero), "no X11 display");
            try
            {
                var message = new Message
                {
                    Type = ClientMessage, Window = window, MessageType = XInternAtom(display, "WM_PROTOCOLS", 0),
                    Format = 32, Protocol = XInternAtom(display, "WM_DELETE_WINDOW", 0)
                };
                Assert.That(XSendEvent(display, window, 0, IntPtr.Zero, ref message), Is.Not.EqualTo(0));
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
    }
}
