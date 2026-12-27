using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The scroll speed of an osu!mania chart over time, as osu!lazer has it (<c>DrawableScrollingRuleset</c> with
    /// <c>RelativeScaleBeatLengths</c>): the speed change in force, times the map's most common beat length divided by the
    /// beat length in force. The player's own scroll speed is therefore that of the most common tempo.
    /// </summary>
    internal static class ManiaScrollSpeed
    {
        // Speeds closer than this, relative to the speed, look the same.
        private const double SameWithin = 1e-5;

        // How long before time 0, or before an earlier first point, the first speed is made to start.
        private const long LeadInTicks = 60 * TimeSpan.TicksPerSecond;

        /// <summary>
        /// The points of the chart's scroll speed curve, which is 1 before its first point. <paramref name="greenLines"/>
        /// are the speed changes as the file writes them, sorted by time; they are returned as they are where they already
        /// describe the curve up to the last note, so that a chart that scrolled right keeps its identity.
        /// </summary>
        public static List<OrtmScrollVelocity> Points(
            ManiaControlPoints controlPoints,
            List<OrtmScrollVelocity> greenLines,
            List<OrtmNote> notes)
        {
            long? lastNoteTicks = notes.Count > 0 ? notes.Max(note => note.EndTicks) : null;
            var steps = Steps(controlPoints, lastNoteTicks);
            return Describes(greenLines, steps, lastNoteTicks) ? greenLines : Written(steps);
        }

        // The speed from each control point on, up to the last note, after which nothing is left to show.
        private static List<OrtmScrollVelocity> Steps(ManiaControlPoints controlPoints, long? lastNoteTicks)
        {
            var tempos = controlPoints.Tempos();
            var changes = controlPoints.ScrollSpeeds();
            double lastMs = lastNoteTicks is { } ticksOfLast
                ? ticksOfLast / (double)TimeSpan.TicksPerMillisecond
                : tempos.Count > 0 ? tempos[^1].TimeMs : 0;
            double common = MostCommonBeatLength(tempos, lastMs);

            var steps = new List<OrtmScrollVelocity>();
            double beatLength = ManiaControlPoints.DefaultBeatLength, change = 1.0;
            for (int t = 0, c = 0; t < tempos.Count || c < changes.Count;)
            {
                double timeMs = Math.Min(
                    t < tempos.Count ? tempos[t].TimeMs : double.MaxValue,
                    c < changes.Count ? changes[c].TimeMs : double.MaxValue);
                if (t < tempos.Count && tempos[t].TimeMs == timeMs) beatLength = tempos[t++].BeatLength;
                if (c < changes.Count && changes[c].TimeMs == timeMs) change = changes[c++].Speed;

                long ticks = ChartTime.FromMilliseconds(timeMs).Ticks;
                if (ticks > lastNoteTicks) break;
                // The ratio first: at the common tempo it is 1, but for that beat length being rounded to 0.001 ms.
                var step = new OrtmScrollVelocity(ticks, change * (common / beatLength));
                if (steps.Count > 0 && steps[^1].TimeTicks == ticks) steps[^1] = step;
                else steps.Add(step);
            }
            return steps;
        }

        // The beat length that lasts longest up to the last note, as Beatmap.GetMostCommonBeatLength finds it.
        private static double MostCommonBeatLength(IReadOnlyList<(double TimeMs, double BeatLength)> tempos, double lastMs)
        {
            if (tempos.Count == 0) return ManiaControlPoints.DefaultBeatLength;

            var common = tempos
                .Select((tempo, i) => (tempo.BeatLength, Lasts: tempo.TimeMs > lastMs
                    ? 0
                    // The first tempo counts from time 0, as in osu!stable.
                    : (i == tempos.Count - 1 ? lastMs : tempos[i + 1].TimeMs) - (i == 0 ? 0 : tempo.TimeMs)))
                .GroupBy(tempo => Math.Round(tempo.BeatLength * 1000) / 1000)
                .Select(group => (BeatLength: group.Key, Lasts: group.Sum(tempo => tempo.Lasts)))
                .OrderByDescending(group => group.Lasts)
                .First();
            return Math.Clamp(common.BeatLength, tempos.Min(tempo => tempo.BeatLength), tempos.Max(tempo => tempo.BeatLength));
        }

        // Whether the green lines alone give the speed of the steps at every time up to the last note. The first step's
        // speed holds before it too.
        private static bool Describes(List<OrtmScrollVelocity> greenLines, List<OrtmScrollVelocity> steps, long? lastNoteTicks)
        {
            double wanted = steps.Count > 0 ? steps[0].Multiplier : 1.0;
            double written = 1.0;
            if (!Same(written, wanted)) return false;

            for (int g = 0, s = 0; g < greenLines.Count || s < steps.Count;)
            {
                long ticks = Math.Min(
                    g < greenLines.Count ? greenLines[g].TimeTicks : long.MaxValue,
                    s < steps.Count ? steps[s].TimeTicks : long.MaxValue);
                if (ticks > lastNoteTicks) break;
                while (g < greenLines.Count && greenLines[g].TimeTicks == ticks) written = greenLines[g++].Multiplier;
                if (s < steps.Count && steps[s].TimeTicks == ticks) wanted = steps[s++].Multiplier;
                if (!Same(written, wanted)) return false;
            }
            return true;
        }

        private static List<OrtmScrollVelocity> Written(List<OrtmScrollVelocity> steps)
        {
            var points = new List<OrtmScrollVelocity>();
            double held = 1.0;
            if (steps.Count > 0 && !Same(held, steps[0].Multiplier))
            {
                held = steps[0].Multiplier;
                points.Add(new OrtmScrollVelocity(Math.Min(0, steps[0].TimeTicks) - LeadInTicks, held));
            }
            foreach (var step in steps)
            {
                if (step.Multiplier == held) continue;
                held = step.Multiplier;
                points.Add(step);
            }
            return points;
        }

        private static bool Same(double a, double b) => Math.Abs(a - b) <= SameWithin * Math.Max(a, b);
    }
}
