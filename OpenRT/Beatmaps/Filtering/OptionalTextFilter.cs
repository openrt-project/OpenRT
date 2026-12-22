using System;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>How a <see cref="OptionalTextFilter"/> compares its term with a field.</summary>
    public enum TextMatchMode
    {
        /// <summary>The field contains the term.</summary>
        Substring,

        /// <summary>The term appears in the field as whole words (<c>"star"</c> matches "A star" but not "Starlight").</summary>
        IsolatedPhrase,

        /// <summary>The field equals the term (<c>"star"!</c>).</summary>
        FullPhrase
    }

    /// <summary>
    /// A text condition on one field. Matching ignores case and compares ordinally, so the result never
    /// depends on the machine's culture. An empty term accepts everything.
    /// </summary>
    public readonly struct OptionalTextFilter
    {
        private OptionalTextFilter(string term, TextMatchMode mode, bool exclude)
        {
            SearchTerm = term;
            MatchMode = mode;
            ExcludeTerm = exclude;
        }

        /// <summary>The term to look for, without its quotes.</summary>
        public string SearchTerm { get; }

        public TextMatchMode MatchMode { get; }

        /// <summary>When true, the filter accepts the fields that do not match the term.</summary>
        public bool ExcludeTerm { get; }

        public bool HasFilter => !string.IsNullOrEmpty(SearchTerm);

        /// <summary>
        /// Reads a user-typed term. Unquoted text is a substring match, <c>"text"</c> an isolated phrase and
        /// <c>"text"!</c> a full-string match. A quote left open still selects the isolated phrase.
        /// </summary>
        public static OptionalTextFilter Parse(string? raw, bool exclude = false)
        {
            string text = raw ?? "";

            if (text.Length == 0 || text[0] != '"')
                return new OptionalTextFilter(text, TextMatchMode.Substring, exclude);

            // The length check keeps the opening quote and the closing `"!` from being the same characters.
            if (text.Length >= 3 && text.EndsWith("\"!", StringComparison.Ordinal))
                return new OptionalTextFilter(text.Substring(1, text.Length - 3).Trim('"'), TextMatchMode.FullPhrase, exclude);

            return new OptionalTextFilter(text.Trim('"'), TextMatchMode.IsolatedPhrase, exclude);
        }

        /// <summary>
        /// Whether <paramref name="value"/> satisfies the filter. A missing or empty field never matches
        /// the term, so it satisfies an excluding filter and fails an including one.
        /// </summary>
        public bool Matches(string? value)
        {
            if (!HasFilter)
                return true;

            if (string.IsNullOrEmpty(value))
                return ExcludeTerm;

            bool result = MatchMode switch
            {
                TextMatchMode.FullPhrase => string.Equals(value, SearchTerm, StringComparison.OrdinalIgnoreCase),
                TextMatchMode.IsolatedPhrase => ContainsAsWords(value, SearchTerm),
                _ => value.Contains(SearchTerm, StringComparison.OrdinalIgnoreCase)
            };

            return result != ExcludeTerm;
        }

        // A word boundary is only required on a side where the term itself ends in a word character, so a
        // term such as "c++" or "\" still matches when it is followed by a space.
        private static bool ContainsAsWords(string value, string term)
        {
            int from = 0;

            while (from <= value.Length - term.Length)
            {
                int index = value.IndexOf(term, from, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    return false;

                bool startsClean = index == 0 || !IsWordChar(term[0]) || !IsWordChar(value[index - 1]);
                int end = index + term.Length;
                bool endsClean = end == value.Length || !IsWordChar(term[^1]) || !IsWordChar(value[end]);

                if (startsClean && endsClean)
                    return true;

                from = index + 1;
            }

            return false;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
    }
}
