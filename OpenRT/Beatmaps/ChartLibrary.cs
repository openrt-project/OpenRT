using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// The player's chart library under a data root. Archives (.rtm and .ortm) are read in place from
    /// <c>Beatmaps/</c> and from any folder listed in <c>library.json</c> ({"chartFolders": [...]}),
    /// through an index cached in <c>Cache/chart-index.json</c>; sets already extracted into
    /// <c>Cache/Songs/</c> load as folders. A set found twice (same mapset id) keeps its newest copy.
    /// </summary>
    public static class ChartLibrary
    {
        public const string ImportFolderName = "Beatmaps";
        public const string SettingsFileName = "library.json";
        private const int ProgressEvery = 25;
        private static readonly object LibrarySettingsLock = new();
        private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        public static string SongsDirectory(string dataRoot) => Path.Combine(dataRoot, "Cache", "Songs");

        public static string ImportDirectory(string dataRoot) => Path.Combine(dataRoot, ImportFolderName);

        /// <summary>Where saved <c>.ortr</c> replay packages are stored.</summary>
        public static string ReplaysDirectory(string dataRoot) => Path.Combine(dataRoot, "Replays");

        /// <summary>Where an archive set's audio and backgrounds are unpacked when it is selected.</summary>
        public static string MediaDirectory(string dataRoot) => Path.Combine(dataRoot, "Cache", "Media");

        /// <summary>Where background-converted <c>.ortm</c> packages are cached for <c>.rtm</c> archives.</summary>
        public static string ConvertedMapsDirectory(string dataRoot) => Path.Combine(dataRoot, "Cache", "Maps");

        public static string IndexPath(string dataRoot) => Path.Combine(dataRoot, "Cache", "chart-index.json");

        /// <summary>The file where <see cref="OpenRT.Rating.RatingCache"/> keeps the ratings of the library's charts.</summary>
        public static string RatingsPath(string dataRoot) => Path.Combine(dataRoot, "Cache", "ratings.json");

        /// <summary>The folders searched for archives: <c>Beatmaps/</c>, then those in library.json (relative paths are from the data root).</summary>
        public static List<string> ChartFolders(string dataRoot)
        {
            var folders = new List<string> { Path.GetFullPath(ImportDirectory(dataRoot)) };
            folders.AddRange(ReadConfiguredFolders(dataRoot, "chartFolders"));
            return folders.Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>Mounted read-only external chart folders configured under <c>"externalFolders"</c> in <c>library.json</c>.</summary>
        public static List<string> ExternalFolders(string dataRoot) =>
            ReadConfiguredFolders(dataRoot, "externalFolders").Distinct(PathComparer).ToList();

        /// <summary>
        /// Adds an existing directory <paramref name="folderPath"/> to <c>"externalFolders"</c> in <c>library.json</c>
        /// without disturbing <c>"chartFolders"</c> or unknown keys. Returns false if missing or already mounted.
        /// </summary>
        public static bool AddExternalFolder(string dataRoot, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(dataRoot) || string.IsNullOrWhiteSpace(folderPath))
                return false;

            string normalized = NormalizeFolderPath(Path.Combine(dataRoot, folderPath));
            if (!Directory.Exists(normalized))
                return false;

            lock (LibrarySettingsLock)
            {
                var current = ExternalFolders(dataRoot);
                if (current.Contains(normalized, PathComparer))
                    return false;

                current.Add(normalized);
                SaveExternalFoldersUnlocked(dataRoot, current);
                return true;
            }
        }

        /// <summary>
        /// Removes <paramref name="folderPath"/> from <c>"externalFolders"</c> in <c>library.json</c> without
        /// disturbing <c>"chartFolders"</c> or unknown keys. Returns false if the folder was not mounted.
        /// </summary>
        public static bool RemoveExternalFolder(string dataRoot, string folderPath)
        {
            if (string.IsNullOrWhiteSpace(dataRoot) || string.IsNullOrWhiteSpace(folderPath))
                return false;

            string normalized = NormalizeFolderPath(Path.Combine(dataRoot, folderPath));
            lock (LibrarySettingsLock)
            {
                var current = ExternalFolders(dataRoot);
                int removed = current.RemoveAll(f => PathComparer.Equals(f, normalized));
                if (removed == 0)
                    return false;

                SaveExternalFoldersUnlocked(dataRoot, current);
                return true;
            }
        }

        /// <summary>
        /// Atomically writes <paramref name="folders"/> to <c>"externalFolders"</c> in <c>library.json</c>,
        /// preserving <c>"chartFolders"</c> and any unknown keys.
        /// </summary>
        public static void SaveExternalFolders(string dataRoot, IReadOnlyList<string> folders)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(folders);
            lock (LibrarySettingsLock)
            {
                SaveExternalFoldersUnlocked(dataRoot, folders);
            }
        }

        private static void SaveExternalFoldersUnlocked(string dataRoot, IReadOnlyList<string> folders)
        {
            string settingsPath = Path.Combine(dataRoot, SettingsFileName);
            JObject root = ReadOrCreateLibrarySettings(settingsPath);
            var normalized = new List<string>(folders.Count);
            var seen = new HashSet<string>(PathComparer);
            foreach (string folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder)) continue;
                string full = NormalizeFolderPath(Path.Combine(dataRoot, folder));
                if (seen.Add(full))
                    normalized.Add(full);
            }

            root["externalFolders"] = new JArray(normalized);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
            string tempPath = $"{settingsPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(tempPath, root.ToString(Formatting.Indented), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                FileReplacement.Move(tempPath, settingsPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }

        private static JObject ReadOrCreateLibrarySettings(string settingsPath)
        {
            if (!File.Exists(settingsPath)) return new JObject();
            try
            {
                return JObject.Parse(File.ReadAllText(settingsPath));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SETTINGS_INVALID: {settingsPath}: {ex.Message}");
                try { File.Copy(settingsPath, settingsPath + ".bad", overwrite: true); }
                catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException) { }
                return new JObject();
            }
        }

        private static string NormalizeFolderPath(string path)
        {
            string full = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && PathComparer.Equals(full, root))
                return full;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static List<string> ReadConfiguredFolders(string dataRoot, string propertyName)
        {
            var folders = new List<string>();
            string settingsPath = Path.Combine(dataRoot, SettingsFileName);
            if (!File.Exists(settingsPath)) return folders;

            try
            {
                var settings = JObject.Parse(File.ReadAllText(settingsPath));
                foreach (var folder in settings[propertyName]?.Values<string>() ?? Enumerable.Empty<string?>())
                {
                    if (!string.IsNullOrWhiteSpace(folder))
                        folders.Add(NormalizeFolderPath(Path.Combine(dataRoot, folder)));
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidCastException)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SETTINGS_INVALID: {settingsPath}: {ex.Message}");
            }
            return folders;
        }

        /// <summary>
        /// Every set in the library, sorted by title. Unchanged archives come from the index; new or changed
        /// ones are read (summaries only) and the index is saved. <paramref name="progress"/> receives
        /// (archives done, archives total).
        /// </summary>
        public static List<BeatmapSet> LoadAll(string dataRoot, IProgress<(int Done, int Total)>? progress = null)
        {
            var byKey = new Dictionary<string, (BeatmapSet Set, DateTime Written)>(StringComparer.Ordinal);
            int duplicates = 0;

            void Add(BeatmapSet set, DateTime written)
            {
                if (set.Difficulties.Count == 0) return;
                if (byKey.TryGetValue(set.SetKey, out var existing))
                {
                    duplicates++;
                    if (written <= existing.Written) return;
                }
                byKey[set.SetKey] = (set, written);
            }

            string songsDir = SongsDirectory(dataRoot);
            if (Directory.Exists(songsDir))
            {
                foreach (var folder in Directory.GetDirectories(songsDir).OrderBy(p => p, StringComparer.Ordinal))
                {
                    var set = RtmParser.LoadFromDirectory(folder);
                    if (set != null) Add(set, Directory.GetLastWriteTimeUtc(folder));
                }
            }

            var archives = ChartFolders(dataRoot).SelectMany(ArchivesIn).Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToList();
            var index = ChartIndex.Load(IndexPath(dataRoot));
            for (int i = 0; i < archives.Count; i++)
            {
                var set = index.Get(archives[i]);
                if (set != null) Add(set, File.GetLastWriteTimeUtc(archives[i]));
                if ((i + 1) % ProgressEvery == 0 || i + 1 == archives.Count) progress?.Report((i + 1, archives.Count));
            }

            index.Prune(new HashSet<string>(archives, StringComparer.Ordinal));
            if (index.Changed) index.Save(IndexPath(dataRoot));
            LoadExternalFolders(dataRoot, Add);
            if (duplicates > 0) Console.WriteLine($"[INFO] {duplicates} duplicate set(s) found in more than one place; kept the newest copy of each");

            return byKey.Values.Select(v => v.Set)
                .OrderBy(s => s.Meta.SongName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Meta.ArtistName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Every set in the library, sorted by title, backed by <paramref name="store"/>. Unchanged archives
        /// are stat-checked without opening them; new, changed, and removed archives are synced in one batch.
        /// </summary>
        public static List<BeatmapSet> LoadAll(string dataRoot, LibraryStore store, IProgress<(int Done, int Total)>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(store);
            var byKey = new Dictionary<string, (BeatmapSet Set, DateTime Written)>(StringComparer.Ordinal);
            int duplicates = 0;

            void Add(BeatmapSet set, DateTime written)
            {
                if (set.Difficulties.Count == 0) return;
                if (byKey.TryGetValue(set.SetKey, out var existing))
                {
                    duplicates++;
                    if (written <= existing.Written) return;
                }
                byKey[set.SetKey] = (set, written);
            }

            string songsDir = SongsDirectory(dataRoot);
            if (Directory.Exists(songsDir))
            {
                foreach (var folder in Directory.GetDirectories(songsDir).OrderBy(p => p, StringComparer.Ordinal))
                {
                    var set = RtmParser.LoadFromDirectory(folder);
                    if (set != null) Add(set, Directory.GetLastWriteTimeUtc(folder));
                }
            }

            var archives = ChartFolders(dataRoot).SelectMany(ArchivesIn).Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToList();
            var cached = store.LoadEntries(IndexPath(dataRoot));
            var upserts = new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
            var removed = new List<string>();

            for (int i = 0; i < archives.Count; i++)
            {
                string archivePath = archives[i];
                var info = new FileInfo(archivePath);
                if (info.Exists)
                {
                    DateTime written = info.LastWriteTimeUtc;
                    if (cached.TryGetValue(archivePath, out var entry) && entry.Length == info.Length && entry.WriteTicks == written.Ticks)
                    {
                        Add(entry.ToSet(archivePath), written);
                    }
                    else
                    {
                        var set = RtmParser.ReadArchive(archivePath);
                        if (set != null)
                        {
                            upserts[archivePath] = ChartIndexEntry.From(set, info);
                            Add(set, written);
                        }
                        else if (cached.ContainsKey(archivePath))
                        {
                            removed.Add(archivePath);
                        }
                    }
                }
                else if (cached.ContainsKey(archivePath))
                {
                    removed.Add(archivePath);
                }

                if ((i + 1) % ProgressEvery == 0 || i + 1 == archives.Count) progress?.Report((i + 1, archives.Count));
            }

            var present = new HashSet<string>(archives, StringComparer.Ordinal);
            foreach (var key in cached.Keys)
            {
                if (!present.Contains(key)) removed.Add(key);
            }

            if (upserts.Count > 0 || removed.Count > 0) store.ApplyChanges(upserts, removed);
            LoadExternalFolders(dataRoot, Add);
            if (duplicates > 0) Console.WriteLine($"[INFO] {duplicates} duplicate set(s) found in more than one place; kept the newest copy of each");

            return byKey.Values.Select(v => v.Set)
                .OrderBy(s => s.Meta.SongName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Meta.ArtistName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static IEnumerable<string> ArchivesIn(string directory)
        {
            if (!Directory.Exists(directory)) return Enumerable.Empty<string>();
            // Filter on the exact extension: on Windows wildcard patterns also match longer extensions.
            return Directory.GetFiles(directory)
                .Where(IsChartArchive)
                .OrderBy(p => p, StringComparer.Ordinal);
        }

        private static void LoadExternalFolders(string dataRoot, Action<BeatmapSet, DateTime> add)
        {
            foreach (string externalRoot in ExternalFolders(dataRoot))
            {
                if (!Directory.Exists(externalRoot)) continue;
                var source = new ExternalFolderChartSource(externalRoot);
                foreach (var set in source.ScanSets())
                    add(set, ExternalFolderChartSource.GetFolderLatestWriteUtc(set.FolderPath));
            }
        }

        private static bool IsChartArchive(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, RtmParser.ArchiveExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, Formats.Importers.ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
