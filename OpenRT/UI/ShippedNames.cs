using System;
using System.Globalization;
using System.Linq;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.UI
{
    /// <summary>
    /// The words of what the game ships or names itself. Judging, the ruleset library and skin loading hold ids and values;
    /// a screen asks here when it draws or names something. What a player named stays as written.
    /// </summary>
    internal static class ShippedNames
    {
        public static string NameOf(CustomRulesetDefinition definition)
        {
            if (definition.Shipped is not { } shipped) return definition.Name;
            // An OD is a number inside its own sentence; the other levels have a short name of their own.
            string level = shipped.Kind is ShippedRulesetKind.OsuMania or ShippedRulesetKind.OfficialRhythmTyper
                ? shipped.Level
                : LevelOf(definition, shipped.Level);
            return shipped.Kind switch
            {
                ShippedRulesetKind.RhythmJudgeLanes => Texts.Rulesets.NameRhythmJudgeLanes(level),
                ShippedRulesetKind.RhythmJudgeTyping => Texts.Rulesets.NameRhythmJudgeTyping(level),
                ShippedRulesetKind.RhythmTyper => shipped.Level == JudgeLevels.LabelOf(JudgeLevels.Standard)
                    ? Texts.Rulesets.NameTypingStandard()
                    : Texts.Rulesets.NameTypingJudged(level),
                ShippedRulesetKind.OfficialRhythmTyper => Texts.Rulesets.NameOfficialRt(shipped.Level),
                ShippedRulesetKind.Etterna => Texts.Rulesets.NameEtterna(level),
                _ => shipped.Scale is { } scale
                    ? Texts.Rulesets.NameOsumaniaScaled(shipped.Level, scale)
                    : Texts.Rulesets.NameOsumania(shipped.Level)
            };
        }

        public static string DescriptionOf(CustomRulesetDefinition definition) => definition.Shipped?.Kind switch
        {
            ShippedRulesetKind.RhythmJudgeLanes or ShippedRulesetKind.RhythmJudgeTyping => Texts.Rulesets.RhythmJudgeDescription(),
            ShippedRulesetKind.RhythmTyper => Texts.Rulesets.TypingDescription(),
            ShippedRulesetKind.OfficialRhythmTyper => Texts.Rulesets.OfficialRtDescription(),
            ShippedRulesetKind.Etterna => Texts.Common.EtternaScoringSummary(),
            ShippedRulesetKind.OsuMania => Texts.Rulesets.OsumaniaDescription(),
            _ => definition.Description
        };

        /// <summary>The short badge of a ruleset, in capitals.</summary>
        public static string BadgeOf(CustomRulesetDefinition definition) => definition.Shipped?.Kind switch
        {
            ShippedRulesetKind.RhythmJudgeLanes or ShippedRulesetKind.RhythmJudgeTyping => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgeRhythmJudge()),
            ShippedRulesetKind.RhythmTyper or ShippedRulesetKind.OfficialRhythmTyper => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgeTyping()),
            ShippedRulesetKind.Etterna => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgeEtterna()),
            ShippedRulesetKind.OsuMania => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgeOsumania()),
            _ => definition.DerivedAbbreviation() ?? Texts.Rulesets.BadgeFallback()
        };

        /// <summary>The badge alone, or with <paramref name="levelLabel"/> when there is one.</summary>
        public static string BadgeOf(CustomRulesetDefinition definition, string? levelLabel)
        {
            string badge = BadgeOf(definition);
            return string.IsNullOrWhiteSpace(levelLabel) ? badge : $"{badge} · {levelLabel.Trim()}";
        }

        /// <summary>
        /// A timing grade of <paramref name="definition"/> as a player reads it: a shipped ruleset's are words of the game, a
        /// player's stay as written.
        /// </summary>
        public static string TierOf(CustomRulesetDefinition definition, string name) => definition.Shipped == null ? name : name switch
        {
            "Marvelous" => Texts.Common.FirstTier(),
            "Perfect" => Texts.Common.SecondTier(),
            "Great" => Texts.Common.ThirdTier(),
            "Good" => Texts.Common.FourthTier(),
            "Bad" => Texts.Common.FifthTier(),
            "OK" => Texts.Common.OfficialOkTier(),
            "Miss" => Texts.Common.SixthTier(),
            _ => name
        };

        /// <summary>A clear award of <paramref name="definition"/> as a player reads it, as <see cref="TierOf"/> does a grade.</summary>
        public static string AwardOf(CustomRulesetDefinition definition, string name) => definition.Shipped == null ? name : name switch
        {
            "SDCB" => Texts.Common.AwardFewBreaks(),
            "FC" => Texts.Common.AwardUnbroken(),
            "GFC" => Texts.Common.AwardTopThree(),
            "PFC" => Texts.Common.AwardTopTwo(),
            "MFC" => Texts.Common.AwardTopOnly(),
            _ => name
        };

        // The numbers of the whole OD levels, so that drawing such a level cuts no new string out of its code.
        private static readonly string[] OdNumbers = Enumerable.Range(0, 11).Select(od => od.ToString(CultureInfo.InvariantCulture)).ToArray();

        /// <summary>
        /// A level of <paramref name="definition"/> as a player reads it. The levels of a shipped ruleset are codes of the game
        /// and come from the texts; a player's are names and stay as written.
        /// </summary>
        public static string LevelOf(CustomRulesetDefinition definition, string label)
        {
            if (definition.Shipped == null) return label;
            if (label.StartsWith("OD ", StringComparison.Ordinal))
            {
                bool whole = int.TryParse(label.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int od) && od < OdNumbers.Length;
                return Texts.Common.OdValue(whole ? OdNumbers[od] : label[3..]);
            }
            if (label.Length > 1 && int.TryParse(label.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int level))
            {
                if (label[0] == 'R') return Texts.Common.RhythmJudgeLevel(level);
                if (label[0] == 'J') return Texts.Common.JudgeLevel(level);
            }
            return label;
        }

        /// <summary>The name a copy of <paramref name="definition"/> is given, which is then stored as the player's own.</summary>
        public static string CopyNameOf(CustomRulesetDefinition definition) => Texts.Rulesets.CopiedName(NameOf(definition));

        /// <summary>The name a copy of <paramref name="tier"/> is given, which is then stored as the player's own.</summary>
        public static string CopyNameOf(CustomJudgementTier tier) =>
            string.IsNullOrWhiteSpace(tier.Name) ? Texts.Rulesets.CopiedUnnamedTier() : Texts.Rulesets.CopiedName(tier.Name);

        /// <summary>
        /// The name a skin is listed under. <paramref name="name"/> is its stored name, which is also what selects it.
        /// </summary>
        public static string SkinName(SkinManager skins, string name)
        {
            if (name == CustomSkinDefaults.SkinName) return Texts.Skins.OwnNameTyping();
            if (name == SkinEditSession.CustomVsrgSkinName) return Texts.Skins.OwnNameLanes();
            // A skin folder of the player's own may carry a shipped name; it then stands in the list in place of the shipped one.
            if (!skins.IsShipped(name)) return name;
            return name switch
            {
                SkinManager.ClassicSkinName => Texts.Skins.ShippedNameSecond(),
                SkinManager.DefaultVsrgSkinName => Texts.Skins.ShippedNameLanes(),
                _ => name
            };
        }
    }
}
