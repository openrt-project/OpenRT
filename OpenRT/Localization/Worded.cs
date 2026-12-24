using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace OpenRT.Localization
{
    /// <summary>
    /// A line with words in it, as data that outlives a frame holds it: how to ask for the words, from ids and numbers, and
    /// never the words alone. They are built the first time they are read and again only when the words in use change, so
    /// reading it every frame looks nothing up and builds nothing. A string converts to a line that stays as it is, for a name
    /// that is data.
    /// </summary>
    public sealed class Worded
    {
        private readonly Func<string> ask;
        private volatile Kept? kept;

        public Worded(Func<string> ask) => this.ask = ask;

        /// <summary>The line in the words in use.</summary>
        public string Words
        {
            get
            {
                var current = TextStore.Current;
                var held = kept;
                if (held == null || !ReferenceEquals(held.From, current)) kept = held = new Kept(current, ask());
                return held.Text;
            }
        }

        /// <summary>A line from <paramref name="ask"/>, or null when it has none to give now.</summary>
        public static Worded? IfAny(Func<string?> ask) => ask() == null ? null : new Worded(() => ask() ?? "");

        [return: NotNullIfNotNull(nameof(words))]
        public static implicit operator Worded?(string? words) => words == null ? null : new Worded(() => words);

        private sealed record Kept(TextSet From, string Text);
    }

    /// <summary>Lines of <see cref="Worded"/> read as a list of strings, each in the words in use when it is read.</summary>
    internal sealed class WordedList : IReadOnlyList<string>
    {
        private readonly IReadOnlyList<Worded> lines;

        public WordedList(IReadOnlyList<Worded> lines) => this.lines = lines;

        public int Count => lines.Count;

        public string this[int index] => lines[index].Words;

        public IEnumerator<string> GetEnumerator() => lines.Select(line => line.Words).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
