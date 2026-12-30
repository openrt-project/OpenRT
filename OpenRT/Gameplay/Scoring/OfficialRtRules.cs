using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Rating.Official;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Official Rhythm Typer scoring and timing rules: four judgment tiers (Perfect, Good, OK, Miss; no Marvelous),
    /// OD-based press windows with 1.5x hold release windows, discrete tier-weight accuracy (100 / 50 / 25 / 0),
    /// combo-scaled score increments, and optional playback-speed OD scaling (enabled by default).
    /// </summary>
    public static class OfficialRtRules
    {
        public const double MinOverallDifficulty = 0.0;
        public const double MaxOverallDifficulty = 10.0;
        public const double DefaultOverallDifficulty = 5.0;
        public const double ReleaseWindowScale = 1.5;

        public const int AccuracyWeightPerfect = 100;
        public const int AccuracyWeightGood = 50;
        public const int AccuracyWeightOk = 25;
        public const int AccuracyWeightMiss = 0;

        public const long ScorePerfect = 300L;
        public const long ScoreGood = 100L;
        public const long ScoreOk = 50L;
        public const long ScoreMiss = 0L;
        public const double ComboMultiplierPerCombo = 0.001;

        public const long FullAccuracyE5 = 10_000_000L;

        /// <summary>Clamps an overall difficulty to the hit-window range <c>[0, 10]</c>, defaulting non-finite values to 5.</summary>
        public static double ClampOd(double overallDifficulty) =>
            double.IsFinite(overallDifficulty)
                ? Math.Clamp(overallDifficulty, MinOverallDifficulty, MaxOverallDifficulty)
                : DefaultOverallDifficulty;

        private static double SafeSpeed(double speed) =>
            double.IsFinite(speed) && speed > 0.0 ? speed : 1.0;

        /// <summary>
        /// Press hit windows in song-time milliseconds for <paramref name="overallDifficulty"/> at <paramref name="speed"/>.
        /// When <paramref name="speedScalesOd"/> is true, song-time windows stay unscaled so faster speeds tighten real-time
        /// windows and slower speeds widen them; when false, song-time windows scale by <paramref name="speed"/> so real-time
        /// windows stay constant.
        /// </summary>
        public static (double PerfectMs, double GoodMs, double OkMs) SongTimeWindowsMs(
            double overallDifficulty,
            double speed = 1.0,
            bool speedScalesOd = true)
        {
            double od = ClampOd(overallDifficulty);
            double scale = speedScalesOd ? 1.0 : SafeSpeed(speed);
            return (
                (80.0 - 6.0 * od) * scale,
                (140.0 - 8.0 * od) * scale,
                (200.0 - 10.0 * od) * scale);
        }

        /// <summary>Press hit windows in real-time milliseconds for <paramref name="overallDifficulty"/> at <paramref name="speed"/>.</summary>
        public static (double PerfectMs, double GoodMs, double OkMs) RealTimeWindowsMs(
            double overallDifficulty,
            double speed = 1.0,
            bool speedScalesOd = true)
        {
            double od = ClampOd(overallDifficulty);
            double divisor = speedScalesOd ? SafeSpeed(speed) : 1.0;
            return (
                (80.0 - 6.0 * od) / divisor,
                (140.0 - 8.0 * od) / divisor,
                (200.0 - 10.0 * od) / divisor);
        }

        /// <summary>
        /// Effective overall difficulty shown for <paramref name="overallDifficulty"/> at <paramref name="speed"/>.
        /// When <paramref name="speedScalesOd"/> is false or speed is normal, returns the clamped base OD.
        /// </summary>
        public static double EffectiveOd(double overallDifficulty, double speed, bool speedScalesOd = true)
        {
            double od = ClampOd(overallDifficulty);
            double safeSpeed = SafeSpeed(speed);
            if (!speedScalesOd || Math.Abs(safeSpeed - 1.0) < 1e-6)
                return od;
            return OfficialModTransforms.TransformOverallDifficultyAtRate(od, safeSpeed);
        }

        /// <summary>Press hit windows in 100 ns chart ticks with Marvelous disabled (0) and Great collapsed to Perfect.</summary>
        public static TickJudgeWindows PressWindows(double overallDifficulty, int ratePermille, bool speedScalesOd = true)
        {
            double rate = ratePermille > 0 ? ratePermille / (double)InputTiming.RatePermilleScale : 1.0;
            var (perfectMs, goodMs, okMs) = SongTimeWindowsMs(overallDifficulty, rate, speedScalesOd);
            return TickJudgeWindows.FromMilliseconds(0.0, perfectMs, perfectMs, goodMs, okMs, okMs);
        }

        /// <summary>Hold release windows in 100 ns chart ticks (1.5x press windows).</summary>
        public static TickJudgeWindows ReleaseWindows(double overallDifficulty, int ratePermille, bool speedScalesOd = true) =>
            ScaleReleaseWindows(PressWindows(overallDifficulty, ratePermille, speedScalesOd));

        /// <summary>Scales Official RT press windows by <see cref="ReleaseWindowScale"/> (1.5x) for hold releases.</summary>
        public static TickJudgeWindows ScaleReleaseWindows(TickJudgeWindows pressWindows)
        {
            pressWindows.Validate();
            return new TickJudgeWindows(
                0L,
                ScaleTicks(pressWindows.Perfect),
                ScaleTicks(pressWindows.Great),
                ScaleTicks(pressWindows.Good),
                ScaleTicks(pressWindows.Bad),
                ScaleTicks(pressWindows.Miss));
        }

        private static long ScaleTicks(long ticks) => checked((long)((Int128)ticks * 3 / 2));

        /// <summary>
        /// Whether <paramref name="windows"/> has the canonical Official RT shape: Marvelous disabled (0),
        /// Perfect positive, Great equal to Perfect (unused), Good strictly wider than Perfect, and Bad/Miss equal and wider than Good.
        /// </summary>
        public static bool IsOfficialRtWindows(TickJudgeWindows windows) =>
            windows.Marvelous == 0L
            && windows.Perfect > 0L
            && windows.Great == windows.Perfect
            && windows.Good > windows.Perfect
            && windows.Bad > windows.Good
            && windows.Miss == windows.Bad;

        /// <summary>Base score points for an Official RT judgment tier before combo scaling.</summary>
        public static long BaseScoreOf(HitResult result) => result switch
        {
            HitResult.Marvelous or HitResult.Perfect => ScorePerfect,
            HitResult.Great or HitResult.Good => ScoreGood,
            HitResult.Bad => ScoreOk,
            _ => ScoreMiss
        };

        /// <summary>
        /// Score increment for one Official RT judgment scored at <paramref name="comboBefore"/> (combo before incrementing):
        /// <c>round(base * (1 + comboBefore * 0.001))</c>.
        /// </summary>
        public static long ScoreDelta(HitResult result, long comboBefore)
        {
            long baseScore = BaseScoreOf(result);
            if (baseScore == 0L) return 0L;
            long safeCombo = Math.Max(0L, comboBefore);
            return (long)Math.Round(baseScore * (1.0 + safeCombo * ComboMultiplierPerCombo), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Official RT discrete accuracy in hundred-thousandths of a percent (<c>10_000_000</c> = 100%) using tier weights
        /// Perfect = 100, Good = 50, OK = 25, Miss = 0, with deterministic half-up rounding. Returns 100% when no notes are judged.
        /// </summary>
        public static long ComputeAccuracyE5(long perfect, long good, long ok, long miss)
        {
            Int128 total = (Int128)perfect + good + ok + miss;
            if (total <= 0) return FullAccuracyE5;
            Int128 quarterUnits = (Int128)4 * perfect + (Int128)2 * good + ok;
            Int128 numerator = quarterUnits * 2_500_000;
            // Half-up rounding: floor((2 * numerator + total) / (2 * total))
            return (long)((2 * numerator + total) / (2 * total));
        }

        /// <summary>Official RT discrete accuracy in percent (<c>0..100</c>, or <c>100</c> before any judgment).</summary>
        public static double ComputeAccuracyPercent(long perfect, long good, long ok, long miss)
        {
            long total = perfect + good + ok + miss;
            if (total <= 0) return 100.0;
            return (AccuracyWeightPerfect * (double)perfect + AccuracyWeightGood * (double)good + AccuracyWeightOk * (double)ok) / total;
        }

        /// <summary>Maps any <see cref="HitResult"/> to its canonical Official RT tier (collapsing Marvelous to Perfect and Great to Good).</summary>
        public static HitResult NormalizeResult(HitResult result) => result switch
        {
            HitResult.Marvelous => HitResult.Perfect,
            HitResult.Great => HitResult.Good,
            _ => result
        };

        /// <summary>
        /// Builds a four-tier Official RT <see cref="CustomRulesetDefinition"/> for timing-window bar rendering and preview displays.
        /// </summary>
        public static CustomRulesetDefinition Preset(double overallDifficulty, double speed = 1.0, bool speedScalesOd = true)
        {
            double od = ClampOd(overallDifficulty);
            var (perfectMs, goodMs, okMs) = RealTimeWindowsMs(od, speed, speedScalesOd);
            double clampedPerfect = Math.Clamp(perfectMs, 1.0, TimingWindowBounds.MaxMs);
            double clampedGood = Math.Clamp(goodMs, clampedPerfect, TimingWindowBounds.MaxMs);
            double clampedOk = Math.Clamp(okMs, clampedGood, TimingWindowBounds.MaxMs);
            double relPerfect = Math.Clamp(perfectMs * ReleaseWindowScale, 1.0, TimingWindowBounds.MaxMs);
            double relGood = Math.Clamp(goodMs * ReleaseWindowScale, relPerfect, TimingWindowBounds.MaxMs);
            double relOk = Math.Clamp(okMs * ReleaseWindowScale, relGood, TimingWindowBounds.MaxMs);

            string odText = od.ToString("0.#", CultureInfo.InvariantCulture);
            return new CustomRulesetDefinition
            {
                Name = $"Official RT (OD {odText})",
                Shipped = new ShippedRuleset(ShippedRulesetKind.OfficialRhythmTyper, odText),
                Abbreviation = "RT",
                Description = "Official Rhythm Typer scoring (OD 0–10)",
                TargetMode = GameMode.Typing,
                DecimalPlaces = 2,
                Judgements = new List<CustomJudgementTier>
                {
                    new() { Name = "Perfect", ColorHex = DefaultColours.OfficialPerfect, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(clampedPerfect) },
                    new() { Name = "Good", ColorHex = DefaultColours.OfficialGood, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(clampedGood) },
                    new() { Name = "OK", ColorHex = DefaultColours.OfficialBad, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(clampedOk) },
                    new() { Name = "Miss", ColorHex = DefaultColours.OfficialMiss, BreaksCombo = true, TimingWindow = null }
                },
                Accuracy = new CustomAccuracyModel
                {
                    Kind = CustomAccuracyKind.DiscretePoints,
                    PointsPerJudgement = new double[] { AccuracyWeightPerfect, AccuracyWeightGood, AccuracyWeightOk, AccuracyWeightMiss },
                    JudgeLevel = JudgeLevels.Standard
                },
                HitMechanics = new CustomHitMechanics
                {
                    NotePriority = CustomNotePriority.Nearest,
                    GhostTapJudgement = null
                },
                HoldMechanics = new CustomHoldMechanics
                {
                    Kind = CustomHoldKind.JudgeReleasesSeparately,
                    ReleaseGraceMs = 0.0,
                    ReleaseWindows = new TimingWindowBounds?[]
                    {
                        TimingWindowBounds.Symmetric(relPerfect),
                        TimingWindowBounds.Symmetric(relGood),
                        TimingWindowBounds.Symmetric(relOk),
                        null
                    },
                    OverheldJudgement = 3,
                    DroppedJudgement = 3
                },
                MineMechanics = new CustomMineMechanics
                {
                    Enabled = false,
                    HitWindowMs = CustomRulesetPresets.DefaultMineHitWindowMs,
                    PenaltyPoints = 0.0,
                    BreaksCombo = true
                },
                Grades = new List<CustomGradeThreshold>
                {
                    new() { MinAccuracy = 0.0, Name = "F", ColorHex = DefaultColours.Miss },
                    new() { MinAccuracy = 60.0, Name = "D", ColorHex = DefaultColours.Bad },
                    new() { MinAccuracy = 70.0, Name = "C", ColorHex = DefaultColours.Good },
                    new() { MinAccuracy = 80.0, Name = "B", ColorHex = DefaultColours.Great },
                    new() { MinAccuracy = 90.0, Name = "A", ColorHex = DefaultColours.Great },
                    new() { MinAccuracy = 95.0, Name = "S", ColorHex = DefaultColours.Perfect },
                    new() { MinAccuracy = 100.0, Name = "SS", ColorHex = DefaultColours.Marvelous }
                },
                Lamps = new List<CustomLampRule>()
            };
        }
    }
}
