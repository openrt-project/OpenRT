using System;
using System.Collections.Generic;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The settings search of the page and the sidebar: how a query matches a setting's label, description, section name and
    /// keywords, and the line that sums up its results.
    /// </summary>
    public static class SettingsSearch
    {
        /// <summary>The most keywords a setting carries; more would make a query match settings it has little to do with.</summary>
        public const int MaxKeywords = 6;

        /// <summary>The query as it is matched and highlighted: without the spaces around it.</summary>
        public static string Normalize(string? query) => query?.Trim() ?? "";

        /// <summary>Whether <paramref name="query"/> narrows the list: an empty or blank query shows every setting.</summary>
        public static bool IsActive(string? query) => Normalize(query).Length > 0;

        /// <summary>
        /// The line a search shows over its results: how many settings match <paramref name="text"/> (a normalized query) and in
        /// how many sections, or that none do.
        /// </summary>
        public static string Summary(string text, int matchTotal, int matchSections) =>
            matchTotal == 0
                ? $"No settings match \"{text}\"."
                : $"{matchTotal} {(matchTotal == 1 ? "setting matches" : "settings match")} \"{text}\" in {matchSections} {(matchSections == 1 ? "section" : "sections")}.";

        /// <summary>
        /// Search summary that appends a short hint when hidden cross-mode settings also match <paramref name="text"/>.
        /// Identical to <see cref="Summary"/> when <paramref name="otherModeMatches"/> is zero.
        /// </summary>
        public static string SummaryWithOtherMode(string text, int matchTotal, int matchSections, int otherModeMatches, string otherModeName)
        {
            string baseSummary = Summary(text, matchTotal, matchSections);
            if (otherModeMatches <= 0) return baseSummary;
            string noun = otherModeMatches == 1 ? "match" : "matches";
            return $"{baseSummary} {otherModeMatches} more {noun} in {otherModeName} — switch Mode to view.";
        }

        /// <summary>Whether the label or the description contains the query, ignoring case.</summary>
        public static bool Matches(string label, string description, string? query)
        {
            string text = Normalize(query);
            if (text.Length == 0) return false;
            return label.Contains(text, StringComparison.OrdinalIgnoreCase) || description.Contains(text, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether every word of the query, ignoring case, is part of the label, the description, the name of the section the
        /// setting is in, or one of its keywords. The words may sit in different places, so "hit windows" finds the row whose
        /// description says "hit" and whose keywords hold "windows", and "hidden fade" still finds "Hidden fade point".
        /// </summary>
        public static bool Matches(string label, string description, string section, IReadOnlyList<string> keywords, string? query)
        {
            var rest = Normalize(query).AsSpan();
            if (rest.IsEmpty) return false;
            // Walked as spans: the list is filtered on every keystroke, and splitting into strings would allocate per row.
            while (!rest.IsEmpty)
            {
                int end = rest.IndexOfAny(' ', '\t');
                var word = end < 0 ? rest : rest[..end];
                rest = end < 0 ? ReadOnlySpan<char>.Empty : rest[(end + 1)..];
                if (word.IsEmpty) continue;
                if (!Holds(label, word) && !Holds(description, word) && !Holds(section, word) && !AnyHolds(keywords, word)) return false;
            }
            return true;
        }

        private static bool Holds(string field, ReadOnlySpan<char> word) => field.AsSpan().IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool AnyHolds(IReadOnlyList<string> fields, ReadOnlySpan<char> word)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                if (Holds(fields[i], word)) return true;
            }
            return false;
        }
    }

    /// <summary>The window of options an open dropdown shows when it has more than fit.</summary>
    public static class DropdownWindow
    {
        /// <summary>
        /// The first option to show for a list of <paramref name="count"/> options of which <paramref name="visible"/> fit, starting
        /// from <paramref name="first"/>: clamped to the list, then moved just far enough to show <paramref name="highlight"/>
        /// (ignored when negative).
        /// </summary>
        public static int Start(int count, int visible, int highlight, int first)
        {
            int last = Math.Max(0, count - visible);
            int start = Math.Clamp(first, 0, last);
            if (highlight < 0) return start;
            if (highlight < start) return Math.Min(highlight, last);
            if (highlight >= start + visible) return Math.Clamp(highlight - visible + 1, 0, last);
            return start;
        }
    }
}
