using System.Collections.Generic;

namespace OpenRT.Skinning
{
    /// <summary>
    /// The names of the skin keys that style a typing section's box, and the ranges the two sizes keep.
    /// <para>
    /// <see cref="GameKeys"/> are the keys the game's settings export also has; the settings import reads exactly these, and
    /// the skin editor and the box use them like any other key. <see cref="OpenRtKeys"/> are OpenRT's own additions. A skin
    /// exported to the game's format leaves out every <see cref="OpenRtKeys"/> entry (see <see cref="SkinFile.ExportDocument"/>),
    /// so the archive holds no typing key the game's settings do not have.
    /// </para>
    /// </summary>
    public static class TypingSkinKeys
    {
        public const string TextSize = "typingTextSize";
        public const string BackgroundColor = "typingBackgroundColor";
        public const string BorderColor = "typingBorderColor";
        public const string Padding = "typingPadding";
        public const string CorrectCharColor = "correctCharColor";
        public const string IncorrectCharColor = "incorrectCharColor";

        public const string CurrentCharColor = "currentCharColor";
        public const string PendingCharColor = "pendingCharColor";

        /// <summary>The time bar's remaining time; the game calls the bar its progress bar.</summary>
        public const string TimeBarColor = "progressBarColor";
        public const string TimeBarTrackColor = "progressBarBackgroundColor";

        public const string GlowColor = "typingGlowColor";

        /// <summary>The keys the game's settings export has for the typing box, in the order the game lists them.</summary>
        public static readonly IReadOnlyList<string> GameKeys = new[]
        {
            TextSize, BackgroundColor, BorderColor, Padding, CorrectCharColor, IncorrectCharColor,
            CurrentCharColor, PendingCharColor, TimeBarColor, TimeBarTrackColor,
        };

        /// <summary>The keys only OpenRT has for the typing box.</summary>
        public static readonly IReadOnlyList<string> OpenRtKeys = new[]
        {
            GlowColor,
        };

        /// <summary>The text size range in pixels at 1080p. The box shrinks text that would make it taller than the room above the keyboard allows.</summary>
        public const float MinTextSize = 12f;
        public const float MaxTextSize = 120f;

        /// <summary>The range of the space between the box edge and its text, in pixels at 1080p.</summary>
        public const float MinPadding = 0f;
        public const float MaxPadding = 100f;
    }
}
