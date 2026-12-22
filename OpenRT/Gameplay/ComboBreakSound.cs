using OpenRT.Gameplay.Scoring;

namespace OpenRT.Gameplay
{
    /// <summary>
    /// Decides when a miss plays the combo break sound. A miss sounds when it ends a combo larger than
    /// <see cref="Threshold"/>, or when it is the first break of the play. A miss right after another miss ends no combo
    /// and stays silent, so a run of misses sounds at most once instead of once per note.
    /// </summary>
    public sealed class ComboBreakSound
    {
        /// <summary>After the first break of a play, a break sounds only when the combo it ends is larger than this.</summary>
        public const int Threshold = 20;

        private int comboBefore;
        private bool broken;

        /// <summary>
        /// Takes every judgment of the play in order, with the combo after it, and returns true when that judgment plays
        /// the combo break sound. Skipping a judgment would leave the combo it ended unseen.
        /// </summary>
        public bool Judged(HitResult result, int comboAfter)
        {
            int ended = comboBefore;
            comboBefore = comboAfter;
            if (result != HitResult.Miss || ended == 0) return false;

            bool first = !broken;
            broken = true;
            return first || ended > Threshold;
        }

        /// <summary>Starts a new play: no combo and no break yet.</summary>
        public void Reset()
        {
            comboBefore = 0;
            broken = false;
        }
    }
}
