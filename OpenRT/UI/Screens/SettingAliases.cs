using System;
using System.Collections.Generic;
using System.Linq;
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
        private static readonly IReadOnlyList<string> ShapeLabels = SettingsLabels.ShapeIds.Select(SettingsLabels.Shape).ToList();

        public static DropdownRow KeyShape(SkinManager s) =>
            new("Key shape", "The outline of every key.", () => ShapeLabels,
                () => SettingsCatalog.IndexOf(SettingsLabels.ShapeIds, s.ShapeType.Value), i => s.ShapeType.Value = SettingsLabels.ShapeIds[i],
                () => SettingsLabels.Shape(s.ShapeType.Value))
            {
                Keywords = new[] { "circle", "square", "hexagon", "diamond", "triangle", "round" }
            };

        public static SliderRow KeySize(SkinManager s) =>
            new("Key size", "Size of each key.", SliderPart.Of(s.KeySize, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
            {
                Keywords = new[] { "scale", "bigger", "smaller", "zoom" }
            };

        public static SliderRow KeySpacing(SkinManager s) =>
            new("Key spacing", "Gap between keys in a row.", SliderPart.Of(s.KeySpacing, v => SettingsLabels.Multiplier(v, 2), NumberEntry.Multiplier))
            {
                Keywords = new[] { "distance", "padding", "horizontal" }
            };

        public static SliderRow UnpressedKeyOpacity(SkinManager s) =>
            new("Unpressed key opacity", "Opacity of keys that are not pressed.", SliderPart.Of(s.NoteOpacity, SettingsLabels.Percent, NumberEntry.Percent))
            {
                Keywords = new[] { "transparent", "transparency", "idle", "alpha", "appearing" }
            };

        public static SliderRow KeyPressGlow(SkinManager s) =>
            new("Key press glow", "Glow around a pressed key.", SliderPart.Of(s.KeyPressGlowIntensity, SettingsLabels.Whole, NumberEntry.Plain))
            {
                Keywords = new[] { "light", "shine", "bloom", "halo" }
            };

        public static SliderRow HitGlow(SkinManager s) =>
            new("Hit glow", "Glow when a note is hit.", SliderPart.Of(s.HitGlowIntensity, SettingsLabels.Whole, NumberEntry.Plain))
            {
                Keywords = new[] { "light", "shine", "bloom", "flash" }
            };

        public static ToggleRow Particles(SkinManager s) =>
            new("Particles", "Particle effects when a note is hit.", s.ParticlesEnabled)
            {
                Keywords = new[] { "sparks", "burst", "explosion" }
            };

        /// <param name="enabled">When the row applies; null for always.</param>
        /// <param name="alsoSet">Runs with every size the row stores, after the setting holds it (the editor writes it into the skin file too).</param>
        public static SliderRow LabelSize(SkinManager s, Func<bool>? enabled = null, Action<double>? alsoSet = null) =>
            new("Label size", "Size of the letters on keys.", SliderPart.Of(s.KeyLabelSize, SettingsLabels.Pixels, NumberEntry.Pixels, alsoSet), enabled)
            {
                Keywords = new[] { "font", "text", "character" }
            };

        /// <param name="enabled">When the row applies; null for always.</param>
        public static ToggleRow IgnoreHolds(SkinManager s, Func<bool>? enabled = null) =>
            new("Ignore holds", "Holds do not count as simultaneous notes.", s.IgnoreSimultaneousHolds, enabled)
            {
                Keywords = new[] { "chord", "long", "ln", "exclude" }
            };
    }
}
