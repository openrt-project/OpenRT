namespace OpenRT.Gameplay.Mods
{
    /// <summary>
    /// Waits for rapid Song Select speed changes (such as holding <c>-</c> or <c>=</c> or spinning the wheel)
    /// to settle before applying heavier side effects such as full-list rating re-sorts and preview music
    /// speed updates. Not thread-safe; runs on the update thread.
    /// </summary>
    public sealed class PlaybackSpeedDebouncer
    {
        /// <summary>Delay after the last speed step before firing side effects.</summary>
        public const double DefaultDelayMs = 180.0;

        private readonly double delayMs;
        private double scheduledAtMs;

        public PlaybackSpeedDebouncer(double delayMs = DefaultDelayMs)
        {
            this.delayMs = delayMs;
        }

        /// <summary>Whether a debounced speed update is waiting to fire.</summary>
        public bool IsPending { get; private set; }

        /// <summary>Starts or restarts the wait from <paramref name="nowMs"/>.</summary>
        public void Schedule(double nowMs)
        {
            scheduledAtMs = nowMs;
            IsPending = true;
        }

        /// <summary>Drops any waiting update without firing.</summary>
        public void Cancel() => IsPending = false;

        /// <summary>Returns true once when at least the configured delay has elapsed since the last schedule.</summary>
        public bool TryFire(double nowMs)
        {
            if (!IsPending) return false;
            if (nowMs - scheduledAtMs < delayMs) return false;
            IsPending = false;
            return true;
        }
    }
}
