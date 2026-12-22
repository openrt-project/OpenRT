using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Rating.Skills
{
    /// <summary>Sustained speed of chords: rows that stay dense, weighted by how fast they come.</summary>
    internal sealed class ChordStreamSkill : Skill
    {
        // Long enough to capture sustained density rather than one wide chord.
        private const int MaxHistory = 6;

        private readonly List<int> densityHistory = new();

        public ChordStreamSkill() : base(0.12)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            double dt = Math.Max((row.Time - prevRow.Time) / 1000.0, 0.02);
            double nps = 1 / dt;

            densityHistory.Add(row.Notes.Count);
            if (densityHistory.Count > MaxHistory) densityHistory.RemoveAt(0);

            double sum = 0;
            foreach (int density in densityHistory) sum += density;
            double avgDensity = sum / densityHistory.Count;

            // Must be consistently dense to count.
            if (avgDensity < 1.1) return 0;

            // 1.8^n: 2 notes weigh 3.24x, 3 notes 5.83x, 4 notes 10.5x. High-speed chords are exponential.
            double densityWeight = Math.Pow(1.8, avgDensity);
            double speedWeight = Math.Pow(nps, 1.1);

            return densityWeight * speedWeight * 0.20;
        }
    }
}
