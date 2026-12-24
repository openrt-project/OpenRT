using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The settings the skin editor offers a second time. Each row is defined here once and built from this definition by both
    /// the settings screen and the editor, so its label, description, range, step, unit and keywords cannot differ between the
    /// two, and both edit the player's own setting.
    /// </summary>
    internal static class SettingAliases
    {
        private static readonly TextBuilt<IReadOnlyList<string>> ShapeLabels =
            new(() => SettingsLabels.ShapeIds.Select(SettingsLabels.Shape).ToList());

        public static DropdownRow KeyShape(SkinManager s) =>
            new(Texts.Settings.KeyShape, Texts.Settings.KeyShapeDescription, () => ShapeLabels.Value,
                () => SettingsCatalog.IndexOf(SettingsLabels.ShapeIds, s.ShapeType.Value), i => s.ShapeType.Value = SettingsLabels.ShapeIds[i],
                () => SettingsLabels.Shape(s.ShapeType.Value))
            {
                SearchWords = Texts.Settings.KeyShapeSearch
            };

        public static SliderRow KeySize(SkinManager s) =>
            new(Texts.Settings.KeySize, Texts.Settings.KeySizeDescription, SliderPart.Of(s.KeySize, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
            {
                SearchWords = Texts.Settings.KeySizeSearch
            };

        public static SliderRow KeySpacing(SkinManager s) =>
            new(Texts.Settings.KeySpacing, Texts.Settings.KeySpacingDescription, SliderPart.Of(s.KeySpacing, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
            {
                SearchWords = Texts.Settings.KeySpacingSearch
            };

        public static SliderRow UnpressedKeyOpacity(SkinManager s) =>
            new(Texts.Settings.IdleKeyOpacity, Texts.Settings.IdleKeyOpacityDescription, SliderPart.Of(s.NoteOpacity, SettingsLabels.Percent, NumberEntry.Percent))
            {
                SearchWords = Texts.Settings.IdleKeyOpacitySearch
            };

        public static SliderRow KeyPressGlow(SkinManager s) =>
            new(Texts.Settings.PressedKeyLight, Texts.Settings.PressedKeyLightDescription, SliderPart.Of(s.KeyPressGlowIntensity, SettingsLabels.Whole, NumberEntry.Plain))
            {
                SearchWords = Texts.Settings.PressedKeyLightSearch
            };

        public static SliderRow HitGlow(SkinManager s) =>
            new(Texts.Settings.NoteHitLight, Texts.Settings.NoteHitLightDescription, SliderPart.Of(s.HitGlowIntensity, SettingsLabels.Whole, NumberEntry.Plain))
            {
                SearchWords = Texts.Settings.NoteHitLightSearch
            };

        public static ToggleRow Particles(SkinManager s) =>
            new(Texts.Settings.HitParticles, Texts.Settings.HitParticlesDescription, s.ParticlesEnabled)
            {
                SearchWords = Texts.Settings.HitParticlesSearch
            };

        /// <param name="enabled">When the row applies; null for always.</param>
        /// <param name="alsoSet">Runs with every size the row stores, after the setting holds it (the editor writes it into the skin file too).</param>
        public static SliderRow LabelSize(SkinManager s, Func<bool>? enabled = null, Action<double>? alsoSet = null) =>
            new(Texts.Settings.KeyLetterSize, Texts.Settings.KeyLetterSizeDescription, SliderPart.Of(s.KeyLabelSize, SettingsLabels.Pixels, NumberEntry.Pixels, alsoSet), enabled)
            {
                SearchWords = Texts.Settings.KeyLetterSizeSearch
            };

        /// <param name="enabled">When the row applies; null for always.</param>
        public static ToggleRow IgnoreHolds(SkinManager s, Func<bool>? enabled = null) =>
            new(Texts.Settings.TogetherIgnoreHolds, Texts.Settings.TogetherIgnoreHoldsDescription, s.IgnoreSimultaneousHolds, enabled)
            {
                SearchWords = Texts.Settings.TogetherIgnoreHoldsSearch
            };
    }
}
