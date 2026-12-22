using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenRT.Timing
{
    /// <summary>The summary of a run of frame times in milliseconds.</summary>
    /// <param name="Frames">How many frames were measured.</param>
    /// <param name="MeanMs">The average frame time.</param>
    /// <param name="P99Ms">The 99th percentile (nearest rank): 99 of 100 frames were as quick or quicker.</param>
    /// <param name="MaxMs">The slowest frame.</param>
    /// <param name="OverBudget">How many frames took longer than the budget given to <see cref="FrameTimeStatistics.Summarize"/>.</param>
    public readonly record struct FrameTimeSummary(int Frames, double MeanMs, double P99Ms, double MaxMs, int OverBudget)
    {
        /// <summary>The summary as one log line body.</summary>
        public string Describe(double budgetMs) => string.Create(CultureInfo.InvariantCulture,
            $"frames={Frames} mean={MeanMs:0.0} ms p99={P99Ms:0.0} ms max={MaxMs:0.0} ms over {budgetMs:0.0} ms={OverBudget}");
    }

    /// <summary>Frame-time statistics for the performance checks of the visual snapshots.</summary>
    public static class FrameTimeStatistics
    {
        /// <summary>A 60 Hz frame; a frame over it was drawn late.</summary>
        public const double SixtyHertzBudgetMs = 16.7;

        /// <summary>A 144 Hz frame, OpenRT's frame-rate target; a frame over it misses the target.</summary>
        public const double TargetBudgetMs = 1000.0 / 144.0;

        /// <summary>Summarizes <paramref name="frameTimesMs"/>; an empty run is all zeros.</summary>
        public static FrameTimeSummary Summarize(IReadOnlyList<double> frameTimesMs, double budgetMs = SixtyHertzBudgetMs)
        {
            if (frameTimesMs.Count == 0) return new FrameTimeSummary(0, 0.0, 0.0, 0.0, 0);

            var sorted = new double[frameTimesMs.Count];
            for (int i = 0; i < sorted.Length; i++) sorted[i] = frameTimesMs[i];
            Array.Sort(sorted);

            double sum = 0.0;
            int over = 0;
            foreach (double ms in sorted)
            {
                sum += ms;
                if (ms > budgetMs) over++;
            }

            int rank = (int)Math.Ceiling(sorted.Length * 0.99);
            return new FrameTimeSummary(sorted.Length, sum / sorted.Length, sorted[Math.Clamp(rank, 1, sorted.Length) - 1], sorted[^1], over);
        }
    }
}
