namespace OpenRT.Rating
{
    /// <summary>
    /// The physical state of the player's hands over time:
    /// when each finger last pressed, which rows it pressed, and until when it holds a note.
    /// </summary>
    internal sealed class FingerState
    {
        public sealed class Finger
        {
            // A finger starts out unused for a long time, resting on the home row.
            public double LastTime { get; set; } = -1000;

            // Every row the finger's keys had at LastTime (a column chord gives it several).
            private readonly int[] lastRows = new int[3];
            public int LastRowCount { get; private set; } = 1;

            public double FreeAt { get; set; } = -1000;

            public int LastRowAt(int i) => lastRows[i];

            internal void ResetRows(int row)
            {
                lastRows[0] = row;
                LastRowCount = 1;
            }

            internal void AddRow(int row)
            {
                for (int i = 0; i < LastRowCount; i++)
                {
                    if (lastRows[i] == row) return;
                }
                lastRows[LastRowCount++] = row;
            }
        }

        private readonly Finger[] fingers = new Finger[KeyLayout.FingerCount];

        public FingerState()
        {
            for (int i = 0; i < fingers.Length; i++)
            {
                fingers[i] = new Finger();
                fingers[i].ResetRows(KeyLayout.RowHome);
            }
        }

        public Finger Get(int finger) => fingers[finger];

        /// <summary>Records a press; <paramref name="duration"/> is the length of the hold (0 for a tap).</summary>
        public void Update(int fingerIndex, double time, int row, double duration)
        {
            if (fingerIndex < 0 || fingerIndex >= KeyLayout.FingerCount) return;

            var finger = fingers[fingerIndex];

            // Several keys at one moment (a column chord): the finger holds until the longest one ends.
            bool sameMoment = time == finger.LastTime;
            if (sameMoment) finger.AddRow(row);
            else finger.ResetRows(row);
            finger.FreeAt = sameMoment ? System.Math.Max(finger.FreeAt, time + duration) : time + duration;
            finger.LastTime = time;
        }
    }
}
