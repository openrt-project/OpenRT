using System;

namespace OpenRT.Timing
{
    /// <summary>
    /// Converts input timestamps and the player's offsets into chart time. Offsets are set in real
    /// milliseconds and scale with the playback rate: judging (notes and typing sections) subtracts the
    /// audio offset, drawing subtracts the audio plus the visual offset.
    /// </summary>
    public static class InputTiming
    {
        /// <summary>
        /// Chart time at which an input happened, from the clock's chart time at <paramref name="frameStampMs"/>
        /// and the input's own stopwatch stamp. An input stamped after the frame (stamps from another thread)
        /// counts as happening at the frame.
        /// </summary>
        public static double EventChartTime(double clockTimeMs, double clockRate, double frameStampMs, double eventStampMs)
        {
            return clockTimeMs - Math.Max(0.0, frameStampMs - eventStampMs) * clockRate;
        }

        /// <summary>Chart milliseconds subtracted from the clock when judging.</summary>
        public static double JudgementOffset(double audioOffsetMs, double clockRate) => audioOffsetMs * clockRate;

        /// <summary>
        /// Chart milliseconds subtracted from the clock when judging a key release: the audio offset plus the release
        /// offset, which players use when they let go of holds consistently late.
        /// </summary>
        public static double ReleaseJudgementOffset(double audioOffsetMs, double releaseOffsetMs, double clockRate) => (audioOffsetMs + releaseOffsetMs) * clockRate;

        /// <summary>Chart milliseconds subtracted from the clock when drawing notes and typing boxes.</summary>
        public static double RenderOffset(double audioOffsetMs, double visualOffsetMs, double clockRate) => (audioOffsetMs + visualOffsetMs) * clockRate;

        /// <summary>Number of 100 ns ticks in one millisecond.</summary>
        public const long TicksPerMillisecond = TimeSpan.TicksPerMillisecond;

        /// <summary>Permille denominator for playback rate (1000 = 1.0x).</summary>
        public const int RatePermilleScale = 1000;

        /// <summary>Quiet period after a typing section ends before free typing may open, in real milliseconds.</summary>
        public const int FreeTypingQuietMs = 500;

        /// <summary>
        /// How far behind the clock a live play judges what is overdue, in real milliseconds. An input stamped before a frame can
        /// still be handled after it. Every input first settles what was overdue at its own time, so this changes no result,
        /// only when a miss shows.
        /// </summary>
        public const double LateInputMs = 50.0;

        /// <summary>
        /// Press, typing, and pause offset in chart ticks: <c>audioOffsetMs * ratePermille * 10</c>.
        /// </summary>
        public static long PressOffsetTicks(int audioOffsetMs, int ratePermille)
        {
            ValidateRatePermille(ratePermille);
            return checked((long)audioOffsetMs * ratePermille * 10L);
        }

        /// <summary>
        /// Total release offset in chart ticks: <c>(audioOffsetMs + releaseOffsetMs) * ratePermille * 10</c>.
        /// </summary>
        public static long ReleaseOffsetTotalTicks(int audioOffsetMs, int releaseOffsetMs, int ratePermille)
        {
            ValidateRatePermille(ratePermille);
            return checked(((long)audioOffsetMs + releaseOffsetMs) * ratePermille * 10L);
        }

        /// <summary>
        /// Free-typing quiet window in chart ticks: <c>500 * ratePermille * 10</c>.
        /// </summary>
        public static long FreeTypingQuietTicks(int ratePermille)
        {
            ValidateRatePermille(ratePermille);
            return checked((long)FreeTypingQuietMs * ratePermille * 10L);
        }

        /// <summary>Converts a positive playback rate to integer permille (non-positive or non-finite defaults to 1000).</summary>
        public static int RateToPermille(double playbackRate)
        {
            if (!(playbackRate > 0.0) || double.IsInfinity(playbackRate))
                return RatePermilleScale;
            double scaled = Math.Round(playbackRate * RatePermilleScale, MidpointRounding.AwayFromZero);
            if (scaled < 1.0) return 1;
            if (scaled > int.MaxValue)
                throw new OverflowException($"ERR_INPUT_TIMING_OVERFLOW: playback rate {playbackRate} exceeds Int32 permille range.");
            return (int)scaled;
        }

        /// <summary>Subtracts <paramref name="pressOffsetTicks"/> from <paramref name="rawTicks"/> with overflow checking.</summary>
        public static long JudgedPressTicks(long rawTicks, long pressOffsetTicks) => checked(rawTicks - pressOffsetTicks);

        /// <summary>Subtracts <paramref name="releaseOffsetTotalTicks"/> from <paramref name="rawTicks"/> with overflow checking.</summary>
        public static long JudgedReleaseTicks(long rawTicks, long releaseOffsetTotalTicks) => checked(rawTicks - releaseOffsetTotalTicks);

        /// <summary>
        /// Converts chart milliseconds to the nearest 100 ns tick (halves away from zero) with overflow checking.
        /// </summary>
        public static long MillisecondsToTicks(double milliseconds)
        {
            if (!double.IsFinite(milliseconds))
                throw new OverflowException("ERR_INPUT_TIMING_OVERFLOW: chart time must be finite.");
            const long maxWholeMs = long.MaxValue / TicksPerMillisecond;
            if (Math.Abs(milliseconds) <= maxWholeMs && milliseconds == Math.Floor(milliseconds))
                return checked((long)milliseconds * TicksPerMillisecond);
            double rounded = Math.Round(milliseconds * TicksPerMillisecond, MidpointRounding.AwayFromZero);
            if (rounded < long.MinValue || rounded >= (double)long.MaxValue)
                throw new OverflowException($"ERR_INPUT_TIMING_OVERFLOW: {milliseconds} ms exceeds Int64 tick range.");
            return (long)rounded;
        }

        /// <summary>Converts 100 ns ticks to chart milliseconds as a double.</summary>
        public static double TicksToMilliseconds(long ticks) => ticks / (double)TicksPerMillisecond;

        private static void ValidateRatePermille(int ratePermille)
        {
            if (ratePermille <= 0)
                throw new ArgumentOutOfRangeException(nameof(ratePermille), ratePermille,
                    "ERR_INPUT_TIMING_INVALID_RATE: ratePermille must be greater than 0.");
        }
    }
}
