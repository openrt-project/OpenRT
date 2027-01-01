using System;

namespace OpenRT.Rating
{
    /// <summary>Rhythm Score (RS): performance points from a difficulty's Rhythm Rating and the player's accuracy.</summary>
    public static class RhythmScore
    {
        /// <summary>
        /// The dated version of Rhythm Score (<c>docs/versions/rhythm-score.md</c>), or <c>draft</c> while it can still change.
        /// </summary>
        public const string Version = "2027-01-01";

        /// <summary>Accuracy that earns exactly the Rhythm Rating.</summary>
        public const double AccuracyPar = 95.0;

        /// <summary>Accuracy at or below which the score is nothing.</summary>
        public const double AccuracyFloor = 80.0;

        /// <summary>
        /// Accuracy from which the score no longer rises. The last half percent is a handful of notes, so it says little
        /// about skill, and log-odds grow without end towards 100%.
        /// </summary>
        public const double AccuracyCeiling = 99.5;

        /// <summary>Share of the rating earned from <see cref="AccuracyCeiling"/> up.</summary>
        public const double MaxBonus = 1.30;

        // Accuracies up to this far above the floor are faded in, so that the score starts from 0 without a step.
        private const double FloorFade = 10.0;

        // Share of the rating lost per unit of log-odds below par.
        private const double LossPerLogit = 0.30;

        private static readonly double ParLogit = Logit(AccuracyPar);

        // Share of the rating gained per unit of log-odds above par, so that the ceiling earns MaxBonus.
        private static readonly double GainPerLogit = (MaxBonus - 1.0) / (Logit(AccuracyCeiling) - ParLogit);

        /// <summary>
        /// The Rhythm Score of a play: <paramref name="rr"/> times a share that depends on the accuracy alone. The share is
        /// 0 up to <see cref="AccuracyFloor"/>, 1 at <see cref="AccuracyPar"/> and <see cref="MaxBonus"/> from
        /// <see cref="AccuracyCeiling"/> up. In between it follows the log-odds of the accuracy, the scale on which a
        /// player's results fall evenly as charts get harder: halving the mistakes is worth about the same at 96% as at 98%.
        /// An accuracy or a rating that is not a finite number scores 0, and so does a rating that is not above 0.
        /// </summary>
        /// <param name="rr">The difficulty's Rhythm Rating.</param>
        /// <param name="accuracyPercent">The player's accuracy from 0 to 100.</param>
        public static double Calculate(double rr, double accuracyPercent)
        {
            if (!double.IsFinite(rr) || rr <= 0) return 0;
            if (!double.IsFinite(accuracyPercent) || accuracyPercent <= AccuracyFloor) return 0;

            // Without a logarithm, whose last bit differs between math libraries, the highest score is the same everywhere.
            if (accuracyPercent >= AccuracyCeiling) return rr * MaxBonus;

            double distance = Logit(accuracyPercent) - ParLogit;
            double share = 1.0 + (distance >= 0 ? GainPerLogit : LossPerLogit) * distance;
            return rr * share * SmoothStep((accuracyPercent - AccuracyFloor) / FloorFade);
        }

        private static double Logit(double percent) => Math.Log(percent / (100.0 - percent));

        private static double SmoothStep(double x)
        {
            double t = Math.Clamp(x, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }
    }
}
