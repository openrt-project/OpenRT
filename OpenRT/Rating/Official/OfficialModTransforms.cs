using System;

namespace OpenRT.Rating.Official
{
    /// <summary>
    /// Mirrors the game client's speed-mod handling that runs before the official formulas: the speed
    /// multiplier, the overall difficulty a speed mod or a custom rate produces, and the note time scaling.
    /// The formulas never see the mod itself, only the transformed chart.
    /// </summary>
    public static class OfficialModTransforms
    {
        /// <summary>Playback speed of the fast mods (double time, nightcore).</summary>
        public const double FastSpeed = 1.5;

        /// <summary>Playback speed of the slow mods (half time, daycore).</summary>
        public const double SlowSpeed = 0.75;

        /// <summary>Lowest overall difficulty the formulas are fed.</summary>
        public const double MinOverallDifficulty = 0;

        /// <summary>Highest overall difficulty the formulas are fed.</summary>
        public const double MaxOverallDifficulty = 11;

        // Overall difficulty under a speed mod is a straight line in the chart's overall difficulty.
        private const double FastIntercept = 4.445;
        private const double FastSlope = 0.667;
        private const double SlowIntercept = -4.445;
        private const double SlowSlope = 1.333;
        private const double FastOverallDifficultyCap = 13;

        /// <summary>
        /// The speed multiplier the game applies for these mods. A fast mod wins over a slow one when both
        /// are present.
        /// </summary>
        public static double SpeedMultiplier(OfficialMods mods)
        {
            if ((mods & (OfficialMods.DoubleTime | OfficialMods.Nightcore)) != 0) return FastSpeed;
            if ((mods & (OfficialMods.HalfTime | OfficialMods.Daycore)) != 0) return SlowSpeed;
            return 1;
        }

        /// <summary>
        /// The overall difficulty the formulas receive for a chart played with <paramref name="mods"/>: clamped
        /// to 0..11, shifted by the speed mod, and clamped again.
        /// </summary>
        public static double TransformOverallDifficulty(double overallDifficulty, OfficialMods mods)
        {
            double clamped = Math.Max(MinOverallDifficulty, Math.Min(MaxOverallDifficulty, overallDifficulty));
            return Math.Max(MinOverallDifficulty, Math.Min(MaxOverallDifficulty, EffectiveOverallDifficulty(clamped, mods)));
        }

        /// <summary>
        /// The overall difficulty the formulas receive at a custom playback <paramref name="rate"/>: clamped to
        /// 0..11, interpolated toward the fast or slow line, and clamped again. A rate of 1 changes nothing.
        /// </summary>
        public static double TransformOverallDifficultyAtRate(double overallDifficulty, double rate)
        {
            double clamped = Math.Max(MinOverallDifficulty, Math.Min(MaxOverallDifficulty, overallDifficulty));
            return Math.Max(MinOverallDifficulty, Math.Min(MaxOverallDifficulty, EffectiveOverallDifficultyAtRate(clamped, rate)));
        }

        /// <summary>The chart time after the speed change, in the same unit as <paramref name="time"/>.</summary>
        public static double ScaleTime(double time, double speed) => speed == 1 ? time : time / speed;

        private static double EffectiveOverallDifficulty(double overallDifficulty, OfficialMods mods)
        {
            if ((mods & (OfficialMods.DoubleTime | OfficialMods.Nightcore)) != 0)
                return Math.Min(FastOverallDifficultyCap, FastLine(overallDifficulty));
            if ((mods & (OfficialMods.HalfTime | OfficialMods.Daycore)) != 0)
                return Math.Max(0, SlowLine(overallDifficulty));
            return overallDifficulty;
        }

        private static double EffectiveOverallDifficultyAtRate(double overallDifficulty, double rate)
        {
            if (rate == 1) return overallDifficulty;
            if (rate == FastSpeed) return Math.Min(FastOverallDifficultyCap, FastLine(overallDifficulty));
            if (rate == SlowSpeed) return Math.Max(0, SlowLine(overallDifficulty));
            if (rate > 1)
                return overallDifficulty + (rate - 1) / 0.5 * (FastLine(overallDifficulty) - overallDifficulty);
            return overallDifficulty + (1 - rate) / 0.25 * (SlowLine(overallDifficulty) - overallDifficulty);
        }

        private static double FastLine(double overallDifficulty) => FastIntercept + FastSlope * overallDifficulty;

        private static double SlowLine(double overallDifficulty) => SlowIntercept + SlowSlope * overallDifficulty;
    }
}
