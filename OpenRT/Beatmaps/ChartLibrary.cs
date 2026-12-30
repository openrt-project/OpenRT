using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>
    /// The player's chart library under a data root. Archives (.rtm, .ortm and .osz) are read in place
    /// from <c>Beatmaps/</c>, from any folder listed under <c>"chartFolders"</c> or
    /// <c>"externalFolders"</c> in <c>library.json</c>, through an index cached in
    /// <c>Cache/chart-index.json</c>; sets already extracted into <c>Cache/Songs/</c> load as folders.
    /// A set found twice (same mapset id) keeps its newest copy.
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
        public static List<string> ChartFolders(string dataRoot) => ChartFolders(dataRoot, unread: null);

        /// <summary><see cref="ChartFolders(string)"/>; <paramref name="unread"/> is called when library.json, or an entry of the list, cannot be read.</summary>
        internal static List<string> ChartFolders(string dataRoot, Action? unread)
        {
            var folders = new List<string> { Path.GetFullPath(ImportDirectory(dataRoot)) };
            folders.AddRange(ReadConfiguredFolders(dataRoot, "chartFolders", unread));
            return folders.Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>Mounted read-only external song folders configured under <c>"externalFolders"</c> in <c>library.json</c>.</summary>
        public static List<string> ExternalFolders(string dataRoot) => ExternalFolders(dataRoot, unread: null);

        /// <summary><see cref="ExternalFolders(string)"/>; <paramref name="unread"/> is called when library.json, or an entry of the list, cannot be read.</summary>
        internal static List<string> ExternalFolders(string dataRoot, Action? unread) =>
            ReadConfiguredFolders(dataRoot, "externalFolders", unread).Distinct(PathComparer).ToList();

        /// <summary>
        /// Adds an existing directory <paramref name="folderPath"/> to <c>"externalFolders"</c> in <c>library.json</c>
        /// without disturbing <c>"chartFolders"</c> or unknown keys. Returns false if missing or already mounted.
        /// </summary>
        /// <exception cref="IOException">library.json cannot be read or written, and is as it was.</exception>
        /// <exception cref="UnauthorizedAccessException">library.json may not be read or written, and is as it was.</exception>
        public static bool AddExternalFolder(string dataRoot, string folderPath) =>
            AddExternalFolder(dataRoot, folderPath, SettingsDisk.Real);

        internal static bool AddExternalFolder(string dataRoot, string folderPath, SettingsDisk disk)
        {
            if (string.IsNullOrWhiteSpace(dataRoot) || string.IsNullOrWhiteSpace(folderPath))
                return false;

            string normalized = NormalizeFolderPath(Path.Combine(dataRoot, folderPath));
            if (!Directory.Exists(normalized))
                return false;

            return ChangeExternalFolders(dataRoot, disk, current =>
            {
                if (current.Contains(normalized, PathComparer))
                    return false;

                current.Add(normalized);
                return true;
            });
        }

        /// <summary>
        /// Removes <paramref name="folderPath"/> from <c>"externalFolders"</c> in <c>library.json</c> without
        /// disturbing <c>"chartFolders"</c> or unknown keys. Returns false if the folder was not mounted.
        /// </summary>
        /// <exception cref="IOException">library.json cannot be read or written, and is as it was.</exception>
        /// <exception cref="UnauthorizedAccessException">library.json may not be read or written, and is as it was.</exception>
        public static bool RemoveExternalFolder(string dataRoot, string folderPath) =>
            RemoveExternalFolder(dataRoot, folderPath, SettingsDisk.Real, out _);

        /// <summary>
        /// <see cref="RemoveExternalFolder(string, string)"/>, which also tells the <paramref name="place"/> the folder had in the
        /// list, for <see cref="PutBackExternalFolder"/>.
        /// </summary>
        internal static bool RemoveExternalFolder(string dataRoot, string folderPath, SettingsDisk disk, out int place)
        {
            place = -1;
            if (string.IsNullOrWhiteSpace(dataRoot) || string.IsNullOrWhiteSpace(folderPath))
                return false;

            string normalized = NormalizeFolderPath(Path.Combine(dataRoot, folderPath));
            int found = -1;
            bool removed = ChangeExternalFolders(dataRoot, disk, current =>
            {
                found = current.FindIndex(f => PathComparer.Equals(f, normalized));
                if (found < 0)
                    return false;

                current.RemoveAt(found);
                return true;
            });
            place = found;
            return removed;
        }

        /// <summary>
        /// Undoes <see cref="RemoveExternalFolder(string, string)"/>: puts <paramref name="folderPath"/> at
        /// <paramref name="place"/> of the list, where it decides which of two copies of a song is shown. The folder need not
        /// be there, as its drive may be away. Returns false when the list has the folder already.
        /// </summary>
        internal static bool PutBackExternalFolder(string dataRoot, string folderPath, int place, SettingsDisk disk)
        {
            string normalized = NormalizeFolderPath(Path.Combine(dataRoot, folderPath));
            return ChangeExternalFolders(dataRoot, disk, current =>
            {
                if (current.Contains(normalized, PathComparer))
                    return false;

                current.Insert(Math.Clamp(place, 0, current.Count), normalized);
                return true;
            });
        }

        /// <summary>
        /// Atomically writes <paramref name="folders"/> to <c>"externalFolders"</c> in <c>library.json</c>,
        /// preserving <c>"chartFolders"</c> and any unknown keys.
        /// </summary>
        public static void SaveExternalFolders(string dataRoot, IReadOnlyList<string> folders)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
            ArgumentNullException.ThrowIfNull(folders);
            ChangeExternalFolders(dataRoot, SettingsDisk.Real, current =>
            {
                current.Clear();
                current.AddRange(folders.Where(folder => !string.IsNullOrWhiteSpace(folder))
                    .Select(folder => NormalizeFolderPath(Path.Combine(dataRoot, folder))).Distinct(PathComparer));
                return true;
            });
        }

        /// <summary>How a change of library.json reads the file and puts the new one in its place; tests give one that fails.</summary>
        internal sealed record SettingsDisk(Func<string, string> Read, Action<string, string, bool> Move)
        {
            public static SettingsDisk Real { get; } = new(File.ReadAllText, FileReplacement.Move);
        }

        // The change is made to the list as it was read here, once, and saved when it returns true. What saving would drop is
        // copied to .bad first. A file that cannot be opened, or no copy of it made, stops the change: taken for an empty list,
        // it would replace the player's folders.
        private static bool ChangeExternalFolders(string dataRoot, SettingsDisk disk, Func<List<string>, bool> change)
        {
            string settingsPath = Path.Combine(dataRoot, SettingsFileName);
            lock (LibrarySettingsLock)
            {
                string? fault = null;
                JObject root = (File.Exists(settingsPath) ? ParseSettings(disk.Read(settingsPath), out fault) : null) ?? new JObject();
                bool everythingRead = fault == null;
                var folders = FoldersIn(dataRoot, root["externalFolders"], ignored: _ => everythingRead = false).Distinct(PathComparer).ToList();
                if (!change(folders)) return false;

                if (!everythingRead) File.Copy(settingsPath, settingsPath + ".bad", overwrite: true);
                root["externalFolders"] = new JArray(folders);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
                string tempPath = $"{settingsPath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllText(tempPath, root.ToString(Formatting.Indented), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    disk.Move(tempPath, settingsPath, true);
                }
                catch
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                    throw;
                }
                return true;
            }
        }

        /// <summary>
        /// What library.json holds, or null when it is no JSON object. <paramref name="fault"/> says what of
        /// <paramref name="text"/> is not in the result, and is null when all of it is.
        /// </summary>
        private static JObject? ParseSettings(string text, out string? fault)
        {
            fault = null;
            try
            {
                return JObject.Parse(text, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            }
            catch (JsonException ex)
            {
                fault = ex.Message;
            }
            try
            {
                // Of a key written twice the last one counts, and the rest of the file is as good as any.
                return JObject.Parse(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// The folders <paramref name="listed"/>, an entry of library.json, names. The player may have written it by hand: a
        /// single path without the brackets of a list counts, and everything that is no path goes to <paramref name="ignored"/>.
        /// </summary>
        private static List<string> FoldersIn(string dataRoot, JToken? listed, Action<JToken> ignored)
        {
            var folders = new List<string>();
            IEnumerable<JToken> entries = listed is JArray list ? list : listed == null ? Array.Empty<JToken>() : new[] { listed };
            foreach (var entry in entries)
            {
                if (entry.Type == JTokenType.Null) continue;
                if (entry.Type != JTokenType.String)
                {
                    ignored(entry);
                    continue;
                }
                string path = entry.Value<string>()!;
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    folders.Add(NormalizeFolderPath(Path.Combine(dataRoot, path)));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
                {
                    ignored(entry);
                }
            }
            return folders;
        }

        private static string NormalizeFolderPath(string path)
        {
            string full = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && PathComparer.Equals(full, root))
                return full;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static List<string> ReadConfiguredFolders(string dataRoot, string propertyName, Action? unread)
        {
            string settingsPath = Path.Combine(dataRoot, SettingsFileName);
            if (!File.Exists(settingsPath)) return new List<string>();

            void Unread(string reason)
            {
                Console.WriteLine($"[WARN] ERR_LIBRARY_SETTINGS_INVALID: {settingsPath}: {reason}");
                unread?.Invoke();
            }

            string text;
            try
            {
                text = File.ReadAllText(settingsPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Unread(ex.Message);
                return new List<string>();
            }
            var root = ParseSettings(text, out string? fault);
            if (fault != null) Unread(fault);
            return FoldersIn(dataRoot, root?[propertyName], entry => Unread($"{propertyName} holds an entry of the kind {entry.Type} that names no folder"));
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
                if (set != null) Add(set, ArchiveWriteUtc(archives[i]));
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
        /// Every set in the library, sorted by title, as <see cref="SongLibrary"/> knows it from <paramref name="store"/>
        /// and the folders.
        /// </summary>
        public static List<BeatmapSet> LoadAll(string dataRoot, LibraryStore store, IProgress<(int Done, int Total)>? progress = null)
        {
            using var library = new SongLibrary(dataRoot, store);
            return library.Load(progress == null ? null : now =>
            {
                if (!now.Searching) progress.Report((now.Done, now.Found));
            });
        }

        internal static IEnumerable<string> ArchivesIn(string directory)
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
                {
                    DateTime written = set.ArchivePath != null
                        ? ArchiveWriteUtc(set.ArchivePath)
                        : ExternalFolderChartSource.GetFolderLatestWriteUtc(set.FolderPath);
                    add(set, written);
                }
            }
        }

        /// <summary>
        /// Returns the resolved archive file for <paramref name="archivePath"/>, following file links to their final
        /// target, or null when the file does not exist or cannot be inspected.
        /// </summary>
        internal static FileInfo? ResolveArchiveFile(string archivePath)
        {
            if (string.IsNullOrWhiteSpace(archivePath))
                return null;

            try
            {
                var info = new FileInfo(archivePath);
                if (info.Attributes == (FileAttributes)(-1))
                    return null;
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if (info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                        return target is FileInfo targetFile && targetFile.Exists ? targetFile : null;
                }
                return info.Exists ? info : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static DateTime ArchiveWriteUtc(string archivePath) =>
            ResolveArchiveFile(archivePath) is { } file ? file.LastWriteTimeUtc : DateTime.MinValue;

        internal static bool IsChartArchive(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, RtmParser.ArchiveExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, Formats.Importers.ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
