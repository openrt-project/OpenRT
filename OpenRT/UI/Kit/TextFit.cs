using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Graphics.Fonts;

namespace OpenRT.UI.Kit
{
    /// <summary>Cuts a line of text with an ellipsis so it fits a width, between whole characters.</summary>
    public static class TextFit
    {
        public const string Ellipsis = "…";

        // A cut keeps whole characters as a reader sees them (extended grapheme clusters): half a surrogate pair or of
        // an emoji sequence lays out as something else, often wider than the whole. A cut's width then never shrinks
        // as it keeps more characters (trimmed spaces only make two cuts equal), so the search finds the same cut as
        // trying every length from the longest. Each measurement of a new cut is a full layout pass, so the search
        // starts from the share of the text that fits and widens its steps from there: about three measurements for
        // an ordinary line, never more than about twice log2(length).

        /// <summary>
        /// <paramref name="text"/> when it fits <paramref name="maxWidth"/>; otherwise its longest start followed by
        /// "…" that fits, or "…" alone.
        /// </summary>
        public static string End(string text, float maxWidth, Func<string, float> measure)
        {
            string bounded = TextSanitiser.CapFromStart(text, TextSanitiser.MaxDisplayLength, out bool truncated);
            string candidate;
            if (truncated)
            {
                int bodyBudget = TextSanitiser.MaxDisplayLength - Ellipsis.Length;
                bounded = bounded.TrimEnd();
                if (bounded.Length > bodyBudget)
                    bounded = TextSanitiser.CapFromStart(bounded, bodyBudget, out _).TrimEnd();
                candidate = bounded + Ellipsis;
            }
            else
            {
                candidate = bounded;
            }

            float full = measure(candidate);
            if (full <= maxWidth) return candidate;
            int[] starts = CharacterStarts(bounded);
            string Cut(int kept) => bounded[..starts[kept]].TrimEnd() + Ellipsis;
            int kept = LongestFitting(starts.Length, Guess(starts.Length, maxWidth, full), k => measure(Cut(k)) <= maxWidth);
            return kept > 0 ? Cut(kept) : Ellipsis;
        }

        /// <summary>
        /// <paramref name="text"/> when it fits <paramref name="maxWidth"/>; otherwise "…" followed by its longest
        /// end that fits (for typed text, whose end matters), or "…" alone.
        /// </summary>
        public static string Start(string text, float maxWidth, Func<string, float> measure)
        {
            string bounded = TextSanitiser.CapFromEnd(text, TextSanitiser.MaxDisplayLength, out bool truncated);
            string candidate;
            if (truncated)
            {
                int bodyBudget = TextSanitiser.MaxDisplayLength - Ellipsis.Length;
                bounded = bounded.TrimStart();
                if (bounded.Length > bodyBudget)
                    bounded = TextSanitiser.CapFromEnd(bounded, bodyBudget, out _).TrimStart();
                candidate = Ellipsis + bounded;
            }
            else
            {
                candidate = bounded;
            }

            float full = measure(candidate);
            if (full <= maxWidth) return candidate;
            int[] starts = CharacterStarts(bounded);
            string Cut(int kept) => Ellipsis + bounded[starts[starts.Length - kept]..].TrimStart();
            int kept = LongestFitting(starts.Length, Guess(starts.Length, maxWidth, full), k => measure(Cut(k)) <= maxWidth);
            return kept > 0 ? Cut(kept) : Ellipsis;
        }

        /// <summary>The index where each character of <paramref name="text"/> starts, as a reader counts characters.</summary>
        public static int[] CharacterStarts(string text)
        {
            var starts = new List<int>(text.Length);
            for (int i = 0; i < text.Length; i += StringInfo.GetNextTextElementLength(text, i)) starts.Add(i);
            return starts.ToArray();
        }

        private static int Guess(int count, float maxWidth, float fullWidth) =>
            Math.Clamp((int)(count * (maxWidth / fullWidth)), 1, Math.Max(1, count - 1));

        /// <summary>
        /// The largest number of kept characters in 1 to <paramref name="count"/> - 1 whose cut fits, or 0 when none
        /// does. The whole text (<paramref name="count"/>) is known not to fit.
        /// </summary>
        private static int LongestFitting(int count, int guess, Func<int, bool> fits)
        {
            if (count < 2) return 0;

            // Bracket the answer between a count that fits (or 0) and one that does not (or the whole text).
            int low = 0, high = count;
            if (fits(guess))
            {
                low = guess;
                for (int step = 1; low + step < count; step *= 2)
                {
                    if (!fits(low + step))
                    {
                        high = low + step;
                        break;
                    }
                    low += step;
                }
            }
            else
            {
                high = guess;
                for (int step = 1; high - step >= 1; step *= 2)
                {
                    if (fits(high - step))
                    {
                        low = high - step;
                        break;
                    }
                    high -= step;
                }
            }

            while (high - low > 1)
            {
                int middle = low + (high - low) / 2;
                if (fits(middle)) low = middle;
                else high = middle;
            }
            return low;
        }
    }
}
