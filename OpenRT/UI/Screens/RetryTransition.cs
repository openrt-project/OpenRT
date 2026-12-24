using System;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The timing of the screen change of "try again": the screen falls black over the old play, the play is started again in
    /// full black, and after a moment the screen gets light. The update thread drives it and the draw thread reads it, so
    /// every member takes the same lock. All times are whole milliseconds on one clock the caller keeps.
    /// </summary>
    public sealed class RetryTransition
    {
        /// <summary>From the darkness of a filled hold meter to black.</summary>
        public const int FallFromHoldMs = 110;

        /// <summary>To black where nothing is dark yet.</summary>
        public const int FallMs = 170;

        public const int BlackMs = 50;
        public const int ShortestRiseMs = 100;
        public const int LongestRiseMs = 300;

        /// <summary>How long getting light takes: as long as the retry delay, within the two limits.</summary>
        public static int RiseMsFor(int retryDelayMs) => Math.Clamp(retryDelayMs, ShortestRiseMs, LongestRiseMs);

        private readonly object sync = new();
        private RetryPhase phase;
        private float from;
        private long fallStartMs;
        private int fallMs;
        // The first frame that showed the new play, which the black moment counts from; -1 until one is drawn. A slow frame
        // after the start thereby shortens neither that moment nor the getting light.
        private long shownMs;
        private int riseMs;

        /// <summary>Starts to fall black from <paramref name="fromBlack"/>, or from how black the screen is now if that is more.</summary>
        public void Fall(long nowMs, int durationMs, float fromBlack)
        {
            lock (sync)
            {
                if (phase == RetryPhase.Falling) return;
                from = Math.Max(fromBlack, RetryLook.Of(StateLocked(nowMs)).Black);
                phase = RetryPhase.Falling;
                fallStartMs = nowMs;
                fallMs = durationMs;
            }
        }

        /// <summary>Whether the screen has fallen all the way to black, so that the play can be started again unseen.</summary>
        public bool HasFallen(long nowMs)
        {
            lock (sync) return phase == RetryPhase.Falling && nowMs - fallStartMs >= fallMs;
        }

        /// <summary>The play has been started again. With <paramref name="waiting"/> the screen stays black until <see cref="Ready"/>.</summary>
        public void Changed(int riseDurationMs, bool waiting)
        {
            lock (sync)
            {
                phase = waiting ? RetryPhase.Waiting : RetryPhase.Black;
                riseMs = riseDurationMs;
                shownMs = -1;
            }
        }

        /// <summary>What the new play waited for is there.</summary>
        public void Ready()
        {
            lock (sync)
            {
                if (phase == RetryPhase.Waiting) phase = RetryPhase.Black;
            }
        }

        public void Clear()
        {
            lock (sync) phase = RetryPhase.None;
            Cleared?.Invoke();
        }

        /// <summary>Told when the black has been taken off by <see cref="Clear"/>; for tests.</summary>
        internal Action? Cleared { get; set; }

        /// <summary>The state at <paramref name="nowMs"/>, for a frame that is not finished yet (draw thread).</summary>
        public RetryState Peek(long nowMs)
        {
            lock (sync) return StateLocked(nowMs);
        }

        /// <summary>The state a frame being drawn at <paramref name="nowMs"/> shows (draw thread).</summary>
        public RetryState Frame(long nowMs)
        {
            lock (sync)
            {
                if (phase == RetryPhase.Black && shownMs < 0) shownMs = nowMs;
                var state = StateLocked(nowMs);
                if (state.Phase == RetryPhase.None) phase = RetryPhase.None;
                return state;
            }
        }

        private RetryState StateLocked(long nowMs)
        {
            switch (phase)
            {
                case RetryPhase.Falling:
                    return new(RetryPhase.Falling, Math.Clamp((nowMs - fallStartMs) / (float)fallMs, 0f, 1f), from);
                case RetryPhase.Waiting:
                    return new(RetryPhase.Waiting, 0f);
                case RetryPhase.Black:
                    long rising = shownMs < 0 ? -1 : nowMs - shownMs - BlackMs;
                    if (rising <= 0) return new(RetryPhase.Black, 0f);
                    return rising >= riseMs ? default : new(RetryPhase.Rising, rising / (float)riseMs);
                default:
                    return default;
            }
        }
    }
}
