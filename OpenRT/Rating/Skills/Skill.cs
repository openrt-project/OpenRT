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
    /// Base of a strain dimension: strain decays between rows,
    /// each row adds its own strain, and the strain is binned into 400 ms sections whose peaks the
    /// calculator aggregates.
    /// </summary>
    internal abstract class Skill
    {
        private const double SectionLengthMs = 400.0;

        private readonly double decayFactor;
        private readonly PeakRuns peaks = new();
        private double currentStrain;
        private double? currentSectionEnd;

        protected Skill(double decayFactor)
        {
            this.decayFactor = decayFactor;
        }

        /// <summary>The raw strain a row adds. <paramref name="prevRow"/> is null for the first row.</summary>
        protected abstract double CalculateNoteStrain(Row row, Row? prevRow, SkillContext context);

        /// <summary>Aligns the sections with the chart's first note.</summary>
        public void SetStartTime(double startTime)
        {
            currentSectionEnd = startTime + SectionLengthMs;
        }

        public void Process(Row row, Row? prevRow, SkillContext context)
        {
            double time = row.Time;
            if (currentSectionEnd == null) SetStartTime(time);

            double dt = prevRow != null ? System.Math.Max((time - prevRow.Time) / 1000.0, 0.001) : 1.0;

            currentStrain = RatingMath.ApplyDecay(currentStrain, decayFactor, dt);
            currentStrain += CalculateNoteStrain(row, prevRow, context);

            // Section ends advance one addition at a time, exactly as the reference calculator's do: a closed-form jump
            // could round a boundary differently and move a peak into the next section. Every section this row closes
            // peaks at the same strain, so they are stored together.
            double sectionEnd = currentSectionEnd!.Value;
            long closed = 0;
            while (time > sectionEnd)
            {
                sectionEnd += SectionLengthMs;
                closed++;
            }
            currentSectionEnd = sectionEnd;
            peaks.Add(currentStrain, closed);
        }

        /// <summary>Flushes the last section and returns the peaks of all sections.</summary>
        public PeakRuns Finish()
        {
            peaks.Add(currentStrain, 1);
            return peaks;
        }
    }
}
