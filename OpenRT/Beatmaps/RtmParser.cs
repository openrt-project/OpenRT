using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using OpenRT.Formats;

namespace OpenRT.Beatmaps
{
    public static class RtmParser
    {
        public const string ArchiveExtension = ".rtm";

        /// <summary><see cref="BeatmapSet.SourceKind"/> for mounted read-only external folders.</summary>
        public const int ExternalFolderSourceKind = ExternalFolderChartSource.ExternalSourceKind;

        /// <summary>Whether <paramref name="path"/> ends with the OpenRT map package extension (<c>.ortm</c>).</summary>
        public static bool IsOrtmArchive(string? path) =>
            !string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether <paramref name="path"/> ends with the <c>.osz</c> archive extension.</summary>
        public static bool IsOszArchive(string? path) =>
            !string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), Formats.Importers.ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Loads one external chart folder read-only (zero media copying) with <c>SourceKind = 3</c>.</summary>
        public static BeatmapSet? LoadFromExternalFolder(string directoryPath, bool loadNotes = false, ChartImporterRegistry? registry = null) =>
            ExternalFolderChartSource.LoadFolder(directoryPath, loadNotes, registry);

        /// <summary>Scans all chart sets provided by <paramref name="source"/>.</summary>
        public static IReadOnlyList<BeatmapSet> LoadFromSource(IChartSource source, IProgress<(int Done, int Total)>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            return source.ScanSets(progress);
        }

        // Written next to an extracted set; holds the archive's size and write time, so an archive is
        // extracted again only after it changes (zip entries keep their own timestamps on extraction).
        private const string ExtractionStampFile = ".openrt-extracted";

        private static readonly string[] ImageExtensions = { "*.jpg", "*.png", "*.jpeg", "*.webp" };
        private static readonly string[] AudioExtensions = { "*.mp3", "*.ogg", "*.wav" };

        public static BeatmapSet? LoadFromArchive(string rtmFilePath, string extractionDirectory = "Cache/Songs")
        {
            string? targetDir = ExtractArchive(rtmFilePath, extractionDirectory);
            return targetDir == null ? null : LoadFromDirectory(targetDir);
        }

        /// <summary>
        /// Extracts a .rtm archive into its own folder under <paramref name="extractionDirectory"/>, skipping
        /// archives already extracted and unchanged since. Returns the folder, or null when the archive is
        /// missing, unreadable, or has an entry that would land outside the folder.
        /// </summary>
        public static string? ExtractArchive(string rtmFilePath, string extractionDirectory)
        {
            if (!File.Exists(rtmFilePath)) return null;

            string targetDir = Path.Combine(extractionDirectory, Path.GetFileNameWithoutExtension(rtmFilePath));
            string stampPath = Path.Combine(targetDir, ExtractionStampFile);
            var archive = new FileInfo(rtmFilePath);
            string stamp = $"{archive.Length}:{archive.LastWriteTimeUtc.Ticks}";

            try
            {
                if (File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp) return targetDir;

                // ExtractToDirectory rejects entries that resolve outside targetDir ("zip slip").
                // Existing files are overwritten in place; files a newer version dropped stay behind
                // but are ignored, since difficulties are loaded from meta.json's list.
                Directory.CreateDirectory(targetDir);
                ZipFile.ExtractToDirectory(rtmFilePath, targetDir, overwriteFiles: true);
                File.WriteAllText(stampPath, stamp);
                return targetDir;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_ARCHIVE_UNREADABLE: failed to extract {rtmFilePath}: {ex.Message}");
                return null;
            }
        }

