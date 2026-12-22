using System;
using System.Buffers;
using System.Text;

namespace OpenRT.Formats
{
    /// <summary>
    /// Turns the bytes of a text chart that names no encoding into text: a byte order mark decides first (a UTF-8 mark
    /// over text that is not UTF-8 means Shift-JIS), then valid UTF-8, then Shift-JIS (code page 932), then EUC-KR (949),
    /// and last Shift-JIS with U+FFFD for what it cannot read.
    /// UTF-8 with a few damaged characters stays UTF-8, with U+FFFD for them: any other reading would garble all of it.
    /// Korean is picked out ahead of Shift-JIS when the bytes have its shape, because Shift-JIS also accepts most Korean
    /// text and shows it as half-width katakana.
    /// </summary>
    internal static class ChartText
    {
        private const int ShiftJisCodePage = 932;
        private const int KoreanCodePage = 949;

        // Fewer byte pairs than this can as well be a few half-width katakana.
        private const int MinKoreanPairs = 3;

        // Text counts as damaged UTF-8 with this many good multi-byte characters for every broken sequence. Text in the
        // other encodings breaks UTF-8 far more often.
        private const int GoodPerBroken = 8;

        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
        private static readonly Encoding StrictShiftJis = CodePage(ShiftJisCodePage, DecoderFallback.ExceptionFallback);
        private static readonly Encoding StrictKorean = CodePage(KoreanCodePage, DecoderFallback.ExceptionFallback);
        private static readonly Encoding LossyShiftJis = CodePage(ShiftJisCodePage, new DecoderReplacementFallback("\uFFFD"));

        internal static string Decode(byte[] bytes)
        {
            if (DecodeMarked(bytes) is { } marked) return marked;
            if (TryDecode(StrictUtf8, bytes) is { } utf8) return utf8;
            if (IsDamagedUtf8(bytes)) return Encoding.UTF8.GetString(bytes);
            if (LooksKorean(bytes) && TryDecode(StrictKorean, bytes) is { } hangul) return hangul;
            if (TryDecode(StrictShiftJis, bytes) is { } japanese && !HasUnassignedShiftJis(japanese)) return japanese;
            return TryDecode(StrictKorean, bytes) ?? DecodeLines(bytes);
        }

        private static Encoding CodePage(int codePage, DecoderFallback fallback) =>
            CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ReplacementFallback, fallback)
            ?? throw new NotSupportedException($"ERR_TEXT_CODE_PAGE_MISSING: code page {codePage} is not available.");

        private static string? DecodeMarked(byte[] bytes)
        {
            ReadOnlySpan<byte> data = bytes;
            // The UTF-32 marks start like the UTF-16 ones, so they are tried first.
            if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            {
                // Some charts carry this mark over Shift-JIS text, so it holds only while the text after it is UTF-8.
                byte[] body = bytes[3..];
                return TryDecode(StrictUtf8, body) ?? (IsDamagedUtf8(body) ? Encoding.UTF8.GetString(body) : DecodeLines(body));
            }
            if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00])) return Encoding.UTF32.GetString(data[4..]);
            if (data.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0xFE, 0xFF])) return new UTF32Encoding(bigEndian: true, byteOrderMark: true).GetString(data[4..]);
            if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(data[2..]);
            if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(data[2..]);
            return null;
        }

        private static string? TryDecode(Encoding encoding, byte[] bytes)
        {
            try
            {
                return encoding.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        private static bool IsDamagedUtf8(byte[] bytes)
        {
            long good = 0, broken = 0;
            ReadOnlySpan<byte> rest = bytes;
            while (!rest.IsEmpty)
            {
                var status = Rune.DecodeFromUtf8(rest, out Rune character, out int length);
                if (status != OperationStatus.Done) broken++;
                else if (!character.IsAscii) good++;
                rest = rest[length..];
            }
            return broken > 0 && broken * GoodPerBroken <= good;
        }

        // Korean text in EUC-KR is pairs of bytes from A1 to FE, mostly Hangul syllables with a first byte from B0 to C8.
        // Japanese Shift-JIS nearly always has first bytes below A1, which breaks the shape.
        private static bool LooksKorean(byte[] bytes)
        {
            int pairs = 0, syllables = 0;
            for (int i = 0; i < bytes.Length; i++)
            {
                byte lead = bytes[i];
                if (lead < 0x80) continue;
                if (lead is < 0xA1 or > 0xFE || i + 1 >= bytes.Length || bytes[i + 1] is < 0xA1 or > 0xFE)
                    return false;
                pairs++;
                if (lead is >= 0xB0 and <= 0xC8) syllables++;
                i++;
            }
            return pairs >= MinKoreanPairs && syllables * 5 >= pairs * 4;
        }

        // The code page maps the bytes 80, A0 and FD to FF, which Shift-JIS leaves unassigned, instead of rejecting them.
        private static bool HasUnassignedShiftJis(string text) =>
            text.AsSpan().IndexOf('\u0080') >= 0 || text.AsSpan().IndexOfAnyInRange('\uF8F0', '\uF8F3') >= 0;

        // Line by line, so that a character cut off at the end of one line cannot take the line break with it.
        private static string DecodeLines(byte[] bytes)
        {
            var text = new StringBuilder(bytes.Length);
            ReadOnlySpan<byte> rest = bytes;
            while (true)
            {
                int end = rest.IndexOf((byte)'\n');
                text.Append(LossyShiftJis.GetString(end < 0 ? rest : rest[..end]));
                if (end < 0) return text.ToString();
                text.Append('\n');
                rest = rest[(end + 1)..];
            }
        }
    }
}
