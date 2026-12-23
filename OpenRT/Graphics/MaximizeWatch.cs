using OpenRT.Configuration;

namespace OpenRT.Graphics
{
    /// <summary>
    /// Tells when the player has just maximized the game's window, which the game answers with fullscreen: by the title bar's
    /// button, a double click, or a drag to the top of the screen. The window system only says what the window is now, so a
    /// window that is still maximized must be seen apart from one that has just become so.
    /// </summary>
    public sealed class MaximizeWatch
    {
        /// <summary>How long the window has to have been a plain window for a maximize to be the player's.</summary>
        public const double SettleMs = 500.0;

        // When the window was first seen as a plain window after it was last maximized or fullscreen.
        private double? plainSinceMs;

        /// <summary>
        /// Takes the window's state as read at <paramref name="nowMs"/>, on any clock that only goes forward; true once for
        /// each time the player maximizes it.
        /// </summary>
        public bool JustMaximized(WindowMode mode, bool maximized, bool minimized, double nowMs)
        {
            // A minimized window comes back as what it was, so what is read meanwhile says nothing.
            if (minimized) return false;
            if (mode != WindowMode.Windowed)
            {
                plainSinceMs = null;
                return false;
            }
            if (!maximized)
            {
                plainSinceMs ??= nowMs;
                return false;
            }
            // A window system reports late: a window can read as plain for a moment after leaving fullscreen, or as it opens,
            // and then as maximized. Neither may send the game to fullscreen.
            bool just = plainSinceMs is { } since && nowMs - since >= SettleMs;
            plainSinceMs = null;
            return just;
        }
    }
}
