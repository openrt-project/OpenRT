using System;
using System.Collections.Generic;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Storage
{
    /// <summary>
    /// The rules a built-in lane-mode ruleset id stands for: the <c>.ortr</c> ruleset number, the Etterna judge level, and
    /// the OD of osu!mania rules (null for each chart's own). Etterna rules ignore the OD, and osu!mania rules the level.
    /// </summary>
    public readonly record struct VsrgRulesetChoice(ulong RulesetId, int JudgeLevel, int? OverallDifficulty)
    {
        public const int MinOd = 0;
        public const int MaxOd = 10;

        private static readonly Dictionary<string, VsrgRulesetChoice> ById = BuildById();

        /// <summary>Etterna at Judge 4.</summary>
        public static VsrgRulesetChoice Default { get; } = new(OrtrReplay.RulesetVsrgContinuous, JudgeLevels.Standard, null);

        public bool IsTimedOd => RulesetId == OrtrReplay.RulesetVsrgTimedOd;

        public static string IdOfJudge(int judgeLevel) => $"builtin:vsrg-continuous-j{JudgeLevels.Clamp(judgeLevel)}";

        public static string IdOfOd(int od) => $"builtin:vsrg-timed-od{Math.Clamp(od, MinOd, MaxOd)}";

        /// <summary>The rules <paramref name="id"/> names, or <see cref="Default"/> for an id that names no built-in rules.</summary>
        public static VsrgRulesetChoice Parse(string? id) =>
            id != null && ById.TryGetValue(id.Trim(), out var choice) ? choice : Default;

        private static Dictionary<string, VsrgRulesetChoice> BuildById()
        {
            var byId = new Dictionary<string, VsrgRulesetChoice>(StringComparer.OrdinalIgnoreCase);
            for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
                byId[IdOfJudge(level)] = new(OrtrReplay.RulesetVsrgContinuous, level, null);
            for (int od = MinOd; od <= MaxOd; od++)
                byId[IdOfOd(od)] = new(OrtrReplay.RulesetVsrgTimedOd, JudgeLevels.Standard, od);
            byId[RulesetLibrary.IdVsrgTimedChartOd] = new(OrtrReplay.RulesetVsrgTimedOd, JudgeLevels.Standard, null);
            return byId;
        }
    }
}