        public static BeatmapSet? LoadFromDirectory(string directoryPath)
        {
            if (!Directory.Exists(directoryPath)) return null;

            var set = new BeatmapSet { FolderPath = directoryPath, SourceKind = 2 };

            string metaPath = Path.Combine(directoryPath, "meta.json");
            if (File.Exists(metaPath))
            {
                try
                {
                    set.Meta = JsonConvert.DeserializeObject<BeatmapMeta>(File.ReadAllText(metaPath)) ?? new BeatmapMeta();
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_META_INVALID: failed to read {metaPath}: {ex.Message}");
                    return null;
                }
            }

            set.AudioFilePath = FirstExistingFile(directoryPath, new[] { set.Meta.AudioFile })
                ?? FirstFileMatching(directoryPath, AudioExtensions);
            set.BackgroundFilePath = FirstExistingFile(directoryPath, set.Meta.BackgroundFiles)
                ?? FirstFileMatching(directoryPath, ImageExtensions);
            set.VideoFilePath = FirstExistingFile(directoryPath, new[] { set.Meta.VideoFile });
            set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileName(directoryPath) : set.Meta.MapsetId;
            set.TimingPoints = TimingPointsFor(set.Meta);
            var timingPoints = set.TimingPoints;

            foreach (var diffFile in DifficultyFiles(directoryPath, set.Meta))
            {
                BeatmapDifficulty? diff;
                try
                {
                    diff = JsonConvert.DeserializeObject<BeatmapDifficulty>(File.ReadAllText(diffFile));
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_INVALID: skipped {diffFile}: {ex.Message}");
                    continue;
                }
                if (diff == null) continue;

                diff.ParentSet = set;
                diff.TimingPoints = new List<TimingPoint>(timingPoints);
                diff.BackgroundFilePath = FirstExistingFile(directoryPath, new[] { diff.BgFile }) ?? set.BackgroundFilePath;
                // A stable sort: notes at one time keep their file order, which the rating depends on.
                diff.Notes = diff.Notes.OrderBy(n => n.StartTime).ToList();
                diff.Summarize();
                set.Difficulties.Add(diff);
            }

            return set;
        }

        /// <summary>The set's timing points sorted by time, or one point from meta.bpm and meta.offset when it has none.</summary>
        public static List<TimingPoint> TimingPointsFor(BeatmapMeta meta)
        {
            var points = meta.TimingPoints.OrderBy(p => p.Time).ToList();
            if (points.Count == 0)
            {
                points.Add(new TimingPoint
                {
                    Time = meta.Offset,
                    Bpm = meta.Bpm > 0 ? meta.Bpm : 120.0,
                    TimeSignature = new[] { 4, 4 }
                });
            }
            return points;
        }

