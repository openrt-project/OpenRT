using System;
using System.Collections.Generic;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Storage
{
    /// <summary>
    /// The rules a built-in lane-mode ruleset id stands for: the <c>.ortr</c> ruleset number, the Etterna judge level, the
    /// OD of osu!mania rules (null for each chart's own) and the Rhythm Judge level (null for other rules). Etterna rules ignore the
    /// OD, osu!mania rules the judge level, and Rhythm Judge rules both.
    /// </summary>
    public readonly record struct VsrgRulesetChoice(ulong RulesetId, int JudgeLevel, int? OverallDifficulty, int? RhythmJudgeLevel = null)
    {
        public const int MinOd = 0;
        public const int MaxOd = 10;

        private static readonly Dictionary<string, VsrgRulesetChoice> ById = BuildById();

        /// <summary>Rhythm Judge R7.</summary>
        public static VsrgRulesetChoice Default { get; } =
            new(OrtrReplay.RulesetRhythmJudgeLanes, JudgeLevels.Standard, null, RhythmJudgeRules.DefaultLevel);

        public bool IsTimedOd => RulesetId == OrtrReplay.RulesetVsrgTimedOd;

        public static string IdOfJudge(int judgeLevel) => $"builtin:vsrg-continuous-j{JudgeLevels.Clamp(judgeLevel)}";

        public static string IdOfOd(int od) => $"builtin:vsrg-timed-od{Math.Clamp(od, MinOd, MaxOd)}";

        public static string IdOfRhythmJudge(int level) =>
            $"builtin:vsrg-rhythm-judge-r{Math.Clamp(level, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel)}";

        /// <summary>Whether <paramref name="id"/> names built-in rules of a lane mode.</summary>
        public static bool Names(string id) => ById.ContainsKey(id.Trim());

        /// <summary>The rules <paramref name="id"/> names, or <see cref="Default"/> for an id that names no built-in rules.</summary>
        public static VsrgRulesetChoice Parse(string? id) =>
            id != null && ById.TryGetValue(id.Trim(), out var choice) ? choice : Default;

        /// <summary>
        /// The id of the ruleset list's row that stands for <paramref name="id"/>: every Rhythm Judge level stands at R7's, an
        /// osu!mania choice without a row of its own (the chart's OD, or OD 0 to 7) at OD 8's, and every other id at its own.
        /// </summary>
        public static string RowIdOf(string id)
        {
            if (id == null || !ById.TryGetValue(id.Trim(), out var choice)) return id!;
            if (choice.RhythmJudgeLevel != null) return RulesetLibrary.IdVsrgRhythmJudge;
            return choice.IsTimedOd && choice.OverallDifficulty is not >= 8 ? RulesetLibrary.IdVsrgTimedOd8 : id;
        }

        private static Dictionary<string, VsrgRulesetChoice> BuildById()
        {
            var byId = new Dictionary<string, VsrgRulesetChoice>(StringComparer.OrdinalIgnoreCase);
            for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
                byId[IdOfJudge(level)] = new(OrtrReplay.RulesetVsrgContinuous, level, null);
            for (int od = MinOd; od <= MaxOd; od++)
                byId[IdOfOd(od)] = new(OrtrReplay.RulesetVsrgTimedOd, JudgeLevels.Standard, od);
            byId[RulesetLibrary.IdVsrgTimedChartOd] = new(OrtrReplay.RulesetVsrgTimedOd, JudgeLevels.Standard, null);
            for (int level = RhythmJudgeRules.MinLevel; level <= RhythmJudgeRules.MaxLevel; level++)
                byId[IdOfRhythmJudge(level)] = new(OrtrReplay.RulesetRhythmJudgeLanes, JudgeLevels.Standard, null, level);
            return byId;
        }
    }
}
