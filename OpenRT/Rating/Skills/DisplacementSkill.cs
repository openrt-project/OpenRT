using System;
using System.Collections.Generic;

namespace OpenRT.Rating.Skills
{
    /// <summary>Vertical travel of fingers between rows: slides, jumps and one-direction stairs, plus the hand's sideways shifts.</summary>
    internal sealed class DisplacementSkill : Skill
    {
        private readonly record struct Travel(int Finger, int Row, int FromRow);

        public DisplacementSkill() : base(0.20)
        {
        }

        protected override double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context)
        {
            if (prevRow == null) return 0;

            var fingerState = context.FingerState;
            double totalStrain = 0;

            // Net direction of movement.
            int rowMoveDirections = 0;

            // A finger travels to one key per row: when the key map gives it several keys at once (a
            // column chord), the hand rotates so other fingers take the rest, which chord shape in
            // ergonomics prices. The finger's own key is the one closest to where it last pressed.
            // Insertion order of the fingers is kept, since strain is summed in that order.
            var travels = new List<Travel>(row.Notes.Count);
            foreach (var note in row.Notes)
            {
                int finger = context.FingerOf(note.KeyIndex);
                int keyRow = KeyLayout.Row(note.KeyIndex);
                var fingerObj = fingerState.Get(finger);

                int fromRow = fingerObj.LastRowAt(0);
                for (int i = 1; i < fingerObj.LastRowCount; i++)
                {
                    int r = fingerObj.LastRowAt(i);
                    if (Math.Abs(keyRow - r) < Math.Abs(keyRow - fromRow)) fromRow = r;
                }

                int existing = travels.FindIndex(t => t.Finger == finger);
                if (existing < 0)
                {
                    travels.Add(new Travel(finger, keyRow, fromRow));
                }
                else if (Math.Abs(keyRow - fromRow) < Math.Abs(travels[existing].Row - travels[existing].FromRow))
                {
                    travels[existing] = new Travel(finger, keyRow, fromRow);
                }
            }

            foreach (var travel in travels)
            {
                var fingerObj = fingerState.Get(travel.Finger);
                double timeSinceLastUse = row.Time - fingerObj.LastTime;

                if (timeSinceLastUse < 250)
                {
                    // Vertical jack: the same finger changing rows quickly.
                    int rowDist = Math.Abs(travel.Row - travel.FromRow);
                    if (rowDist > 0)
                    {
                        double slideCost = Math.Pow(4.0, rowDist);
                        double speedFactor = 250 / Math.Max(40, timeSinceLastUse);
                        totalStrain += slideCost * speedFactor * 2.0;

                        if (travel.Row > travel.FromRow) rowMoveDirections++;
                        else rowMoveDirections--;
                    }
                }
                else
                {
                    // Standard jump: a finger back after a pause starts from home once rested.
                    int startRow = timeSinceLastUse > 600 ? KeyLayout.RowHome : travel.FromRow;
                    int rowDist = Math.Abs(travel.Row - startRow);

                    if (rowDist >= 2) totalStrain += 4.0;
                    else if (rowDist >= 1) totalStrain += 1.2;
                }
            }

            // Sustained movement bonus (stairs) only for unidirectional movement (all fingers up or all
            // down), which targets Q-W-E-R stairs while ignoring jitter chords such as Q+Z.
            if (Math.Abs(rowMoveDirections) > 1) totalStrain *= 1.35;

            // Hand movement: sideways shifts the posture model made to reach this row.
            return totalStrain + context.RowShift;
        }
    }
}