        /// <summary>
        /// Reads a set from its .rtm or .ortm archive without extracting anything: metadata, timing points and a
        /// summary of each difficulty (counts, length, stars). Notes are not kept; <see cref="LoadDifficulty"/>
        /// reads them when the difficulty is selected. Null when the archive or its metadata is unreadable.
        /// </summary>
        public static BeatmapSet? ReadArchive(string rtmFilePath)
        {
            if (IsOrtmArchive(rtmFilePath))
                return ReadOrtmArchive(rtmFilePath);
            if (IsOszArchive(rtmFilePath))
                return ReadOszArchive(rtmFilePath);

            try
            {
                using var zip = ZipFile.OpenRead(rtmFilePath);
                var entries = ArchiveEntries(zip);
                var set = new BeatmapSet
                {
                    ArchivePath = Path.GetFullPath(rtmFilePath),
                    FolderPath = Path.GetDirectoryName(Path.GetFullPath(rtmFilePath)) ?? "",
                    SourceKind = 0
                };

                if (FindEntry(entries, "meta.json") is { } metaEntry)
                    set.Meta = Deserialize<BeatmapMeta>(metaEntry) ?? new BeatmapMeta();

                set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileNameWithoutExtension(rtmFilePath) : set.Meta.MapsetId;
                set.TimingPoints = TimingPointsFor(set.Meta);
                set.AudioEntryName = FindEntry(entries, set.Meta.AudioFile)?.FullName
                    ?? entries.Values.FirstOrDefault(e => HasExtension(e.Name, ".mp3", ".ogg", ".wav"))?.FullName;
                set.BackgroundEntryName = set.Meta.BackgroundFiles.Select(f => FindEntry(entries, f)).FirstOrDefault(e => e != null)?.FullName
                    ?? entries.Values.FirstOrDefault(e => HasExtension(e.Name, ".jpg", ".png", ".jpeg", ".webp"))?.FullName;

                var listed = set.Meta.Difficulties.Select(d => FindEntry(entries, d.Filename)).OfType<ZipArchiveEntry>().Distinct().ToList();
                var difficultyEntries = listed.Count > 0
                    ? listed
                    : entries.Values.Where(e => e.Name.EndsWith(".rtm.json", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName, StringComparer.Ordinal).ToList();

                foreach (var entry in difficultyEntries)
                {
                    BeatmapDifficulty? diff;
                    try
                    {
                        diff = Deserialize<BeatmapDifficulty>(entry);
                    }
                    catch (JsonException ex)
                    {
                        Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_INVALID: skipped {entry.FullName} in {rtmFilePath}: {ex.Message}");
                        continue;
                    }
                    if (diff == null) continue;

                    diff.ParentSet = set;
                    diff.EntryName = entry.FullName;
                    diff.BackgroundEntryName = FindEntry(entries, diff.BgFile)?.FullName ?? set.BackgroundEntryName;
                    diff.Summarize();
                    diff.Notes.Clear();
                    diff.TypingSections.Clear();
                    diff.IsLoaded = false;
                    set.Difficulties.Add(diff);
                }
                return set;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_ARCHIVE_UNREADABLE: failed to read {rtmFilePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapSet? ReadOrtmArchive(string ortmFilePath)
        {
            try
            {
                string fullPath = Path.GetFullPath(ortmFilePath);
                var result = OrtmPackage.Read(fullPath);
                var set = OrtmPackage.ToBeatmapSet(result, fullPath, loadNotes: false);
                set.ArchivePath = fullPath;
                if (string.IsNullOrEmpty(set.FolderPath))
                    set.FolderPath = Path.GetDirectoryName(fullPath) ?? "";
                set.SourceKind = 1;
                set.HasStoryboard = result.HasStoryboard;
                set.Meta.TitleRomanized = result.Map.TitleRomanized ?? "";
                set.Meta.ArtistRomanized = result.Map.ArtistRomanized ?? "";
                set.Meta.Source = result.Map.Source ?? "";
                set.Meta.VideoStartTime = result.Map.VideoStartTicks is long videoTicks ? TimeSpan.FromTicks(videoTicks) : null;
                if (string.IsNullOrEmpty(set.SetKey))
                    set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileNameWithoutExtension(fullPath) : set.Meta.MapsetId;
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    var diff = set.Difficulties[i];
                    diff.ParentSet = set;
                    if (string.IsNullOrEmpty(diff.EntryName))
                        diff.EntryName = $"chart:{i}";
                    if (i < result.Map.Charts.Count)
                        diff.ChartHash = result.Map.Charts[i].ChartHash ?? "";
                }
                return set;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or CborContentException or FormatException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_ARCHIVE_UNREADABLE: failed to read {ortmFilePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapSet? ReadOszArchive(string oszFilePath)
        {
            var imported = ChartImporterRegistry.Default.ImportFile(oszFilePath);
            if (!imported.Succeeded || imported.Map == null)
            {
                string err = imported.Errors.Count > 0 ? $"{imported.Errors[0].Code}: {imported.Errors[0].Message}" : "no supported charts";
                Console.WriteLine($"[ERROR] ERR_OSZ_ARCHIVE_UNREADABLE: failed to read {oszFilePath}: {err}");
                return null;
            }
            return ExternalFolderChartSource.BuildArchiveBeatmapSet(imported, oszFilePath, loadNotes: false);
        }

        /// <summary>
        /// Reads the notes, typing sections, sounds and timing points of a difficulty from its set's archive. Returns
        /// whether the difficulty is loaded (folder sets always are).
        /// </summary>
        public static bool LoadDifficulty(BeatmapDifficulty difficulty)
        {
            if (difficulty.IsLoaded) return true;
            var full = ReadDetached(difficulty);
            if (full == null) return false;

            difficulty.Notes = full.Notes;
            difficulty.TypingSections = full.TypingSections;
            difficulty.TimingPoints = full.TimingPoints;
            difficulty.ScrollVelocities = full.ScrollVelocities;
            difficulty.ChartTimingPoints = full.ChartTimingPoints;
            difficulty.Sounds = full.Sounds;
            difficulty.BackgroundSounds = full.BackgroundSounds;
            difficulty.PlaysNoMusic = full.PlaysNoMusic;
            if (!string.IsNullOrEmpty(full.ChartHash))
                difficulty.ChartHash = full.ChartHash;
            difficulty.Summarize();
            difficulty.IsLoaded = true;
            return true;
        }

        /// <summary>
        /// The difficulty with its notes, typing sections and timing points read into a new object, leaving the
        /// library's summary untouched (background rating reads every chart once and must not keep their notes).
        /// A difficulty that is already loaded is returned itself; null when it cannot be read.
        /// </summary>
        public static BeatmapDifficulty? ReadDetached(BeatmapDifficulty difficulty)
        {
            if (difficulty.IsLoaded) return difficulty;
            var set = difficulty.ParentSet;
            if (set == null) return null;
            if (set.SourceKind == ExternalFolderSourceKind && !string.IsNullOrEmpty(set.FolderPath))
                return ExternalFolderChartSource.LoadDifficultyFromFolder(set, difficulty);
            if (set.ArchivePath == null) return null;
            if (IsOrtmArchive(set.ArchivePath))
                return ReadDetachedOrtm(set, difficulty);
            if (IsOszArchive(set.ArchivePath))
                return ReadDetachedOsz(set, difficulty);
            if (difficulty.EntryName == null) return null;

            try
            {
                using var zip = ZipFile.OpenRead(set.ArchivePath);
                var entry = zip.GetEntry(difficulty.EntryName);
                var full = entry == null ? null : Deserialize<BeatmapDifficulty>(entry);
                if (full == null)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_MISSING: {difficulty.EntryName} is no longer in {set.ArchivePath}");
                    return null;
                }

                // A stable sort: notes at one time keep their file order, which the rating depends on.
                full.Notes = full.Notes.OrderBy(n => n.StartTime).ToList();
                full.ParentSet = set;
                full.EntryName = difficulty.EntryName;
                full.TimingPoints = new List<TimingPoint>(set.TimingPoints);
                full.Summarize();
                full.IsLoaded = true;
                return full;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_ARCHIVE_UNREADABLE: failed to read {difficulty.EntryName} from {set.ArchivePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapDifficulty? ReadDetachedOrtm(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int chartIndex = ResolveOrtmChartIndex(set, difficulty);
            if (chartIndex < 0)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_DIFFICULTY_MISSING: could not resolve chart index for {difficulty.Name} in {set.ArchivePath}");
                return null;
            }

            try
            {
                var full = OrtmPackage.LoadDifficulty(set.ArchivePath!, chartIndex, set);
                if (full == null)
                {
                    Console.WriteLine($"[ERROR] ERR_ORTM_DIFFICULTY_MISSING: chart {chartIndex} is no longer in {set.ArchivePath}");
                    return null;
                }

                full.ParentSet = set;
                if (string.IsNullOrEmpty(full.EntryName))
                    full.EntryName = difficulty.EntryName ?? $"chart:{chartIndex}";
                if (string.IsNullOrEmpty(full.ChartHash))
                    full.ChartHash = difficulty.ChartHash;
                if (full.TimingPoints.Count == 0 && set.TimingPoints.Count > 0)
                    full.TimingPoints = new List<TimingPoint>(set.TimingPoints);
                full.Summarize();
                full.IsLoaded = true;
                return full;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or CborContentException or FormatException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_ARCHIVE_UNREADABLE: failed to read chart {chartIndex} from {set.ArchivePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapDifficulty? ReadDetachedOsz(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int chartIndex = ResolveOrtmChartIndex(set, difficulty);
            if (chartIndex < 0)
            {
                Console.WriteLine($"[ERROR] ERR_OSZ_DIFFICULTY_MISSING: could not resolve chart index for {difficulty.Name} in {set.ArchivePath}");
                return null;
            }

            var imported = ChartImporterRegistry.Default.ImportFile(set.ArchivePath!);
            if (!imported.Succeeded || imported.Map == null || chartIndex >= imported.Map.Charts.Count)
                return null;

            var loadedSet = ExternalFolderChartSource.BuildArchiveBeatmapSet(imported, set.ArchivePath!, loadNotes: true);
            if (chartIndex >= loadedSet.Difficulties.Count)
                return null;

            var full = loadedSet.Difficulties[chartIndex];
            full.ParentSet = set;
            full.EntryName = difficulty.EntryName ?? $"chart:{chartIndex}";
            full.IsLoaded = true;
            return full;
        }

        private static int ResolveOrtmChartIndex(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int index = set.Difficulties.IndexOf(difficulty);
            if (index >= 0) return index;

            if (!string.IsNullOrEmpty(difficulty.EntryName))
            {
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    if (string.Equals(set.Difficulties[i].EntryName, difficulty.EntryName, StringComparison.Ordinal))
                        return i;
                }

                int sep = difficulty.EntryName.LastIndexOfAny(new[] { ':', '#' });
                string suffix = sep >= 0 ? difficulty.EntryName[(sep + 1)..] : difficulty.EntryName;
                if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                    return parsed;
            }

            return -1;
        }

        /// <summary>
        /// Unpacks an archive set's audio and background images into <c>&lt;mediaRoot&gt;/&lt;set key&gt;/</c> (again
        /// only after the archive changes) and points the set's media paths at them. Folder sets are left as they are.
        /// </summary>
        public static void ExtractMedia(BeatmapSet set, string mediaRoot)
        {
            if (set.SourceKind == ExternalFolderSourceKind || set.ArchivePath == null) return;
            lock (set.MediaLock) ExtractMediaLocked(set, set.ArchivePath, mediaRoot);
        }

        /// <summary>
        /// Unpacks only a set's background images (no audio, a few hundred kilobytes rather than megabytes), for the song
        /// list's thumbnails, and points the set's background paths at them. Files already on disk are kept. Safe to call
        /// from a worker thread while the same set is being selected.
        /// </summary>
        public static void ExtractBackgrounds(BeatmapSet set, string mediaRoot)
        {
            if (set.SourceKind == ExternalFolderSourceKind || set.ArchivePath == null) return;
            lock (set.MediaLock)
            {
                string folder = Path.Combine(mediaRoot, SafeFolderName(set.SetKey));
                string? OnDisk(string? entryName) => string.IsNullOrEmpty(entryName) ? null : Path.Combine(folder, Path.GetFileName(entryName));
                var wanted = new[] { set.BackgroundEntryName }.Concat(set.Difficulties.Select(d => d.BackgroundEntryName))
                    .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
                try
                {
                    var missing = wanted.Where(n => !File.Exists(OnDisk(n))).ToList();
                    if (missing.Count > 0)
                    {
                        Directory.CreateDirectory(folder);
                        if (IsOrtmArchive(set.ArchivePath))
                        {
                            foreach (var name in missing) OrtmPackage.TryExtractAsset(set.ArchivePath, name!, OnDisk(name)!);
                        }
                        else
                        {
                            using var zip = ZipFile.OpenRead(set.ArchivePath);
                            foreach (var name in missing) zip.GetEntry(name!)?.ExtractToFile(OnDisk(name)!, overwrite: true);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_RTM_BACKGROUND_UNREADABLE: failed to unpack the art of {set.ArchivePath}: {ex.Message}");
                    return;
                }

                set.BackgroundFilePath = OnDisk(set.BackgroundEntryName) is { } background && File.Exists(background) ? background : null;
                foreach (var diff in set.Difficulties)
                    diff.BackgroundFilePath = OnDisk(diff.BackgroundEntryName) is { } path && File.Exists(path) ? path : set.BackgroundFilePath;
            }
        }

        private static void ExtractMediaLocked(BeatmapSet set, string archivePath, string mediaRoot)
        {
            string folder = Path.Combine(mediaRoot, SafeFolderName(set.SetKey));
            string stampPath = Path.Combine(folder, ExtractionStampFile);
            var archive = new FileInfo(archivePath);
            // A set whose archive was deleted, or whose drive was unplugged while the game runs, keeps the media it has.
            if (!archive.Exists)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_MEDIA_UNREADABLE: {archivePath} no longer exists");
                return;
            }

            string stamp = $"{archive.Length}:{archive.LastWriteTimeUtc.Ticks}";
            var wanted = new[] { set.AudioEntryName, set.BackgroundEntryName }
                .Concat(set.Difficulties.Select(d => d.BackgroundEntryName))
                .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();

            // Only the entry's file name is used on disk, so an entry name cannot leave the folder.
            string? OnDisk(string? entryName) => string.IsNullOrEmpty(entryName) ? null : Path.Combine(folder, Path.GetFileName(entryName));

            try
            {
                bool fresh = File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp && wanted.All(n => File.Exists(OnDisk(n)));
                if (!fresh)
                {
                    Directory.CreateDirectory(folder);
                    bool stale = File.Exists(stampPath) && File.ReadAllText(stampPath) != stamp;
                    if (IsOrtmArchive(archivePath))
                    {
                        foreach (var name in wanted)
                        {
                            string target = OnDisk(name)!;
                            // Thumbnails may have unpacked this art without a stamp, and the draw thread may be decoding it.
                            if (!stale && File.Exists(target) && new FileInfo(target).Length > 0) continue;
                            OrtmPackage.TryExtractAsset(archivePath, name!, target);
                        }
                    }
                    else
                    {
                        using var zip = ZipFile.OpenRead(archivePath);
                        foreach (var name in wanted)
                        {
                            var entry = zip.GetEntry(name!);
                            string target = OnDisk(name)!;
                            // Thumbnails may have unpacked this art without a stamp, and the draw thread may be decoding it:
                            // rewriting an open file fails on Windows and hands a reader a truncated image elsewhere.
                            if (entry == null || (!stale && File.Exists(target) && new FileInfo(target).Length == entry.Length)) continue;
                            entry.ExtractToFile(target, overwrite: true);
                        }
                    }
                    File.WriteAllText(stampPath, stamp);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_MEDIA_UNREADABLE: failed to unpack media of {set.ArchivePath}: {ex.Message}");
                return;
            }

            set.AudioFilePath = OnDisk(set.AudioEntryName) is { } audio && File.Exists(audio) ? audio : null;
            set.BackgroundFilePath = OnDisk(set.BackgroundEntryName) is { } background && File.Exists(background) ? background : null;
            foreach (var diff in set.Difficulties)
            {
                diff.BackgroundFilePath = OnDisk(diff.BackgroundEntryName) is { } path && File.Exists(path) ? path : set.BackgroundFilePath;
            }
        }

        private static Dictionary<string, ZipArchiveEntry> ArchiveEntries(ZipArchive zip)
        {
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length > 0) entries.TryAdd(entry.FullName, entry);
            }
            return entries;
        }

        /// <summary>An entry named by a chart: exactly, or by file name when the chart drops a folder prefix.</summary>
        private static ZipArchiveEntry? FindEntry(Dictionary<string, ZipArchiveEntry> entries, string? name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (entries.TryGetValue(name, out var exact)) return exact;
            string fileName = Path.GetFileName(name);
            foreach (var entry in entries.Values)
            {
                if (entry.Name == fileName) return entry;
            }
            return null;
        }

        private static bool HasExtension(string name, params string[] extensions) =>
            extensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        private static T? Deserialize<T>(ZipArchiveEntry entry)
        {
            using var reader = new StreamReader(entry.Open());
            using var json = new JsonTextReader(reader);
            return JsonSerializer.CreateDefault().Deserialize<T>(json);
        }

        private static string SafeFolderName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim('.', ' ');
            return safe.Length == 0 ? "set" : safe;
        }

        /// <summary>
        /// Difficulty files in the order meta.json lists them; every *.rtm.json (by name) when it lists
        /// none that exist.
        /// </summary>
        private static IEnumerable<string> DifficultyFiles(string directoryPath, BeatmapMeta meta)
        {
            var listed = meta.Difficulties
                .Select(d => ResolveInside(directoryPath, d.Filename))
                .OfType<string>()
                .Where(File.Exists)
                .Distinct()
                .ToList();

            if (listed.Count > 0) return listed;
            return Directory.GetFiles(directoryPath, "*.rtm.json").OrderBy(p => p, StringComparer.Ordinal);
        }

        private static string? FirstExistingFile(string directoryPath, IEnumerable<string?> fileNames)
        {
            foreach (var name in fileNames)
            {
                string? path = ResolveInside(directoryPath, name);
                if (path != null && File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>
        /// The full path of a file named by a chart, or null when the name is empty or points outside the
        /// set's folder (charts come from a public catalogue, so their file names are untrusted).
        /// </summary>
        private static string? ResolveInside(string directoryPath, string? fileName)
        {
            if (string.IsNullOrEmpty(fileName) || fileName.Contains('\0')) return null;
            string root = Path.GetFullPath(directoryPath);
            string path = Path.GetFullPath(Path.Combine(root, fileName));
            string rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            return path.StartsWith(rootWithSeparator, StringComparison.Ordinal) ? path : null;
        }

        private static string? FirstFileMatching(string directoryPath, IEnumerable<string> patterns)
        {
            foreach (var pattern in patterns)
            {
                var found = Directory.GetFiles(directoryPath, pattern);
                if (found.Length > 0)
                {
                    Array.Sort(found, StringComparer.Ordinal);
                    return found[0];
                }
            }
            return null;
        }
    }
}
