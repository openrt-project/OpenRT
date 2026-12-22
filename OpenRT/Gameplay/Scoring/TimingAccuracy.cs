using System;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Continuous millisecond accuracy curve for OpenRT ruleset 0, version 1 (see <c>docs/formats/ortr.md</c>).
    /// Maps hit timing error in real milliseconds to points in <c>[-5.5, +2.0]</c> scaled by the active Perfect window.
    /// </summary>
    public static class TimingAccuracy
    {
        public const double MaxPointsPerJudgment = 2.0;
        public const double MissPoints = -5.5;
        public const double RidicMs = 5.0;
        public const double ZeroMs = 65.0;
        public const double DevMs = 22.7;
        public const double JudgePow = 0.75;
        public const double J4PerfectMs = 45.0;
        public const double J4BadMs = 180.0;
        public const double MinTimingScale = 0.05;
        public const double MaxTimingScale = 1_000_000.0;
        public const long MaxAccuracyE5 = 10_000_000L;

        // 45.0 ms * 10,000 ticks/ms / 1,000 permille = 450.0 ticks per permille unit.
        private const double J4PerfectTicksPerPermille = 450.0;

        /// <summary>
        /// Derives the timing scale from the active tick windows and playback rate permille, floored at <see cref="MinTimingScale"/>.
        /// For Judge 4 through Judge 9 this matches <see cref="JudgeLevels.ScaleOf"/>; for OD windows it equals <c>realPerfectMs / 45.0</c>.
        /// </summary>
        public static double ScaleOf(TickJudgeWindows windows, int ratePermille)
        {
            windows.Validate();
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_TIMING_ACCURACY_INVALID_RATE: ratePermille must be greater than 0.");
            }

            double scale = windows.Perfect / (J4PerfectTicksPerPermille * ratePermille);
            return double.IsFinite(scale) ? Math.Clamp(scale, MinTimingScale, MaxTimingScale) : MinTimingScale;
        }

        /// <summary>
        /// Accuracy points earned by a note hit with non-negative real-millisecond error <paramref name="realAbsMs"/>
        /// at <paramref name="timingScale"/>. Non-finite or negative errors earn <see cref="MissPoints"/>.
        /// </summary>
        public static double HitPoints(double realAbsMs, double timingScale)
        {
            if (!double.IsFinite(realAbsMs) || realAbsMs < 0.0 || !double.IsFinite(timingScale))
                return MissPoints;

            double ts = Math.Clamp(timingScale, MinTimingScale, MaxTimingScale);
            if (realAbsMs <= RidicMs * ts)
                return MaxPointsPerJudgment;

            double scalePow = Math.Pow(ts, JudgePow);
            double zero = ZeroMs * scalePow;
            double dev = DevMs * scalePow;
            double maxBad = Math.Max(zero + 1.0, J4BadMs * ts);

            if (realAbsMs <= zero)
                return MaxPointsPerJudgment * Erf((zero - realAbsMs) / dev);
            if (realAbsMs <= maxBad)
                return ((realAbsMs - zero) / (maxBad - zero)) * MissPoints;
            return MissPoints;
        }

        /// <summary>
        /// Gaussian error function approximation (Abramowitz and Stegun formula 7.1.26, maximum absolute error 1.5e-7)
        /// evaluated in IEEE-754 binary64 so re-judging is deterministic across runtimes without platform libm variance.
        /// </summary>
        public static double Erf(double x)
        {
            if (double.IsNaN(x)) return double.NaN;
            if (x == 0.0) return 0.0;
            if (double.IsPositiveInfinity(x)) return 1.0;
            if (double.IsNegativeInfinity(x)) return -1.0;

            double sign = x < 0.0 ? -1.0 : 1.0;
            double ax = Math.Abs(x);
            double t = 1.0 / (1.0 + 0.3275911 * ax);
            double poly = (((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t);
            double y = 1.0 - poly * Math.Exp(-ax * ax);
            return sign * y;
        }

        /// <summary>
        /// Accuracy points earned by a note hit with signed chart-tick error <paramref name="errorTicks"/>
        /// at <paramref name="ratePermille"/> and <paramref name="timingScale"/>.
        /// </summary>
        public static double HitPointsFromTicks(long errorTicks, int ratePermille, double timingScale)
        {
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_TIMING_ACCURACY_INVALID_RATE: ratePermille must be greater than 0.");
            }

            double absTicks = errorTicks == long.MinValue ? (double)long.MaxValue + 1.0 : Math.Abs((double)errorTicks);
            return HitPoints(absTicks / (10.0 * ratePermille), timingScale);
        }

        /// <summary>Fixed accuracy points earned by a typing-section judgment.</summary>
        public static double TypingPoints(HitResult result) => result switch
        {
            HitResult.Marvelous => MaxPointsPerJudgment,
            HitResult.Good => 1.0,
            HitResult.Bad => 0.0,
            HitResult.Miss => MissPoints,
            _ => 0.0
        };

        /// <summary>
        /// Converts accumulated <paramref name="earnedPoints"/> across <paramref name="judgedCount"/> judgments
        /// into a percentage clamped to <c>[0.0, 100.0]</c>, or <c>100.0</c> when <paramref name="judgedCount"/> is non-positive.
        /// </summary>
        public static double PercentFromPoints(double earnedPoints, long judgedCount)
        {
            if (judgedCount <= 0) return 100.0;
            if (!double.IsFinite(earnedPoints)) return 0.0;
            return Math.Clamp((earnedPoints / (MaxPointsPerJudgment * judgedCount)) * 100.0, 0.0, 100.0);
        }

        /// <summary>
        /// Converts accumulated <paramref name="earnedPoints"/> across <paramref name="judgedCount"/> judgments
        /// into integer hundred-thousandths of a percent (<c>10,000,000 = 100%</c>), rounding half-ties up.
        /// </summary>
        public static long AccuracyE5FromPoints(double earnedPoints, long judgedCount)
        {
            if (judgedCount <= 0) return MaxAccuracyE5;
            double pct = PercentFromPoints(earnedPoints, judgedCount);
            return Math.Clamp((long)Math.Floor(pct * 100_000.0 + 0.5), 0L, MaxAccuracyE5);
        }
    }
}
