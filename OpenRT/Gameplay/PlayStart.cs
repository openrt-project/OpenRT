namespace OpenRT.Gameplay
{
    /// <summary>How a play comes about, which decides how long it waits before chart time 0.</summary>
    public enum PlayStart
    {
        /// <summary>A chart chosen from song select: waits the "Initial delay".</summary>
        First,

        /// <summary>The same chart played again (quick retry, the pause menu, the results screen): waits the "Retry delay".</summary>
        Retry
    }

    public static class PlayStartDelay
    {
        /// <summary>The wall-clock lead-in in milliseconds of a play started as <paramref name="start"/>.</summary>
        public static int LeadInMs(PlayStart start, int initialDelayMs, int retryDelayMs) =>
            start == PlayStart.Retry ? retryDelayMs : initialDelayMs;
    }
}
