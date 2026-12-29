using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OpenRT.Library.OsuLazer
{
    /// <summary>
    /// The file in which the reading process hands its result to the game: one JSON object per line, a set each, and a last line
    /// that says how many there are. A list that was cut off has no such line and is refused.
    /// </summary>
    internal static class LazerList
    {
        // A damaged list can be one single line, and .NET holds no text of 1 GiB.
        public const long MaxBytes = 1_000_000_000;

        private static readonly JsonSerializerOptions Options = new()
        {
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true
        };

        private sealed record Line(LazerSet? Set = null, Ending? End = null);

        private sealed record Ending(int Written, IReadOnlyList<Guid> Gone, int Total, int LeftOut);

        /// <summary>Writes the list to <paramref name="path"/>.</summary>
        public sealed class Writer(string path) : IDisposable
        {
            private readonly FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            private long bytes;
            private int written;

            /// <exception cref="InvalidDataException">The list would grow over <see cref="MaxBytes"/>.</exception>
            public void Add(LazerSet set)
            {
                Write(new Line(Set: set));
                written++;
            }

            public void Finish(IReadOnlyList<Guid> gone, int total, int leftOut) => Write(new Line(End: new Ending(written, gone, total, leftOut)));

            private void Write(Line line)
            {
                byte[] text = JsonSerializer.SerializeToUtf8Bytes(line, Options);
                bytes += text.Length + 1;
                if (bytes > MaxBytes) throw new InvalidDataException("the list grows too large");
                file.Write(text);
                file.WriteByte((byte)'\n');
            }

            public void Dispose() => file.Dispose();
        }

        /// <exception cref="InvalidDataException">The list is cut off, too large, or says something no set can have.</exception>
        /// <exception cref="IOException">The list is missing or cannot be read.</exception>
        /// <exception cref="UnauthorizedAccessException">The list may not be read.</exception>
        public static LazerSongs Read(string path)
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("the list is too large");
            var sets = new List<LazerSet>();
            var ids = new HashSet<Guid>();
            Ending? end = null;
            foreach (string text in File.ReadLines(path))
            {
                if (end != null) throw new InvalidDataException("the list goes on after its end");
                // The writer escapes every other letter, so one that stands here is a damaged byte.
                if (!Ascii.IsValid(text)) throw new InvalidDataException("a line of the list is damaged");
                Line? line;
                try
                {
                    line = JsonSerializer.Deserialize<Line>(text, Options);
                }
                catch (JsonException)
                {
                    throw new InvalidDataException("a line of the list is damaged");
                }

                end = line?.End;
                if (end != null && line!.Set == null) continue;
                if (end != null || line?.Set is not { } set || !LazerRules.IsProper(set) || !ids.Add(set.Id))
                    throw new InvalidDataException("a line of the list is no set");
                sets.Add(set);
            }

            if (end == null || end.Written != sets.Count || end.Total < sets.Count || end.LeftOut < 0) throw new InvalidDataException("the list is cut off");
            return new LazerSongs(sets, end.Gone, end.Total, end.LeftOut);
        }
    }
}
