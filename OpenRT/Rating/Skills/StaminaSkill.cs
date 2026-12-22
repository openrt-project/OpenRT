using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>Endurance: effort above a comfort baseline accumulates and recovers slowly.</summary>
    internal sealed class StaminaSkill : Skill
    {
        private const int MaxHistory = 10;

        // Below this intensity the player is effectively recovering.
        private const double EffortThreshold = 7.0;

        private readonly List<double> history = new();

        // A decay factor close to 1 per second means strain persists for a long time.
        public StaminaSkill() : base(0.97)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            double dt = Math.Max((row.Time - prevRow.Time) / 1000.0, 0.001);

            // A short window gives the current effort level.
            history.Add(dt);
            if (history.Count > MaxHistory) history.RemoveAt(0);

            double sum = 0;
            foreach (double d in history) sum += d;
            double avgDt = sum / history.Count;
            double nps = 1 / avgDt;
            int density = row.Notes.Count;

            // Chords drain stamina significantly faster than single notes.
            double intensity = nps * Math.Pow(density, 1.6);
            if (intensity <= EffortThreshold) return 0;

            return (intensity - EffortThreshold) * 0.08;
        }
    }
}
