using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;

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

    /// <summary>
    /// Read-only, zero-copy chart source that mounts an external directory containing chart folders
    /// (<c>.osu</c>, <c>.sm</c>/<c>.ssc</c>, <c>.bms</c>/<c>.bme</c>/<c>.bml</c>/<c>.pms</c>), emitting
    /// <see cref="BeatmapSet"/> entries with <see cref="BeatmapSet.SourceKind"/> set to <c>3</c> and media
    /// paths pointing directly to the source files.
    /// </summary>
    public sealed class ExternalFolderChartSource : IChartSource
    {
        /// <summary><see cref="BeatmapSet.SourceKind"/> value for mounted read-only external folders.</summary>
        public const int ExternalSourceKind = 3;

        private const int MaxScanDepth = 4;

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

            var folders = DiscoverChartFolders(RootPath, registry);
            var sets = new List<BeatmapSet>(folders.Count);

            for (int i = 0; i < folders.Count; i++)
            {
                try
                {
                    var set = LoadFolder(folders[i], RootPath, loadNotesOnScan, registry);
                    if (set != null && set.Difficulties.Count > 0)
                        sets.Add(set);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or FormatException)
                {
                    Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_SKIPPED: {folders[i]}: {ex.Message}");
                }
                progress?.Report((i + 1, folders.Count));
            }

            return sets;
        }

        public BeatmapDifficulty? LoadDifficulty(BeatmapSet set, BeatmapDifficulty difficulty) =>
            LoadDifficultyFromFolder(set, difficulty, registry);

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

        /// <summary>Returns the newest UTC last-write timestamp among files in <paramref name="folderPath"/>.</summary>
        public static DateTime GetFolderLatestWriteUtc(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return DateTime.MinValue;

            DateTime latest = Directory.GetLastWriteTimeUtc(folderPath);
            try
            {
                foreach (string file in Directory.EnumerateFiles(folderPath))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (written > latest) latest = written;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_UNREADABLE: {folderPath}: {ex.Message}");
            }
            return latest;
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

                return BuildExternalBeatmapSet(imported, fullFolder, mountRoot, loadNotes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException or FormatException)
            {
                Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_SKIPPED: {fullFolder}: {ex.Message}");
                return null;
            }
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

            var loadedSet = LoadFolder(set.FolderPath, mountRoot: null, loadNotes: true, registry);
            if (loadedSet == null || loadedSet.Difficulties.Count == 0)
                return null;

            int index = set.Difficulties.IndexOf(difficulty);
            if (index < 0 && !string.IsNullOrEmpty(difficulty.EntryName))
            {
                int sep = difficulty.EntryName.LastIndexOf(':');
                if (sep >= 0 && int.TryParse(difficulty.EntryName[(sep + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                    index = parsed;
            }

            // Two files of a folder can hold the same notes, and so one identity, under different sounds and names. The
            // folder can also have changed since it was read, so the name decides between them before the place does.
            bool IsSame(BeatmapDifficulty? d) =>
                d != null && string.Equals(d.ChartHash, difficulty.ChartHash, StringComparison.Ordinal);
            bool IsNamed(BeatmapDifficulty? d) =>
                IsSame(d) && string.Equals(d!.Name, difficulty.Name, StringComparison.Ordinal);

            BeatmapDifficulty? match = index >= 0 && index < loadedSet.Difficulties.Count ? loadedSet.Difficulties[index] : null;
            if (!string.IsNullOrEmpty(difficulty.ChartHash) && !IsNamed(match))
            {
                match = loadedSet.Difficulties.FirstOrDefault(IsNamed)
                    ?? (IsSame(match) ? match : loadedSet.Difficulties.FirstOrDefault(IsSame))
                    ?? match;
            }

            if (match == null)
                return null;

            match.ParentSet = set;
            if (match.EarlierReading is { } earlier) earlier.ParentSet = set;
            return match;
        }

        internal static List<string> DiscoverChartFolders(
            string rootPath,
            ChartImporterRegistry registry,
            Action<string>? unreadable = null,
            Func<DirectoryInfo, IEnumerable<DirectoryInfo>>? listSubfolders = null)
        {
            listSubfolders ??= folder => folder.EnumerateDirectories();
            var found = new List<string>();
            var visited = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            Walk(rootPath, depth: 0);
            found.Sort(StringComparer.Ordinal);
            return found;

            void Walk(string dir, int depth)
            {
                if (depth > MaxScanDepth) return;
                string full = Path.GetFullPath(dir);
                if (!visited.Add(full)) return;

                try
                {
                    if (registry.FindForDirectory(full) != null)
                    {
                        found.Add(full);
                        return;
                    }

                    foreach (string sub in listSubfolders(new DirectoryInfo(full)).Select(d => d.FullName).OrderBy(p => p, StringComparer.Ordinal))
                    {
                        string name = Path.GetFileName(sub);
                        if (name.Length > 0 && name[0] == '.') continue;
                        Walk(sub, depth + 1);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_EXTERNAL_FOLDER_UNREADABLE: {full}: {ex.Message}");
                    unreadable?.Invoke(full);
                }
            }
        }

        private static BeatmapSet BuildExternalBeatmapSet(
            ChartImportResult imported,
            string folderPath,
            string? mountRoot,
            bool loadNotes)
        {
            var map = imported.Map!;
            var timingPoints = OrtmPackage.BuildBeatmapTimingPoints(map.TimingPoints);
            var missing = new HashSet<string>(StringComparer.Ordinal);

            string? audioDiskPath = imported.AssetPaths.TryGetValue(map.Audio, out string? aPath) && File.Exists(aPath) ? aPath : null;
            string? bgEntry = map.Backgrounds.FirstOrDefault(b => imported.AssetPaths.ContainsKey(b));
            string? bgDiskPath = bgEntry != null && imported.AssetPaths.TryGetValue(bgEntry, out string? bPath) && File.Exists(bPath) ? bPath : null;

            string setKey;
            if (!string.IsNullOrEmpty(map.OnlineId))
            {
                setKey = map.OnlineId;
            }
            else if (!string.IsNullOrEmpty(mountRoot))
            {
                string rel = Path.GetRelativePath(mountRoot, folderPath).Replace('\\', '/');
                setKey = rel == "." ? Path.GetFileName(folderPath) : rel;
            }
            else
            {
                setKey = Path.GetFileName(folderPath);
            }

            var meta = BuildBeatmapMeta(map, timingPoints);
            var set = new BeatmapSet
            {
                FolderPath = folderPath,
                ArchivePath = null,
                SourceKind = ExternalSourceKind,
                HasStoryboard = false,
                Meta = meta,
                SetKey = setKey,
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
                if (string.IsNullOrEmpty(chart.ChartHash))
                    chart.ChartHash = ChartIdentity.ComputeFromModel(map.TimingPoints, chart.Play);

                meta.Difficulties.Add(new BeatmapDiffRef
                {
                    DiffId = chart.OnlineId ?? "",
                    Name = chart.Name,
                    Filename = $"chart:{i}"
                });

                var diff = OrtmPackage.BuildBeatmapDifficulty(chart, i, set, timingPoints, fallbackBg: null, missing, loadNotes);
                diff.BackgroundEntryName = null;
                diff.BackgroundFilePath = !string.IsNullOrEmpty(chart.Background)
                    && imported.AssetPaths.TryGetValue(chart.Background, out string? chartBgPath)
                    && File.Exists(chartBgPath)
                    ? chartBgPath
                    : bgDiskPath;
                KeepEarlierIdentity(diff, imported, i, timingPoints, missing, loadNotes);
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
                if (string.IsNullOrEmpty(chart.ChartHash))
                    chart.ChartHash = ChartIdentity.ComputeFromModel(map.TimingPoints, chart.Play);

                meta.Difficulties.Add(new BeatmapDiffRef
                {
                    DiffId = chart.OnlineId ?? "",
                    Name = chart.Name,
                    Filename = $"chart:{i}"
                });

                var diff = OrtmPackage.BuildBeatmapDifficulty(chart, i, set, timingPoints, bgEntryName, missing, loadNotes);
                diff.BackgroundEntryName = !string.IsNullOrEmpty(chart.Background)
                    && imported.AssetPaths.TryGetValue(chart.Background, out string? chartBgEntry)
                    ? chartBgEntry
                    : bgEntryName;
                KeepEarlierIdentity(diff, imported, i, timingPoints, missing, loadNotes);
                set.Difficulties.Add(diff);
            }

            return set;
        }

        // The identity an earlier build gave the chart and, with its notes read, the chart as that build read it where it
        // differs. Call once the chart's own background is set, which the earlier reading shows too.
        private static void KeepEarlierIdentity(
            BeatmapDifficulty diff,
            ChartImportResult imported,
            int chart,
            List<TimingPoint> timingPoints,
            HashSet<string> missing,
            bool loadNotes)
        {
            if (chart < imported.EarlierChartHashes.Count)
                diff.EarlierChartHash = imported.EarlierChartHashes[chart] ?? "";
            if (!loadNotes || chart >= imported.EarlierCharts.Count || imported.EarlierCharts[chart] is not { } was) return;

            var earlier = OrtmPackage.BuildBeatmapDifficulty(was, chart, diff.ParentSet, timingPoints, fallbackBg: null, missing, loadNotes: true);
            earlier.BackgroundEntryName = diff.BackgroundEntryName;
            earlier.BackgroundFilePath = diff.BackgroundFilePath;
            diff.EarlierReading = earlier;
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
