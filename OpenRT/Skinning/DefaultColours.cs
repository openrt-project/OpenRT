using System.Collections.Generic;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Skinning
{
    /// <summary>
    /// The colours OpenRT starts from: the purple accent and one judgment colour per tier, in the order lane games use
    /// (cyan, gold, green, blue, pink, red). The default UI skin file states the same accent and dark judgment colours, and
    /// adds darker judgment colours for light menu panels. Official RhythmTyper scoring uses Rhythm Typer's own palette
    /// (green Perfect, sky/blue Great and Good, amber Bad/Ok, red Miss). What a skin file means where it leaves a colour out
    /// is not here (see <c>OrtsDefaults</c> and <see cref="SkinColors"/>).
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

        // The judgment colours on dark backgrounds (Mania and Rhythm Judge 6-tier palette).
        public const string Marvelous = "#2EF0F5";
        public const string Perfect = "#FFCB3D";
        public const string Great = "#34D17F";
        public const string Good = "#3F8CFF";
        public const string Bad = "#FF4FB8";
        public const string Miss = "#FF4B4B";

        // Official Rhythm Typer judgment colours on dark backgrounds (used in Typing mode when official ratings are active).
        public const string OfficialMarvelous = Marvelous;
        public const string OfficialPerfect = "#4ADE80";
        public const string OfficialGreat = "#38BDF8";
        public const string OfficialGood = "#3B82F6";
        public const string OfficialBad = "#F59E0B";
        public const string OfficialMiss = "#EF4444";

        /// <summary>Maps <paramref name="result"/> to its 0..5 tier index (Marvelous to Miss), or -1 for <see cref="HitResult.None"/>.</summary>
        public static int JudgmentTier(HitResult result) => result switch
        {
            HitResult.Marvelous => 0,
            HitResult.Perfect => 1,
            HitResult.Great => 2,
            HitResult.Good => 3,
            HitResult.Bad => 4,
            HitResult.Miss => 5,
            _ => -1
        };

        /// <summary>The judgment hex for <paramref name="tier"/> (0 Marvelous to 5 Miss) in Mania/Rhythm Judge or official Rhythm Typer.</summary>
        public static string JudgmentHex(int tier, bool official = false) => official
            ? tier switch
            {
                0 => OfficialMarvelous,
                1 => OfficialPerfect,
                2 => OfficialGreat,
                3 => OfficialGood,
                4 => OfficialBad,
                _ => OfficialMiss
            }
            : tier switch
            {
                0 => Marvelous,
                1 => Perfect,
                2 => Great,
                3 => Good,
                4 => Bad,
                _ => Miss
            };

        /// <summary>
        /// The judgment hex for <paramref name="tier"/> (0 Marvelous to 5 Miss) in RhythmTyper: a skin that explicitly
        /// states judgment colours keeps its set; otherwise official scoring uses Rhythm Typer's palette and Rhythm Judge
        /// uses the 6-tier Mania palette.
        /// </summary>
        public static string TypingJudgmentHex(SkinColors colors, int tier, bool official) =>
            colors.StatedJudgmentHex(tier) ?? JudgmentHex(tier, official);

        /// <summary>Resolves the RhythmTyper judgment colour for <paramref name="result"/> (<see cref="Colour4.White"/> for <see cref="HitResult.None"/>).</summary>
        public static Colour4 TypingJudgmentColour(SkinColors colors, HitResult result, bool official)
        {
            int tier = JudgmentTier(result);
            return tier < 0 ? Colour4.White : Colour4.FromHex(TypingJudgmentHex(colors, tier, official));
        }
    }
}
