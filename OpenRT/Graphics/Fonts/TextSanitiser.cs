using System;
using System.Buffers;
using System.Globalization;
using System.Text;

namespace OpenRT.Graphics.Fonts
{
    /// <summary>
    /// Bounds untrusted text (song titles, artist names, difficulty names) before font shaping and rasterisation so
    /// oversized strings and stacked combining-mark runs cannot stall layout or exhaust texture memory.
    /// </summary>
    public static class TextSanitiser
    {
        /// <summary>
        /// Maximum combining marks kept on a single base character. Preserves normal multi-mark scripts (Vietnamese,
        /// Thai, Devanagari, Tibetan, Hebrew, Arabic, emoji keycaps and variation selectors) while cutting stacked-mark
        /// runs down to a handful of glyphs.
        /// </summary>
        public const int MaxCombiningMarksPerBase = 8;

        /// <summary>
        /// Maximum UTF-16 code units kept for a single display line passed to font layout or rasterisation. Wide enough
        /// to overflow every single-line UI slot on screen while keeping shaping passes to a few milliseconds.
        /// </summary>
        public const int MaxDisplayLength = 512;

        /// <summary>
        /// Maximum UTF-16 code units measured in one <see cref="TextRasteriser.CharacterAdvances"/> pass, leaving room
        /// for multi-line typing passages while still bounding malformed metadata.
        /// </summary>
        public const int MaxCharacterAdvancesLength = 4096;

        private const string Ellipsis = "…";

        /// <summary>
        /// Returns <paramref name="text"/> with combining-mark runs capped at <see cref="MaxCombiningMarksPerBase"/>
        /// and length capped at <paramref name="maxLength"/> UTF-16 code units from the start.
        /// </summary>
        public static string Sanitise(string text, int maxLength = MaxDisplayLength) =>
            CapFromStart(text, maxLength, out _);

        /// <summary>
        /// Bounds <paramref name="text"/> for fitting to a width, keeping its start (or its end when
        /// <paramref name="keepEnd"/> is true) and adding an ellipsis when the length cap removed text.
        /// </summary>
        public static string CapForFit(string text, bool keepEnd)
        {
            int bodyBudget = MaxDisplayLength - Ellipsis.Length;
            if (keepEnd)
            {
                string bounded = CapFromEnd(text, MaxDisplayLength, out bool truncated);
                if (!truncated) return bounded;
                bounded = bounded.TrimStart();
                if (bounded.Length > bodyBudget)
                    bounded = CapFromEnd(bounded, bodyBudget, out _).TrimStart();
                return Ellipsis + bounded;
            }
            else
            {
                string bounded = CapFromStart(text, MaxDisplayLength, out bool truncated);
                if (!truncated) return bounded;
                bounded = bounded.TrimEnd();
                if (bounded.Length > bodyBudget)
                    bounded = CapFromStart(bounded, bodyBudget, out _).TrimEnd();
                return bounded + Ellipsis;
            }
        }

        /// <summary>
        /// Keeps the start of <paramref name="text"/> up to <paramref name="maxLength"/> UTF-16 code units on a
        /// grapheme boundary, capping every combining-mark run to <see cref="MaxCombiningMarksPerBase"/>.
        /// <paramref name="truncated"/> is true only when kept text existed beyond <paramref name="maxLength"/>.
        /// </summary>
        public static string CapFromStart(string text, int maxLength, out bool truncated)
        {
            if (string.IsNullOrEmpty(text))
            {
                truncated = false;
                return text ?? "";
            }
            if (maxLength <= 0)
            {
                truncated = true;
                return "";
            }

            ReadOnlySpan<char> span = text.AsSpan();
            if (!NeedsSanitising(span, maxLength))
            {
                truncated = false;
                return text;
            }

            var buffer = new StringBuilder(Math.Min(span.Length, maxLength));
            int combiningRun = 0;
            int i = 0;
            truncated = false;

            while (i < span.Length)
            {
                char c = span[i];
                if (c < 0x0300)
                {
                    combiningRun = 0;
                    if (buffer.Length + 1 > maxLength)
                    {
                        truncated = true;
                        break;
                    }
                    buffer.Append(c);
                    i++;
                    continue;
                }
                if (!char.IsSurrogate(c))
                {
                    if (IsBmpCombiningMark(c))
                    {
                        if (++combiningRun > MaxCombiningMarksPerBase)
                        {
                            i++;
                            continue;
                        }
                    }
                    else
                    {
                        combiningRun = 0;
                    }

                    if (buffer.Length + 1 > maxLength)
                    {
                        truncated = true;
                        break;
                    }
                    buffer.Append(c);
                    i++;
                    continue;
                }

                var status = Rune.DecodeFromUtf16(span[i..], out Rune rune, out int consumed);
                int step = Math.Max(1, consumed);
                if (status == OperationStatus.Done && IsCombiningCategory(Rune.GetUnicodeCategory(rune)))
                {
                    if (++combiningRun > MaxCombiningMarksPerBase)
                    {
                        i += step;
                        continue;
                    }
                }
                else
                {
                    combiningRun = 0;
                }

                if (buffer.Length + step > maxLength)
                {
                    truncated = true;
                    break;
                }
                buffer.Append(span.Slice(i, step));
                i += step;
            }

            string result = buffer.ToString();
            if (truncated && i < span.Length && result.Length > 0)
                result = TrimSplitTrailingCluster(result, span[i..]);
            return result;
        }

