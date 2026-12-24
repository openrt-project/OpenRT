using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenRT.Snapshots;

namespace OpenRT.Localization
{
    /// <summary>The command lines for whoever writes the game's words; they open no window (docs/texts.md).</summary>
    public static class TextCommand
    {
        public const string ListFlag = "--list-open-texts";
        public const string NotesFlag = "--write-text-notes";

        /// <summary>English lacks at least one text.</summary>
        public const int ExitOpenTexts = 1;

        /// <summary>The files could not be found, read or written.</summary>
        public const int ExitUnusable = 4;

        public const int ExitUsage = 64;

        public static string[] Usage { get; } = { $"OpenRT {ListFlag}", $"OpenRT {NotesFlag}" };

        public static bool IsCommand(string[] args) => args.Length > 0 && args[0] is ListFlag or NotesFlag;

        /// <summary>
        /// Runs a command on the files of the source checkout <paramref name="programDirectory"/> belongs to; listing also works
        /// on the files beside an installed program. Returns the process exit code.
        /// </summary>
        public static int Run(string[] args, string programDirectory, Action<string> log)
        {
            if (args.Length != 1)
            {
                log($"[ERROR] ERR_TEXTS_USAGE: {string.Join(" | ", Usage)}");
                return ExitUsage;
            }

            string? checkout = SourceCheckout.FindRoot(programDirectory);
            string folder = checkout != null
                ? Path.Combine(checkout, "OpenRT", "Resources", "Texts")
                : Path.Combine(programDirectory, "Resources", "Texts");
            if (args[0] == ListFlag) return List(folder, log);
            if (checkout != null) return WriteNotes(folder, TextCatalog.All, log);
            log($"[ERROR] ERR_TEXTS_NO_CHECKOUT: {NotesFlag} changes the files of a source checkout, and there is none here");
            return ExitUnusable;
        }

        /// <summary>Writes every text English lacks, with its key, values and note.</summary>
        public static int List(string folder, Action<string> log)
        {
            var english = FluentFiles.Read(folder, TextSet.English);
            foreach (string mistake in english.Mistakes) log($"[WARN] {mistake}");

            var open = TextCatalog.All.Where(t => !english.Has(t.Key, t.Part)).ToList();
            foreach (var text in open)
            {
                log($"{text.FullKey}   ({text.Screen}.ftl)");
                if (text.Values.Length > 0)
                    log($"  Values: {string.Join(", ", text.Values.Select(v => v.Note.Length > 0 ? $"${v.Name} ({v.Note})" : $"${v.Name}"))}");
                foreach (string line in text.Note.Split('\n')) log($"  {line}");
            }
            log($"[INFO] {open.Count} open of {TextCatalog.All.Length} texts");
            return open.Count == 0 ? 0 : ExitOpenTexts;
        }

        /// <summary>Puts the notes of <paramref name="texts"/> above their entries in the English files.</summary>
        public static int WriteNotes(string folder, IReadOnlyList<TextEntry> texts, Action<string> log)
        {
            int changed = 0;
            try
            {
                foreach (var screen in texts.GroupBy(t => t.Screen))
                {
                    string path = Path.Combine(folder, TextSet.English, $"{screen.Key}.ftl");
                    // A screen whose texts are all open has no file yet.
                    if (!File.Exists(path)) continue;
                    string before = File.ReadAllText(path, Encoding.UTF8);
                    string after = TextNotes.Apply(before, screen);
                    if (after == before) continue;
                    File.WriteAllText(path, after, new UTF8Encoding(false));
                    log($"[INFO] {path}");
                    changed++;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                log($"[ERROR] ERR_TEXTS_IO: {ex.Message}");
                return ExitUnusable;
            }
            log($"[SUCCESS] notes written; {changed} file(s) changed");
            return 0;
        }
    }
}
