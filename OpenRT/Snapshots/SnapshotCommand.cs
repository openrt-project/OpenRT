using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenRT.Snapshots
{
    /// <summary>What a run that drives the game through its screens does.</summary>
    public enum SnapshotMode
    {
        /// <summary><c>--visual-snapshots</c>: one PNG per screen.</summary>
        VisualSnapshots,

        /// <summary><c>--perf-runs</c>: the timed fast-scroll, search and dense-chart runs, written as JSON.</summary>
        PerfRuns
    }

    /// <summary>A parsed <c>--visual-snapshots</c> or <c>--perf-runs</c> command line.</summary>
    /// <param name="OutputFolder">Where the shots, or the performance JSON, go.</param>
    /// <param name="Filter">Only shots whose name contains this text are taken; null takes all.</param>
    /// <param name="BaselineFolder">The folder to compare the finished run with; null for no comparison.</param>
    /// <param name="PartialRun">Whether the run holds only some of the baseline's shots, so the others are not reported missing.</param>
    public sealed record SnapshotRunPlan(SnapshotMode Mode, string OutputFolder, string? Filter, string? BaselineFolder, bool PartialRun);

    /// <summary>
    /// The command lines of the snapshot tooling and the process exit code that follows from a run. The exit code is a sum of the
    /// <c>Exit*</c> bits, 0 when the run found nothing to fail on, so a script can test one bit or just non-zero.
    /// </summary>
    public static class SnapshotCommand
    {
        /// <summary>A shot differs from the baseline, is missing from either side, or cannot be read.</summary>
        public const int ExitDifferences = 1;

        /// <summary>The run logged an <c>ERR_*</c> code the rules do not allow.</summary>
        public const int ExitUnexpectedErrors = 2;

        /// <summary>The baseline, the store or the rules could not be used.</summary>
        public const int ExitUnusable = 4;

        /// <summary>The game stopped with an unhandled exception before the run finished.</summary>
        public const int ExitRunCrashed = 8;

        /// <summary>The command line is wrong.</summary>
        public const int ExitUsage = 64;

        public const string VisualSnapshotsFlag = "--visual-snapshots";
        public const string PerfRunsFlag = "--perf-runs";
        public const string CompareFlag = "--compare-snapshots";
        public const string ApproveFlag = "--approve-snapshots";

        public static string[] Usage { get; } =
        {
            $"OpenRT {VisualSnapshotsFlag} <output folder> [name filter] [--baseline <label or folder>]",
            $"OpenRT {PerfRunsFlag} <output folder>",
            $"OpenRT {CompareFlag} <label or folder> <run folder> [--partial]",
            $"OpenRT {ApproveFlag} <run folder> <label> [--replace]"
        };

        /// <summary>Whether <paramref name="args"/> starts a run that opens the game window.</summary>
        public static bool IsRun(string[] args) => args.Length > 0 && args[0] is VisualSnapshotsFlag or PerfRunsFlag;

        /// <summary>Whether <paramref name="args"/> is a command that works on existing folders and opens no window.</summary>
        public static bool IsOffline(string[] args) => args.Length > 0 && args[0] is CompareFlag or ApproveFlag;

        /// <summary>
        /// Parses a run command and checks what can be checked before a run of minutes starts: the baseline exists, and a shot
        /// folder holds no shots yet (old shots with other numbers would be taken for this run's). Returns the exit code to end with
        /// when the command cannot start, otherwise 0 and the plan.
        /// </summary>
        public static int Prepare(string[] args, string programDirectory, Func<string, string?> environment, Action<string> log, out SnapshotRunPlan? plan)
        {
            plan = null;
            var mode = args[0] == PerfRunsFlag ? SnapshotMode.PerfRuns : SnapshotMode.VisualSnapshots;
            string usage = mode == SnapshotMode.PerfRuns ? Usage[1] : Usage[0];
            if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
                return UsageError("ERR_SNAPSHOT_USAGE", usage, log);

            string? filter = null, baseline = null;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--baseline" && mode == SnapshotMode.VisualSnapshots && i + 1 < args.Length) baseline = args[++i];
                else if (!args[i].StartsWith("--", StringComparison.Ordinal) && filter == null && mode == SnapshotMode.VisualSnapshots) filter = args[i];
                else return UsageError("ERR_SNAPSHOT_USAGE", usage, log);
            }

            string output = Path.GetFullPath(args[1]);
            if (mode == SnapshotMode.VisualSnapshots && Directory.Exists(output) && Directory.EnumerateFiles(output, "*.png").Any())
            {
                log($"[ERROR] ERR_SNAPSHOT_OUTPUT_NOT_EMPTY: {output} already holds shots, whose numbers may not match this run's; use a new folder");
                return ExitUsage;
            }

            string? baselineFolder = null;
            if (baseline != null)
            {
                try
                {
                    baselineFolder = SnapshotStore.ResolveBaseline(baseline, () => SnapshotStore.Root(programDirectory, environment));
                }
                catch (SnapshotException ex)
                {
                    log($"[ERROR] {ex.Message}");
                    return ExitUnusable;
                }
            }
            plan = new SnapshotRunPlan(mode, output, filter, baselineFolder, PartialRun: filter != null);
            return 0;
        }

        /// <summary>
        /// The exit code of a finished run: the unexpected <c>ERR_*</c> lines it logged and, when the plan names a baseline, how its
        /// shots compare. Every finding is written to <paramref name="log"/> first.
        /// </summary>
        public static int Finish(SnapshotRunPlan plan, ConsoleErrorWatch? watch, bool crashed, Action<string> log)
        {
            int exit = crashed ? ExitRunCrashed : 0;
            SnapshotRules rules;
            try
            {
                rules = SnapshotRules.Load(SnapshotRules.DefaultPath);
            }
            catch (InvalidDataException ex)
            {
                log($"[ERROR] {ex.Message}");
                rules = SnapshotRules.Strict;
                exit |= ExitUnusable;
            }

            if (watch != null)
            {
                var unexpected = watch.UnexpectedLines(rules);
                foreach (string line in unexpected) log($"[ERROR] ERR_SNAPSHOT_UNEXPECTED_ERROR_LINE: {line}");
                if (unexpected.Count > 0) exit |= ExitUnexpectedErrors;
            }

            if (plan.BaselineFolder != null)
            {
                if (!Directory.Exists(plan.OutputFolder))
                {
                    log($"[ERROR] ERR_SNAPSHOT_RUN_MISSING: the run wrote no folder {plan.OutputFolder}");
                    return exit | ExitDifferences;
                }
                try
                {
                    var report = SnapshotComparer.CompareFolders(plan.BaselineFolder, plan.OutputFolder, rules, plan.PartialRun);
                    foreach (string line in report.Lines()) log(line);
                    if (!report.Passed) exit |= ExitDifferences;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log($"[ERROR] ERR_SNAPSHOT_IO: {ex.Message}");
                    exit |= ExitUnusable;
                }
            }
            log(exit == 0 ? "[SUCCESS] snapshot run passed" : $"[ERROR] ERR_SNAPSHOT_RUN_FAILED: exit code {exit}");
            return exit;
        }

        /// <summary>Runs <c>--compare-snapshots</c> or <c>--approve-snapshots</c> and returns the process exit code.</summary>
        public static int RunOffline(string[] args, string programDirectory, Func<string, string?> environment, Action<string> log)
        {
            try
            {
                var positional = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
                var flags = args.Skip(1).Where(a => a.StartsWith("--", StringComparison.Ordinal)).ToList();
                Func<string> store = () => SnapshotStore.Root(programDirectory, environment);

                if (args[0] == CompareFlag)
                {
                    if (positional.Count != 2 || flags.Any(f => f != "--partial")) return UsageError("ERR_SNAPSHOT_USAGE", Usage[2], log);
                    string baseline = SnapshotStore.ResolveBaseline(positional[0], store);
                    string run = Path.GetFullPath(positional[1]);
                    if (!Directory.Exists(run)) throw new SnapshotException("ERR_SNAPSHOT_RUN_MISSING", $"{run} is not a folder");
                    var plan = new SnapshotRunPlan(SnapshotMode.VisualSnapshots, run, null, baseline, flags.Contains("--partial"));
                    return Finish(plan, watch: null, crashed: false, log);
                }

                if (positional.Count != 2 || flags.Any(f => f != "--replace")) return UsageError("ERR_SNAPSHOT_USAGE", Usage[3], log);
                string destination = SnapshotStore.Approve(Path.GetFullPath(positional[0]), positional[1], flags.Contains("--replace"), store());
                log($"[SUCCESS] snapshot baseline '{positional[1]}' now holds {Directory.EnumerateFiles(destination, "*.png").Count()} shots: {destination}");
                return 0;
            }
            catch (SnapshotException ex)
            {
                log($"[ERROR] {ex.Message}");
                return ExitUnusable;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"[ERROR] ERR_SNAPSHOT_IO: {ex.Message}");
                return ExitUnusable;
            }
        }

        private static int UsageError(string code, string usage, Action<string> log)
        {
            log($"[ERROR] {code}: {usage}");
            return ExitUsage;
        }
    }
}
