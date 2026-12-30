using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Rating.Skills;

namespace OpenRT.Rating
{
    /// <summary>The eight skill values of a chart at one playback rate, as the rating model weighs them.</summary>
    public readonly record struct SkillValues(
        double Stream,
        double Jack,
        double Chord,
        double Prec,
        double Ergo,
        double Disp,
        double Stam,
        double Type);

    /// <summary>Skill values of a chart and their combined strain total.</summary>
    internal readonly record struct StrainResult(double Total, SkillValues Skills);

    /// <summary>
    /// The strain calculator: turns a chart's notes into skill values.
    /// </summary>
    internal static class StrainCalculator
    {
        // Chord, stamina and precision weigh many sections, rewarding consistency; the rest weigh peaks.
        private const double SustainedDecay = 0.94;
        private const double PeakDecay = 0.72;

        private static readonly Playstyle[] Playstyles = { Playstyle.Index, Playstyle.Thumb };

        /// <summary>
        /// Reusable per-chart buffers shared across playback speeds so hand placements, Viterbi arrays,
        /// and normalized rows are allocated once per chart rather than once per speed.
        /// </summary>
        internal sealed class StrainWorkspace
        {
            public Posture.PostureWorkspace Posture { get; } = new();
            public List<Row> ActiveRows { get; } = new();
            public List<Row> RowPool { get; } = new();
            public List<RatingSection> ScaledSections { get; } = new();

            public Row RentRow(int poolIndex, double time)
            {
                if (poolIndex < RowPool.Count)
                {
                    Row reused = RowPool[poolIndex];
                    reused.Time = time;
                    reused.Notes.Clear();
                    return reused;
                }
                var created = new Row(time);
                RowPool.Add(created);
                return created;
            }
        }

        /// <summary>
        /// Skill values and strain total of a chart at <paramref name="rate"/> using pre-sorted notes and a
        /// reusable <paramref name="workspace"/>. Bit-identical to scaling, snapping, normalizing, and calling
        /// <see cref="Calculate(IReadOnlyList{RatingNote}, double, IReadOnlyList{RatingSection})"/>.
        /// </summary>
        public static StrainResult CalculateAtRate(
            RatingNote[] sortedChartNotes,
            int holdCount,
            double rate,
            double overallDifficulty,
            IReadOnlyList<RatingSection> chartSections,
            StrainWorkspace workspace)
        {
            double safeRate = ModUtils.SafeRate(rate);
            bool neutral = ModUtils.IsNeutral(safeRate);

            IReadOnlyList<RatingSection> sections;
            if (neutral || chartSections.Count == 0)
            {
                sections = chartSections;
            }
            else
            {
                var scaledSections = workspace.ScaledSections;
                scaledSections.Clear();
                if (scaledSections.Capacity < chartSections.Count)
                    scaledSections.Capacity = chartSections.Count;
                for (int i = 0; i < chartSections.Count; i++)
                {
                    RatingSection s = chartSections[i];
                    scaledSections.Add(s with { StartTime = s.StartTime / safeRate, EndTime = s.EndTime / safeRate });
                }
                sections = scaledSections;
            }

            double type = Typing.TypingSkill(sections, sortedChartNotes.Length - holdCount, holdCount);
            if (sortedChartNotes.Length == 0)
                return EmptyResult(type);

            var rows = workspace.ActiveRows;
            rows.Clear();
            int poolUsed = 0;

            double firstNoteTime = 0.0;
            double clusterTime = 0.0;
            double currentAllRowTime = 0.0;
            Row? currentRow = null;

            for (int i = 0; i < sortedChartNotes.Length; i++)
            {
                RatingNote note = sortedChartNotes[i];
                double start = neutral ? note.Start : note.Start / safeRate;
                double snappedStart;
                if (i == 0)
                {
                    clusterTime = start;
                    snappedStart = start;
                    firstNoteTime = snappedStart;
                    currentAllRowTime = snappedStart;
                }
                else
                {
                    if (start - clusterTime < ModUtils.SnapThresholdMs)
                        snappedStart = clusterTime;
                    else
                    {
                        clusterTime = start;
                        snappedStart = start;
                    }

                    if (Math.Abs(snappedStart - currentAllRowTime) >= Normalization.ChordToleranceMs)
                    {
                        if (currentRow != null && currentRow.Notes.Count > 0)
                            rows.Add(currentRow);
                        currentRow = null;
                        currentAllRowTime = snappedStart;
                    }
                }

                if (note.KeyIndex >= 0)
                {
                    currentRow ??= workspace.RentRow(poolUsed++, currentAllRowTime);
                    double duration = 0;
                    if (note.IsHold && note.End != 0)
                    {
                        double scaledEnd = neutral ? note.End : note.End / safeRate;
                        duration = Math.Max(0, scaledEnd - snappedStart);
                        if (duration < Normalization.MinHoldMs) duration = 0;
                    }
                    currentRow.Notes.Add(new RowNote(note.KeyIndex, duration, note.SnapRel));
                }
            }
            if (currentRow != null && currentRow.Notes.Count > 0)
                rows.Add(currentRow);

            if (rows.Count == 0)
                return EmptyResult(type);

            var timing = RunTimingPass(rows, firstNoteTime);
            Fingering? cheapest = null;
            foreach (var playstyle in Playstyles)
            {
                var fingering = Posture.SolveFingering(rows, playstyle, workspace.Posture);
                if (cheapest == null || fingering.Cost < cheapest.Cost) cheapest = fingering;
            }
            var finger = RunFingerPass(rows, cheapest!, firstNoteTime);

            double Aggregate(PeakRuns peaks, double decay) => Normalization.AggregatePeaks(peaks, decay);
            return WeighResults(
                stream: Aggregate(finger.Stream, PeakDecay),
                jack: Aggregate(finger.Jack, PeakDecay),
                chord: Aggregate(timing.Chord, SustainedDecay),
                prec: Aggregate(timing.Prec, SustainedDecay),
                ergo: Aggregate(finger.Ergo, PeakDecay),
                disp: Aggregate(finger.Disp, PeakDecay),
                stam: Aggregate(timing.Stam, SustainedDecay),
                overallDifficulty,
                type);
        }

