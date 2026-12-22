namespace OpenRT.Input
{
    /// <summary>When the operating system's mouse cursor is shown over the window.</summary>
    public static class CursorRule
    {
        /// <summary>
        /// The cursor is hidden only while a chart is being played: the gameplay screen, not paused, with no overlay that
        /// takes the pointer (the settings, which Ctrl+O opens over a play, or the skin gallery). Every other screen, the
        /// pause menu and the results show it.
        /// </summary>
        public static bool IsVisible(ScreenState screen, bool paused, bool settingsOpen = false, bool galleryOpen = false) =>
            screen != ScreenState.Gameplay || paused || settingsOpen || galleryOpen;
    }
}
