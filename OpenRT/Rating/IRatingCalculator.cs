using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;

namespace OpenRT.Rating
{
    /// <summary>Structured difficulty breakdown produced by an <see cref="IRatingCalculator"/>.</summary>
    public readonly record struct ChartRatingResult(
        double Overall,
        double AverageNps,
        double PeakNps,
        double HoldRatio,
        double MineRatio,
        double ChordRatio)
    {
        /// <summary>Zero-difficulty result returned when a chart has no playable notes.</summary>
        public static ChartRatingResult Zero => new(0.0, 0.0, 0.0, 0.0, 0.0, 0.0);
    }

    /// <summary>Computes difficulty ratings for charts belonging to supported gameplay modes and key counts.</summary>
    public interface IRatingCalculator
    {
        /// <summary>Stable identifier stored in <c>chart_ratings.calc_id</c>.</summary>
        string CalcId { get; }

        /// <summary>Version string stored in <c>chart_ratings.calc_version</c>; changing it invalidates cached rows.</summary>
        string CalcVersion { get; }

        /// <summary>Whether this calculator can rate charts with the given <paramref name="mode"/> and <paramref name="keyCount"/>.</summary>
        bool Supports(GameMode mode, int keyCount);

        /// <summary>Computes a deterministic difficulty breakdown for <paramref name="diff"/> at playback <paramref name="rate"/>.</summary>
        ChartRatingResult Calculate(BeatmapDifficulty diff, double rate);
    }

    /// <summary>Extension of <see cref="IRatingCalculator"/> producing per-skillset difficulty breakdowns and rate sweeps.</summary>
    public interface ISkillsetRatingCalculator : IRatingCalculator
    {
        /// <summary>Computes the full per-skillset difficulty breakdown for <paramref name="diff"/> at playback <paramref name="rate"/>.</summary>
        VsrgDifficultyBreakdown CalculateBreakdown(BeatmapDifficulty diff, double rate);

        /// <summary>Computes difficulty breakdowns across <paramref name="rates"/> (or the default sweep when null).</summary>
        VsrgRateSweepResult CalculateRateSweep(BeatmapDifficulty diff, IReadOnlyList<double>? rates = null);
    }

    /// <summary>Thread-safe registry mapping gameplay modes and key counts to their <see cref="IRatingCalculator"/>.</summary>
    public sealed class RatingCalculatorRegistry
    {
        private readonly object gate = new();
        private readonly List<IRatingCalculator> calculators = new();

        /// <summary>Default registry pre-populated with <see cref="MultiKeyRatingCalculator"/> and <see cref="VsrgBaselineRatingCalculator"/>.</summary>
        public static RatingCalculatorRegistry Default { get; } = CreateDefault();

        /// <summary>Creates a fresh registry populated with the built-in calculators.</summary>
        public static RatingCalculatorRegistry CreateDefault()
        {
            var registry = new RatingCalculatorRegistry();
            registry.Register(MultiKeyRatingCalculator.Instance);
            registry.Register(VsrgBaselineRatingCalculator.Instance);
            return registry;
        }

        /// <summary>Snapshot of all currently registered calculators.</summary>
        public IReadOnlyList<IRatingCalculator> Calculators
        {
            get
            {
                lock (gate) return calculators.ToArray();
            }
        }

        /// <summary>Registers <paramref name="calculator"/>, replacing any existing entry with the same <see cref="IRatingCalculator.CalcId"/>.</summary>
        public void Register(IRatingCalculator calculator)
        {
            ArgumentNullException.ThrowIfNull(calculator);
            if (string.IsNullOrWhiteSpace(calculator.CalcId))
                throw new ArgumentException("ERR_RATING_CALC_ID_INVALID: calculator CalcId cannot be empty.", nameof(calculator));

            lock (gate)
            {
                for (int i = 0; i < calculators.Count; i++)
                {
                    if (string.Equals(calculators[i].CalcId, calculator.CalcId, StringComparison.Ordinal))
                    {
                        calculators[i] = calculator;
                        return;
                    }
                }
                calculators.Add(calculator);
            }
        }

        /// <summary>Returns the first registered calculator that supports <paramref name="mode"/> and <paramref name="keyCount"/>, or null.</summary>
        public IRatingCalculator? Resolve(GameMode mode, int keyCount)
        {
            lock (gate)
            {
                for (int i = 0; i < calculators.Count; i++)
                {
                    if (calculators[i].Supports(mode, keyCount))
                        return calculators[i];
                }
                return null;
            }
        }

        /// <summary>Returns the calculator registered under <paramref name="calcId"/>, or null.</summary>
        public IRatingCalculator? GetById(string calcId)
        {
            ArgumentNullException.ThrowIfNull(calcId);
            lock (gate)
            {
                for (int i = 0; i < calculators.Count; i++)
                {
                    if (string.Equals(calculators[i].CalcId, calcId, StringComparison.Ordinal))
                        return calculators[i];
                }
                return null;
            }
        }
    }
}