        /// <summary>
        /// Keeps the end of <paramref name="text"/> up to <paramref name="maxLength"/> UTF-16 code units on a
        /// grapheme boundary, capping every combining-mark run to <see cref="MaxCombiningMarksPerBase"/>.
        /// <paramref name="truncated"/> is true only when kept text existed before the returned suffix.
        /// </summary>
        public static string CapFromEnd(string text, int maxLength, out bool truncated)
        {
            if (string.IsNullOrEmpty(text))
            {
                truncated = false;
                return text ?? "";
            }
            if (maxLength <= 0)
            {
                truncated = true;
                return "";
            }

            ReadOnlySpan<char> span = text.AsSpan();
            if (!NeedsSanitising(span, maxLength))
            {
                truncated = false;
                return text;
            }

            var buffer = new char[maxLength];
            int writePos = maxLength;
            int pos = span.Length;
            truncated = false;

            while (pos > 0)
            {
                int marksEnd = pos;
                int marksStart = pos;
                while (marksStart > 0 && TryStepBackCombiningMark(span, marksStart, out int prev))
                    marksStart = prev;

                ReadOnlySpan<char> keptMarks = marksStart < marksEnd
                    ? TakeFirstMarks(span[marksStart..marksEnd], MaxCombiningMarksPerBase)
                    : ReadOnlySpan<char>.Empty;

                ReadOnlySpan<char> baseSlice = ReadOnlySpan<char>.Empty;
                int nextPos = marksStart;
                if (marksStart > 0)
                {
                    nextPos = StepBackRune(span, marksStart);
                    baseSlice = span[nextPos..marksStart];
                }

                int unitLen = baseSlice.Length + keptMarks.Length;
                if (unitLen > writePos)
                {
                    truncated = true;
                    if (writePos == maxLength)
                    {
                        int fromBase = baseSlice.Length <= maxLength ? baseSlice.Length : 0;
                        int fromMarks = 0;
                        if (fromBase == baseSlice.Length)
                        {
                            int markBudget = maxLength - fromBase;
                            while (fromMarks < keptMarks.Length)
                            {
                                int step = fromMarks + 1 < keptMarks.Length
                                    && char.IsHighSurrogate(keptMarks[fromMarks])
                                    && char.IsLowSurrogate(keptMarks[fromMarks + 1]) ? 2 : 1;
                                if (fromMarks + step > markBudget) break;
                                fromMarks += step;
                            }
                        }

                        if (fromMarks > 0)
                        {
                            keptMarks[..fromMarks].CopyTo(buffer.AsSpan(writePos - fromMarks, fromMarks));
                            writePos -= fromMarks;
                        }
                        if (fromBase > 0)
                        {
                            baseSlice[..fromBase].CopyTo(buffer.AsSpan(writePos - fromBase, fromBase));
                            writePos -= fromBase;
                        }
                        if (fromBase > 0 || fromMarks > 0)
                            pos = nextPos;
                    }
                    break;
                }

                if (keptMarks.Length > 0)
                {
                    keptMarks.CopyTo(buffer.AsSpan(writePos - keptMarks.Length, keptMarks.Length));
                    writePos -= keptMarks.Length;
                }
                if (baseSlice.Length > 0)
                {
                    baseSlice.CopyTo(buffer.AsSpan(writePos - baseSlice.Length, baseSlice.Length));
                    writePos -= baseSlice.Length;
                }
                pos = nextPos;
            }

            string result = new(buffer, writePos, maxLength - writePos);
            if (truncated && pos > 0 && result.Length > 0)
                result = TrimSplitLeadingCluster(span[..pos], result);
            return result;
        }

