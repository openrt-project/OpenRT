using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenRT.Formats
{
    /// <summary>
    /// Finds the files a chart names inside its song folder, ignoring case and Unicode form. Each folder is listed at most
    /// once, when a name first reaches into it, so a chart with hundreds of sounds costs one listing. A name is only ever matched
    /// against listed entries, so a result cannot lie outside the song folder. Not thread-safe: make one per import.
    /// </summary>
    public sealed class ChartFolderIndex
    {
        private readonly string root;
        private readonly Func<string, IEnumerable<FileSystemInfo>> listFolder;
        private readonly Dictionary<string, Folder> folders = new(StringComparer.Ordinal);

        /// <param name="baseDirectory">The song folder.</param>
        /// <param name="listFolder">Lists the entries of one folder; null reads the disk.</param>
        public ChartFolderIndex(string baseDirectory, Func<string, IEnumerable<FileSystemInfo>>? listFolder = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
            root = Path.GetFullPath(baseDirectory);
            this.listFolder = listFolder ?? (directory => new DirectoryInfo(directory).EnumerateFileSystemInfos());
        }

        /// <summary>Full paths of the files directly in the song folder, ordered by name.</summary>
        public IEnumerable<string> Files() => Open(root).Files.Names.Select(name => Path.Combine(root, name));

        /// <summary>The first file directly in the song folder, by name, with one of <paramref name="extensions"/>.</summary>
        public string? FindFirstFileWithExtensions(string[] extensions) =>
            Files().FirstOrDefault(file => extensions.Any(ext => file.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));

        /// <summary>
        /// The full path of <paramref name="relativeName"/>, or null when the name is not a safe relative path or names no
        /// file. A file spelled exactly like the name wins over one that differs only in case, and that over one that differs
        /// in Unicode form.
        /// </summary>
        public string? Resolve(string? relativeName)
        {
            string? safe = ChartImportUtilities.SanitizeRelativeEntryName(relativeName);
            if (safe == null) return null;

            string[] segments = safe.Split('/');
            string directory = root;
            for (int i = 0; i < segments.Length - 1; i++)
            {
                string? sub = Open(directory).Folders.Find(segments[i]);
                if (sub == null) return null;
                directory = Path.Combine(directory, sub);
            }

            string? file = Open(directory).Files.Find(segments[^1]);
            return file == null ? null : Path.Combine(directory, file);
        }

        /// <summary><see cref="Resolve"/>, then the same name as <c>.ogg</c>, <c>.mp3</c>, <c>.wav</c> or <c>.flac</c>.</summary>
        public string? ResolveAudio(string? relativeName)
        {
            foreach (string name in AudioNames(relativeName))
            {
                if (Resolve(name) is { } found) return found;
            }
            return null;
        }

        /// <summary>The names to try for an audio file a chart names, the written one first; none for an unsafe name.</summary>
        internal static IEnumerable<string> AudioNames(string? relativeName)
        {
            if (ChartImportUtilities.SanitizeRelativeEntryName(relativeName) is not { } safe) yield break;
            yield return safe;
            string stem = Path.ChangeExtension(safe, null);
            foreach (string extension in ChartImportUtilities.AudioExtensions)
                yield return stem + extension;
        }

        private Folder Open(string directory)
        {
            if (folders.TryGetValue(directory, out var known)) return known;

            var files = new List<string>();
            var subfolders = new List<string>();
            try
            {
                foreach (var entry in listFolder(directory))
                    (entry is DirectoryInfo ? subfolders : files).Add(entry.Name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Half a list would give a song other charts, and so other identities.
                files.Clear();
                subfolders.Clear();
                Console.WriteLine($"[WARN] ERR_IMPORT_FOLDER_UNREADABLE: {directory}: {ex.Message}");
            }

            var folder = new Folder(new EntryNames(files), new EntryNames(subfolders));
            folders[directory] = folder;
            return folder;
        }

        private sealed record Folder(EntryNames Files, EntryNames Folders);

        /// <summary>
        /// Names looked up as they are written first, then without regard to case, then also without regard to Unicode form.
        /// </summary>
        internal sealed class EntryNames
        {
            private readonly HashSet<string> exact;
            private readonly Dictionary<string, string> anyCase = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> anyForm = new(StringComparer.OrdinalIgnoreCase);

            public EntryNames(List<string> names)
            {
                names.Sort((a, b) =>
                {
                    int order = StringComparer.OrdinalIgnoreCase.Compare(a, b);
                    return order != 0 ? order : StringComparer.Ordinal.Compare(a, b);
                });
                Names = names;
                exact = new HashSet<string>(names, StringComparer.Ordinal);
                foreach (string name in names)
                {
                    anyCase.TryAdd(name, name);
                    anyForm.TryAdd(Composed(name), name);
                }
            }

            public IReadOnlyList<string> Names { get; }

            public string? Find(string name) =>
                exact.Contains(name) ? name
                : anyCase.TryGetValue(name, out string? found) ? found
                : anyForm.GetValueOrDefault(Composed(name));

            // A Mac can store accents, kana marks and Hangul taken apart, while charts write them whole.
            private static string Composed(string name)
            {
                try
                {
                    return name.Normalize(NormalizationForm.FormC);
                }
                catch (ArgumentException)
                {
                    // Half a surrogate pair has no composed form.
                    return name;
                }
            }
        }
    }
}
