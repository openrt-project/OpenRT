using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>
    /// How far the characters of a readout advance the pen, remembered for each of its pieces, a digit or the run of characters
    /// between two digits, so that a new number is placed where <see cref="IGlyphSource.CharacterAdvances"/> would place it
    /// without laying its text out again.
    /// <para>
    /// A piece's advances depend on two things outside it. The first is the character after it, which it may be kerned with. The
    /// second is the script it is shaped in, which digits and signs take from the letters of the text: with the bundled
    /// typeface the font library kerns "7." twice as tightly in a text without letters as beside Latin ones. Both are part of
    /// what a piece is remembered by.
    /// </para>
    /// One per glyph source, whose font never changes. Everything is forgotten when more is kept than <see cref="Limit"/>.
    /// Thread-safe.
    /// </summary>
    internal sealed class RememberedAdvances
    {
        /// <summary>A piece of a readout: its characters, and how far each of them advances the pen.</summary>
        internal sealed record Piece(string Text, float[] Advances);

        // Far more than the readouts hold: ten digits and their pairs, and a few words, at a handful of sizes.
        private const int Limit = 4096;

        private static readonly ConditionalWeakTable<IGlyphSource, RememberedAdvances> Sources = new();
        private static readonly string EveryDigitPair = BuildEveryDigitPair();

        private readonly object sync = new();
        private readonly Dictionary<(float Size, bool Bold, char Script), Table> tables = new();
        private int kept;

        /// <summary>What is remembered of <paramref name="source"/>'s font.</summary>
        public static RememberedAdvances For(IGlyphSource source) => Sources.GetValue(source, static _ => new RememberedAdvances());

        /// <summary>
        /// Whether <paramref name="text"/> can be placed piece by piece, and the letter that stands for its script
        /// (<paramref name="script"/>, '\0' for a text without letters). That holds for letters of one of the Latin, Greek and
        /// Cyrillic scripts among digits, signs and spaces. Anything else is laid out whole: other scripts, letters of two,
        /// combining and formatting characters, and opening brackets, whose width the bundled typeface takes from what stands
        /// on both sides of them.
        /// </summary>
        public static bool TryScriptOf(ReadOnlySpan<char> text, out char script)
        {
            script = '\0';
            foreach (char c in text)
            {
                bool known = c is < '\u0250' or >= '\u0370' and <= '\u052F' or >= '\u1E00' and <= '\u1EFF' or >= '\u2000' and <= '\u206F';
                if (!known || c is '(' or '[') return false;
                if (char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                    return false;
                if (!char.IsLetter(c)) continue;

                char own = c is >= '\u0370' and <= '\u03FF' ? '\u03BF' : c is >= '\u0400' and <= '\u052F' ? '\u043E' : 'o';
                if (script != '\0' && script != own) return false;
                script = own;
            }
            return true;
        }

        /// <summary>
        /// The piece <paramref name="slice"/> begins with: its first character if that is a digit, otherwise the characters up to
        /// the first digit. The rest of <paramref name="slice"/> is the character that follows the piece, if the text goes on.
        /// Allocates nothing for a piece already seen before the same character in the same script; a new digit or run of
        /// characters is measured here with every neighbour a number can bring it, so that no later number has to be.
        /// </summary>
        /// <param name="script">What <see cref="TryScriptOf"/> gave for the whole text.</param>
        public Piece Of(IGlyphSource source, ReadOnlySpan<char> slice, char script, float fontSize, bool isBold)
        {
            lock (sync)
            {
                if (kept >= Limit)
                {
                    tables.Clear();
                    kept = 0;
                }

                if (!tables.TryGetValue((fontSize, isBold, script), out var table))
                    tables[(fontSize, isBold, script)] = table = new Table();
                if (table.Find(slice) is { } known) return known;

                bool isDigit = char.IsAsciiDigit(slice[0]);
                if (isDigit ? !table.HasDigits : !table.Runs.Contains(slice[..Length(slice)].ToString()))
                {
                    Learn(source, table, slice[..Length(slice)].ToString(), script, fontSize, isBold);
                    if (table.Find(slice) is { } learned) return learned;
                }
                // A digit before a run of characters that is new: the run's pairs follow when the run itself is asked for.
                Measure(source, table, slice.ToString(), script, fontSize, isBold, firstOnly: true);
                return table.Find(slice)!;
            }
        }

        // How many characters the piece at the start of the text has: one digit, or everything up to the next digit.
        private static int Length(ReadOnlySpan<char> text)
        {
            if (char.IsAsciiDigit(text[0])) return 1;
            int length = 1;
            while (length < text.Length && !char.IsAsciiDigit(text[length])) length++;
            return length;
        }

        // Records every neighbour a number can bring a new piece: every digit before every digit and at the end of a text, and a
        // run of characters at the end of a text, before every digit and after every digit. Two runs never stand side by side.
        private void Learn(IGlyphSource source, Table table, string piece, char script, float fontSize, bool isBold)
        {
            if (!table.HasDigits)
            {
                table.HasDigits = true;
                // Among digits alone nothing past the neighbour matters, so one sample holds every pair.
                Measure(source, table, EveryDigitPair, script, fontSize, isBold);
                for (char digit = '0'; digit <= '9'; digit++)
                    Measure(source, table, NumberText.SingleCharacter(digit), script, fontSize, isBold);
            }
            if (char.IsAsciiDigit(piece[0])) return;

            table.Runs.Add(piece);
            Measure(source, table, piece, script, fontSize, isBold);
            // Each pair on its own: in one long sample, what stands further on would reach into the pair's advances.
            for (char digit = '0'; digit <= '9'; digit++)
            {
                Measure(source, table, piece + digit, script, fontSize, isBold, firstOnly: true);
                Measure(source, table, string.Concat(NumberText.SingleCharacter(digit), piece.AsSpan(0, 1)), script, fontSize, isBold, firstOnly: true);
            }
        }

        private static string BuildEveryDigitPair()
        {
            var pairs = new StringBuilder(200);
            for (int pair = 0; pair < 100; pair++) pairs.Append((char)('0' + pair / 10)).Append((char)('0' + pair % 10));
            return pairs.ToString();
        }

        // Lays the sample out once and records its pieces (or only the first), each under its characters and the one that
        // follows it, with its characters' advances. A letter of the script, set apart by a space in front, gives the digits and
        // signs of the sample the script they have in a text with that letter.
        private void Measure(IGlyphSource source, Table table, string sample, char script, float fontSize, bool isBold, bool firstOnly = false)
        {
            if (firstOnly && table.Find(sample) != null) return;

            string text = script == '\0' ? sample : string.Concat(NumberText.SingleCharacter(script), " ", sample);
            float[] advances = source.CharacterAdvances(text, fontSize, isBold);
            int lead = text.Length - sample.Length;
            for (int start = 0; start < sample.Length;)
            {
                int length = Length(sample.AsSpan(start));
                string slice = sample.Substring(start, Math.Min(sample.Length - start, length + 1));
                if (table.Find(slice) == null)
                {
                    string piece = length == 1 ? NumberText.SingleCharacter(sample[start]) : sample.Substring(start, length);
                    table.Add(slice, new Piece(piece, advances.AsSpan(lead + start, length).ToArray()));
                    kept++;
                }
                if (firstOnly) return;
                start += length;
            }
        }

        // The pieces of one size, weight and script, each under its characters and the one that follows it.
        private sealed class Table
        {
            private readonly Dictionary<string, Piece> pieces = new(StringComparer.Ordinal);
            private readonly Dictionary<string, Piece>.AlternateLookup<ReadOnlySpan<char>> bySpan;

            public Table() => bySpan = pieces.GetAlternateLookup<ReadOnlySpan<char>>();

            public bool HasDigits { get; set; }
            public HashSet<string> Runs { get; } = new(StringComparer.Ordinal);

            public Piece? Find(ReadOnlySpan<char> slice) => bySpan.TryGetValue(slice, out var piece) ? piece : null;

            public void Add(string slice, Piece piece) => pieces[slice] = piece;
        }
    }
}
