namespace OpenRT.Configuration
{
    public enum WindowMode
    {
        Windowed = 0,
        Borderless = 1,
        Fullscreen = 2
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
