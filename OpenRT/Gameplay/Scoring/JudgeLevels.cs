using System;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>Hit windows in milliseconds either side of a note, one per judgment tier above a miss.</summary>
    public readonly record struct JudgeWindows(double Marvelous, double Perfect, double Great, double Good, double Bad);

    /// <summary>
    /// The judge levels of Rhythm Rating mode. A level scales one fixed window table, so a play at any level can be
    /// compared with a play at any other, and the chart's overall difficulty does not move the windows. Windows are in real
    /// milliseconds: the score processor stretches them to chart time by the playback rate.
    /// </summary>
    public static class JudgeLevels
    {
        public const int Min = 4;
        public const int Max = 9;

        /// <summary>The level the table is written for, and the one Rhythm Score is worked out at.</summary>
        public const int Standard = 4;

        /// <summary>The Bad window, which is also where a miss starts, at every level.</summary>
        public const double BadWindowMs = 180.0;

        private const double MarvelousMs = 22.5;
        private const double PerfectMs = 45.0;
        private const double GreatMs = 90.0;
        private const double GoodMs = 135.0;

        // Indexed by level - Min.
        private static readonly double[] Scales = { 1.00, 0.84, 0.66, 0.50, 0.33, 0.20 };

        public static int Clamp(int level) => Math.Clamp(level, Min, Max);

        public static double ScaleOf(int level) => Scales[Clamp(level) - Min];

        /// <summary>
        /// The windows of <paramref name="level"/> (clamped to the supported levels). The four tighter tiers are the Standard
        /// level's value times the scale, unrounded; Bad does not scale, so a press that any level accepts at all is judged
        /// at worst Bad by every level.
        /// </summary>
        public static JudgeWindows WindowsOf(int level)
        {
            double scale = ScaleOf(level);
            return new JudgeWindows(MarvelousMs * scale, PerfectMs * scale, GreatMs * scale, GoodMs * scale, BadWindowMs);
        }

        /// <summary>The short name the results screen shows: "J4" to "J9".</summary>
        public static string LabelOf(int level) => "J" + Clamp(level);
    }
}
