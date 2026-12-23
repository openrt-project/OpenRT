namespace OpenRT.Timing
{
    /// <summary>
    /// The rate of the frames drawn, measured over a quarter of a second at a time, so the number stays readable and does
    /// not follow single frames. Counting a frame allocates nothing.
    /// </summary>
    public sealed class FrameRateMeter
    {
        public const double UpdateEveryMs = 250.0;

        private readonly long ticksPerSecond;
        private long windowStart;
        private int frames;
        private bool started;

        public FrameRateMeter(long ticksPerSecond)
        {
            this.ticksPerSecond = ticksPerSecond;
        }

        /// <summary>Frames a second over the last full window; 60 before the first one ends.</summary>
        public double FramesPerSecond { get; private set; } = 60.0;

        /// <summary>The average time from one frame to the next over the last full window.</summary>
        public double FrameTimeMs => 1000.0 / FramesPerSecond;

        /// <summary>Counts a frame drawn at <paramref name="timestamp"/>.</summary>
        public void Frame(long timestamp)
        {
            if (!started)
            {
                started = true;
                windowStart = timestamp;
                return;
            }

            frames++;
            double elapsedMs = (timestamp - windowStart) * 1000.0 / ticksPerSecond;
            if (elapsedMs < UpdateEveryMs) return;
            FramesPerSecond = frames * 1000.0 / elapsedMs;
            frames = 0;
            windowStart = timestamp;
        }
    }
}
