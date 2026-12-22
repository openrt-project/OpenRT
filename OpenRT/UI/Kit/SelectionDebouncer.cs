namespace OpenRT.UI.Kit
{
    /// <summary>
    /// Waits for a selection to stop changing before the expensive work for it starts (unpacking and decoding its audio,
    /// its large background, its colours). Each change restarts the wait; while a navigation key is held, so that
    /// the selection moves on every repeat, the wait is doubled, because the next change is certain to come. Not thread-safe.
    /// </summary>
    public sealed class SelectionDebouncer
    {
        /// <summary>The wait after the last change.</summary>
        public const double DefaultDelayMs = 150.0;

        /// <summary>A key repeat this recent counts as the key still being held.</summary>
        public const double RepeatWindowMs = 200.0;

        private readonly double delayMs;
        private double changedAtMs;
        private double repeatedAtMs = double.NegativeInfinity;

        public SelectionDebouncer(double delayMs = DefaultDelayMs)
        {
            this.delayMs = delayMs;
        }

        /// <summary>Whether a change is waiting out its delay.</summary>
        public bool IsPending { get; private set; }

        /// <summary>The selection changed: the wait starts over.</summary>
        public void Changed(double nowMs)
        {
            changedAtMs = nowMs;
            IsPending = true;
        }

        /// <summary>A navigation key repeated: it is still held.</summary>
        public void KeyRepeated(double nowMs) => repeatedAtMs = nowMs;

        /// <summary>Drops the waiting change (the work is no longer wanted).</summary>
        public void Cancel() => IsPending = false;

        /// <summary>True once, when the selection has stayed put for the delay; the change is then no longer pending.</summary>
        public bool TryFire(double nowMs)
        {
            if (!IsPending) return false;
            double wait = nowMs - repeatedAtMs <= RepeatWindowMs ? delayMs * 2.0 : delayMs;
            if (nowMs - changedAtMs < wait) return false;
            IsPending = false;
            return true;
        }
    }
}
