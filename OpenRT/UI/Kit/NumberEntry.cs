using System;
using System.Collections.Concurrent;
using System.Globalization;

namespace OpenRT.UI.Kit
{
    /// <summary>The unit a number field shows after its value, and the suffixes it accepts when text is typed.</summary>
    public enum FieldUnit
    {
        None,

        /// <summary>A time stored in milliseconds; "ms" and "s" are both accepted.</summary>
        Milliseconds,

        /// <summary>A time stored in milliseconds and shown in seconds; "ms" and "s" are both accepted.</summary>
        Seconds,
        Percent,
        Pixels,
        Multiplier,

        /// <summary>An angle in degrees; the degree sign is accepted.</summary>
        Degrees
    }

    /// <summary>
    /// How text typed into a number field is read: the unit it may end with, and how many stored units one shown unit is.
    /// What the field shows is the setting's own label (see <c>SettingsLabels</c>); this only reads what is typed back.
    /// </summary>
    /// <param name="Factor">Stored value of one shown unit: 1000 for seconds over a time stored in milliseconds, 0.01 for a percentage over a fraction.</param>
    public sealed record NumberEntry(FieldUnit Unit, double Factor = 1.0)
    {
        private const double MillisecondsPerSecond = 1000.0;

        public static NumberEntry Plain { get; } = new(FieldUnit.None);

        public static NumberEntry Milliseconds { get; } = new(FieldUnit.Milliseconds);

        public static NumberEntry Seconds { get; } = new(FieldUnit.Seconds, MillisecondsPerSecond);

        /// <summary>A value on a 0 to 100 scale shown as a percentage.</summary>
        public static NumberEntry Percent { get; } = new(FieldUnit.Percent);

        /// <summary>A 0 to 1 fraction shown as a percentage.</summary>
        public static NumberEntry FractionPercent { get; } = new(FieldUnit.Percent, 0.01);

        /// <summary>An angle shown in degrees, such as a hue.</summary>
        public static NumberEntry Degrees { get; } = new(FieldUnit.Degrees);

        public static NumberEntry Pixels { get; } = new(FieldUnit.Pixels);

        public static NumberEntry Multiplier { get; } = new(FieldUnit.Multiplier);

        /// <summary>
        /// Reads <paramref name="text"/> as a number of this field: surrounding spaces, a decimal comma or point, a leading minus
        /// (also the Unicode minus sign) and one of the field's unit suffixes are accepted. A time field takes "ms" and "s"
        /// and converts. On success <paramref name="stored"/> is in the setting's own scale.
        /// </summary>
        public bool TryParse(string text, out double stored)
        {
            stored = 0.0;
            string body = text.Trim();
            double factor = Factor;
            foreach (var (suffix, suffixFactor) in SuffixesOf(Unit))
            {
                if (!body.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                body = body[..^suffix.Length].TrimEnd();
                factor = suffixFactor ?? Factor;
                break;
            }

            body = body.Replace('−', '-').Replace(',', '.');
            if (!IsPlainNumber(body)) return false;
            if (!double.TryParse(body, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)) return false;
            // The product of two decimal values carries float noise (70 times 0.01 is 0.7000000000000001).
            stored = Math.Round(number * factor, 6);
            return true;
        }

        // Every field of every frame splits its value's text; the distinct texts are few, so each is split once. A lookup of a
        // known text allocates nothing, which keeps the draw path free of per-frame garbage.
        private static readonly ConcurrentDictionary<string, (string Number, string Unit)> KnownSplits = new();
        private const int MaxKnownSplits = 512;

        /// <summary>
        /// Whether <paramref name="draft"/> holds anything but the characters of a plain number: a draft with its own unit or other
        /// letters is shown as typed, without the field's fixed unit beside it. Both minus signs, the point and the comma count as
        /// plain. It is a loop because it runs for every frame a field is edited, and a string's enumerator would allocate.
        /// </summary>
        public static bool CarriesUnit(string draft)
        {
            foreach (char ch in draft)
            {
                if (!(ch is >= '0' and <= '9' || ch is '.' or ',' or '-' or '−')) return true;
            }
            return false;
        }

        /// <summary>Splits a formatted value into its number and its unit: "1300 ms" is ("1300", "ms"); text with no number has an empty number.</summary>
        public static (string Number, string Unit) Split(string text)
        {
            if (KnownSplits.TryGetValue(text, out var known)) return known;
            int split = 0;
            while (split < text.Length && (text[split] is >= '0' and <= '9' || text[split] is '-' or '.')) split++;
            var parts = (text[..split], text[split..].Trim());
            if (KnownSplits.Count >= MaxKnownSplits) KnownSplits.Clear();
            KnownSplits[text] = parts;
            return parts;
        }

        // "ms" is tried before "s" so that "1500ms" is not read as 1500 m followed by s.
        private static (string Suffix, double? Factor)[] SuffixesOf(FieldUnit unit) => unit switch
        {
            FieldUnit.Milliseconds or FieldUnit.Seconds => new (string, double?)[] { ("ms", 1.0), ("s", MillisecondsPerSecond) },
            FieldUnit.Percent => new (string, double?)[] { ("%", null) },
            FieldUnit.Pixels => new (string, double?)[] { ("px", null) },
            FieldUnit.Degrees => new (string, double?)[] { ("°", null) },
            FieldUnit.Multiplier => new (string, double?)[] { ("x", null), ("×", null) },
            _ => Array.Empty<(string, double?)>()
        };

        // double.TryParse also reads names such as "Infinity" and "NaN", which are no numbers a player means.
        private static bool IsPlainNumber(string text)
        {
            int start = text.Length > 0 && text[0] == '-' ? 1 : 0;
            bool digit = false, point = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c is >= '0' and <= '9') digit = true;
                else if (c == '.' && !point) point = true;
                else return false;
            }
            return digit;
        }
    }
}
