using System;

namespace OpenRT.Rating
{
    /// <summary>Rhythm Score (RS): performance points from a difficulty's Rhythm Rating and the player's accuracy.</summary>
    public static class RhythmScore
    {
        /// <summary>
        /// The dated version of Rhythm Score (<c>docs/versions/rhythm-score.md</c>), or <c>draft</c> while it can still change.
        /// </summary>
        public const string Version = "2026-12-31";

        /// <summary>Accuracy that earns exactly the Rhythm Rating.</summary>
        public const double AccuracyPar = 95.0;

        /// <summary>Accuracy at or below which the score is nothing.</summary>
        public const double AccuracyFloor = 80.0;

        /// <summary>Share of the rating earned at 100% accuracy.</summary>
        public const double MaxBonus = 1.30;

        /// <summary>
        /// The Rhythm Score of a play. Below <see cref="AccuracyFloor"/> it is 0; from there to
        /// <see cref="AccuracyPar"/> it rises from 0 to <paramref name="rr"/> along a steep curve that
        /// discourages mashing; from par to 100% it rises to <see cref="MaxBonus"/> times
        /// <paramref name="rr"/> along a quadratic lift that rewards near-perfect play.
        /// </summary>
        /// <param name="rr">The difficulty's Rhythm Rating.</param>
        /// <param name="accuracyPercent">The player's accuracy from 0 to 100.</param>
        public static double Calculate(double rr, double accuracyPercent)
        {
            if (accuracyPercent < AccuracyFloor) return 0;

            if (accuracyPercent < AccuracyPar)
            {
                double progress = (accuracyPercent - AccuracyFloor) / (AccuracyPar - AccuracyFloor);
                return rr * Math.Pow(progress, 1.5);
            }

            double lift = (accuracyPercent - AccuracyPar) / (100 - AccuracyPar);
            double bonus = (MaxBonus - 1.0) * Math.Pow(lift, 2);
            return rr * (1.0 + bonus);
        }
    }
}
