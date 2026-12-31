using System;

namespace OpenRT.Rating
{
    /// <summary>
    /// Converts a chart's <see cref="VsrgDifficultyBreakdown"/> and a play's accuracy percentage into an
    /// accuracy-scaled skillset performance rating (SSR).
    /// </summary>
    public static class VsrgPerformanceCalculator
    {
        /// <summary>
        /// The dated version of Mania play performance rating (<c>docs/versions/mania-play-rating.md</c>), or
        /// <c>draft</c> while it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        public const double AccuracyFloor = 70.0;
        public const double AccuracyPar = 93.0;
        public const double MaxBonus = 1.25;

        private const double BelowParExponent = 2.2;
        private const double AboveParExponent = 1.8;

        /// <summary>Clamps <paramref name="accuracyPercent"/> into <c>[0, 100]</c>, mapping <c>NaN</c> and <c>-Inf</c> to 0.</summary>
        public static double ClampAccuracy(double accuracyPercent)
        {
            if (double.IsNaN(accuracyPercent) || double.IsNegativeInfinity(accuracyPercent))
                return 0.0;
            if (double.IsPositiveInfinity(accuracyPercent))
                return 100.0;

            return Math.Clamp(accuracyPercent, 0.0, 100.0);
        }

        /// <summary>
        /// Computes the smooth monotonic accuracy multiplier: 0 at or below 70%, 1.0 at 93% par, and 1.25 at 100%.
        /// </summary>
        public static double ComputeAccuracyMultiplier(double accuracyPercent)
        {
            double clamped = ClampAccuracy(accuracyPercent);
            if (clamped <= AccuracyFloor)
                return 0.0;

            if (clamped <= AccuracyPar)
            {
                double t = (clamped - AccuracyFloor) / (AccuracyPar - AccuracyFloor);
                return Math.Pow(t, BelowParExponent);
            }

            double bonusT = (clamped - AccuracyPar) / (100.0 - AccuracyPar);
            return 1.0 + (MaxBonus - 1.0) * Math.Pow(bonusT, AboveParExponent);
        }

        /// <summary>Computes the accuracy-scaled performance rating for <paramref name="breakdown"/>.</summary>
        public static VsrgPerformanceRating Calculate(VsrgDifficultyBreakdown breakdown, double accuracyPercent)
        {
            double clampedAcc = ClampAccuracy(accuracyPercent);
            double multiplier = ComputeAccuracyMultiplier(clampedAcc);
            double cleanOverall = double.IsFinite(breakdown.Overall) && breakdown.Overall > 0.0 ? breakdown.Overall : 0.0;
            double cleanRate = double.IsFinite(breakdown.Rate) && breakdown.Rate > 0.0 ? breakdown.Rate : 1.0;

            double overall = cleanOverall * multiplier;
            if (!double.IsFinite(overall) || overall < 0.0)
                overall = 0.0;

            SkillsetRatings scaledSkillsets = breakdown.Skillsets.Scale(multiplier);
            return new VsrgPerformanceRating(
                overall,
                clampedAcc,
                cleanRate,
                breakdown.Keymode,
                scaledSkillsets,
                multiplier);
        }
    }
}