        /// <summary>
        /// Sanitises <paramref name="text"/> up to <paramref name="maxLength"/> UTF-16 code units and returns
        /// <paramref name="indexMap"/> mapping each index of the returned string back to its original UTF-16 index
        /// in <paramref name="text"/> (or null when <paramref name="text"/> needed no change).
        /// </summary>
        internal static string SanitiseWithMap(string text, int maxLength, out int[]? indexMap)
        {
            if (string.IsNullOrEmpty(text) || maxLength <= 0)
            {
                indexMap = null;
                return "";
            }

            ReadOnlySpan<char> span = text.AsSpan();
            if (!NeedsSanitising(span, maxLength))
            {
                indexMap = null;
                return text;
            }

            var chars = new char[Math.Min(span.Length, maxLength)];
            var map = new int[chars.Length];
            int outLen = 0;
            int combiningRun = 0;
            int i = 0;

            while (i < span.Length)
            {
                char c = span[i];
                if (c < 0x0300)
                {
                    combiningRun = 0;
                    if (outLen + 1 > chars.Length) break;
                    chars[outLen] = c;
                    map[outLen] = i;
                    outLen++;
                    i++;
                    continue;
                }
                if (!char.IsSurrogate(c))
                {
                    if (IsBmpCombiningMark(c))
                    {
                        if (++combiningRun > MaxCombiningMarksPerBase)
                        {
                            i++;
                            continue;
                        }
                    }
                    else
                    {
                        combiningRun = 0;
                    }

                    if (outLen + 1 > chars.Length) break;
                    chars[outLen] = c;
                    map[outLen] = i;
                    outLen++;
                    i++;
                    continue;
                }

                var status = Rune.DecodeFromUtf16(span[i..], out Rune rune, out int consumed);
                int step = Math.Max(1, consumed);
                if (status == OperationStatus.Done && IsCombiningCategory(Rune.GetUnicodeCategory(rune)))
                {
                    if (++combiningRun > MaxCombiningMarksPerBase)
                    {
                        i += step;
                        continue;
                    }
                }
                else
                {
                    combiningRun = 0;
                }

                if (outLen + step > chars.Length) break;
                for (int k = 0; k < step; k++)
                {
                    chars[outLen] = span[i + k];
                    map[outLen] = i + k;
                    outLen++;
                }
                i += step;
            }

            indexMap = map;
            return new string(chars, 0, outLen);
        }

        private static bool NeedsSanitising(ReadOnlySpan<char> span, int maxLength)
        {
            if (span.Length > maxLength) return true;
            int combiningRun = 0;
            int i = 0;
            while (i < span.Length)
            {
                char c = span[i];
                if (c < 0x0300)
                {
                    combiningRun = 0;
                    i++;
                    continue;
                }
                if (!char.IsSurrogate(c))
                {
                    if (IsBmpCombiningMark(c))
                    {
                        if (++combiningRun > MaxCombiningMarksPerBase) return true;
                    }
                    else
                    {
                        combiningRun = 0;
                    }
                    i++;
                    continue;
                }

                var status = Rune.DecodeFromUtf16(span[i..], out Rune rune, out int consumed);
                if (status == OperationStatus.Done && IsCombiningCategory(Rune.GetUnicodeCategory(rune)))
                {
                    if (++combiningRun > MaxCombiningMarksPerBase) return true;
                }
                else
                {
                    combiningRun = 0;
                }
                i += Math.Max(1, consumed);
            }
            return false;
        }

        private static string TrimSplitTrailingCluster(string candidate, ReadOnlySpan<char> remainder)
        {
            if (candidate.Length == 0 || remainder.Length == 0) return candidate;

            int lastStart = 0;
            for (int pos = 0; pos < candidate.Length;)
            {
                lastStart = pos;
                pos += StringInfo.GetNextTextElementLength(candidate, pos);
            }
            if (lastStart == 0) return candidate;

            int nextLen = remainder.Length >= 2 && char.IsHighSurrogate(remainder[0]) && char.IsLowSurrogate(remainder[1]) ? 2 : 1;
            string probe = string.Concat(candidate.AsSpan(lastStart), remainder[..nextLen]);
            int lastLen = candidate.Length - lastStart;
            return StringInfo.GetNextTextElementLength(probe, 0) > lastLen ? candidate[..lastStart] : candidate;
        }

