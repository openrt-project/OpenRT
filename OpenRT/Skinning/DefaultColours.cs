using System.Collections.Generic;

namespace OpenRT.Skinning
{
    /// <summary>
    /// The colours OpenRT starts from: the purple accent and one judgment colour per tier, in the order lane games use
    /// (cyan, gold, green, blue, pink, red). The default UI skin file states the same accent and dark judgment colours, and
    /// adds darker judgment colours for light menu panels. What a skin file means where it leaves a colour out is not here
    /// (see <c>OrtsDefaults</c> and <see cref="SkinColors"/>).
    /// </summary>
    public static class DefaultColours
    {
        /// <summary>The accent on light surfaces.</summary>
        public const string AccentLight = "#9333EA";

        /// <summary>The accent on dark surfaces, which includes gameplay.</summary>
        public const string AccentDark = "#C084FC";

        /// <summary>
        /// The scratch lane of the built-in look and of new lane skins, whatever the accent. A skin file that leaves its
        /// scratch color out means <c>OrtsDefaults.VsrgScratchColor</c>, another color, so that existing files look the same.
        /// </summary>
        public const string ScratchLane = "#FF4040";

        /// <summary>A Mania long note that was let go.</summary>
        public const string LetGoHold = "#1C1F26";

        /// <summary>A Mania long note held again, where the player gives it a color of its own.</summary>
        public const string HeldAgainHold = "#5B4A8A";

        /// <summary>The receptors of a Mania lane, scratch lanes apart, while notes are colored by beat.</summary>
        public const string BeatReceptor = "#9A9AA2";

        /// <summary>
        /// Mania's note colors by beat: for each number of parts a beat is divided into ("1" for 4th notes, "4" for 16th
        /// notes), the color of a note on that grid. A note on none of them is white.
        /// </summary>
        public static readonly IReadOnlyList<(string Division, string Hex)> Beats = new[]
        {
            ("1", "#FF4040"), ("2", "#4D7CFF"), ("3", "#3DDC5A"), ("4", "#FFDB3B"),
            ("6", "#FF4FC8"), ("8", "#FF9A2E"), ("12", "#35E6F0"), ("16", "#A8A8A8")
        };

        // The judgment colours on dark backgrounds.
        public const string Marvelous = "#2EF0F5";
        public const string Perfect = "#FFCB3D";
        public const string Great = "#34D17F";
        public const string Good = "#3F8CFF";
        public const string Bad = "#FF4FB8";
        public const string Miss = "#FF4B4B";
    }
}
