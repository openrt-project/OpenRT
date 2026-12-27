using System;
using System.Runtime.InteropServices;
using Veldrid.Sdl2;

namespace OpenRT.Graphics
{
    /// <summary>A rectangle in desktop coordinates, laid out as SDL's.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct DesktopRect(int X, int Y, int Width, int Height);

    /// <summary>How much the title bar and the frame add to each side of a window.</summary>
    public readonly record struct WindowFrame(int Top, int Left, int Bottom, int Right);

    /// <summary>
    /// What the game asks of the desktop for its window beyond what Veldrid offers. Call it on the thread that owns the
    /// window.
    /// </summary>
    public static class DesktopWindow
    {
        /// <summary>The size of the game in a window.</summary>
        public const int Width = 1280, Height = 720;

        // Taken where the window system cannot say how tall its title bar is, or says so only later.
        private const int AssumedTitleBar = 32;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ChangeWindow(IntPtr window);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FlashWindow(IntPtr window, int operation);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetDisplayUsableBounds(int displayIndex, out DesktopRect bounds);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetWindowBordersSize(IntPtr window, out int top, out int left, out int bottom, out int right);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetWindowSize(IntPtr window, int width, int height);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetWindowPosition(IntPtr window, int x, int y);

        /// <summary>
        /// Where a window of the game's size goes on a screen whose free area (without the taskbar) is
        /// <paramref name="usable"/>: in the middle, with its title bar and frame inside. A screen too small for that gets a
        /// window as large as fits.
        /// </summary>
        public static DesktopRect WindowedArea(DesktopRect usable, WindowFrame frame)
        {
            int roomWidth = usable.Width - frame.Left - frame.Right;
            int roomHeight = usable.Height - frame.Top - frame.Bottom;
            int width = Math.Min(Width, roomWidth);
            int height = Math.Min(Height, roomHeight);
            return new DesktopRect(usable.X + frame.Left + (roomWidth - width) / 2, usable.Y + frame.Top + (roomHeight - height) / 2, width, height);
        }

        /// <summary>Lets other windows come in front of a fullscreen game. Call it before the window is created.</summary>
        // SDL 2.0.8, which Veldrid.SDL2 brings to 64-bit Windows, otherwise minimizes a fullscreen window when it loses the
        // focus, borderless fullscreen included, and keeps it above other windows, such as a folder dialog. A variable of the
        // same name in the environment wins over either hint.
        public static void ShareTheScreen()
        {
            var set = Load<SetHint>("SDL_SetHint");
            set("SDL_VIDEO_MINIMIZE_ON_FOCUS_LOSS", "0");
            set("SDL_ALLOW_TOPMOST", "0");
        }

        /// <summary>Takes a maximized window out of that state; any other window is left as it is.</summary>
        public static void Unmaximize(IntPtr window)
        {
            if ((Sdl2Native.SDL_GetWindowFlags(window) & SDL_WindowFlags.Maximized) != 0) Load<ChangeWindow>("SDL_RestoreWindow")(window);
        }

        /// <summary>
        /// Gives a window that has left fullscreen the game's size, fully on <paramref name="screen"/> (an SDL display index).
        /// </summary>
        public static void PlaceWindowed(IntPtr window, int screen)
        {
            var resize = Load<SetWindowSize>("SDL_SetWindowSize");
            if (Load<GetDisplayUsableBounds>("SDL_GetDisplayUsableBounds")(screen, out DesktopRect usable) != 0)
            {
                Console.WriteLine($"[WARN] ERR_WINDOW_SCREEN_UNKNOWN: no bounds for screen {screen}; the window keeps its place");
                resize(window, Width, Height);
                return;
            }
            bool known = Load<GetWindowBordersSize>("SDL_GetWindowBordersSize")(window, out int top, out int left, out int bottom, out int right) == 0 && top > 0;
            DesktopRect area = WindowedArea(usable, known ? new WindowFrame(top, left, bottom, right) : new WindowFrame(AssumedTitleBar, 0, 0, 0));
            resize(window, area.Width, area.Height);
            Load<SetWindowPosition>("SDL_SetWindowPosition")(window, area.X, area.Y);
        }

        /// <summary>
        /// Shows <paramref name="window"/> to the player: out of the taskbar and in front of other windows. A desktop that does not
        /// let a program take the focus, as is usual on Wayland, marks the window as wanting attention instead.
        /// </summary>
        public static void BringToFront(Sdl2Window window)
        {
            // SDL_FLASH_UNTIL_FOCUSED.
            const int UntilFocused = 2;

            IntPtr handle = window.SdlWindowHandle;
            if ((Sdl2Native.SDL_GetWindowFlags(handle) & SDL_WindowFlags.Minimized) != 0) Load<ChangeWindow>("SDL_RestoreWindow")(handle);
            Load<ChangeWindow>("SDL_RaiseWindow")(handle);
            if (OperatingSystem.IsWindows())
            {
                // Raising alone need not move the keyboard there. A refusal makes Windows flash the button in the taskbar by itself.
                SetForegroundWindow(window.Handle);
                return;
            }
            // Whether the desktop agreed shows only later. SDL takes the mark back when the focus arrives, and only SDL from 2.0.16
            // on can set it.
            if ((Sdl2Native.SDL_GetWindowFlags(handle) & SDL_WindowFlags.InputFocus) == 0)
                Sdl2Native.LoadFunction<FlashWindow>("SDL_FlashWindow")?.Invoke(handle, UntilFocused);
        }

        /// <summary>
        /// Leaves <paramref name="window"/> open when it is asked to close, and calls <paramref name="asked"/> for the player's
        /// request or <paramref name="told"/> for the system's instead, on the thread that reads the window's events: a window
        /// destroyed while a frame is drawn into it can leave the graphics driver waiting for ever. <see cref="Destroy"/> takes
        /// it once drawing and the graphics device are done. The returned action stops listening for both.
        /// </summary>
        public static Action KeepOpenWhenAskedToClose(Sdl2Window window, Action asked, Action told)
        {
            // Veldrid would also hand the window some quit requests, by a window number SDL does not fill in for them. So its
            // handler only keeps the window open, and the events themselves say what is asked.
            window.SetCloseRequestedHandler(() => true);
            var requests = new CloseRequests();
            SDLEventHandler listen = (ref SDL_Event e) =>
            {
                switch (requests.Of(ref e))
                {
                    case CloseRequest.Player:
                        asked();
                        break;
                    case CloseRequest.System:
                        told();
                        break;
                }
            };
            Sdl2Events.Subscribe(listen);
            return () => Sdl2Events.Unsubscribe(listen);
        }

        /// <summary>Destroys <paramref name="window"/>. Nothing happens for one that is gone or was never made.</summary>
        public static void Destroy(Sdl2Window? window)
        {
            if (window is not { Exists: true }) return;
            window.SetCloseRequestedHandler(null);
            window.Close();
        }

        // Sdl2Native.LoadFunction answers null for a function SDL lacks, whatever its documentation says.
        private static T Load<T>(string name) where T : Delegate =>
            Sdl2Native.LoadFunction<T>(name) ?? throw new InvalidOperationException($"SDL has no function {name}");
    }
}
