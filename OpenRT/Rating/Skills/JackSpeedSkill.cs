using System;

namespace OpenRT.Rating.Skills
{
    /// <summary>Repeated presses of one finger faster than about 5.5 per second.</summary>
    internal sealed class JackSpeedSkill : Skill
    {
        public JackSpeedSkill() : base(0.20)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            double jackStrain = 0;
            foreach (var note in row.Notes)
            {
                var finger = context.FingerState.Get(context.FingerOf(note.KeyIndex));
                double fingerDt = (row.Time - finger.LastTime) / 1000.0;

                // 180 ms (5.5 per second) captures slower jacks than a 130 ms threshold would.
                if (fingerDt > 0.01 && fingerDt < 0.18)
                {
                    double jackNps = 1 / fingerDt;
                    double cappedNps = Math.Min(jackNps, 18.0);

                    // (NPS - 5)^2.5 starts gently, so 5.5 per second jacks are not over-punished,
                    // and still scales hard from 10 per second up.
                    jackStrain += Math.Pow(Math.Max(0, cappedNps - 5), 2.5) / 15.0;
                }
            }
            return jackStrain;
        }
    }
}
