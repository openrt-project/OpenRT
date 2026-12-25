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

        // The judgment colours on dark backgrounds.
        public const string Marvelous = "#2EF0F5";
        public const string Perfect = "#FFCB3D";
        public const string Great = "#34D17F";
        public const string Good = "#3F8CFF";
        public const string Bad = "#FF4FB8";
        public const string Miss = "#FF4B4B";
    }
}
