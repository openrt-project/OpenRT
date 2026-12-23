namespace OpenRT.Configuration
{
    /// <summary>
    /// How the game's window is shown. The numbers are those a settings file may hold; 1 was a second name for the
    /// fullscreen window and is read as <see cref="Fullscreen"/> (<see cref="SettingsMigrations"/>).
    /// </summary>
    public enum WindowMode
    {
        Windowed = 0,
        Fullscreen = 2
    }

    public static class WindowModes
    {
        /// <summary>The mode F11 and Alt+Enter change to from <paramref name="mode"/>.</summary>
        public static WindowMode Other(WindowMode mode) => mode == WindowMode.Windowed ? WindowMode.Fullscreen : WindowMode.Windowed;
    }

    /// <summary>
    /// How many frames are drawn: in step with the screen, up to a multiple of its refresh rate without vertical sync, or
    /// as many as the computer can draw.
    /// </summary>
    public enum FrameLimit
    {
        VSync = 0,
        Refresh2x = 1,
        Refresh4x = 2,
        Refresh8x = 3,
        Unlimited = 4
    }
}
