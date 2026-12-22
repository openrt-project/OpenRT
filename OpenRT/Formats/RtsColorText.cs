using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenRT.Formats
{
    /// <summary>
    /// The colors of a skin file that Rhythm Typer hands to its canvas as they are, which takes text only: an
    /// <c>{r, g, b, a}</c> object there draws nothing, and its hidden mode fails on one. The game converts its other colors
    /// itself.
    /// </summary>
    internal static class RtsColorText
    {
        /// <summary>The entries of <c>colors</c> that hold one such color.</summary>
        public static readonly IReadOnlyList<string> Names = new[] { "border", "label", "approachCircle", "holdNote", "holdNoteActive" };

        /// <summary>The tables of <c>colors</c> with such a color for single keys.</summary>
        public static readonly IReadOnlyList<string> KeyTables = new[]
        {
            "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors", "keyHoverColors",
            "keyApproachCircles", "keyHoldNotes", "keyHoldNotesActive",
        };

        /// <summary>
        /// A color as text the canvas reads: <c>#RRGGBB</c> or <c>#RRGGBBAA</c>, and <c>rgba()</c> for an alpha those
        /// cannot hold to three decimals. Channels are 0 to 255, <paramref name="a"/> 0 to 1.
        /// </summary>
        public static string Of(double r, double g, double b, double a)
        {
            byte red = Channel(r), green = Channel(g), blue = Channel(b);
            double alpha = Math.Clamp(a, 0.0, 1.0);
            byte opacity = Channel(alpha * 255.0);
            if (Math.Abs(Math.Round(opacity / 255.0, 3, MidpointRounding.AwayFromZero) - alpha) > 1e-9)
                return string.Create(CultureInfo.InvariantCulture, $"rgba({red}, {green}, {blue}, {alpha})");
            return opacity == 255 ? $"#{red:X2}{green:X2}{blue:X2}" : $"#{red:X2}{green:X2}{blue:X2}{opacity:X2}";
        }

        /// <summary>
        /// The name the game looks the entry called <paramref name="name"/> of a key table up by (the space bar is
        /// <c>" "</c>, letters are lower case), or null for a name that is no key.
        /// </summary>
        public static string? LookedUpName(string name) =>
            FormatKeys.TryFromRhythmTyper(name, out byte key) ? FormatKeys.ToRtmKey(key) : null;

        private static byte Channel(double value) =>
            (byte)Math.Round(Math.Clamp(value, 0.0, 255.0), MidpointRounding.AwayFromZero);
    }
}
