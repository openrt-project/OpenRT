using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRT.Localization
{
    /// <summary>
    /// The comment above each entry of an English file: the note of the code, so that whoever writes the words reads what
    /// they are for without the code. The note of an attribute follows the entry's own, under a line that names it.
    /// </summary>
    public static class TextNotes
    {
        /// <summary>The comment lines of the entry that holds <paramref name="texts"/>, all with one key.</summary>
        public static IReadOnlyList<string> CommentOf(IEnumerable<TextEntry> texts)
        {
            var lines = new List<string>();
            foreach (var text in texts.OrderBy(t => t.Part ?? "", StringComparer.Ordinal))
            {
                if (text.Part != null) lines.Add($"# .{text.Part}");
                foreach (string line in text.Note.Split('\n')) lines.Add($"# {line}");
                foreach (var (name, note) in text.Values)
                {
                    if (note.Length > 0) lines.Add($"# ${name}: {note}");
                }
            }
            return lines;
        }

        /// <summary>
        /// <paramref name="file"/> with the comment above each entry the code declares made to match the code. Words, headings
        /// (<c>##</c>), other entries and the kind of line ending stay as they are.
        /// </summary>
        public static string Apply(string file, IEnumerable<TextEntry> texts)
        {
            var notes = texts.GroupBy(t => t.Key).ToDictionary(g => g.Key, g => CommentOf(g), StringComparer.Ordinal);
            string ending = file.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var result = new List<string>();
            foreach (string line in file.Replace("\r\n", "\n").Split('\n'))
            {
                if (KeyOf(line) is { } key && notes.TryGetValue(key, out var comment))
                {
                    while (result.Count > 0 && IsNote(result[^1])) result.RemoveAt(result.Count - 1);
                    result.AddRange(comment);
                }
                result.Add(line);
            }
            return string.Join(ending, result);
        }

        // A comment of one entry: a single number sign; two or three head a group or a file.
        private static bool IsNote(string line) => line == "#" || line.StartsWith("# ", StringComparison.Ordinal);

        private static string? KeyOf(string line)
        {
            if (line.Length == 0 || !char.IsAsciiLetter(line[0])) return null;
            int equals = line.IndexOf('=');
            return equals < 0 ? null : line[..equals].TrimEnd();
        }
    }
}
