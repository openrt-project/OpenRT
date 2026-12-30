using System;
using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Rating;
using OpenRT.UI.Screens;

namespace OpenRT.Localization
{
    /// <summary>
    /// The words for what the code keeps as an id, a number or a date. Each is chosen when it is asked for, so nothing keeps
    /// it in the words of one language.
    /// </summary>
    public static class TextNames
    {
        /// <summary>The name of a keymode, such as 4K or 7K+1; a mode the game does not know keeps its own label.</summary>
        public static string Mode(KeymodeKey mode) => mode.Mode switch
        {
            GameMode.Typing => Texts.Common.TypingMode(),
            GameMode.Vsrg when mode.HasScratch =>
                Texts.Common.ModeKeysScratch(mode.KeyCount - mode.ScratchCount, mode.ScratchCount),
            GameMode.Vsrg when mode.IsDouble => Texts.Common.ModeKeysDouble(mode.KeyCount / 2),
            GameMode.Vsrg => Texts.Common.ModeKeys(mode.KeyCount),
            _ => mode.Label
        };

        /// <summary>The name of the typing mode, or of the falling-note modes as one group.</summary>
        public static string Mode(GameMode mode) => mode == GameMode.Typing ? Texts.Common.TypingMode() : Texts.Common.LaneMode();

        /// <summary>The player-facing label of a RhythmTyper keymode variation, such as 30K, 31K, 40K, or 41K.</summary>
        public static string TypingVariation(TypingVariation variation) => Texts.Common.ModeKeys((int)variation);

        /// <summary>The mode a ruleset is for; null, and a value the game does not know, mean every mode.</summary>
        public static string TargetMode(GameMode? mode) =>
            mode is GameMode.Typing or GameMode.Vsrg ? Mode(mode.Value) : Texts.Rulesets.ModeTargetAny();

        /// <summary>A grade as saved plays carry it; a grade of a player's own ruleset is returned as it is.</summary>
        public static string Grade(string grade) => grade switch
        {
            "SS" => Texts.Common.GradeFirst(),
            "S" => Texts.Common.GradeSecond(),
            "A" => Texts.Common.GradeThird(),
            "B" => Texts.Common.GradeFourth(),
            "C" => Texts.Common.GradeFifth(),
            "D" => Texts.Common.GradeSixth(),
            "F" => Texts.Common.GradeFailed(),
            "AA" => Texts.Common.GradeAboveThird(),
            "AAA" => Texts.Common.GradeTwoAboveThird(),
            "AAAA" => Texts.Common.GradeThreeAboveThird(),
            _ => grade
        };

        /// <exception cref="ArgumentOutOfRangeException">The id is not one of the skillsets.</exception>
        public static string Pattern(SkillsetId id) => id switch
        {
            SkillsetId.Stream => Texts.Common.PatternStream(),
            SkillsetId.Jumpstream => Texts.Common.PatternJumpstream(),
            SkillsetId.Handstream => Texts.Common.PatternHandstream(),
            SkillsetId.Stamina => Texts.Common.PatternStamina(),
            SkillsetId.JackSpeed => Texts.Common.PatternJack(),
            SkillsetId.Chordjack => Texts.Common.PatternChordjack(),
            SkillsetId.Technical => Texts.Common.PatternTechnical(),
            SkillsetId.Scratch => Texts.Common.PatternScratch(),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "ERR_SKILLSET_ID_INVALID: unknown skillset id.")
        };

        /// <summary>A pattern by the name a skillset bar is kept under; any other name is returned as it is.</summary>
        public static string Pattern(string name) => name switch
        {
            ProfileSkillsetLabels.Stream => Pattern(SkillsetId.Stream),
            ProfileSkillsetLabels.Jumpstream => Pattern(SkillsetId.Jumpstream),
            ProfileSkillsetLabels.Handstream => Pattern(SkillsetId.Handstream),
            ProfileSkillsetLabels.Stamina => Pattern(SkillsetId.Stamina),
            ProfileSkillsetLabels.Jack => Pattern(SkillsetId.JackSpeed),
            ProfileSkillsetLabels.Chordjack => Pattern(SkillsetId.Chordjack),
            ProfileSkillsetLabels.Technical => Pattern(SkillsetId.Technical),
            ProfileSkillsetLabels.Scratch => Pattern(SkillsetId.Scratch),
            _ => name
        };

        // Dates have no entry in the text files: every language reads them with English month names, in these orders.

        /// <summary>A month, such as March 2026.</summary>
        public static string MonthAndYear(DateTime date) => date.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        /// <summary>A day without its year, such as Mar 5.</summary>
        public static string MonthAndDay(DateOnly day) => day.ToString("MMM d", CultureInfo.InvariantCulture);

        /// <summary>A day with its year, such as Mar 5, 2026.</summary>
        public static string FullDate(DateOnly day) => day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

        /// <summary>
        /// A time of day where the player is, such as 8:00 PM or 20:00: with 12 or 24 hours as the system of
        /// <paramref name="system"/> has it, and in every language with the same signs, as the dates are.
        /// </summary>
        public static string TimeOfDay(DateTimeOffset at, TimeZoneInfo zone, CultureInfo system)
        {
            string pattern = system.DateTimeFormat.ShortTimePattern;
            string form = pattern.Contains("HH", StringComparison.Ordinal) ? "HH:mm" : pattern.Contains('H') ? "H:mm" : "h:mm tt";
            return TimeZoneInfo.ConvertTime(at, zone).ToString(form, CultureInfo.InvariantCulture);
        }
    }
}
