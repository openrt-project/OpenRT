using System.Globalization;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT
{
    /// <summary>
    /// The short name of the rules a play is judged by, the same wherever the play is shown: the header, the results, the
    /// score lists and a watched replay.
    /// </summary>
    public static class PlayLabel
    {
        /// <summary>The typing mode's official rating, judged by the chart's own OD.</summary>
        public static string Official => Texts.Common.ChartOwnRules();

        /// <summary>The name of an OD: "OD 8", or "OD 8.5".</summary>
        public static string OfOd(double overallDifficulty) => Texts.Common.OdValue(overallDifficulty.ToString("0.#", CultureInfo.InvariantCulture));

        /// <summary>
        /// "R7" for a Rhythm Judge play, "J4" for a judge level, "OD 8" for osu!mania rules, and <see cref="Official"/> for a typing
        /// play judged by its chart's OD. Null when the values that name the rules are missing.
        /// </summary>
        /// <param name="rulesetId">The <c>.ortr</c> ruleset number of the play.</param>
        /// <param name="rhythmJudgeLevel">The Rhythm Judge level of a Rhythm Judge play.</param>
        /// <param name="judgeLevel">The judge level of a play judged by one.</param>
        /// <param name="overallDifficulty">The OD an osu!mania lane play was judged at.</param>
        public static string? Of(ulong rulesetId, int? rhythmJudgeLevel = null, int? judgeLevel = null, double? overallDifficulty = null)
        {
            if (rulesetId is OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes)
                return rhythmJudgeLevel is int level && RhythmJudgeRules.IsValidLevel(level) ? Texts.Common.RhythmJudgeLevel(level) : null;
            if (judgeLevel is int judge) return Texts.Common.JudgeLevel(JudgeLevels.Clamp(judge));
            if (rulesetId == OrtrReplay.RulesetVsrgTimedOd)
                return overallDifficulty is double od && double.IsFinite(od) ? OfOd(od) : null;
            return rulesetId == OrtrReplay.RulesetVsrgContinuous ? null : Official;
        }
    }
}