        private static string TrimSplitLeadingCluster(ReadOnlySpan<char> preceding, string candidate)
        {
            if (preceding.Length == 0 || candidate.Length == 0) return candidate;

            if (IsRegionalIndicatorAtEnd(preceding) && IsRegionalIndicatorAtStart(candidate.AsSpan()))
            {
                if ((CountTrailingRegionalIndicators(preceding) & 1) == 1)
                {
                    int trim = candidate.Length >= 4 && IsRegionalIndicatorAtStart(candidate.AsSpan(2))
                        ? 2
                        : StringInfo.GetNextTextElementLength(candidate, 0);
                    return trim < candidate.Length ? candidate[trim..] : candidate;
                }
                return candidate;
            }

            int contextStart = preceding.Length;
            int budget = 32;
            while (contextStart > 0 && budget > 0)
            {
                int prev = StepBackRune(preceding, contextStart);
                int len = contextStart - prev;
                if (len > budget) break;
                contextStart = prev;
                budget -= len;
            }

            string context = preceding[contextStart..].ToString();
            int ctxLastStart = 0;
            for (int pos = 0; pos < context.Length;)
            {
                ctxLastStart = pos;
                pos += StringInfo.GetNextTextElementLength(context, pos);
            }

            string prefix = context[ctxLastStart..];
            int offset = 0;
            while (offset < candidate.Length)
            {
                int elemLen = StringInfo.GetNextTextElementLength(candidate, offset);
                string probe = string.Concat(prefix.AsSpan(), candidate.AsSpan(offset, elemLen));
                if (StringInfo.GetNextTextElementLength(probe, 0) <= prefix.Length) break;
                prefix = probe;
                offset += elemLen;
            }

            return offset > 0 && offset < candidate.Length ? candidate[offset..] : candidate;
        }

        private static int StepBackRune(ReadOnlySpan<char> span, int end) =>
            end >= 2 && char.IsLowSurrogate(span[end - 1]) && char.IsHighSurrogate(span[end - 2]) ? end - 2 : end - 1;

        private static bool TryStepBackCombiningMark(ReadOnlySpan<char> span, int end, out int start)
        {
            char last = span[end - 1];
            if (last < 0x0300)
            {
                start = end;
                return false;
            }
            if (!char.IsSurrogate(last))
            {
                if (IsBmpCombiningMark(last))
                {
                    start = end - 1;
                    return true;
                }
                start = end;
                return false;
            }

            if (end >= 2 && char.IsLowSurrogate(last) && char.IsHighSurrogate(span[end - 2]))
            {
                var status = Rune.DecodeFromUtf16(span.Slice(end - 2, 2), out Rune rune, out _);
                if (status == OperationStatus.Done && IsCombiningCategory(Rune.GetUnicodeCategory(rune)))
                {
                    start = end - 2;
                    return true;
                }
            }
            start = end;
            return false;
        }

        private static ReadOnlySpan<char> TakeFirstMarks(ReadOnlySpan<char> marks, int maxMarks)
        {
            int pos = 0;
            int count = 0;
            while (pos < marks.Length && count < maxMarks)
            {
                int step = pos + 1 < marks.Length && char.IsHighSurrogate(marks[pos]) && char.IsLowSurrogate(marks[pos + 1]) ? 2 : 1;
                pos += step;
                count++;
            }
            return marks[..pos];
        }

        private static bool IsRegionalIndicator(Rune rune) => rune.Value is >= 0x1F1E6 and <= 0x1F1FF;

        private static bool IsRegionalIndicatorAtStart(ReadOnlySpan<char> span) =>
            Rune.DecodeFromUtf16(span, out Rune rune, out _) == OperationStatus.Done && IsRegionalIndicator(rune);

        private static bool IsRegionalIndicatorAtEnd(ReadOnlySpan<char> span) =>
            Rune.DecodeLastFromUtf16(span, out Rune rune, out _) == OperationStatus.Done && IsRegionalIndicator(rune);

        private static int CountTrailingRegionalIndicators(ReadOnlySpan<char> span)
        {
            int count = 0;
            int pos = span.Length;
            while (pos >= 2 && Rune.DecodeLastFromUtf16(span[..pos], out Rune rune, out int consumed) == OperationStatus.Done && IsRegionalIndicator(rune))
            {
                count++;
                pos -= consumed;
            }
            return count;
        }

        private static bool IsBmpCombiningMark(char c) =>
            // Combining Diacritical Marks (U+0300..U+036F) are all NonSpacingMark and cover almost all stacked-mark runs.
            (uint)(c - 0x0300) <= 0x006Fu || IsCombiningCategory(CharUnicodeInfo.GetUnicodeCategory(c));

        private static bool IsCombiningCategory(UnicodeCategory category) =>
            category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;
    }
}
