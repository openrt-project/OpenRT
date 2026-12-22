using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>
    /// Rhythm complexity from RhythmTyper's own snaps, charged only where the gap between rows changes:
    /// entering a triplet-family row, switching between the binary and triplet families, changing snap
    /// within a family, and unsnapped notes. Each row's cost is capped, then scaled by the row's speed
    /// (also capped).
    ///
    /// A snap is relative to the mapper's declared bpm (a 1/8 stream at 150 bpm is the same chart as a
    /// 1/4 stream at 300 bpm), so binary snaps cost nothing by themselves; speed is the stream and
    /// stamina skills' job. Precision prices what changes how a rhythm must be read.
    /// </summary>
    internal sealed class PrecisionSkill : Skill
    {
        private static readonly HashSet<int> Ternary = new() { 3, 6, 12 };

        private enum Family
        {
            Binary = 0,
            Ternary = 1,
            None = 2,
        }

        private const double TernaryCost = 1.0;
        private const double UnsnappedCost = 2.0;
        private const double CrossFamilyCost = 2.0;

        // Per halving or doubling of the snap within one family.
        private const double LevelChangeCost = 0.5;
        private const double MaxLevelChangeCost = 1.0;
        private const double MaxRowCost = 4.0;
        private const double MaxSpeedFactor = 3.0;
        private const double StrainScale = 5.0;

        // Rows further apart than this start a new phrase: no change is charged across a rest.
        private const double RestMs = 1000.0;

        // A gap within this ratio of the previous gap continues the same rhythm. Snap labels can still
        // differ along it: a steady stream off the grid (common when a chart's bpm is slightly wrong)
        // lands on grid points by chance, and none of that is a change the player must read.
        private const double SteadyRatio = 0.05;

        private int? prevSnap;
        private double? prevDt;

        public PrecisionSkill() : base(0.12)
        {
        }

        private static Family FamilyOf(int snap) => snap == 0 ? Family.None : Ternary.Contains(snap) ? Family.Ternary : Family.Binary;

        /// <summary>
        /// The row's snap: the least demanding snap among its notes. A row can merge notes up to 20 ms
        /// apart (a flam), and the later note of a flam is usually off the grid, but a flam is played as
        /// a chord.
        /// </summary>
        internal static int RowSnap(Row row)
        {
            int? best = null;
            foreach (var note in row.Notes)
            {
                if (best == null || FamilyOf(note.SnapRel) < FamilyOf(best.Value)) best = note.SnapRel;
            }
            return best ?? 0;
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            int snap = RowSnap(row);
            if (prevRow == null)
            {
                prevSnap = snap;
                return 0;
            }

            // The first gap sets the rhythm, so it has no earlier rhythm to change.
            double dt = Math.Max(1, row.Time - prevRow.Time);
            bool steady = prevDt == null || Math.Abs(dt / prevDt.Value - 1) <= SteadyRatio;
            int? prev = prevSnap;
            prevSnap = snap;
            prevDt = dt;
            if (steady) return 0;

            double cost = 0;
            if (FamilyOf(snap) == Family.Ternary) cost += TernaryCost;
            if (snap == 0) cost += UnsnappedCost;

            // A relative snap of 1 means a beat or more to both neighbours: an isolated note, whose
            // neighbours' snaps are not a change of rhythm.
            if (dt <= RestMs && prev != null && prev != snap && prev != 1 && snap != 1 && prev != 0 && snap != 0)
            {
                if (FamilyOf(prev.Value) != FamilyOf(snap)) cost += CrossFamilyCost;
                else cost += Math.Min(MaxLevelChangeCost, LevelChangeCost * Math.Abs(Math.Log2((double)prev.Value / snap)));
            }
            if (cost == 0) return 0;

            double nps = 1000 / dt;
            double speed = Math.Min(MaxSpeedFactor, Math.Max(1.0, Math.Pow(nps / 4, 0.6)));
            return StrainScale * Math.Min(MaxRowCost, cost) * speed;
        }
    }
}
