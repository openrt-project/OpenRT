using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace OpenRT.Localization
{
    /// <summary>
    /// The words of the game in one language. What that language lacks shows from the English files, and what those lack
    /// from the English the program was built with, so a missing or damaged file costs a player no words. A text that none
    /// of them has is open and shows its own name in single angle quotes: <c>‹song count: 3›</c>. Safe to read from any
    /// thread.
    /// </summary>
    public sealed class TextSet
    {
        public const string English = "en";

        /// <summary>What the words of an open text start with.</summary>
        public const char OpenMark = '‹';

        private const char CloseMark = '›';
        private const char Ellipsis = '…';

        private readonly FluentFiles english;
        private readonly FluentFiles? chosen;
        private readonly FluentFiles? builtIn;
        private readonly Action<string> log;
        private readonly string[] fixedTexts;
        // Each open text as shown, by instance, because two screens may name a text alike. A string nothing holds any more
        // drops out by itself.
        private readonly ConditionalWeakTable<string, TextEntry> shownOpen = new();
        private readonly HashSet<string> told = new(StringComparer.Ordinal);

        private TextSet(FluentFiles english, FluentFiles? chosen, FluentFiles? builtIn, Action<string> log)
        {
            this.english = english;
            this.chosen = chosen;
            this.builtIn = builtIn;
            this.log = log;
            var shipped = builtIn ?? english;
            HasOpenTexts = TextCatalog.All.Any(entry => !shipped.Has(entry.Key, entry.Part));
            fixedTexts = new string[TextCatalog.All.Length];
            for (int i = 0; i < fixedTexts.Length; i++)
            {
                if (TextCatalog.All[i].Values.Length == 0) fixedTexts[i] = Format(i, Array.Empty<TextValue>());
            }
        }

        /// <summary>The folder beside the program that holds one folder of files per language.</summary>
        public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "Resources", "Texts");

        /// <summary>
        /// Whether the program was built while English lacked a text. A download never was: its build refuses that. Without
        /// the built-in English this asks the files that were read.
        /// </summary>
        public bool HasOpenTexts { get; }

        /// <summary>
        /// Reads the files of <paramref name="language"/> and of English in <paramref name="folder"/>. What cannot be read is
        /// written to <paramref name="log"/> and shows in English: from the files, else from <paramref name="builtIn"/>
        /// (<see cref="FluentFiles.ReadBuiltIn"/>), else open.
        /// </summary>
        public static TextSet Read(string folder, string language, Action<string> log, FluentFiles? builtIn = null)
        {
            var english = FluentFiles.Read(folder, English);
            var chosen = language == English ? null : FluentFiles.Read(folder, language);
            foreach (string mistake in english.Mistakes.Concat(chosen?.Mistakes ?? Array.Empty<string>()))
                log($"[WARN] {mistake}");
            // A file that is gone leaves no mistake of its own to log.
            var gone = builtIn?.Texts.Select(t => t.Screen).Except(english.Texts.Select(t => t.Screen)).ToList();
            if (gone is { Count: > 0 })
                log($"[WARN] ERR_TEXTS_FILE_MISSING: {Path.Combine(folder, English)} has no words for {string.Join(", ", gone)}; " +
                    "the ones the program was built with show");
            return new TextSet(english, chosen, builtIn, log);
        }

        /// <summary>The words of the text <paramref name="number"/>, which takes no values.</summary>
        public string Fixed(int number) => fixedTexts[number];

        /// <summary>The words of the text <paramref name="number"/> with <paramref name="values"/> put in; a new string each time.</summary>
        public string Format(int number, IReadOnlyList<TextValue> values)
        {
            var entry = TextCatalog.All[number];
            if (chosen != null && TryFormat(chosen, entry, values, out string text)) return text;
            if (TryFormat(english, entry, values, out text)) return text;
            if (builtIn != null && TryFormat(builtIn, entry, values, out text)) return text;
            return Open(entry, values);
        }

        /// <summary>The open text that <paramref name="shown"/>, a line on screen, holds or is the cut start of.</summary>
        public bool TryFindOpen(string shown, out TextEntry entry)
        {
            entry = null!;
            int mark = shown.IndexOf(OpenMark);
            if (mark < 0) return false;
            if (shownOpen.TryGetValue(shown, out var exact))
            {
                entry = exact;
                return true;
            }
            string cut = shown.Substring(mark).TrimEnd(Ellipsis);
            foreach (var (words, open) in shownOpen)
            {
                if (!shown.Contains(words, StringComparison.Ordinal) && !words.StartsWith(cut, StringComparison.Ordinal)) continue;
                entry = open;
                return true;
            }
            return false;
        }

        private bool TryFormat(FluentFiles files, TextEntry entry, IReadOnlyList<TextValue> values, out string text)
        {
            if (files.TryFormat(entry.Key, entry.Part, values, out text, out string? mistake)) return true;
            if (mistake != null)
            {
                lock (told)
                {
                    // A text drawn every frame is told once, not every time its values change.
                    if (!told.Add(entry.FullKey)) return false;
                }
                log($"[WARN] {mistake}");
            }
            return false;
        }

        /// <summary>The open form of <paramref name="entry"/>: a new string, known to <see cref="TryFindOpen"/>.</summary>
        internal string Open(TextEntry entry, IReadOnlyList<TextValue> values)
        {
            string text = values.Count == 0
                ? $"{OpenMark}{entry.Words}{CloseMark}"
                : $"{OpenMark}{entry.Words}: {string.Join(", ", values.Select(v => v.Written))}{CloseMark}";
            shownOpen.AddOrUpdate(text, entry);
            return text;
        }
    }
}
