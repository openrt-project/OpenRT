using System;
using System.Globalization;
using OpenRT.Framework.Graphics;

namespace OpenRT.Skinning
{
    /// <summary>The hex colour text the skin editor shows and reads: opaque "#RRGGBB" with the opacity kept apart.</summary>
    public static class HexColour
    {
        /// <summary>The colour's red, green and blue as "#RRGGBB" in capitals; alpha is not part of the text.</summary>
        public static string Format(Colour4 colour) => $"#{Channel(colour.R):X2}{Channel(colour.G):X2}{Channel(colour.B):X2}";

        /// <summary>As <see cref="Format"/>, in lower case (the style of Rhythm Typer's snap colour table).</summary>
        public static string FormatLower(Colour4 colour) => Format(colour).ToLowerInvariant();

        /// <summary>
        /// Reads "#RRGGBB" or "#RGB" (the '#' is optional) into <paramref name="colour"/>, opaque. Returns false for any other
        /// text, including one with an alpha part, which the editor sets with its opacity slider instead.
        /// </summary>
        public static bool TryParse(string text, out Colour4 colour)
        {
            colour = Colour4.White;
            string hex = text.Trim().TrimStart('#');
            if (hex.Length == 3) hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            if (hex.Length != 6) return false;
            foreach (char ch in hex)
            {
                if (!Uri.IsHexDigit(ch)) return false;
            }
            colour = new Colour4(
                byte.Parse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return true;
        }

        /// <summary>Whether two colours are the same at the 8 bits a channel a skin's text holds, opacity included.</summary>
        public static bool SameShade(Colour4 first, Colour4 second) =>
            Channel(first.R) == Channel(second.R) && Channel(first.G) == Channel(second.G)
            && Channel(first.B) == Channel(second.B) && Channel(first.A) == Channel(second.A);

        private static int Channel(float value) => (int)Math.Round(Math.Clamp(value, 0f, 1f) * 255f);
    }
}
