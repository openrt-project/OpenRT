using OpenRT.Gameplay.Mods;

namespace OpenRT
{
    /// <summary>
    /// Localized labels, badges, tips, and chips for mods and playback speed. Mod rules and state live in
    /// <see cref="Gameplay.Mods"/> without UI text dependencies; screens and game formatting resolve their words here.
    /// </summary>
    public static class ModWords
    {
        /// <summary>Localized display name for a registered mod id, or empty when unknown.</summary>
        public static string NameOf(string modId) => modId switch
        {
            "autoplay" => Texts.Common.AutomaticPlay(),
            OdOverrideMod.Id => Texts.Settings.ForcedDifficulty(),
            VsrgModIds.Mirror => Texts.Mods.ReversedLanes(),
            VsrgModIds.Random => Texts.Mods.MixedLanes(),
            VsrgModIds.NoLongNotes => Texts.Mods.TapsOnly(),
            VsrgModIds.NoMines => Texts.Mods.MineFree(),
            _ => ""
        };

        /// <summary>Localized short badge for a registered mod id, or empty when unknown.</summary>
        public static string ShortNameOf(string modId) => modId switch
        {
            "autoplay" => Texts.Mods.AutomaticPlayBadge(),
            OdOverrideMod.Id => Texts.Mods.FixedDifficultyBadge(),
            VsrgModIds.Mirror => Texts.Mods.ReversedLanesBadge(),
            VsrgModIds.Random => Texts.Mods.MixedLanesBadge(),
            VsrgModIds.NoLongNotes => Texts.Mods.TapsOnlyBadge(),
            VsrgModIds.NoMines => Texts.Mods.MineFreeBadge(),
            _ => ""
        };

        /// <summary>Localized one-line description for a registered mod id, or empty when unknown.</summary>
        public static string DescriptionOf(string modId) => modId switch
        {
            "autoplay" => Texts.Mods.AutomaticPlayTip(),
            OdOverrideMod.Id => Texts.Settings.ForcedDifficultyDescription(),
            VsrgModIds.Mirror => Texts.Mods.ReversedLanesTip(),
            VsrgModIds.Random => Texts.Mods.MixedLanesTip(),
            VsrgModIds.NoLongNotes => Texts.Mods.TapsOnlyTip(),
            VsrgModIds.NoMines => Texts.Mods.MineFreeTip(),
            _ => ""
        };

        /// <summary>The chip of the active OD override mod (e.g. "OD 8.5").</summary>
        public static string OdChip(double od) => Texts.Common.OdValue(OdOverrideMod.Format(od));

        /// <summary>
        /// The text of <paramref name="mod"/>'s chip: its short badge, or for the OD override while active,
        /// "OD" with the configured value (e.g. "OD 8.5").
        /// </summary>
        public static string ChipOf(ModManager manager, Mod mod) =>
            mod.Id == OdOverrideMod.Id && manager.IsModActive(OdOverrideMod.Id)
                ? OdChip(manager.OdValue)
                : ShortNameOf(mod.Id);

        /// <summary>Formats a permille speed in the localized display form (e.g. <c>"1.15x"</c>, <c>"1.00x"</c>).</summary>
        public static string FormatSpeed(int ratePermille) =>
            Texts.Common.SpeedFactor(PlaybackSpeed.FormatNumber(ratePermille));

        /// <summary>Formats a speed multiplier in the localized display form (e.g. <c>"1.15x"</c>, <c>"1.00x"</c>).</summary>
        public static string FormatSpeed(double rate) =>
            Texts.Common.SpeedFactor(PlaybackSpeed.FormatNumber(rate));
    }
}
