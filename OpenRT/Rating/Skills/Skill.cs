namespace OpenRT.Rating.Skills
{
    /// <summary>What a skill reads while rating one row: the hands' state and the player's fingering of this row.</summary>
    internal sealed class SkillContext
    {
        public FingerState FingerState { get; } = new();

        /// <summary>The finger of each key index for the current row; null means the home key map.</summary>
        public int[]? RowFingers { get; set; }

        /// <summary>Cost of the row's chord shape under the chosen hand postures.</summary>
        public double RowShape { get; set; }

        /// <summary>Cost of the hand movement into the row's postures.</summary>
        public double RowShift { get; set; }

        public int FingerOf(int keyIndex) => RowFingers != null ? RowFingers[keyIndex] : KeyLayout.HomeFinger(keyIndex);
    }

    /// <summary>
    /// Base of a strain dimension: strain decays between rows and each row adds its own. The calculator weighs the
    /// resulting curve from its hardest moments down.
    /// </summary>
    internal abstract class Skill
    {
        private readonly double decayFactor;
        private readonly StrainCurve curve;
        private double currentStrain;

        protected Skill(double decayFactor)
        {
            this.decayFactor = decayFactor;
            curve = new StrainCurve(decayFactor);
        }

        /// <summary>The raw strain a row adds. <paramref name="prevRow"/> is null for the first row.</summary>
        protected abstract double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context);

        public void Process(Row row, Row? prevRow, SkillContext context)
        {
            double dt = prevRow != null ? System.Math.Max((row.Time - prevRow.Time) / 1000.0, 0.001) : 1.0;

            double decayed = RatingMath.ApplyDecay(currentStrain, decayFactor, dt);
            curve.AddFall(currentStrain, decayed);
            currentStrain = decayed + CalculateNoteStrain(row, prevRow, context);
        }

        /// <summary>Lets the strain after the last row fall to nothing and returns the whole curve.</summary>
        /// <remarks>
        /// The time after the last note counts too. A skill that fades slowly gains by it: stamina keeps 97% of its strain
        /// per second, so it comes out higher on a short chart. The shipped model gives stamina no weight.
        /// </remarks>
        public StrainCurve Finish()
        {
            curve.AddFall(currentStrain, 0);
            return curve;
        }
    }
}