        /// <summary>
        /// Skill values and strain total of a chart.
        /// </summary>
        /// <param name="rawNotes">Chart notes annotated with rhythm snaps, in the time of the rate being rated.</param>
        /// <param name="overallDifficulty">Overall difficulty at that rate.</param>
        /// <param name="sections">The chart's typing sections, scaled to the same rate as the notes.</param>
        public static StrainResult Calculate(IReadOnlyList<RatingNote> rawNotes, double overallDifficulty, IReadOnlyList<RatingSection> sections)
        {
            int holdCount = rawNotes.Count(n => n.IsHold);
            double type = Typing.TypingSkill(sections, rawNotes.Count - holdCount, holdCount);

            // Flams closer than 20 ms are chords, not impossibly fast streams.
            var snappedNotes = ModUtils.SnapNotes(rawNotes);
            var allRows = Normalization.NormalizeNotes(snappedNotes);
            if (allRows.Count == 0) return EmptyResult(type);

            double firstNoteTime = allRows[0].Time;

            // Keys outside the layout are dropped (every playstyle maps the same keys).
            var rows = new List<Row>(allRows.Count);
            foreach (var allRow in allRows)
            {
                var row = new Row(allRow.Time);
                foreach (var note in allRow.Notes)
                {
                    if (note.KeyIndex >= 0) row.Notes.Add(note);
                }
                if (row.Notes.Count > 0) rows.Add(row);
            }
            if (rows.Count == 0) return EmptyResult(type);

            // Timing skills see only timing and chord sizes: rated once. Finger skills are rated on the
            // playstyle whose fingering costs least over the whole chart (a player keeps one playstyle
            // through a chart).
            var timing = RunTimingPass(rows, firstNoteTime);
            Fingering? cheapest = null;
            foreach (var playstyle in Playstyles)
            {
                var fingering = Posture.SolveFingering(rows, playstyle);
                if (cheapest == null || fingering.Cost < cheapest.Cost) cheapest = fingering;
            }
            var finger = RunFingerPass(rows, cheapest!, firstNoteTime);

            double Aggregate(PeakRuns peaks, double decay) => Normalization.AggregatePeaks(peaks, decay);
            return WeighResults(
                stream: Aggregate(finger.Stream, PeakDecay),
                jack: Aggregate(finger.Jack, PeakDecay),
                chord: Aggregate(timing.Chord, SustainedDecay),
                prec: Aggregate(timing.Prec, SustainedDecay),
                ergo: Aggregate(finger.Ergo, PeakDecay),
                disp: Aggregate(finger.Disp, PeakDecay),
                stam: Aggregate(timing.Stam, SustainedDecay),
                overallDifficulty,
                type);
        }

