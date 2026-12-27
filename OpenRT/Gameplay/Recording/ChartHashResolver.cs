using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Gameplay.Recording
{
    /// <summary>
    /// Resolves a chart's 64-character lowercase SHA-256 identity (<c>ChartHash</c>) for both native
    /// <c>.ortm</c> charts and unconverted <c>.rtm</c> charts, matching <see cref="OrtmConverter"/>'s
    /// canonical CBOR encoding bit-for-bit.
    /// </summary>
    public static class ChartHashResolver
    {
        /// <summary>Whether <paramref name="hex"/> is a 64-character lowercase hexadecimal SHA-256 digest.</summary>
        public static bool IsValidHex(string? hex)
        {
            if (hex is null || hex.Length != ChartIdentity.HexLength)
                return false;

            for (int i = 0; i < hex.Length; i++)
            {
                char c = hex[i];
                bool isLowerHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isLowerHex)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Returns <paramref name="diff"/>'s valid 64-character lowercase hex <c>ChartHash</c>. When not already
        /// cached, encodes the chart's timing points and play map canonically via <see cref="OrtmPackage.EncodeMapCbor"/>,
        /// caches the computed hash on <see cref="BeatmapDifficulty.ChartHash"/>, and returns it. Returns <c>null</c>
        /// cleanly when the chart is unloaded, uses keys outside the 41-key layout, or fails canonical map validation; for a
        /// loaded chart <see cref="BeatmapDifficulty.HasNoIdentity"/> then says so.
        /// </summary>
        public static string? Resolve(BeatmapSet? set, BeatmapDifficulty diff)
        {
            ArgumentNullException.ThrowIfNull(diff);

            if (IsValidHex(diff.ChartHash))
                return diff.ChartHash;

            if (!diff.IsLoaded)
                return null;

            string? hash = ComputeLoaded(set, diff);
            diff.HasNoIdentity = hash == null;
            if (hash != null)
                diff.ChartHash = hash;
            return hash;
        }

        private static string? ComputeLoaded(BeatmapSet? set, BeatmapDifficulty diff)
        {
            BeatmapSet? effectiveSet = set ?? diff.ParentSet;
            var timingPoints = BuildTimingPoints(effectiveSet, diff);
            if (timingPoints is null)
                return null;

            var chart = BuildChart(diff);
            if (chart is null)
                return null;

            // Only timingPoints (map[17]) and chart.play (map[18][0][4]) enter ChartIdentity; minimal
            // metadata avoids failing on unrelated oversized strings in unconverted .rtm sets.
            var map = new OrtmMap
            {
                Title = "",
                Artist = "",
                Mapper = "",
                Audio = "audio.mp3",
                TimingPoints = timingPoints,
                Charts = new List<OrtmChart> { chart }
            };

            try
            {
                OrtmPackage.EncodeMapCbor(map);
            }
            catch (InvalidDataException)
            {
                return null;
            }

            return IsValidHex(chart.ChartHash) ? chart.ChartHash : null;
        }

        private static List<OrtmTimingPoint>? BuildTimingPoints(BeatmapSet? set, BeatmapDifficulty diff)
        {
            List<TimingPoint>? sourcePoints = null;
            if (diff.TimingPoints is { Count: > 0 })
                sourcePoints = diff.TimingPoints;
            else if (set?.TimingPoints is { Count: > 0 })
                sourcePoints = set.TimingPoints;
            else if (set?.Meta.TimingPoints is { Count: > 0 })
                sourcePoints = set.Meta.TimingPoints;

            if (sourcePoints is { Count: > 0 })
            {
                if (sourcePoints.Count > OrtmPackage.MaxTimingPoints)
                    return null;

                // RtmParser.TimingPointsFor synthesizes one point with Offset == null and TimeSeconds == null when
                // meta.json has no timingPoints array; OrtmConverter encodes that fallback with SecondsOnly == false.
                bool fromMetaTimingPoints = set?.Meta.TimingPoints is { Count: > 0 };
                var points = new List<OrtmTimingPoint>(sourcePoints.Count);

                for (int i = 0; i < sourcePoints.Count; i++)
                {
                    var tp = sourcePoints[i];
                    if (tp is null || !double.IsFinite(tp.Bpm) || tp.Bpm < 0.0)
                        return null;
                    if (tp.TimeSeconds is double rawSec && !double.IsFinite(rawSec))
                        return null;

                    long timeTicks;
                    double? exactSeconds;
                    bool secondsOnly;

                    if (tp.Offset is TimeSpan offset)
                    {
                        timeTicks = offset.Ticks;
                        exactSeconds = tp.TimeSeconds;
                        secondsOnly = false;
                    }
                    else if (tp.TimeSeconds is double seconds)
                    {
                        timeTicks = ChartTime.FromSeconds(seconds).Ticks;
                        exactSeconds = seconds;
                        secondsOnly = true;
                    }
                    else
                    {
                        timeTicks = tp.Time.Ticks;
                        exactSeconds = null;
                        secondsOnly = fromMetaTimingPoints;
                    }

                    int num = 4;
                    int den = 4;
                    if (tp.TimeSignature is { Length: 2 } ts && ts[0] >= 1 && ts[1] >= 1)
                    {
                        num = ts[0];
                        den = ts[1];
                    }

                    points.Add(new OrtmTimingPoint
                    {
                        TimeTicks = timeTicks,
                        Bpm = tp.Bpm,
                        MeterNumerator = num,
                        MeterDenominator = den,
                        ExactSeconds = exactSeconds,
                        SecondsOnly = secondsOnly
                    });
                }

                // Stable sort preserves listed order for points sharing a start tick, matching OrtmConverter.
                return points.OrderBy(p => p.TimeTicks).ToList();
            }

            long fallbackOffset = set?.Meta.Offset.Ticks ?? 0L;
            double rawBpm = set?.Meta.Bpm ?? 120.0;
            if (!double.IsFinite(rawBpm))
                return null;
            double fallbackBpm = rawBpm > 0.0 ? rawBpm : 120.0;

            return new List<OrtmTimingPoint>
            {
                new()
                {
                    TimeTicks = fallbackOffset,
                    Bpm = fallbackBpm,
                    MeterNumerator = 4,
                    MeterDenominator = 4
                }
            };
        }

        private static OrtmChart? BuildChart(BeatmapDifficulty diff)
        {
            if (!double.IsFinite(diff.OverallDifficulty))
                return null;

            var rawNotes = diff.Notes ?? new List<HitNote>();
            if (rawNotes.Count > OrtmPackage.MaxNotesPerChart)
                return null;

            var notes = new List<OrtmNote>(rawNotes.Count);
            for (int i = 0; i < rawNotes.Count; i++)
            {
                var note = rawNotes[i];
                if (note is null)
                    return null;

                if (!FormatKeys.TryFromPlayfield(note.Key, out byte keyNum))
                    return null;

                long startTicks = note.StartTime.Ticks;
                var kind = ToOrtmNoteKind(note.Type);
                long holdLengthTicks = 0;
                var holdFlags = OrtmHoldFlags.None;

                if (kind == OrtmNoteKind.Hold)
                {
                    if (!TryComputeHoldLengthTicks(note, startTicks, out holdLengthTicks))
                        return null;
                    if (note.CatchStart) holdFlags |= OrtmHoldFlags.CatchStart;
                    if (note.CatchEnd) holdFlags |= OrtmHoldFlags.CatchEnd;
                }

                notes.Add(new OrtmNote(startTicks, keyNum, kind, holdLengthTicks, holdFlags));
            }

            var rawSections = diff.TypingSections ?? new List<TypingSection>();
            if (rawSections.Count > OrtmPackage.MaxTypingSectionsPerChart)
                return null;

            var sections = new List<OrtmTypingSection>(rawSections.Count);
            for (int i = 0; i < rawSections.Count; i++)
            {
                var section = rawSections[i];
                if (section is null)
                    return null;

                long startTicks = section.StartTime.Ticks;
                long endTicks = section.EndTime.Ticks;
                Int128 length = (Int128)endTicks - startTicks;
                if (length < 0 || length > OrtmPackage.MaxTimeMagnitudeTicks)
                    return null;

                sections.Add(new OrtmTypingSection(startTicks, (long)length, section.Text ?? ""));
            }

            return new OrtmChart
            {
                Name = "",
                OverallDifficulty = diff.OverallDifficulty,
                Notes = notes.OrderBy(n => n.StartTicks).ToList(),
                TypingSections = sections.OrderBy(s => s.StartTicks).ToList()
            };
        }

        private static bool TryComputeHoldLengthTicks(HitNote note, long startTicks, out long holdLengthTicks)
        {
            holdLengthTicks = 0;

            if (note.EndTime is TimeSpan endTime)
            {
                Int128 diff = (Int128)endTime.Ticks - startTicks;
                if (diff <= 0 || diff > OrtmPackage.MaxTimeMagnitudeTicks)
                    return false;
                holdLengthTicks = (long)diff;
                return true;
            }

            if (note.Duration is TimeSpan duration)
            {
                long durTicks = duration.Ticks;
                if (durTicks <= 0)
                    return false;

                Int128 end = (Int128)startTicks + durTicks;
                if (end > OrtmPackage.MaxTimeMagnitudeTicks) end = OrtmPackage.MaxTimeMagnitudeTicks;
                if (end < -OrtmPackage.MaxTimeMagnitudeTicks) end = -OrtmPackage.MaxTimeMagnitudeTicks;
                Int128 diff = end - startTicks;
                if (diff <= 0 || diff > OrtmPackage.MaxTimeMagnitudeTicks)
                    return false;

                holdLengthTicks = (long)diff;
                return true;
            }

            return false;
        }

        private static OrtmNoteKind ToOrtmNoteKind(NoteType type) => type switch
        {
            NoteType.Hold => OrtmNoteKind.Hold,
            NoteType.Catch => OrtmNoteKind.Catch,
            NoteType.Typing => OrtmNoteKind.Typing,
            _ => OrtmNoteKind.Tap
        };
    }
}
