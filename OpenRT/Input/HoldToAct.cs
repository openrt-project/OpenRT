using System;

namespace OpenRT.Input
{
    /// <summary>What a key held through a play asks for once the hold time has passed.</summary>
    public enum HoldAction
    {
        /// <summary>Esc: opens the pause menu.</summary>
        Pause,

        /// <summary>The ` key: plays the chart again, once the screen has gone black.</summary>
        Retry
    }

    /// <summary>
    /// The hold-to-act meters of a play. Esc and the ` key each fill a meter while held and act only once it is full, so a
    /// stray tap does nothing; letting go early drains the meter over <see cref="DrainMs"/> (a full meter takes the whole
    /// time, a half one half of it). All times are whole milliseconds on one clock the caller keeps (the wall clock: the
    /// chart clock stops while paused and runs below zero in the lead-in). A hold time of 0 acts on the press.
    /// <para>
    /// The update thread presses, releases and ticks; the draw thread reads <see cref="Strongest"/>, so every member takes
    /// the same lock.
    /// </para>
    /// </summary>
    public sealed class HoldToAct
    {
        /// <summary>How long a full meter takes to empty after an early release.</summary>
        public const int DrainMs = 200;

        private enum Phase
        {
            Idle,
            Filling,
            Draining
        }

        private struct Meter
        {
            public Phase Phase;
            public int HoldMs;

            /// <summary>Filling: the time the fill began, moved back when a press resumes a draining meter. Draining: when the release happened.</summary>
            public long Anchor;

            /// <summary>Draining: how much of the hold time was filled at the release.</summary>
            public long FilledAtRelease;
        }

        private readonly object sync = new();
        private readonly Meter[] meters = new Meter[Enum.GetValues<HoldAction>().Length];

        /// <summary>
        /// A key press for <paramref name="action"/>. An auto-repeat never starts, restarts or extends a hold, and neither
        /// does a press of a key already held. A press while the meter drains continues from where it has drained to.
        /// Returns true when the press itself acts (a hold time of 0); every meter is then cleared.
        /// </summary>
        public bool Press(HoldAction action, bool repeat, long nowMs, int holdMs)
        {
            if (repeat) return false;
            lock (sync)
            {
                ref var meter = ref meters[(int)action];
                if (meter.Phase == Phase.Filling) return false;
                if (holdMs <= 0)
                {
                    ResetLocked();
                    return true;
                }

                long filled = meter.Phase == Phase.Draining ? FilledLocked(meter, nowMs) : 0;
                meter.Phase = Phase.Filling;
                meter.HoldMs = holdMs;
                meter.Anchor = nowMs - Math.Min(filled, holdMs);
                return false;
            }
        }

        /// <summary>
        /// The key for <paramref name="action"/> came up. A meter that had already filled when the key went up acts (the
        /// release caught it between two ticks) and the result is true; otherwise the meter starts to drain.
        /// </summary>
        public bool Release(HoldAction action, long nowMs)
        {
            lock (sync)
            {
                ref var meter = ref meters[(int)action];
                if (meter.Phase != Phase.Filling) return false;
                long filled = nowMs - meter.Anchor;
                if (filled >= meter.HoldMs)
                {
                    ResetLocked();
                    return true;
                }
                meter.Phase = Phase.Draining;
                meter.Anchor = nowMs;
                meter.FilledAtRelease = Math.Max(0, filled);
                return false;
            }
        }

        /// <summary>Lets every filling meter drain, as when the window loses focus and the key-up events never come.</summary>
        public void ReleaseAll(long nowMs)
        {
            foreach (var action in Enum.GetValues<HoldAction>()) Release(action, nowMs);
        }

        /// <summary>
        /// The action whose meter has filled by <paramref name="nowMs"/>, or null. The meters are cleared when one acts, so
        /// an action fires once and the other key's hold is dropped.
        /// </summary>
        public HoldAction? Tick(long nowMs)
        {
            lock (sync)
            {
                foreach (var action in Enum.GetValues<HoldAction>())
                {
                    var meter = meters[(int)action];
                    if (meter.Phase != Phase.Filling || nowMs - meter.Anchor < meter.HoldMs) continue;
                    ResetLocked();
                    return action;
                }
                return null;
            }
        }

        /// <summary>Empties every meter at once, for a play that starts or ends.</summary>
        public void Reset()
        {
            lock (sync) ResetLocked();
        }

        /// <summary>The fill of <paramref name="action"/>'s meter from 0 to 1.</summary>
        public float Progress(HoldAction action, long nowMs)
        {
            lock (sync) return ProgressLocked(meters[(int)action], nowMs);
        }

        /// <summary>The meter that is fullest now and how full it is; null when every meter is empty.</summary>
        public (HoldAction Action, float Progress)? Strongest(long nowMs)
        {
            lock (sync)
            {
                (HoldAction, float)? best = null;
                foreach (var action in Enum.GetValues<HoldAction>())
                {
                    float progress = ProgressLocked(meters[(int)action], nowMs);
                    if (progress > 0f && (best is null || progress > best.Value.Item2)) best = (action, progress);
                }
                return best;
            }
        }

        private void ResetLocked()
        {
            for (int i = 0; i < meters.Length; i++) meters[i] = default;
        }

        private static long FilledLocked(Meter meter, long nowMs)
        {
            switch (meter.Phase)
            {
                case Phase.Filling:
                    return Math.Clamp(nowMs - meter.Anchor, 0, meter.HoldMs);
                case Phase.Draining:
                    // Draining at the same pace a full meter would: HoldMs of fill per DrainMs.
                    long drained = Math.Max(0, nowMs - meter.Anchor) * meter.HoldMs / DrainMs;
                    return Math.Max(0, meter.FilledAtRelease - drained);
                default:
                    return 0;
            }
        }

        private static float ProgressLocked(Meter meter, long nowMs) =>
            meter.Phase == Phase.Idle ? 0f : (float)FilledLocked(meter, nowMs) / meter.HoldMs;
    }
}
