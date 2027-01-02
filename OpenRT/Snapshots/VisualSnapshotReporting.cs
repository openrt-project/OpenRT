using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRT.Graphics;
using OpenRT.Snapshots;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT
{
    /// <summary>
    /// Logging, settle comparison, and performance-run reporting helpers used by visual snapshot runs.
    /// </summary>
    internal static class VisualSnapshotReporting
    {
        /// <summary>Logs how a settled step ended; a step that ran into its limit while busy is a warning and is shot anyway.</summary>
        public static void ReportSettle(string shot, SettleVerdict verdict, double elapsedMs, SnapshotSettle settle,
            ref int settledShots, ref int timedOutShots)
        {
            if (verdict == SettleVerdict.TimedOut)
            {
                timedOutShots++;
                // Nothing busy in the last frame means too few frames were drawn to call the screen idle.
                string busy = settle.LastBusy == BusySource.None ? $"no source busy, {settle.FramesCounted} frames drawn" : BusyTracker.Describe(settle.LastBusy);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[WARN] ERR_SNAPSHOT_NOT_SETTLED: {shot}: not settled after {elapsedMs:0} ms ({busy})"));
                return;
            }
            settledShots++;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[INFO] settled: {shot}: {elapsedMs:0} ms, {settle.FramesCounted} frames"));
        }

        /// <summary>
        /// Compares the shot taken at the fixed wait with the settled one taken before it. A difference is kept as
        /// a PNG under the run's settle-verify folder for review.
        /// </summary>
        public static void CompareWithSettledShot(string shot, string snapshotDirectory,
            VisualSnapshotCapturedFrame? settledFrame, VisualSnapshotCapturedFrame? laterFrame, ref int mismatchedShots)
        {
            if (settledFrame is not { } settled || laterFrame is not { } later || settled.Width != later.Width || settled.Height != later.Height)
            {
                mismatchedShots++;
                Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH: {shot}: the two captures could not be compared");
                return;
            }
            int differing = ScreenshotDiff.CountDifferent(settled.Pixels, later.Pixels, settled.Width, settled.Height);
            if (differing == 0) return;
            mismatchedShots++;
            Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH: {shot}: {differing} pixels differ");
            string path = Path.Combine(snapshotDirectory, "settle-verify", shot + ".png");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                PngFile.Write(path, later.Pixels, later.Width, later.Height);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_SNAPSHOT_SETTLE_MISMATCH_UNSAVED: {path}: {ex.Message}");
            }
        }

        public static void LogSettleSummary(int settleStepCount, bool settleVerify, int settledShots, int timedOutShots, int mismatchedShots)
        {
            if (settleStepCount == 0) return;
            string verified = settleVerify ? $", {mismatchedShots} differ from their fixed-wait shot" : "";
            Console.WriteLine($"[INFO] settle summary: {settledShots} settled, {timedOutShots} ran into their limit while busy{verified}");
        }

        public static void RecordSearchRun(List<PerfRunResult> results, List<double> frames, List<int> marks,
            string[] queries, double queryIntervalMs, TimeSpan startGcPause, int startFullCollections)
        {
            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            double gcPauseMs = (GC.GetTotalPauseDuration() - startGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - startFullCollections;
            int stalls = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            // The frames from one query to the next belong to the first of the two: the pause after a query is when its page of rows
            // is cut, drawn and uploaded, so the longest frame in it is what that search cost the player.
            var longest = new List<string>();
            var perQuery = new List<object>();
            for (int i = 0; i < marks.Count; i++)
            {
                int end = i + 1 < marks.Count ? marks[i + 1] : frames.Count;
                double worst = 0.0;
                for (int f = marks[i]; f < end && f < frames.Count; f++) worst = Math.Max(worst, frames[f]);
                longest.Add(string.Create(CultureInfo.InvariantCulture, $"\"{queries[i]}\"={worst:0.0}"));
                perQuery.Add(new Dictionary<string, object> { ["query"] = queries[i], ["longestFrameMs"] = Math.Round(worst, 3) });
            }
            results.Add(new PerfRunResult("game-song-select-search", summary, FrameTimeStatistics.TargetBudgetMs, stalls, gcPauseMs, fullCollections,
                new Dictionary<string, object> { ["queryIntervalMs"] = queryIntervalMs, ["longestFrameAfterEachQuery"] = perQuery }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] game-song-select-search: {queries.Length} searches, one every {queryIntervalMs:0} ms, uncapped: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={stalls} gc pause={gcPauseMs:0} ms gen2={fullCollections} longest frame ms after each search: {string.Join(" ", longest)}"));
        }

        public static void RecordFastScrollRun(List<PerfRunResult> results, List<double> frames,
            int rows, double rowIntervalMs, TimeSpan startGcPause, int startFullCollections)
        {
            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            // Garbage collection pauses every thread, and frames over twice the budget tell a few long stalls from
            // many slight overruns: the two call for different fixes.
            double gcPauseMs = (GC.GetTotalPauseDuration() - startGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - startFullCollections;
            int stalls = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            results.Add(new PerfRunResult("game-song-select-fast-scroll", summary, FrameTimeStatistics.TargetBudgetMs, stalls, gcPauseMs, fullCollections,
                new Dictionary<string, object> { ["rows"] = rows, ["rowIntervalMs"] = rowIntervalMs }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] game-song-select-fast-scroll: {rows} rows, one every {rowIntervalMs:0} ms, uncapped: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={stalls} gc pause={gcPauseMs:0} ms gen2={fullCollections}"));
        }

        public static void RecordDenseRun(List<PerfRunResult> results, List<double> frames, long rasterised, double windowS,
            double stallMs, string chartName, double notesPerSecond, TimeSpan startGcPause, int startFullCollections)
        {
            var summary = FrameTimeStatistics.Summarize(frames, FrameTimeStatistics.TargetBudgetMs);
            double gcPauseMs = (GC.GetTotalPauseDuration() - startGcPause).TotalMilliseconds;
            int fullCollections = GC.CollectionCount(2) - startFullCollections;
            int overTwo = frames.Count(ms => ms > 2 * FrameTimeStatistics.TargetBudgetMs);
            int overStall = frames.Count(ms => ms > stallMs);
            results.Add(new PerfRunResult("gameplay-dense", summary, FrameTimeStatistics.TargetBudgetMs, overTwo, gcPauseMs, fullCollections,
                new Dictionary<string, object>
                {
                    ["chart"] = chartName,
                    ["notesPerSecond"] = Math.Round(notesPerSecond, 3),
                    ["windowSeconds"] = Math.Round(windowS, 3),
                    ["stallMs"] = stallMs,
                    ["overStall"] = overStall,
                    ["textRasterisations"] = rasterised,
                    ["textRasterisationsPerSecond"] = Math.Round(rasterised / windowS, 3)
                }));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[INFO] gameplay-dense: \"{chartName}\" {notesPerSecond:0.0} notes/s, autoplay, uncapped, {windowS:0.0} s from the first note: {summary.Describe(FrameTimeStatistics.TargetBudgetMs)} over {2 * FrameTimeStatistics.TargetBudgetMs:0.0} ms={overTwo} over {stallMs:0} ms={overStall} gc pause={gcPauseMs:0} ms gen2={fullCollections} text rasterisations={rasterised} ({rasterised / windowS:0.0}/s)"));
        }

        public static void WritePerfRunReport(string snapshotDirectory, List<PerfRunResult> results)
        {
            try
            {
                string path = PerfRunReport.Write(snapshotDirectory, results);
                Console.WriteLine($"[INFO] perf runs: {results.Count} runs written to {path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_SNAPSHOT_PERF_WRITE_FAILED: {snapshotDirectory}: {ex.Message}");
            }
        }
    }
}
