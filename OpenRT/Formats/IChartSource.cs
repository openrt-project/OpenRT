using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats.Importers;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Formats
{
    /// <summary>
    /// Abstraction over a read-only or mounted collection of chart sets that can be scanned and lazily loaded
    /// into OpenRT's <see cref="BeatmapSet"/> runtime model.
    /// </summary>
    public interface IChartSource
    {
        /// <summary>Stable lowercase source identifier (for example <c>"external-folder"</c>).</summary>
        string SourceId { get; }

        /// <summary>Root path scanned by this source.</summary>
        string RootPath { get; }

        /// <summary>
        /// Scans this source read-only and returns discovered chart sets with summary metadata and canonical
        /// <see cref="BeatmapDifficulty.ChartHash"/> values.
        /// </summary>
        IReadOnlyList<BeatmapSet> ScanSets(IProgress<(int Done, int Total)>? progress = null);

        /// <summary>
        /// Reads full notes, timing points, and scroll velocities for <paramref name="difficulty"/> from
        /// <paramref name="set"/> without modifying source files on disk.
        /// </summary>
        BeatmapDifficulty? LoadDifficulty(BeatmapSet set, BeatmapDifficulty difficulty);
    }

    /// <summary>Why a folder inside a song folder was not searched.</summary>
    public enum FolderSkip
    {
        /// <summary>It lies deeper than the search goes.</summary>
        TooDeep,

        /// <summary>It cannot be listed.</summary>
        Unreadable
    }

    /// <summary>
    /// Read-only, zero-copy chart source that mounts an external directory containing unpacked chart folders
    /// (<c>.osu</c>, <c>.sm</c>/<c>.ssc</c>, <c>.bms</c>/<c>.bme</c>/<c>.bml</c>/<c>.pms</c>) and chart archives
    /// (<c>.rtm</c>, <c>.ortm</c>, <c>.osz</c>). Unpacked folders emit <see cref="BeatmapSet"/> entries with
    /// <see cref="BeatmapSet.SourceKind"/> set to <c>3</c> and media paths pointing directly to the source files;
    /// archives are read in place the same way as chart folders.
    /// </summary>
    public sealed class ExternalFolderChartSource : IChartSource
    {
        /// <summary><see cref="BeatmapSet.SourceKind"/> value for mounted read-only external folders.</summary>
        public const int ExternalSourceKind = 3;

        /// <summary>
        /// How many folders below an added one the search goes. Packs sorted by source, table, level, artist and song
        /// reach about seven; this is more than twice that, and still ends on a drive added by mistake.
        /// </summary>
        internal const int MaxScanDepth = 16;

        // More links than this on the way to one folder lead in a circle.
        private const int MaxLinksOnTheWay = 63;

        private readonly ChartImporterRegistry registry;
        private readonly bool loadNotesOnScan;

        public string SourceId => "external-folder";

        public string RootPath { get; }

        public ExternalFolderChartSource(string rootPath, ChartImporterRegistry? registry = null, bool loadNotesOnScan = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
            RootPath = Path.GetFullPath(rootPath);
            this.registry = registry ?? ChartImporterRegistry.Default;
            this.loadNotesOnScan = loadNotesOnScan;
        }

        public IReadOnlyList<BeatmapSet> ScanSets(IProgress<(int Done, int Total)>? progress = null)
        {
            if (!Directory.Exists(RootPath))
                return Array.Empty<BeatmapSet>();

            var entries = DiscoverSongs(RootPath, registry);
            var sets = new List<BeatmapSet>(entries.Count);

            for (int i = 0; i < entries.Count; i++)
            {
                try
                {
                    string path = entries[i];
                    var set = Directory.Exists(path)
                        ? LoadFolder(path, RootPath, loadNotesOnScan, registry)
                        : ChartLibrary.IsChartArchive(path) && File.Exists(path)
                            ? LoadArchive(path, loadNotesOnScan)
                            : null;
                    if (set != null && set.Difficulties.Count > 0)
                        sets.Add(set);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or FormatException)
                {
                    Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_SKIPPED: {entries[i]}: {ex.Message}");
                }
                progress?.Report((i + 1, entries.Count));
            }

            return sets;
        }

        public BeatmapDifficulty? LoadDifficulty(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentNullException.ThrowIfNull(difficulty);
            if (set.ArchivePath != null)
                return RtmParser.ReadDetached(difficulty);
            return LoadDifficultyFromFolder(set, difficulty, registry);
        }

        private static BeatmapSet? LoadArchive(string archivePath, bool loadNotes)
        {
            var set = RtmParser.ReadArchive(archivePath);
            if (set == null || !loadNotes)
                return set;
            for (int i = 0; i < set.Difficulties.Count; i++)
                RtmParser.LoadDifficulty(set.Difficulties[i]);
            return set;
        }

        /// <summary>
        /// Computes a deterministic 64-character lowercase SHA-256 content fingerprint of a chart folder from its
        /// sorted file names, byte lengths, and UTC last-write ticks.
        /// </summary>
        public static string ComputeFolderFingerprint(string folderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
            string fullPath = Path.GetFullPath(folderPath);
            if (!Directory.Exists(fullPath))
                return "";

            var files = Directory.EnumerateFiles(fullPath)
                .Select(p => new FileInfo(p))
                .OrderBy(f => f.Name, StringComparer.Ordinal)
                .ToList();

            var sb = new StringBuilder(files.Count * 48);
            for (int i = 0; i < files.Count; i++)
            {
                sb.Append(files[i].Name)
                    .Append('\0')
                    .Append(files[i].Length.ToString(CultureInfo.InvariantCulture))
                    .Append('\0')
                    .Append(files[i].LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            byte[] bytes = Encoding.UTF8.GetBytes(sb.ToString());
            return Convert.ToHexStringLower(SHA256.HashData(bytes));
        }

        /// <summary>Loads a single external chart folder read-only (zero media copying) with <c>SourceKind = 3</c>.</summary>
        public static BeatmapSet? LoadFolder(
            string folderPath,
            bool loadNotes = false,
            ChartImporterRegistry? registry = null) =>
            LoadFolder(folderPath, mountRoot: null, loadNotes, registry);

        internal static BeatmapSet? LoadFolder(
            string folderPath,
            string? mountRoot,
            bool loadNotes,
            ChartImporterRegistry? registry)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return null;

            string fullFolder = Path.GetFullPath(folderPath);
            var effectiveRegistry = registry ?? ChartImporterRegistry.Default;
            try
            {
                var imported = effectiveRegistry.ImportDirectory(fullFolder);
                if (!imported.Succeeded || imported.Map == null)
                    return null;

                var set = BuildMountedBeatmapSet(imported, FolderKey(fullFolder, mountRoot), File.Exists, loadNotes,
                    song => Locate(song, imported.AssetPaths, fullFolder));
                set.FolderPath = fullFolder;
                set.SourceKind = ExternalSourceKind;
                return set;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or FormatException)
            {
                Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_SKIPPED: {fullFolder}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Loads one song of an osu!lazer library read-only, with the importer that reads the same charts from a folder, or null
        /// when none of its charts can be read.
        /// </summary>
        internal static BeatmapSet? LoadStored(LazerSongFiles stored, bool loadNotes)
        {
            ArgumentNullException.ThrowIfNull(stored);
            try
            {
                using var files = stored.Open();
                var imported = new ManiaChartImporter().ReadSong(files);
                if (!imported.Succeeded || imported.Map == null)
                    return null;

                var placed = imported with
                {
                    AssetPaths = imported.AssetPaths.ToDictionary(asset => asset.Key, asset => stored.PathOf(asset.Value) ?? "", StringComparer.Ordinal)
                };
                // The library says that the files are there, and one that is not cannot be opened later either.
                var set = BuildMountedBeatmapSet(placed, $"osu-lazer-{stored.Id:N}", isThere: path => path.Length > 0, loadNotes,
                    song => LocateStored(song, imported.AssetPaths, stored));
                set.StoredFiles = stored;
                set.SourceKind = LazerSongFiles.SourceKind;
                return set;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or FormatException)
            {
                Console.WriteLine($"[WARN] ERR_OSU_LAZER_SONG_SKIPPED: {stored.Id}: {ex.GetType().Name}");
                return null;
            }
        }

        /// <summary>Loads a detached, note-populated difficulty of a song of an osu!lazer library.</summary>
        internal static BeatmapDifficulty? LoadDifficultyFromStored(BeatmapSet set, BeatmapDifficulty difficulty) =>
            FindIn(LoadStored(set.StoredFiles!, loadNotes: true), set, difficulty);

        // The name of a song without an online id: its place under the added folder.
        private static string FolderKey(string folderPath, string? mountRoot)
        {
            if (string.IsNullOrEmpty(mountRoot)) return Path.GetFileName(folderPath);
            string rel = Path.GetRelativePath(mountRoot, folderPath).Replace('\\', '/');
            return rel == "." ? Path.GetFileName(folderPath) : rel;
        }

        /// <summary>Loads a detached, note-populated difficulty from an external folder set (<c>SourceKind == 3</c>).</summary>
        public static BeatmapDifficulty? LoadDifficultyFromFolder(
            BeatmapSet set,
            BeatmapDifficulty difficulty,
            ChartImporterRegistry? registry = null)
        {
            ArgumentNullException.ThrowIfNull(set);
            ArgumentNullException.ThrowIfNull(difficulty);
            if (string.IsNullOrWhiteSpace(set.FolderPath) || !Directory.Exists(set.FolderPath))
                return null;

            return FindIn(LoadFolder(set.FolderPath, mountRoot: null, loadNotes: true, registry), set, difficulty);
        }

        // The chart of a song just read that the library lists as the difficulty of the set.
        private static BeatmapDifficulty? FindIn(BeatmapSet? loadedSet, BeatmapSet set, BeatmapDifficulty difficulty)
        {
            if (loadedSet == null || loadedSet.Difficulties.Count == 0)
                return null;

            int index = set.Difficulties.IndexOf(difficulty);
            if (index < 0 && !string.IsNullOrEmpty(difficulty.EntryName))
            {
                int sep = difficulty.EntryName.LastIndexOf(':');
                if (sep >= 0 && int.TryParse(difficulty.EntryName[(sep + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                    index = parsed;
            }

            // Two files of a folder can hold the same notes, and so one identity, under other names, sounds and tempos. The
            // folder can also have changed since it was read. So each of these decides only between charts alike in those before.
            (bool Notes, bool Name, bool Rating, bool Place) Likeness(BeatmapDifficulty d) => (
                string.Equals(d.ChartHash, difficulty.ChartHash, StringComparison.Ordinal),
                string.Equals(d.Name, difficulty.Name, StringComparison.Ordinal),
                string.Equals(d.RatingHash, difficulty.RatingHash, StringComparison.Ordinal),
                loadedSet.Difficulties.IndexOf(d) == index);

            // Charts without an identity are not known to be alike: only the name and the place find one again.
            bool hasIdentity = !string.IsNullOrEmpty(difficulty.ChartHash);
            BeatmapDifficulty? match = loadedSet.Difficulties
                .Where(d => Likeness(d) is { Name: true } or { Place: true } || (hasIdentity && Likeness(d).Notes))
                .MaxBy(d => hasIdentity ? Likeness(d) : Likeness(d) with { Notes = false, Rating = false });

            if (match == null)
                return null;

            match.ParentSet = set;
            return match;
        }

        /// <summary>Every chart folder under <paramref name="rootPath"/>, sorted by path.</summary>
        internal static List<string> DiscoverChartFolders(string rootPath, ChartImporterRegistry registry)
        {
            var found = WalkChartFolders(rootPath, registry, skipped: null).ToList();
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        /// <summary>Every chart folder and chart archive (<c>.rtm</c>, <c>.ortm</c>, <c>.osz</c>) under <paramref name="rootPath"/>, sorted by path.</summary>
        internal static List<string> DiscoverSongs(string rootPath, ChartImporterRegistry registry)
        {
            var found = WalkSongs(rootPath, registry, skipped: null).ToList();
            found.Sort(StringComparer.Ordinal);
            return found;
        }

        /// <summary>
        /// Every chart folder under <paramref name="rootPath"/>, one at a time as the search reaches it. Each real folder
        /// is searched once, whatever links lead to it: links are followed after everything else, so that a song keeps the
        /// place it really lies at, and a link to the added folder or to one above it is not followed.
        /// </summary>
        /// <param name="rootPath">The added folder.</param>
        /// <param name="registry">Tells which folders hold charts.</param>
        /// <param name="skipped">Told of each folder that is left out, and why.</param>
        /// <param name="listSubfolders">Lists the folders directly in a folder; null reads the disk.</param>
        /// <param name="goOn">
        /// Asked before each folder is searched and at each folder that is found in it; the search ends when it says no.
        /// </param>
        internal static IEnumerable<string> WalkChartFolders(
            string rootPath,
            ChartImporterRegistry registry,
            Action<string, FolderSkip>? skipped,
            Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders = null,
            Func<bool>? goOn = null,
            Func<string, bool>? isKnownSongFolder = null) =>
            Walk(rootPath, registry, includeArchives: false, skipped, listSubfolders, goOn, isKnownSongFolder);

        /// <summary>
        /// Every chart folder and chart archive (<c>.rtm</c>, <c>.ortm</c>, <c>.osz</c>) under <paramref name="rootPath"/>,
        /// one at a time as the search reaches it, with the same depth and link guards as <see cref="WalkChartFolders"/>.
        /// </summary>
        internal static IEnumerable<string> WalkSongs(
            string rootPath,
            ChartImporterRegistry registry,
            Action<string, FolderSkip>? skipped,
            Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders = null,
            Func<bool>? goOn = null,
            Func<string, bool>? isKnownSongFolder = null) =>
            Walk(rootPath, registry, includeArchives: true, skipped, listSubfolders, goOn, isKnownSongFolder);

        private static IEnumerable<string> Walk(
            string rootPath,
            ChartImporterRegistry registry,
            bool includeArchives,
            Action<string, FolderSkip>? skipped,
            Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders,
            Func<bool>? goOn,
            Func<string, bool>? isKnownSongFolder)
        {
            listSubfolders ??= folder => folder.EnumerateDirectories();
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var visited = new HashSet<string>(comparer);
            var visitedFiles = new HashSet<string>(comparer);
            var linksSeen = new Dictionary<string, string?>(comparer);
            string root = Path.GetFullPath(rootPath);
            string top = Path.GetPathRoot(root)!;
            string realRoot = RealPath(top, root[top.Length..], linksSeen) ?? root;
            var folders = new Stack<(string Path, string Real, int Depth)>();
            var links = new Queue<(string Path, string Real, int Depth)>();
            var linkedArchives = new Queue<(string Path, string Real)>();
            folders.Push((root, realRoot, 0));

            while (folders.Count > 0 || links.Count > 0)
            {
                var (folder, real, depth) = folders.Count > 0 ? folders.Pop() : links.Dequeue();
                if (!visited.Add(real)) continue;
                if (goOn != null && !goOn()) yield break;

                bool holdsCharts = false;
                var below = new List<DirectoryInfo>();
                var archives = new List<FileInfo>();
                try
                {
                    holdsCharts = (isKnownSongFolder != null && isKnownSongFolder(folder))
                        || registry.FindForDirectory(folder) != null;
                    if (includeArchives && Directory.Exists(folder))
                    {
                        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                        {
                            if (goOn != null && !goOn()) yield break;
                            if (file.Name.Length > 0 && file.Name[0] != '.' && ChartLibrary.IsChartArchive(file.Name))
                                archives.Add(file);
                        }
                        archives.Sort((one, other) => string.CompareOrdinal(one.Name, other.Name));
                    }
                    if (!holdsCharts)
                    {
                        // One folder can hold thousands, and the system hands them out one after another.
                        foreach (var sub in listSubfolders(new DirectoryInfo(folder)))
                        {
                            if (goOn != null && !goOn()) yield break;
                            if (sub.Name.Length > 0 && sub.Name[0] != '.') below.Add(sub);
                        }
                        below.Sort((one, other) => string.CompareOrdinal(other.Name, one.Name));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_UNREADABLE: {folder}: {ex.Message}");
                    skipped?.Invoke(folder, FolderSkip.Unreadable);
                    continue;
                }

                if (holdsCharts)
                    yield return folder;

                foreach (var archive in archives)
                {
                    if (goOn != null && !goOn()) yield break;
                    FileAttributes attrs = archive.Attributes;
                    if (attrs == (FileAttributes)(-1)) continue;
                    string place = Path.Join(real, archive.Name);
                    bool mayBeLink = (attrs & FileAttributes.ReparsePoint) != 0;
                    if (!mayBeLink)
                    {
                        if (visitedFiles.Add(place))
                            yield return archive.FullName;
                        continue;
                    }
                    if (RealPath(real, archive.Name, linksSeen, finalIsFile: true) is not { } target || !File.Exists(target))
                        continue;
                    if (comparer.Equals(target, place))
                    {
                        if (visitedFiles.Add(place))
                            yield return archive.FullName;
                        continue;
                    }
                    linkedArchives.Enqueue((archive.FullName, target));
                }

                if (holdsCharts)
                    continue;

                if (depth >= MaxScanDepth)
                {
                    foreach (var sub in below)
                    {
                        Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_TOO_DEEP: {sub.FullName}: more than {MaxScanDepth} folders down");
                        skipped?.Invoke(sub.FullName, FolderSkip.TooDeep);
                    }
                    continue;
                }

                // Listed last name first, so that the stack gives the first name first. Links wait in line, first name first.
                var linked = new Stack<(string Path, string Real, int Depth)>();
                foreach (var sub in below)
                {
                    if (goOn != null && !goOn()) yield break;
                    // Only a link can lie elsewhere than under the folder that lists it, so nothing else is looked up. Windows
                    // marks more than links this way.
                    string place = Path.Join(real, sub.Name);
                    bool mayBeLink = sub.Exists && (sub.Attributes & FileAttributes.ReparsePoint) != 0;
                    if (!mayBeLink || RealPath(real, sub.Name, linksSeen) is not { } target || comparer.Equals(target, place))
                    {
                        folders.Push((sub.FullName, place, depth + 1));
                        continue;
                    }
                    // A folder that holds the added one would lead the search back to where it is.
                    if (!WithSeparator(realRoot).StartsWith(WithSeparator(target), comparison))
                        linked.Push((sub.FullName, target, depth + 1));
                }
                foreach (var link in linked) links.Enqueue(link);
            }

            while (linkedArchives.Count > 0)
            {
                if (goOn != null && !goOn()) yield break;
                var (archivePath, realTarget) = linkedArchives.Dequeue();
                if (visitedFiles.Add(realTarget))
                    yield return archivePath;
            }
        }

        // The top of a disk ends in a separator already.
        private static string WithSeparator(string folder) =>
            Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;

        /// <summary>
        /// Where <paramref name="path"/>, taken from the real folder <paramref name="from"/>, really leads: every link on the
        /// way is followed, not only the last one, so one folder has one real path however the links to it are written. Null
        /// when a link cannot be followed.
        /// </summary>
        /// <param name="from">A folder whose own path holds no link.</param>
        /// <param name="path">The way from there.</param>
        /// <param name="linksSeen">What each folder on earlier ways links to, null for none, so that the disk is asked once.</param>
        private static string? RealPath(string from, string path, Dictionary<string, string?> linksSeen, bool finalIsFile = false)
        {
            string at = from;
            var ahead = new Stack<string>();
            void GoAlong(string way)
            {
                string[] names = way.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = names.Length - 1; i >= 0; i--) ahead.Push(names[i]);
            }

            try
            {
                GoAlong(path);
                int followed = 0;
                while (ahead.TryPop(out string? name))
                {
                    if (name == ".") continue;
                    if (name == "..")
                    {
                        at = Path.GetDirectoryName(at) ?? at;
                        continue;
                    }
                    string next = Path.Join(at, name);
                    if (!linksSeen.TryGetValue(next, out string? target))
                        linksSeen[next] = target = (finalIsFile && ahead.Count == 0
                            ? (FileSystemInfo)new FileInfo(next)
                            : new DirectoryInfo(next)).LinkTarget;
                    if (target == null)
                    {
                        at = next;
                        continue;
                    }
                    if (++followed > MaxLinksOnTheWay) throw new IOException("the links on the way lead in a circle");
                    // Windows takes ".." in a link as text, before it follows the links in front of it; Linux follows them first.
                    if (OperatingSystem.IsWindows()) target = Path.GetFullPath(target, at);
                    if (Path.IsPathRooted(target))
                    {
                        at = Path.GetPathRoot(target)!;
                        target = target[at.Length..];
                    }
                    GoAlong(target);
                }
                return at;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_LINK_UNRESOLVED: {Path.Join(from, path)}: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// The set of a song whose files are used where they lie; <paramref name="imported"/> names them by their paths. The caller
        /// says where the song itself is.
        /// </summary>
        /// <param name="keyWithoutId">The key of a song without an online id.</param>
        /// <param name="isThere">Whether a path of <paramref name="imported"/> leads to a file.</param>
        private static BeatmapSet BuildMountedBeatmapSet(
            ChartImportResult imported,
            string keyWithoutId,
            Func<string, bool> isThere,
            bool loadNotes,
            Action<DifficultySong> locateSong)
        {
            var map = imported.Map!;
            var timingPoints = OrtmPackage.BuildBeatmapTimingPoints(map.TimingPoints);
            var missing = new HashSet<string>(StringComparer.Ordinal);

            string? audioDiskPath = imported.AssetPaths.TryGetValue(map.Audio, out string? aPath) && isThere(aPath) ? aPath : null;
            string? bgEntry = map.Backgrounds.FirstOrDefault(b => imported.AssetPaths.ContainsKey(b));
            string? bgDiskPath = bgEntry != null && imported.AssetPaths.TryGetValue(bgEntry, out string? bPath) && isThere(bPath) ? bPath : null;

            var meta = BuildBeatmapMeta(map, timingPoints);
            var set = new BeatmapSet
            {
                ArchivePath = null,
                HasStoryboard = false,
                Meta = meta,
                SetKey = string.IsNullOrEmpty(map.OnlineId) ? keyWithoutId : map.OnlineId,
                AudioFilePath = audioDiskPath,
                AudioIsKeySound = imported.AudioIsKeySound,
                BackgroundFilePath = bgDiskPath,
                AudioEntryName = null,
                BackgroundEntryName = null,
                TimingPoints = new List<TimingPoint>(timingPoints)
            };

            for (int i = 0; i < map.Charts.Count; i++)
            {
                var chart = map.Charts[i];
                meta.Difficulties.Add(new BeatmapDiffRef
                {
                    DiffId = chart.OnlineId ?? "",
                    Name = chart.Name,
                    Filename = $"chart:{i}"
                });

                var diff = OrtmPackage.BuildBeatmapDifficulty(chart, i, set, timingPoints, fallbackBg: null, missing, loadNotes);
                diff.BackgroundEntryName = null;
                if (diff.Song is { } song) locateSong(song);
                diff.BackgroundFilePath = !string.IsNullOrEmpty(chart.Background)
                    && imported.AssetPaths.TryGetValue(chart.Background, out string? chartBgPath)
                    && isThere(chartBgPath)
                    ? chartBgPath
                    : bgDiskPath;
                set.Difficulties.Add(diff);
            }

            return set;
        }

        internal static BeatmapSet BuildArchiveBeatmapSet(
            ChartImportResult imported,
            string archivePath,
            bool loadNotes)
        {
            var map = imported.Map!;
            string fullPath = Path.GetFullPath(archivePath);
            var timingPoints = OrtmPackage.BuildBeatmapTimingPoints(map.TimingPoints);
            var missing = new HashSet<string>(StringComparer.Ordinal);

            string? audioEntryName = imported.AssetPaths.TryGetValue(map.Audio, out string? aEntry) ? aEntry : null;
            string? bgKey = map.Backgrounds.FirstOrDefault(b => imported.AssetPaths.ContainsKey(b));
            string? bgEntryName = bgKey != null && imported.AssetPaths.TryGetValue(bgKey, out string? bEntry) ? bEntry : null;

            var meta = BuildBeatmapMeta(map, timingPoints);
            var set = new BeatmapSet
            {
                ArchivePath = fullPath,
                FolderPath = Path.GetDirectoryName(fullPath) ?? "",
                SourceKind = 0,
                HasStoryboard = false,
                Meta = meta,
                SetKey = string.IsNullOrEmpty(map.OnlineId) ? Path.GetFileNameWithoutExtension(fullPath) : map.OnlineId,
                AudioEntryName = audioEntryName,
                BackgroundEntryName = bgEntryName,
                TimingPoints = new List<TimingPoint>(timingPoints)
            };

            for (int i = 0; i < map.Charts.Count; i++)
            {
                var chart = map.Charts[i];
                meta.Difficulties.Add(new BeatmapDiffRef
                {
                    DiffId = chart.OnlineId ?? "",
                    Name = chart.Name,
                    Filename = $"chart:{i}"
                });

                var diff = OrtmPackage.BuildBeatmapDifficulty(chart, i, set, timingPoints, bgEntryName, missing, loadNotes);
                if (diff.Song is { AudioName.Length: > 0 } own)
                {
                    if (imported.AssetPaths.TryGetValue(own.AudioName, out string? songEntry))
                    {
                        own.AudioName = songEntry;
                        own.AudioMissing = false;
                    }
                    else
                    {
                        own.AudioMissing = true;
                    }
                }
                diff.BackgroundEntryName = !string.IsNullOrEmpty(chart.Background)
                    && imported.AssetPaths.TryGetValue(chart.Background, out string? chartBgEntry)
                    ? chartBgEntry
                    : bgEntryName;
                set.Difficulties.Add(diff);
            }

            return set;
        }

        // A folder's set names its files by their place in the folder. A music file that is not there keeps its name with
        // no disk path, so that its difficulty stays one of another song than the set's without appearing playable.
        private static void Locate(DifficultySong song, IReadOnlyDictionary<string, string> assetPaths, string folderPath)
        {
            string? Found(string? name) =>
                name != null && assetPaths.TryGetValue(name, out string? path) && File.Exists(path) ? path : null;
            string InFolder(string path) => Path.GetRelativePath(folderPath, path).Replace(Path.DirectorySeparatorChar, '/');

            if (song.AudioName != null)
            {
                if (Found(song.AudioName) is { } found)
                {
                    song.AudioPath = found;
                    song.AudioName = InFolder(found);
                    song.AudioMissing = false;
                }
                else
                {
                    song.AudioPath = null;
                    song.AudioMissing = true;
                }
            }
            if (song.ClipName != null)
            {
                song.ClipPath = Found(song.ClipName);
                song.ClipName = song.ClipPath == null ? null : InFolder(song.ClipPath);
            }
        }

        // An osu!lazer set names its files as osu! stores them; a missing file keeps its name with no disk path.
        private static void LocateStored(DifficultySong song, IReadOnlyDictionary<string, string> storedNames, LazerSongFiles stored)
        {
            if (song.AudioName != null)
            {
                if (storedNames.TryGetValue(song.AudioName, out string? exact) && stored.PathOf(exact) is { } path)
                {
                    song.AudioName = exact;
                    song.AudioPath = path;
                    song.AudioMissing = false;
                }
                else
                {
                    song.AudioPath = null;
                    song.AudioMissing = true;
                }
            }
            if (song.ClipName != null)
            {
                if (storedNames.TryGetValue(song.ClipName, out string? exact) && stored.PathOf(exact) is { } path)
                {
                    song.ClipName = exact;
                    song.ClipPath = path;
                }
                else
                {
                    song.ClipName = null;
                    song.ClipPath = null;
                }
            }
        }

        private static BeatmapMeta BuildBeatmapMeta(OrtmMap map, List<TimingPoint> timingPoints) => new()
        {
            MapsetId = map.OnlineId ?? "",
            SongName = map.Title,
            TitleRomanized = map.TitleRomanized ?? "",
            ArtistName = map.Artist,
            ArtistRomanized = map.ArtistRomanized ?? "",
            Mapper = map.Mapper,
            Source = map.Source ?? "",
            Description = map.Description ?? "",
            Tags = map.Tags.Count > 0 ? string.Join(" ", map.Tags) : "",
            Language = map.Language ?? "",
            Explicit = map.Explicit,
            Bpm = map.TimingPoints.Count > 0 ? map.TimingPoints[0].Bpm : 120.0,
            Offset = map.TimingPoints.Count > 0 ? TimeSpan.FromTicks(map.TimingPoints[0].TimeTicks) : TimeSpan.Zero,
            AudioFile = map.Audio,
            BackgroundFiles = new List<string>(map.Backgrounds),
            VideoFile = map.Video,
            VideoStartTime = map.VideoStartTicks is long vs ? TimeSpan.FromTicks(vs) : null,
            PreviewTime = map.PreviewTimeTicks is long pt && pt > 0 ? TimeSpan.FromTicks(pt) : TimeSpan.Zero,
            HasCustomHitsounds = false,
            TimingPoints = timingPoints
        };
    }
}
