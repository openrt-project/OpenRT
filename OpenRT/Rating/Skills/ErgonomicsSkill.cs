using System;

namespace OpenRT.Rating.Skills
{
    /// <summary>
    /// Biomechanical awkwardness. High strain for inversions, split hands, anchored trills, and chords a
    /// hand reaches over several rows against its natural angle (the row's chord shape cost from the
    /// posture model). Low strain for alternation and rolls.
    /// </summary>
    internal sealed class ErgonomicsSkill : Skill
    {
        // Shape costs grow with the row's speed (capped): slow chords leave time to set the hands.
        private const double MaxShapeSpeedFactor = 3.0;

        private readonly PatternAnalyzer patternAnalyzer = new();

        public ErgonomicsSkill() : base(0.20)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            var fingerState = context.FingerState;
            double totalStrain = 0;

            foreach (var note in row.Notes)
            {
                int finger = context.FingerOf(note.KeyIndex);

                // Roll versus inversion: above 1 is awkward and adds strain, below 1 is comfortable and adds none.
                double patternMod = patternAnalyzer.Analyze(finger, fingerState, row.Time);
                double awkwardness = 0;
                if (patternMod > 1.1) awkwardness = (patternMod - 1.0) * 10.0;

                // Hand independence: an adjacent finger holding a key restricts movement.
                int first = KeyLayout.HandFirstFinger(KeyLayout.HandOf(finger));
                double interference = 0;
                for (int i = first; i < first + 5; i++)
                {
                    if (i == finger) continue;
                    if (fingerState.Get(i).FreeAt > row.Time + 20)
                    {
                        if (Math.Abs(i - finger) == 1) interference += 5.0;
                        else interference += 2.0;
                    }
                }

                totalStrain += awkwardness + interference;
            }

            double shape = context.RowShape;
            if (shape > 0)
            {
                double nps = 1000 / Math.Max(1, row.Time - prevRow.Time);
                totalStrain += shape * Math.Min(MaxShapeSpeedFactor, Math.Max(1.0, Math.Pow(nps / 4, 0.6)));
            }

            return totalStrain;
        }
    }
}
