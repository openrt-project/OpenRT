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
            return shipped.Kind switch
            {
                ShippedRulesetKind.PulseLanes => Texts.Rulesets.NamePulseLanes(shipped.Level),
                ShippedRulesetKind.PulseTyping => Texts.Rulesets.NamePulseTyping(shipped.Level),
                ShippedRulesetKind.RhythmTyper => shipped.Level == JudgeLevels.LabelOf(JudgeLevels.Standard)
                    ? Texts.Rulesets.NameTypingStandard()
                    : Texts.Rulesets.NameTypingJudged(shipped.Level),
                ShippedRulesetKind.Etterna => Texts.Rulesets.NameEtterna(shipped.Level),
                _ => shipped.Scale is { } scale
                    ? Texts.Rulesets.NameOsumaniaScaled(shipped.Level, scale)
                    : Texts.Rulesets.NameOsumania(shipped.Level)
            };
        }

        public static string DescriptionOf(CustomRulesetDefinition definition) => definition.Shipped?.Kind switch
        {
            ShippedRulesetKind.PulseLanes or ShippedRulesetKind.PulseTyping => Texts.Rulesets.PulseDescription(),
            ShippedRulesetKind.RhythmTyper => Texts.Rulesets.TypingDescription(),
            ShippedRulesetKind.Etterna => Texts.Common.EtternaScoringSummary(),
            ShippedRulesetKind.OsuMania => Texts.Rulesets.OsumaniaDescription(),
            _ => definition.Description
        };

        /// <summary>The short badge of a ruleset, in capitals.</summary>
        public static string BadgeOf(CustomRulesetDefinition definition) => definition.Shipped?.Kind switch
        {
            ShippedRulesetKind.PulseLanes or ShippedRulesetKind.PulseTyping => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgePulse()),
            ShippedRulesetKind.RhythmTyper => CustomRulesetDefinition.AsBadge(Texts.Rulesets.BadgeTyping()),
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
