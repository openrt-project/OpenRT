using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenRT.Snapshots
{
    /// <summary>How one shot compared with its baseline.</summary>
    public enum ShotVerdict
    {
        /// <summary>No pixel differs.</summary>
        Same,

        /// <summary>Some pixels differ, within the shot's tolerance.</summary>
        Allowed,

        /// <summary>The shot is on the noisy list and differs beyond its tolerance; reported, never a failure.</summary>
        Noisy,

        /// <summary>More pixels differ than the shot's tolerance allows.</summary>
        Different,

        /// <summary>The two images have different sizes, so no pixel comparison is possible.</summary>
        SizeMismatch,

        /// <summary>The baseline has the shot and the run does not.</summary>
        OnlyInBaseline,

        /// <summary>The run has the shot and the baseline does not.</summary>
        OnlyInRun,

        /// <summary>One of the two files could not be read as an image.</summary>
        Unreadable
    }

    /// <summary>The outcome for one shot (<see cref="Name"/> has no <c>NN-</c> prefix or extension).</summary>
    /// <param name="DifferingPixels">Pixels beyond the threshold among the <paramref name="ComparedPixels"/>; zero when no comparison was made.</param>
    /// <param name="ComparedPixels">Pixels left after the masks.</param>
    /// <param name="Detail">A reason for a verdict that has no pixel counts (sizes, a read error); empty otherwise.</param>
    public sealed record ShotResult(string Name, ShotVerdict Verdict, long DifferingPixels, long ComparedPixels, double MaxDifferingShare, string Detail = "", string? DiffImagePath = null)
    {
        public double DifferingShare => ComparedPixels == 0 ? 0.0 : (double)DifferingPixels / ComparedPixels;
    }

    /// <summary>Every shot's outcome from comparing a run with a baseline, and the process exit code that follows from them.</summary>
    public sealed class SnapshotReport
    {
        public IReadOnlyList<ShotResult> Shots { get; }

        public SnapshotReport(IReadOnlyList<ShotResult> shots)
        {
            Shots = shots;
        }

        public int Count(ShotVerdict verdict) => Shots.Count(shot => shot.Verdict == verdict);

        /// <summary>The shots that fail the run: everything except same, allowed and noisy.</summary>
        public IEnumerable<ShotResult> Failures => Shots.Where(shot => shot.Verdict is not (ShotVerdict.Same or ShotVerdict.Allowed or ShotVerdict.Noisy));

        public bool Passed => !Failures.Any();

        /// <summary>
        /// The report as log lines: one summary line, then one line per shot that is not the same. Failures carry an
        /// <c>ERR_SNAPSHOT_*</c> code and an <c>[ERROR]</c> tag; allowed and noisy differences are <c>[INFO]</c> lines.
        /// </summary>
        public IEnumerable<string> Lines()
        {
            yield return string.Create(CultureInfo.InvariantCulture,
                $"[INFO] snapshot comparison: {Shots.Count} shots, {Count(ShotVerdict.Same)} same, {Count(ShotVerdict.Allowed)} allowed, {Count(ShotVerdict.Noisy)} noisy, {Count(ShotVerdict.Different) + Count(ShotVerdict.SizeMismatch) + Count(ShotVerdict.Unreadable)} different, {Count(ShotVerdict.OnlyInBaseline)} missing from the run, {Count(ShotVerdict.OnlyInRun)} not in the baseline");

            foreach (var shot in Shots.Where(shot => shot.Verdict != ShotVerdict.Same).OrderBy(shot => shot.Verdict).ThenBy(shot => shot.Name, StringComparer.Ordinal))
            {
                string diff = shot.DiffImagePath == null ? "" : $", diff image {shot.DiffImagePath}";
                string pixels = string.Create(CultureInfo.InvariantCulture,
                    $"{shot.DifferingPixels} of {shot.ComparedPixels} pixels differ ({shot.DifferingShare:P3}), allowed {shot.MaxDifferingShare:P3}{diff}");
                yield return shot.Verdict switch
                {
                    ShotVerdict.Allowed => $"[INFO] snapshot allowed: {shot.Name}: {pixels}",
                    ShotVerdict.Noisy => $"[INFO] snapshot noisy: {shot.Name}: {(shot.Detail.Length > 0 ? shot.Detail : pixels)}",
                    ShotVerdict.Different => $"[ERROR] ERR_SNAPSHOT_DIFFERENT: {shot.Name}: {pixels}",
                    ShotVerdict.SizeMismatch => $"[ERROR] ERR_SNAPSHOT_SIZE_MISMATCH: {shot.Name}: {shot.Detail}",
                    ShotVerdict.OnlyInBaseline => $"[ERROR] ERR_SNAPSHOT_MISSING: {shot.Name}: in the baseline, not in the run",
                    ShotVerdict.OnlyInRun => $"[ERROR] ERR_SNAPSHOT_EXTRA: {shot.Name}: in the run, not in the baseline",
                    ShotVerdict.Unreadable => $"[ERROR] ERR_SNAPSHOT_UNREADABLE: {shot.Name}: {shot.Detail}",
                    _ => $"[INFO] snapshot {shot.Verdict}: {shot.Name}"
                };
            }
        }
    }
}
