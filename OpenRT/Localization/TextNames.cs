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
        public static string Mode(KeymodeKey mode) =>
            mode.Mode == GameMode.Typing ? Texts.Common.TypingMode()
            : mode.HasScratch ? Texts.Common.ModeKeysScratch(mode.KeyCount - mode.ScratchCount, mode.ScratchCount)
            : Texts.Common.ModeKeys(mode.KeyCount);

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
    }
}