        private static (PeakRuns Chord, PeakRuns Prec, PeakRuns Stam) RunTimingPass(List<Row> rows, double startTime)
        {
            var chord = new ChordStreamSkill();
            var prec = new PrecisionSkill();
            var stam = new StaminaSkill();
            var skills = new Skill[] { chord, prec, stam };
            foreach (var skill in skills) skill.SetStartTime(startTime);

            var context = new SkillContext();
            Row? prevRow = null;
            foreach (var row in rows)
            {
                foreach (var skill in skills) skill.Process(row, prevRow, context);
                prevRow = row;
            }
            return (chord.Finish(), prec.Finish(), stam.Finish());
        }

        /// <summary>
        /// One pass over the rows with fresh skills: each row is pressed with its own fingers and the
        /// skills see its shape and shift costs.
        /// </summary>
        private static (PeakRuns Stream, PeakRuns Jack, PeakRuns Ergo, PeakRuns Disp) RunFingerPass(List<Row> rows, Fingering fingering, double startTime)
        {
            var stream = new StreamSkill();
            var jack = new JackSpeedSkill();
            var ergo = new ErgonomicsSkill();
            var disp = new DisplacementSkill();
            var skills = new Skill[] { stream, jack, ergo, disp };
            foreach (var skill in skills) skill.SetStartTime(startTime);

            var context = new SkillContext();
            Row? prevRow = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                context.RowFingers = fingering.Fingers[i];
                context.RowShape = fingering.Shape[i];
                context.RowShift = fingering.Shift[i];
                foreach (var skill in skills) skill.Process(row, prevRow, context);
                foreach (var note in row.Notes)
                {
                    context.FingerState.Update(context.FingerOf(note.KeyIndex), row.Time, KeyLayout.Row(note.KeyIndex), note.Duration);
                }
                prevRow = row;
            }
            return (stream.Finish(), jack.Finish(), ergo.Finish(), disp.Finish());
        }

        /// <summary>Skill values from aggregated strains; typing is reported as is and kept out of the total.</summary>
        private static StrainResult WeighResults(double stream, double jack, double chord, double prec, double ergo, double disp, double stam, double od, double type)
        {
            double odScale = 1 + 0.04 * (od - 5);

            double streamValue = Math.Sqrt(stream) * 0.50;
            double jackValue = Math.Sqrt(jack) * 0.65;
            double chordValue = Math.Sqrt(chord) * 0.75;
            double precValue = Math.Sqrt(prec) * 0.60 * odScale;
            double ergoValue = Math.Sqrt(ergo) * 0.55;
            double dispValue = Math.Sqrt(disp) * 0.50;
            double stamValue = Math.Sqrt(stam) * 0.60;

            // The strongest skill counts fully and each weaker one less (diminishing returns).
            double[] ranked = { streamValue, jackValue, chordValue, precValue, ergoValue, dispValue, stamValue };
            Array.Sort(ranked);
            Array.Reverse(ranked);
            double[] weights = { 1.0, 0.95, 0.85, 0.75, 0.65, 0.55, 0.45 };
            double total = ranked[0];
            for (int i = 1; i < ranked.Length; i++)
            {
                if (ranked[i] != 0) total += ranked[i] * weights[i];
            }

            return new StrainResult(total, new SkillValues(streamValue, jackValue, chordValue, precValue, ergoValue, dispValue, stamValue, type));
        }

        private static StrainResult EmptyResult(double type) => new(0, new SkillValues(0, 0, 0, 0, 0, 0, 0, type));
    }
}
