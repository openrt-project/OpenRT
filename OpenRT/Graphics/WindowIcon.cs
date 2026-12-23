using System.Runtime.InteropServices;
using Veldrid.Sdl2;

namespace OpenRT.Graphics
{
    /// <summary>
    /// The name and picture the desktop knows the game's window by, in its taskbar and window switcher. Neither one is needed
    /// to play: a failure is logged and the window keeps what the desktop gives it.
    /// </summary>
    public static class WindowIcon
    {
        /// <summary>
        /// The Wayland app id and X11 window class of the window. A Linux desktop takes the icon of the window from the
        /// <c>.desktop</c> file of this name.
        /// </summary>
        public const string AppId = "openrt";

        /// <summary>
        /// The picture the window is given. SDL 2 takes one size, so it is the largest of the usual ones, which the desktop
        /// scales down.
        /// </summary>
        public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Resources", "Icons", "hicolor", "256x256", "apps", "openrt.png");

        /// <summary>
        /// Opens the window with its name and picture: the name is set before <paramref name="createHidden"/>, because SDL reads
        /// it when it makes the window, and <paramref name="show"/> runs after <paramref name="setPicture"/>, so the desktop
        /// does not see the window without them. Call it before anything else loads SDL.
        /// </summary>
        public static void Open(Action createHidden, Action setPicture, Action show)
        {
            SetAppId();
            createHidden();
            setPicture();
            show();
        }

        /// <summary>Gives the SDL 2 window at <paramref name="window"/> the game's picture, where the program file does not already.</summary>
        public static void Set(IntPtr window)
        {
            if (ProgramFileHasIcon(Environment.ProcessPath, OperatingSystem.IsWindows())) return;
            TrySet(DefaultPath, image => GiveToSdl(window, image), Console.WriteLine);
        }

        /// <summary>
        /// Whether the window already has an icon from the program file at <paramref name="processPath"/>. On Windows, SDL 2 gives
        /// a window the icons of its program file, drawn for each size, and <c>SDL_SetWindowIcon</c> would replace them by one
        /// scaled picture. Only the game's own program carries them, not the <c>dotnet</c> host.
        /// </summary>
        public static bool ProgramFileHasIcon(string? processPath, bool windows) =>
            windows && string.Equals(Path.GetFileNameWithoutExtension(processPath), typeof(WindowIcon).Assembly.GetName().Name, StringComparison.OrdinalIgnoreCase);

        /// <summary>Reads the picture at <paramref name="path"/> and hands it to <paramref name="give"/>.</summary>
        /// <returns><see langword="false"/> when the picture could not be read or handed over, which <paramref name="log"/> is told.</returns>
        public static bool TrySet(string path, Action<RgbaImage> give, Action<string> log)
        {
            try
            {
                ImageReadStatus status = ImageDecoding.DecodeFile(path, out RgbaImage? image);
                if (status != ImageReadStatus.Ok || image == null)
                {
                    log($"[WARN] ERR_WINDOW_ICON_UNREADABLE: {path}: {status}");
                    return false;
                }
                give(image);
                return true;
            }
            // A missing file is an IOException, a missing image library a DllNotFoundException, and a function SDL lacks an
            // InvalidOperationException (Load).
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or InvalidOperationException)
            {
                log($"[WARN] ERR_WINDOW_ICON_NOT_SET: {path}: {ex.Message}");
                return false;
            }
        }

        // SDL 2 reads the first variable for a Wayland window and the second for an X11 one, and sdl2-compat turns either into
        // the app id of SDL 3. They are set through libc because Environment.SetEnvironmentVariable changes only the copy that
        // .NET keeps, which native code never reads. A value the player set stays.
        private static void SetAppId()
        {
            if (!OperatingSystem.IsLinux()) return;
            foreach (string name in new[] { "SDL_VIDEO_WAYLAND_WMCLASS", "SDL_VIDEO_X11_WMCLASS" })
            {
                if (SetNativeVariable(name, AppId, overwrite: 0) != 0)
                    Console.WriteLine($"[WARN] ERR_WINDOW_APP_ID_NOT_SET: {name}: error {Marshal.GetLastPInvokeError()}");
            }
        }

        [DllImport("libc", EntryPoint = "setenv", SetLastError = true)]
        private static extern int SetNativeVariable(string name, string value, int overwrite);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CreateSurfaceFrom(IntPtr pixels, int width, int height, int depth, int pitch, uint redMask, uint greenMask, uint blueMask, uint alphaMask);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetIconOfWindow(IntPtr window, IntPtr surface);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FreeSurface(IntPtr surface);

        // Sdl2Native.LoadFunction answers null for a function SDL lacks, whatever its documentation says.
        private static T Load<T>(string name) where T : Delegate =>
            Sdl2Native.LoadFunction<T>(name) ?? throw new InvalidOperationException($"SDL has no function {name}");

        // The surface borrows the pixels instead of copying them, so they stay pinned until it is freed. SDL keeps its own copy
        // of the icon, so neither has to outlive the call.
        private static unsafe void GiveToSdl(IntPtr window, RgbaImage image)
        {
            var create = Load<CreateSurfaceFrom>("SDL_CreateRGBSurfaceFrom");
            var setIcon = Load<SetIconOfWindow>("SDL_SetWindowIcon");
            var free = Load<FreeSurface>("SDL_FreeSurface");
            fixed (RgbaPixel* pixels = image.Pixels)
            {
                // The masks name the bytes of an RgbaPixel as a little-endian machine reads them.
                IntPtr surface = create((IntPtr)pixels, image.Width, image.Height, 32, image.Width * sizeof(RgbaPixel),
                    0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000);
                if (surface == IntPtr.Zero) throw new InvalidOperationException("SDL_CreateRGBSurfaceFrom returned no surface");
                try
                {
                    setIcon(window, surface);
                }
                finally
                {
                    free(surface);
                }
            }
        }
    }
}
