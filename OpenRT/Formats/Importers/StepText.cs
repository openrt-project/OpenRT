using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenRT.Library;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// The text of a <c>.sm</c> or <c>.ssc</c> file, taken apart as Etterna does it: byte by byte, so that a slip in a file has
    /// the same effect in both games. The functions it follows are <c>MsdFile::ReadBuf</c>, <c>split</c>, <c>StringToFloat</c>
    /// and the removal of comments in <c>NoteDataUtil::LoadFromSMNoteDataString</c>.
    /// </summary>
    internal static partial class StepText
    {
        /// <summary>The bytes of a file, each as the sign with its number. A file in UTF-16 is taken as if it were UTF-8.</summary>
        public static string BytesOf(SongFile file) => BytesOf(ChartImportUtilities.ReadChartBytes(file));

        /// <summary>Decodes raw file bytes as Latin-1 (converting UTF-16 BOM files via UTF-8), matching <see cref="BytesOf(SongFile)"/>.</summary>
        public static string BytesOf(byte[] rawBytes)
        {
            var bytes = new MemoryStream(rawBytes, writable: false);
            using var reader = new StreamReader(bytes, Encoding.Latin1, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd();
            return reader.CurrentEncoding.Equals(Encoding.Latin1) ? text : Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));
        }

        /// <summary>Words of the file, such as a title.</summary>
        public static string Words(string bytes) => Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(WithoutBlanks(bytes))).Trim();

        /// <summary>
        /// The tags of a file, <c>#NAME:part:part;</c>, each as its parts, the name first. Between tags <c>//</c> starts a
        /// comment, in a tag it does not. A tag without its <c>;</c> ends before a <c>#</c> that has only blanks in front of
        /// it on its line or in its part, unless a <c>:</c> stands right before that <c>#</c>.
        /// </summary>
        public static IEnumerable<List<string>> Tags(string bytes)
        {
            List<string>? tag = null;
            var part = new char[bytes.Length];
            int length = 0, at = 0;
            while (at < bytes.Length)
            {
                char sign = bytes[at];
                if (tag != null && sign == '#' && bytes[at - 1] != ':')
                {
                    int end = length;
                    while (end > 0 && part[end - 1] is ' ' or '\t') end--;
                    if (end == 0 || part[end - 1] is '\r' or '\n')
                    {
                        while (end > 0 && part[end - 1] is ' ' or '\t' or '\r' or '\n') end--;
                        tag.Add(new string(part, 0, end));
                        yield return tag;
                        tag = null;
                    }
                }
                if (tag == null)
                {
                    if (sign == '#') (tag, length) = (new List<string>(), 0);
                    if (sign == '/' && at + 1 < bytes.Length && bytes[at + 1] == '/')
                    {
                        int end = bytes.IndexOf('\n', at);
                        at = end < 0 ? bytes.Length : end;
                    }
                    else
                    {
                        at += sign == '\\' ? 2 : 1;
                    }
                    continue;
                }
                if (sign is ':' or ';')
                {
                    tag.Add(new string(part, 0, length));
                    length = 0;
                    at++;
                    if (sign == ':') continue;
                    yield return tag;
                    tag = null;
                    continue;
                }
                if (sign == '\\') at++;
                if (at < bytes.Length) part[length++] = bytes[at++];
            }
            if (tag == null) yield break;
            tag.Add(new string(part, 0, length));
            yield return tag;
        }

        /// <summary>The entries of a list, <c>beat=value,beat=value</c>, each as its sides. What is empty does not count.</summary>
        public static IEnumerable<string[]> Entries(string list) => list
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('=', StringSplitOptions.RemoveEmptyEntries));

        /// <summary>The number a text starts with, whatever follows it. It is 0 without one, and for one that no float holds.</summary>
        public static ChartNumber Number(string text) =>
            ChartNumber.TryRead(NumberAtStart().Match(text).Value, out ChartNumber number) && float.IsFinite((float)number.Value) ? number : default;

        /// <summary>Whether a text starts with a whole number of 1 or more.</summary>
        public static bool StartsWithACount(string text) => CountAtStart().IsMatch(text);

        /// <summary>A text without the blanks at its ends. A byte of 0 is one, as in Etterna's <c>Trim</c>.</summary>
        public static string WithoutBlanks(string text) => text.Trim('\r', '\n', '\t', ' ', '\0');

        /// <summary>
        /// The lines of notes of each measure. A comment takes the end of its line with it. A first measure of blanks only does
        /// not count, because Etterna takes the blanks around the notes away before it plays them.
        /// </summary>
        public static IEnumerable<List<string>> Measures(string notes) => Comment().Replace(WithoutBlanks(notes), "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(measure => measure.Split('\n').Select(WithoutBlanks).Where(line => line.Length > 0).ToList());

        [GeneratedRegex(@"^[ \t\n\v\f\r]*[+-]?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][+-]?[0-9]+)?", RegexOptions.CultureInvariant)]
        private static partial Regex NumberAtStart();

        [GeneratedRegex(@"^[ \t\n\v\f\r]*\+?0*[1-9]", RegexOptions.CultureInvariant)]
        private static partial Regex CountAtStart();

        [GeneratedRegex(@"//[^\n]*\n?", RegexOptions.CultureInvariant)]
        private static partial Regex Comment();
    }
}
