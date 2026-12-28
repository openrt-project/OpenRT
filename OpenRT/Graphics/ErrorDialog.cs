using System;
using System.Runtime.InteropServices;
using Veldrid.Sdl2;

namespace OpenRT.Graphics
{
    /// <summary>
    /// The system's own message box, for what a start has to say before the game can draw a message itself.
    /// </summary>
    internal static class ErrorDialog
    {
        // SDL_MESSAGEBOX_ERROR and SDL_MESSAGEBOX_INFORMATION.
        private const uint Error = 0x10, Information = 0x40;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ShowSimpleMessageBox(
            uint flags,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string message,
            IntPtr window);

        /// <summary>
        /// Shows the message over <paramref name="window"/> and waits until the player closes it. A system on which SDL
        /// cannot show one gets a line in the log only.
        /// </summary>
        public static void Show(IntPtr window, string title, string message) => Show(Error, window, title, message);

        /// <summary>The same for what is no failure of this start. <paramref name="window"/> is zero where none is open.</summary>
        public static void ShowNote(IntPtr window, string title, string message) => Show(Information, window, title, message);

        private static void Show(uint kind, IntPtr window, string title, string message)
        {
            try
            {
                // Sdl2Native.LoadFunction answers null for a function SDL lacks.
                var show = Sdl2Native.LoadFunction<ShowSimpleMessageBox>("SDL_ShowSimpleMessageBox");
                if (show == null || show(kind, title, message, window) != 0)
                    Console.WriteLine($"[WARN] ERR_ERROR_DIALOG_NOT_SHOWN: {title}: {message}");
            }
            catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_ERROR_DIALOG_NOT_SHOWN: {title}: {ex.Message}");
            }
        }
    }
}
