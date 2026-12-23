using System;
using System.Runtime.InteropServices;
using Veldrid.Sdl2;

namespace OpenRT.Threading
{
    /// <summary>
    /// The refresh rate of the screen a window is on, asked from the window system. Call it on the thread that owns the
    /// window.
    /// </summary>
    internal static class ScreenRefresh
    {
        // SDL_DisplayMode of SDL 2.
        [StructLayout(LayoutKind.Sequential)]
        private struct DisplayMode
        {
            public uint Format;
            public int Width;
            public int Height;
            public int RefreshRate;
            public IntPtr DriverData;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetWindowDisplayIndex(IntPtr window);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetCurrentDisplayMode(int displayIndex, out DisplayMode mode);

        private static readonly GetWindowDisplayIndex DisplayIndexOf = Sdl2Native.LoadFunction<GetWindowDisplayIndex>("SDL_GetWindowDisplayIndex");
        private static readonly GetCurrentDisplayMode CurrentModeOf = Sdl2Native.LoadFunction<GetCurrentDisplayMode>("SDL_GetCurrentDisplayMode");

        /// <summary>The refresh rate in Hz of the screen <paramref name="window"/> is on; 0 or 1 when the system does not know it.</summary>
        public static double Of(Sdl2Window window) =>
            OperatingSystem.IsWindows() ? WindowsScreenRefresh.Of(window.Handle) : RateFromSdl(window.SdlWindowHandle);

        /// <summary>The SDL display index of the screen <paramref name="window"/> is on; below 0 when the system does not know it.</summary>
        public static int ScreenOf(IntPtr window) => DisplayIndexOf(window);

        private static double RateFromSdl(IntPtr window)
        {
            int display = DisplayIndexOf(window);
            if (display < 0) return 0.0;
            return CurrentModeOf(display, out var mode) == 0 ? mode.RefreshRate : 0.0;
        }
    }
}
