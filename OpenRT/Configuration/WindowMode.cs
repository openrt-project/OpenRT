using OpenRT.Framework.Bindables;
using OpenRT.Storage;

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

        /// <summary>The mode of a player who has not chosen one.</summary>
        // A Mac keeps the window: the fullscreen window has not been seen on a real Mac yet.
        public static WindowMode Default(bool macOs) => macOs ? WindowMode.Windowed : WindowMode.Fullscreen;

        /// <summary>
        /// The mode the game's window opens in: the one saved in <paramref name="dataRoot"/>, or <see cref="Default"/>. It is
        /// read ahead of the other settings, before there is a window, so a fullscreen start never shows the small window.
        /// </summary>
        /// <param name="patience">Shared with the later read of all settings, so that a held file is waited for once.</param>
        public static WindowMode AtStartup(string dataRoot, bool macOs, FilePatience? patience = null)
        {
            // Binding the settings later reports whatever is wrong with the file.
            using var settings = new SettingsStore(dataRoot, _ => { }, writable: false, patience);
            SettingsMigrations.Apply(settings, macOs);
            var mode = new Bindable<WindowMode>(Default(macOs));
            settings.Bind("display.windowMode", mode);
            return Enum.IsDefined(mode.Value) ? mode.Value : Default(macOs);
        }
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
