using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>Burst speed of single notes on varied fingers, discounted for rolls and unstable rhythm.</summary>
    internal sealed class StreamSkill : Skill
    {
        // Window size for averaging the speed.
        private const int MaxHistory = 12;

        private readonly PatternAnalyzer patternAnalyzer = new();
        private readonly List<double> deltaHistory = new();

        // Fast decay for burst speed detection.
        public StreamSkill() : base(0.15)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            double dt = Math.Max((row.Time - prevRow.Time) / 1000.0, 0.001);

            // Long breaks reset the window so they do not skew the average.
            if (dt > 1.0) deltaHistory.Clear();

            deltaHistory.Add(dt);
            if (deltaHistory.Count > MaxHistory) deltaHistory.RemoveAt(0);

            // Early notes use the raw gap; stability needs a filled window.
            double effectiveNps = 1 / dt;

            if (deltaHistory.Count >= 4)
            {
                double sum = 0;
                foreach (double d in deltaHistory) sum += d;
                double avgDt = sum / deltaHistory.Count;
                double stdev = Math.Sqrt(RatingMath.Variance(deltaHistory));

                // Coefficient of variation: low is a stable stream (0.0 - 0.2), high is jitter or a gallop (> 0.3).
                double cv = stdev / avgDt;

                // The windowed average smooths out micro-pauses.
                effectiveNps = 1 / avgDt;

                // Complex rhythms belong in precision, not raw speed: 0.2 CV keeps 1.0x, 0.5 CV gives 0.7x.
                double stabilityPenalty = Math.Max(0.4, 1.0 - Math.Max(0, cv - 0.1) * 1.5);
                effectiveNps *= stabilityPenalty;
            }

            // Chords are handled by the chord skill.
            if (row.Notes.Count > 1) return 0;

            var note = row.Notes[0];
            int finger = context.FingerOf(note.KeyIndex);

            // A finger used again within 180 ms makes a jack, not a stream.
            var fingerObj = context.FingerState.Get(finger);
            if (row.Time - fingerObj.LastTime < 180) return 0;

            double patternMod = patternAnalyzer.Analyze(finger, context.FingerState, row.Time);

            // Rolls are easier than trills and streams; uncomfortable patterns get a slight capped boost.
            if (patternMod < 1.0) effectiveNps *= Math.Pow(patternMod, 2.5);
            else effectiveNps *= Math.Min(1.1, patternMod);

            // Logarithmic scaling from a base speed.
            const double npsBase = 7.0;
            if (effectiveNps <= npsBase) return 0;

            return Math.Log2(effectiveNps / npsBase) * 8.5;
        }
    }
}
