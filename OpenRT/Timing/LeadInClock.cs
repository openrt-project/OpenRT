using System;
using System.Diagnostics;

namespace OpenRT.Timing
{
    /// <summary>
    /// The gameplay clock at the start of a map, after Rhythm Typer's "initial delay": for a fixed stretch of wall-clock
    /// time it reads negative chart time (the remaining delay scaled by the playback rate), then it starts the source
    /// and follows it. The wait is wall-clock time, so mods and rates do not change how long the player has before the
    /// first note.
    /// <para>
    /// It stays the gameplay clock for the whole play and also carries the pause: <see cref="Pause"/> freezes the remaining
    /// delay before the source has started and stops the source after, so no chart time passes in either phase.
    /// </para>
    /// </summary>
    public sealed class LeadInClock : IClock
    {
        private readonly IClock source;
        private readonly Action<double> startAt;
        private readonly Action? pauseSource;
        private readonly Action? resumeSource;
        private readonly Func<double> wallMs;
        private readonly double delayMs;
        private double startWallMs;
        private double pausedElapsedMs;

        /// <summary>Whether the source has been started (the delay passed or the intro was skipped).</summary>
        public bool Started { get; private set; }

        /// <summary>Whether <see cref="Pause"/> is in effect.</summary>
        public bool Paused { get; private set; }

        public double Rate => source.Rate;

        /// <summary>False while paused, so a clock that interpolates between source readings holds still instead of running on.</summary>
        public bool IsRunning => !Paused && (!Started || source.IsRunning);

        public double CurrentTime => Started ? source.CurrentTime : -Math.Max(0.0, delayMs - ElapsedMs) * Rate;

        private double ElapsedMs => Paused ? pausedElapsedMs : wallMs() - startWallMs;

        /// <param name="source">The track's clock, followed once the delay has passed.</param>
        /// <param name="startAt">Starts the track at the given chart time in milliseconds.</param>
        /// <param name="delayMs">The wall-clock wait before chart time 0.</param>
        /// <param name="wallMs">Wall-clock time in milliseconds; a stopwatch when null.</param>
        /// <param name="pauseSource">Stops the started source where it is; it is called only when the source has started.</param>
        /// <param name="resumeSource">Lets the source run on from where <paramref name="pauseSource"/> stopped it.</param>
        public LeadInClock(IClock source, Action<double> startAt, double delayMs, Func<double>? wallMs = null, Action? pauseSource = null, Action? resumeSource = null)
        {
            this.source = source;
            this.startAt = startAt;
            this.pauseSource = pauseSource;
            this.resumeSource = resumeSource;
            this.delayMs = Math.Max(0.0, delayMs);
            this.wallMs = wallMs ?? (() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
            startWallMs = this.wallMs();
        }

        /// <summary>Starts the source once the delay has passed; called every update frame before the time is read.</summary>
        public void Update()
        {
            if (!Paused && !Started && ElapsedMs >= delayMs) StartAt(0.0);
        }

        /// <summary>Starts (or moves) the source to <paramref name="timeMs"/> now, ending any remaining delay.</summary>
        public void StartAt(double timeMs)
        {
            startAt(timeMs);
            Started = true;
        }

        /// <summary>Freezes the clock where it is. Pausing a paused clock changes nothing.</summary>
        public void Pause()
        {
            if (Paused) return;
            pausedElapsedMs = wallMs() - startWallMs;
            Paused = true;
            if (Started) pauseSource?.Invoke();
        }

        /// <summary>Lets the clock run on from where it was frozen, with the whole remaining delay still to wait.</summary>
        public void Resume()
        {
            if (!Paused) return;
            startWallMs = wallMs() - pausedElapsedMs;
            Paused = false;
            if (Started) resumeSource?.Invoke();
        }
    }
}
