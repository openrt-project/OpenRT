using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Timing;

namespace OpenRT.Snapshots
{
    /// <summary>The statistics of one timed run (fast scroll, search or dense chart).</summary>
    /// <param name="Name">The run's name, as in its log line.</param>
    /// <param name="Frames">The frame times drawn during the run, summarized against <paramref name="BudgetMs"/>.</param>
    /// <param name="BudgetMs">The frame budget the over-budget counts are measured against.</param>
    /// <param name="OverTwiceBudget">How many frames took longer than twice the budget: a stall rather than a slight overrun.</param>
    /// <param name="GcPauseMs">Time every thread spent paused by garbage collection during the run.</param>
    /// <param name="FullCollections">How many generation 2 collections ran during the run.</param>
    /// <param name="Details">What only this run measures, such as the notes per second of the chart; values are numbers, strings or lists of them.</param>
    public sealed record PerfRunResult(string Name, FrameTimeSummary Frames, double BudgetMs, int OverTwiceBudget, double GcPauseMs, int FullCollections,
        IReadOnlyDictionary<string, object> Details);

    /// <summary>Writes the results of a performance run as JSON, one file per run of the game.</summary>
    public static class PerfRunReport
    {
        public const string FileName = "perf-runs.json";

        /// <summary>The results as indented JSON with the time of writing; numbers use the invariant culture.</summary>
        public static string ToJson(IEnumerable<PerfRunResult> runs, DateTimeOffset writtenAt)
        {
            var root = new JObject
            {
                ["writtenAt"] = writtenAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                ["runs"] = new JArray(runs.Select(run => new JObject
                {
                    ["name"] = run.Name,
                    ["frames"] = run.Frames.Frames,
                    ["meanMs"] = Round(run.Frames.MeanMs),
                    ["p99Ms"] = Round(run.Frames.P99Ms),
                    ["maxMs"] = Round(run.Frames.MaxMs),
                    ["budgetMs"] = Round(run.BudgetMs),
                    ["overBudget"] = run.Frames.OverBudget,
                    ["overTwiceBudget"] = run.OverTwiceBudget,
                    ["gcPauseMs"] = Round(run.GcPauseMs),
                    ["gen2Collections"] = run.FullCollections,
                    ["details"] = JObject.FromObject(run.Details)
                }))
            };
            return root.ToString(Formatting.Indented);
        }

        /// <summary>Writes <see cref="FileName"/> into <paramref name="folder"/> (created if needed) and returns its path.</summary>
        public static string Write(string folder, IEnumerable<PerfRunResult> runs)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FileName);
            File.WriteAllText(path, ToJson(runs, DateTimeOffset.UtcNow) + "\n");
            return path;
        }

        private static double Round(double value) => Math.Round(value, 3);
    }
}
