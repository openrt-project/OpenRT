using System;
using System.Collections.Generic;

namespace OpenRT.Localization
{
    /// <summary>The words the running game shows, which the methods of <see cref="Texts"/> read.</summary>
    public static class TextStore
    {
        private static readonly object loading = new();
        private static volatile TextSet? current;

        /// <summary>The words in use, read the first time they are needed.</summary>
        public static TextSet Current => current ?? Load();

        /// <summary>Reads the files now, so that the start of the log says what is wrong with them.</summary>
        public static TextSet Load()
        {
            lock (loading)
            {
                return current ??= ReadGame(TextSet.DefaultFolder, Console.WriteLine);
            }
        }

        /// <summary>
        /// The words as the game reads them: the files in <paramref name="folder"/>, over the English it was built with.
        /// </summary>
        internal static TextSet ReadGame(string folder, Action<string> log) =>
            TextSet.Read(folder, TextSet.English, log, FluentFiles.ReadBuiltIn());

        /// <summary>Uses <paramref name="texts"/> until the result is disposed, for a test that needs words of its own.</summary>
        internal static IDisposable Use(TextSet texts)
        {
            var before = current;
            current = texts;
            return new Restore(before);
        }

        internal static string Fixed(int number) => Current.Fixed(number);

        private sealed class Restore : IDisposable
        {
            private readonly TextSet? before;

            public Restore(TextSet? before) => this.before = before;

            public void Dispose() => current = before;
        }
    }

    /// <summary>
    /// The built words of one text that takes values, kept by value, so that drawing it every frame builds and allocates
    /// nothing until a value changes.
    /// </summary>
    internal sealed class TextCache<TKey> where TKey : notnull
    {
        // Far more than a screen shows of one text at a time; past it the cache starts again.
        private const int Limit = 256;

        private readonly int number;
        private readonly Dictionary<TKey, string> built = new();
        private TextSet? from;

        public TextCache(int number) => this.number = number;

        /// <summary>The words built for <paramref name="key"/> from the words in use, or null.</summary>
        public string? Find(TKey key)
        {
            var texts = TextStore.Current;
            lock (built) return ReferenceEquals(texts, from) && built.TryGetValue(key, out var text) ? text : null;
        }

        public string Build(TKey key, params TextValue[] values)
        {
            var texts = TextStore.Current;
            string text = texts.Format(number, values);
            lock (built)
            {
                if (!ReferenceEquals(texts, from) || built.Count >= Limit)
                {
                    built.Clear();
                    from = texts;
                }
                built[key] = text;
            }
            return text;
        }
    }
}
