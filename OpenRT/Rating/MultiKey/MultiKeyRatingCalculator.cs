using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>
    /// Pure-C# multi-key difficulty and skillset rating calculator for VSRG charts across 1K to 18K
    /// (including specialized 4K, 6K, 7K, and scratch-aware layouts such as 7K+1).
    /// </summary>
    public sealed class MultiKeyRatingCalculator : ISkillsetRatingCalculator
    {
        public const string DefaultCalcId = "vsrg-multikey";

        /// <summary>
        /// The dated version of Mania multi-key difficulty rating (<c>docs/versions/mania-difficulty.md</c>), or
        /// <c>draft</c> while it can still change.
        /// </summary>
        public const string DefaultCalcVersion = "2026-12-31";

        /// <summary>Default 14-rate sweep from 0.7x to 2.0x in 0.1x steps.</summary>
        public static IReadOnlyList<double> DefaultSweepRates { get; } = Array.AsReadOnly(new[]
        {
            0.7, 0.8, 0.9, 1.0, 1.1, 1.2, 1.3, 1.4, 1.5, 1.6, 1.7, 1.8, 1.9, 2.0
        });

        /// <summary>Shared stateless singleton instance.</summary>
        public static MultiKeyRatingCalculator Instance { get; } = new();

        public string CalcId => DefaultCalcId;
        public string CalcVersion => DefaultCalcVersion;

        public bool Supports(GameMode mode, int keyCount) =>
            mode == GameMode.Vsrg
            && keyCount >= KeymodeKey.MinVsrgKeyCount
            && keyCount <= KeymodeKey.MaxVsrgKeyCount;

        public ChartRatingResult Calculate(BeatmapDifficulty diff, double rate) =>
            CalculateBreakdown(diff, rate).ToChartRatingResult();

        public VsrgDifficultyBreakdown CalculateBreakdown(BeatmapDifficulty diff, double rate)
        {
            ArgumentNullException.ThrowIfNull(diff);
            VsrgStrainEngine.ValidateRate(rate);

            PreparedVsrgChart prepared = VsrgPatternExtractor.Prepare(diff, rate);
            return VsrgStrainEngine.Evaluate(prepared, rate);
        }

        public VsrgRateSweepResult CalculateRateSweep(BeatmapDifficulty diff, IReadOnlyList<double>? rates = null)
        {
            ArgumentNullException.ThrowIfNull(diff);
            IReadOnlyList<double> effectiveRates = rates ?? DefaultSweepRates;

            // A roll asks for more presses the slower it is played, so such a chart is prepared again for every speed.
            if (RollPresses.In(diff.Notes))
            {
                var entries = new VsrgRateSweepEntry[effectiveRates.Count];
                for (int i = 0; i < entries.Length; i++)
                    entries[i] = new VsrgRateSweepEntry(effectiveRates[i], CalculateBreakdown(diff, effectiveRates[i]));
                return new VsrgRateSweepResult(diff.Keymode, entries);
            }

            PreparedVsrgChart prepared = VsrgPatternExtractor.Prepare(diff);
            return VsrgStrainEngine.EvaluateSweep(prepared, effectiveRates);
        }
    }
}
