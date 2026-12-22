using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Rating
{
    /// <summary>
    /// Typing sections: a time window and a text the player types inside it.
    /// The game grades a section as one judgement by how much of its text is typed in
    /// order inside the window (all of it is perfect, at least 75% good, at least 50% ok), so a
    /// section's demand is the typing speed needed to finish it.
    /// </summary>
    internal static class Typing
    {
        // Beyond human typing: a section this fast is a miss however it is typed, so faster ones count the same.
        private const double MaxCharsPerSecond = 30.0;

        // Brings typing speeds (about 3 to 17 characters per second on curated charts) into the range of the other skills.
        private const double TypeScale = 2.0;

        /// <summary>Required characters per second of each section with text, capped at 30.</summary>
        private static List<double> SectionSpeeds(IReadOnlyList<RatingSection> sections)
        {
            var speeds = new List<double>();
            foreach (var section in sections)
            {
                if (section.Characters <= 0) continue;
                double seconds = (section.EndTime - section.StartTime) / 1000.0;
                speeds.Add(seconds > 0 ? Math.Min(MaxCharsPerSecond, section.Characters / seconds) : MaxCharsPerSecond);
            }
            return speeds;
        }

        /// <summary>
        /// Typing skill value of a chart: the hardest section's required characters per second, weighted by
        /// the sections' share of its judgements (notes once, holds twice, sections once), so typing counts
        /// as much as the game counts it toward accuracy. Section times must be in the same (rate-scaled)
        /// time as the notes they are rated with.
        /// </summary>
        public static double TypingSkill(IReadOnlyList<RatingSection> sections, int tapCount, int holdCount)
        {
            if (sections.Count == 0) return 0;
            var speeds = SectionSpeeds(sections);
            if (speeds.Count == 0) return 0;
            double share = (double)sections.Count / (tapCount + 2 * holdCount + sections.Count);
            return TypeScale * speeds.Max() * share;
        }

        /// <summary>
        /// The typing speed (characters per second) a player needs to reach <paramref name="accuracy"/>,
        /// counting every note as perfect: the fastest sections may be failed while they stay within the
        /// allowed share of judgements, so this is the speed of the fastest section that must be finished
        /// (0 when none).
        /// </summary>
        public static double TypingSpeedForAccuracy(IReadOnlyList<RatingSection> sections, int tapCount, int holdCount, double accuracy = 0.95)
        {
            if (sections.Count == 0) return 0;
            var speeds = SectionSpeeds(sections);
            speeds.Sort();
            speeds.Reverse();
            double affordable = Math.Floor((1 - accuracy) * (tapCount + 2 * holdCount + sections.Count) + 1e-9);
            return affordable < speeds.Count ? speeds[(int)affordable] : 0;
        }
    }
}
