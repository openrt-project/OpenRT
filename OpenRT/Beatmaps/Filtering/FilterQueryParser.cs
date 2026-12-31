using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenRT.Beatmaps.Filtering
{
    /// <summary>
    /// Turns the text typed into the song select search box into a <see cref="FilterCriteria"/>. The query
    /// syntax is described below.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A keyword condition is <c>key</c>, an operator (<c>=</c> <c>:</c> <c>!=</c> <c>!:</c> <c>&lt;</c>
    /// <c>&lt;=</c> <c>&lt;:</c> <c>&gt;</c> <c>&gt;=</c> <c>&gt;:</c>) and a value, for example
    /// <c>stars&gt;=5 bpm:180 artist="the band"</c>. A recognised condition is cut out of the text. An
    /// unknown keyword, an operator the keyword does not support, or a value that does not parse leaves the
    /// text in place as a free-text term.
    /// </para>
    /// <para>
    /// What is left is free text: <c>[Name</c> or <c>[Name]</c> after whitespace is a difficulty-name
    /// condition, <c>"a phrase"</c> is an isolated-phrase term, <c>"a phrase"!</c> a full-string term, and
    /// every other whitespace-separated word is a substring term.
    /// </para>
    /// <para>
    /// Parsing never throws. A query longer than <see cref="MaxQueryLength"/> characters is cut to that
    /// length.
    /// </para>
    /// </remarks>
    public static partial class FilterQueryParser
    {
        public const int MaxQueryLength = 1024;

        // Regex timeouts bound the work a hostile query can cost; the parser falls back to plain words.
        private const int RegexTimeoutMilliseconds = 250;

        private const double StarsTolerance = 0;
        private const double BpmTolerance = 0.5;
        private const double OverallDifficultyTolerance = 0.05;

        private readonly record struct NumericKeyword(NumericField Field, double Tolerance, bool IsDuration = false);

        private static readonly Dictionary<string, NumericKeyword> NumericKeywords = new(StringComparer.Ordinal)
        {
            ["rr"] = new NumericKeyword(NumericField.Rating, StarsTolerance),
            ["star"] = new NumericKeyword(NumericField.Stars, StarsTolerance),
            ["stars"] = new NumericKeyword(NumericField.Stars, StarsTolerance),
            ["sr"] = new NumericKeyword(NumericField.Stars, StarsTolerance),
            ["bpm"] = new NumericKeyword(NumericField.Bpm, BpmTolerance),
            ["length"] = new NumericKeyword(NumericField.Length, 0, IsDuration: true),
            ["od"] = new NumericKeyword(NumericField.OverallDifficulty, OverallDifficultyTolerance),
            ["notes"] = new NumericKeyword(NumericField.Notes, 0),
            ["holds"] = new NumericKeyword(NumericField.Holds, 0),
            ["rolls"] = new NumericKeyword(NumericField.Rolls, 0),
            ["typing"] = new NumericKeyword(NumericField.Typing, 0),
            ["key"] = new NumericKeyword(NumericField.Keys, 0),
            ["keys"] = new NumericKeyword(NumericField.Keys, 0),
            ["k"] = new NumericKeyword(NumericField.Keys, 0)
        };

        private static readonly Dictionary<string, TextField> TextKeywords = new(StringComparer.Ordinal)
        {
            ["artist"] = TextField.Artist,
            ["title"] = TextField.Title,
            ["mapper"] = TextField.Mapper,
            ["creator"] = TextField.Mapper,
            ["author"] = TextField.Mapper,
            ["diff"] = TextField.Difficulty,
            ["difficulty"] = TextField.Difficulty,
            ["tag"] = TextField.Tag,
            ["tags"] = TextField.Tag,
            ["language"] = TextField.Language
        };

        // key, operator, then a quoted value (with an optional full-phrase "!") or the rest of the word.
        [GeneratedRegex(@"\b(?<key>\w+)(?<op>(!?(:|=)|(>|<)(:|=)?))(?<value>("".*?""[!]?)|(\S*))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex QuerySyntax();

        // A difficulty tag opens after whitespace and runs to a "]" that ends the word, or to the end of
        // the text when it is left open. Lazy, so a second bracketed tag is not swallowed by the first.
        [GeneratedRegex(@"(?<!\S)\[(?<name>.*?)(\](?=\s|\z)|\z)",
            RegexOptions.Singleline | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex BracketedDifficulty();

        [GeneratedRegex(@"""[^""]+""!?", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex QuotedPhrase();

        // Digits are spelled [0-9] so that non-Latin digits never reach the number parser.
        [GeneratedRegex(@"^((?<hours>[0-9]+):)?(?<minutes>[0-9]+):(?<seconds>[0-9]+)\z",
            RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex ClockDuration();

        [GeneratedRegex(@"^((?<hours>[0-9]+(\.[0-9]+)?)h)?((?<minutes>[0-9]+(\.[0-9]+)?)m)?((?<seconds>[0-9]+(\.[0-9]+)?)s)?\z",
            RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex UnitDuration();

        [GeneratedRegex(@"^(?<seconds>[0-9]+(\.[0-9]+)?)\z", RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex BareSeconds();

        // The keys of the two halves as they are shown, the same on both sides, such as 4k+4k.
        [GeneratedRegex(@"^(?<keys>[0-9]{1,2})k\+\k<keys>k\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex ShorthandHalves();

        [GeneratedRegex(@"^(?<keys>[0-9]{1,2})k(\+(?<scratch>[0-9]{1,2}))?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
        private static partial Regex ShorthandKeymode();

        /// <summary>Parses <paramref name="query"/>; a null or blank query gives criteria that match everything.</summary>
        public static FilterCriteria Parse(string? query)
        {
            string text = query ?? "";
            if (text.Length > MaxQueryLength)
                text = text.Substring(0, MaxQueryLength);

            var criteria = new FilterCriteria();

            try
            {
                string remaining = ExtractKeywords(criteria, text);
                remaining = ExtractShorthandTokens(criteria, remaining);
                criteria.SearchText = remaining.Trim();
                ExtractFreeText(criteria, remaining);
                return criteria;
            }
            catch (RegexMatchTimeoutException)
            {
                var fallback = new FilterCriteria { SearchText = text.Trim() };
                foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    fallback.AddSearchTerm(OptionalTextFilter.Parse(word));
                return fallback;
            }
        }

        private static string ExtractKeywords(FilterCriteria criteria, string text)
        {
            var remaining = new StringBuilder(text.Length);
            int copiedUpTo = 0;

            foreach (Match match in QuerySyntax().Matches(text))
            {
                string key = match.Groups["key"].Value.ToLowerInvariant();

                if (!TryParseOperator(match.Groups["op"].Value, out var op)
                    || !TryApplyKeyword(criteria, key, op, match.Groups["value"].Value))
                    continue;

                remaining.Append(text, copiedUpTo, match.Index - copiedUpTo).Append(' ');
                copiedUpTo = match.Index + match.Length;
            }

            remaining.Append(text, copiedUpTo, text.Length - copiedUpTo);
            return remaining.ToString();
        }

        // Extracts bare keymode shorthand tokens (4k, 6k, 7k, 8k, 7k+1, 5k+1, scratch) while skipping quoted phrases and brackets.
        private static string ExtractShorthandTokens(FilterCriteria criteria, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return text;

            var excludedSpans = new List<(int Start, int End)>();
            foreach (Match m in QuotedPhrase().Matches(text))
                excludedSpans.Add((m.Index, m.Index + m.Length));
            foreach (Match m in BracketedDifficulty().Matches(text))
            {
                if (!OverlapsAny(excludedSpans, m.Index, m.Index + m.Length))
                    excludedSpans.Add((m.Index, m.Index + m.Length));
            }

            var remaining = new StringBuilder(text.Length);
            int copiedUpTo = 0;
            bool changed = false;
            int i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    i++;
                    continue;
                }

                int tokenStart = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]))
                    i++;
                int tokenEnd = i;

                if (OverlapsAny(excludedSpans, tokenStart, tokenEnd))
                    continue;

                string token = text.Substring(tokenStart, tokenEnd - tokenStart);
                if (TryApplyDoubleName(criteria, token, text, excludedSpans, ref tokenEnd))
                    i = tokenEnd;
                else if (!TryApplyShorthandToken(criteria, token))
                    continue;

                remaining.Append(text, copiedUpTo, tokenStart - copiedUpTo).Append(' ');
                copiedUpTo = tokenEnd;
                changed = true;
            }

            if (!changed)
                return text;

            remaining.Append(text, copiedUpTo, text.Length - copiedUpTo);
            return remaining.ToString();
        }

        private static bool OverlapsAny(List<(int Start, int End)> spans, int start, int end)
        {
            for (int i = 0; i < spans.Count; i++)
            {
                if (start < spans[i].End && end > spans[i].Start)
                    return true;
            }
            return false;
        }

        // The two words of a name such as "4k double", the lanes of one half and the word for two of them.
        private static bool TryApplyDoubleName(FilterCriteria criteria, string token, string text,
            List<(int Start, int End)> excludedSpans, ref int tokenEnd)
        {
            int start = tokenEnd;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                start++;
            int end = start;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
                end++;
            if (end == start || OverlapsAny(excludedSpans, start, end)
                || !KeymodeKey.TryParse($"{token} {text.AsSpan(start, end - start)}", out var layout) || !layout.IsDouble
                || !token.EndsWith("k", StringComparison.OrdinalIgnoreCase))
                return false;

            criteria.RequireMode(GameMode.Vsrg);
            criteria.Add(new NumericCriterion(NumericField.Keys, BuildRange(Operator.Equal, layout.KeyCount, 0)));
            // 10K+2 has two halves of six lanes as well, and is not what 6K Double names.
            criteria.RequireScratch(false);
            criteria.RequiresHalves = true;
            tokenEnd = end;
            return true;
        }

        private static bool TryApplyShorthandToken(FilterCriteria criteria, string token)
        {
            if (string.Equals(token, "scratch", StringComparison.OrdinalIgnoreCase))
            {
                criteria.RequireScratch(true);
                return true;
            }

            var halved = ShorthandHalves().Match(token);
            if (halved.Success)
            {
                int side = int.Parse(halved.Groups["keys"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
                if (side < 1 || side * 2 > KeymodeKey.MaxVsrgKeyCount)
                    return false;

                criteria.RequireMode(GameMode.Vsrg);
                criteria.Add(new NumericCriterion(NumericField.Keys, BuildRange(Operator.Equal, side * 2, 0)));
                criteria.RequireScratch(false);
                criteria.RequiresHalves = true;
                return true;
            }

            var match = ShorthandKeymode().Match(token);
            if (!match.Success)
                return false;

            if (!int.TryParse(match.Groups["keys"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int keys))
                return false;

            if (match.Groups["scratch"].Success)
            {
                if (!int.TryParse(match.Groups["scratch"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int scratch))
                    return false;
                if (keys < 1 || scratch < 1 || keys + scratch > KeymodeKey.MaxVsrgKeyCount)
                    return false;

                criteria.RequireMode(GameMode.Vsrg);
                criteria.Add(new NumericCriterion(NumericField.Keys, BuildRange(Operator.Equal, keys + scratch, 0)));
                criteria.RequireScratch(true);
                criteria.RequireScratchCount(scratch);
                return true;
            }

            if (TypingVariations.IsValidKeyCount(keys))
            {
                criteria.RequireMode(GameMode.Typing);
                criteria.Add(new NumericCriterion(NumericField.Keys, BuildRange(Operator.Equal, keys, 0)));
                return true;
            }

            if (keys < KeymodeKey.MinVsrgKeyCount || keys > KeymodeKey.MaxVsrgKeyCount)
                return false;

            criteria.RequireMode(GameMode.Vsrg);
            criteria.Add(new NumericCriterion(NumericField.Keys, BuildRange(Operator.Equal, keys, 0)));
            return true;
        }

        // Quoted phrases are taken first so that spaces and brackets inside them are kept.
        private static void ExtractFreeText(FilterCriteria criteria, string text)
        {
            var quoted = new List<OptionalTextFilter>();
            string withoutQuotes = CutMatches(text, QuotedPhrase(), match => quoted.Add(OptionalTextFilter.Parse(match.Value)));

            string withoutBrackets = CutMatches(withoutQuotes, BracketedDifficulty(), match =>
            {
                string name = match.Groups["name"].Value.Trim(']').Trim();
                criteria.Add(new TextCriterion(TextField.Difficulty, OptionalTextFilter.Parse(name)));
            });

            foreach (var phrase in quoted)
                criteria.AddSearchTerm(phrase);

            foreach (string word in withoutBrackets.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                criteria.AddSearchTerm(OptionalTextFilter.Parse(word));
        }

        /// <summary>Calls <paramref name="onMatch"/> for each match of <paramref name="regex"/> and returns the text with only those matches replaced by a space.</summary>
        private static string CutMatches(string text, Regex regex, Action<Match> onMatch)
        {
            var result = new StringBuilder(text.Length);
            int copiedUpTo = 0;

            foreach (Match match in regex.Matches(text))
            {
                onMatch(match);
                result.Append(text, copiedUpTo, match.Index - copiedUpTo).Append(' ');
                copiedUpTo = match.Index + match.Length;
            }

            result.Append(text, copiedUpTo, text.Length - copiedUpTo);
            return result.ToString();
        }

        private static bool TryParseOperator(string value, out Operator op)
        {
            switch (value)
            {
                case "=":
                case ":":
                    op = Operator.Equal;
                    return true;

                case "!=":
                case "!:":
                    op = Operator.NotEqual;
                    return true;

                case "<":
                    op = Operator.Less;
                    return true;

                case "<=":
                case "<:":
                    op = Operator.LessOrEqual;
                    return true;

                case ">":
                    op = Operator.Greater;
                    return true;

                case ">=":
                case ">:":
                    op = Operator.GreaterOrEqual;
                    return true;

                default:
                    op = default;
                    return false;
            }
        }

        private static bool TryApplyKeyword(FilterCriteria criteria, string key, Operator op, string value)
        {
            if (string.Equals(key, "mode", StringComparison.Ordinal))
            {
                if (op != Operator.Equal && op != Operator.NotEqual)
                    return false;

                string normalized = value.Trim('"').ToLowerInvariant();
                GameMode parsedMode;
                if (normalized == "typing") parsedMode = GameMode.Typing;
                else if (normalized == "vsrg") parsedMode = GameMode.Vsrg;
                else return false;

                if (op == Operator.Equal) criteria.RequireMode(parsedMode);
                else criteria.ExcludeMode(parsedMode);
                return true;
            }

            if (string.Equals(key, "scratch", StringComparison.Ordinal))
            {
                if (op != Operator.Equal && op != Operator.NotEqual)
                    return false;

                string normalized = value.Trim('"').ToLowerInvariant();
                bool parsedScratch;
                if (normalized is "true" or "1" or "yes") parsedScratch = true;
                else if (normalized is "false" or "0" or "no") parsedScratch = false;
                else return false;

                criteria.RequireScratch(op == Operator.Equal ? parsedScratch : !parsedScratch);
                return true;
            }

            if (TextKeywords.TryGetValue(key, out var field))
            {
                if (op != Operator.Equal && op != Operator.NotEqual)
                    return false;

                criteria.Add(new TextCriterion(field, OptionalTextFilter.Parse(value, exclude: op == Operator.NotEqual)));
                return true;
            }

            if (!NumericKeywords.TryGetValue(key, out var keyword))
                return false;

            double number;
            double tolerance = keyword.Tolerance;

            if (keyword.IsDuration)
            {
                if (!TryParseDurationMilliseconds(value, out number, out tolerance))
                    return false;
            }
            else if (!TryParseNumber(value, out number))
            {
                return false;
            }

            criteria.Add(new NumericCriterion(keyword.Field, BuildRange(op, number, tolerance)));
            return true;
        }

        /// <summary>
        /// The range for <c>field op value</c>. With a tolerance the bounds are exclusive and widened around
        /// the value, so <c>bpm=120</c> accepts 120.4 and <c>bpm&gt;120</c> starts above 120.5; without one
        /// the bounds are the value itself.
        /// </summary>
        internal static OptionalRange<double> BuildRange(Operator op, double value, double tolerance)
        {
            bool exact = tolerance == 0;

            return op switch
            {
                Operator.Equal => new OptionalRange<double>(value - tolerance, value + tolerance, exact, exact),
                Operator.NotEqual => new OptionalRange<double>(value - tolerance, value + tolerance, exact, exact, invert: true),
                Operator.Greater => new OptionalRange<double>(value + tolerance, null, false, false),
                Operator.GreaterOrEqual => new OptionalRange<double>(value - tolerance, null, exact, false),
                Operator.Less => new OptionalRange<double>(null, value - tolerance, false, false),
                _ => new OptionalRange<double>(null, value + tolerance, false, exact)
            };
        }

        // Only plain decimals: no sign, no exponent, no thousands separators. A value too large for a double
        // parses to infinity and is rejected, so the term stays in the text.
        private static bool TryParseNumber(string value, out double number) =>
            double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

        /// <summary>
        /// Reads <c>m:s</c>, <c>h:m:s</c>, <c>1h2m3.5s</c>-style units or bare seconds. Every part except the
        /// largest must be below 60, and only the smallest part may have a fraction. The tolerance is half
        /// the smallest unit written, so <c>length=9m</c> covers 8:30 to 9:30.
        /// </summary>
        private static bool TryParseDurationMilliseconds(string value, out double milliseconds, out double toleranceMilliseconds)
        {
            milliseconds = 0;
            toleranceMilliseconds = 0;

            var match = ClockDuration().Match(value);
            if (!match.Success) match = UnitDuration().Match(value);
            if (!match.Success) match = BareSeconds().Match(value);
            if (!match.Success)
                return false;

            // Smallest unit first.
            var parts = new List<(string Text, double Scale)>(3);
            if (match.Groups["seconds"].Success) parts.Add((match.Groups["seconds"].Value, 1000));
            if (match.Groups["minutes"].Success) parts.Add((match.Groups["minutes"].Value, 60000));
            if (match.Groups["hours"].Success) parts.Add((match.Groups["hours"].Value, 3600000));

            if (parts.Count == 0)
                return false;

            double total = 0;
            double smallestScale = parts[0].Scale;

            for (int i = 0; i < parts.Count; i++)
            {
                if (!TryParseNumber(parts[i].Text, out double amount))
                    return false;

                bool isLargest = i == parts.Count - 1;
                if (!isLargest && amount >= 60)
                    return false;
                if (i != 0 && parts[i].Text.Contains('.'))
                    return false;

                total += amount * parts[i].Scale;
            }

            milliseconds = total;
            toleranceMilliseconds = smallestScale / 2;
            return double.IsFinite(total);
        }
    }
}
