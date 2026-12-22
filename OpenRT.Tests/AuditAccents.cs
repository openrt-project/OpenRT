using System.Collections.Generic;
using System.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>The accent choices the colour audits run with.</summary>
    internal static class AuditAccents
    {
        /// <summary>Own colours at the awkward ends: the lightest hue, near black and mid grey.</summary>
        public static readonly string[] OwnColours = { "#FFFF00", "#101010", "#808080" };

        /// <summary>Every ready colour <paramref name="shipped"/> offers, then the awkward own colours, in <paramref name="mode"/>.</summary>
        public static IReadOnlyList<(string Name, UiPreferences Preferences)> In(UiSkin shipped, ThemeMode mode) =>
            shipped.AccentPresets.Keys
                .Select(name => (name, new UiPreferences { Mode = mode, Accent = AccentSource.Preset, Preset = name }))
                .Concat(OwnColours.Select(hex => (hex, new UiPreferences { Mode = mode, Accent = AccentSource.Custom, Custom = Colour4.FromHex(hex) })))
                .ToList();
    }
}
