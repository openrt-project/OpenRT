using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenRT.Beatmaps;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Imports mode-3 vertical-scrolling <c>.osu</c> chart files, folders of <c>.osu</c> charts, and
    /// <c>.osz</c> zip archives into OpenRT's canonical <see cref="OrtmMap"/> model and <c>.ortm</c> packages.
    /// Non-mode-3 charts are skipped cleanly.
    /// </summary>
    public sealed class ManiaChartImporter : IChartImporter
    {
        public const string ChartExtension = ".osu";
        public const string ArchiveExtension = ".osz";

        private static readonly string[] Extensions = { ChartExtension, ArchiveExtension };

        public string FormatId => "mania";

        public IReadOnlyCollection<string> SupportedExtensions => Extensions;

        public bool CanImportFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            string ext = Path.GetExtension(filePath);
            return string.Equals(ext, ChartExtension, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ArchiveExtension, StringComparison.OrdinalIgnoreCase);
        }

        public bool CanImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return false;
            return Directory.EnumerateFiles(directoryPath)
                .Any(f => string.Equals(Path.GetExtension(f), ChartExtension, StringComparison.OrdinalIgnoreCase));
        }

        public ChartImportResult ImportFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart file '{filePath}' does not exist.", FormatId);

            string ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                return ImportOszArchive(filePath, PackageArchive.MaxUnpackedBytes);
            if (string.Equals(ext, ChartExtension, StringComparison.OrdinalIgnoreCase))
                return ImportOsuFiles(new[] { Path.GetFullPath(filePath) }, Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? "");

            return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"Unsupported file extension '{ext}'.", FormatId);
        }

        public ChartImportResult ImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart directory '{directoryPath}' does not exist.", FormatId);

            string fullDir = Path.GetFullPath(directoryPath);
            var files = Directory.EnumerateFiles(fullDir)
                .Where(f => string.Equals(Path.GetExtension(f), ChartExtension, StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => Path.GetFileName(f), StringComparer.Ordinal)
                .ToList();

            if (files.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .osu charts found in '{fullDir}'.", FormatId);

            return ImportOsuFiles(files, fullDir);
        }

        public ChartImportResult ConvertToOrtm(string sourcePath, string outputOrtmPath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", "Source path cannot be empty.", FormatId);

            if (File.Exists(sourcePath) && string.Equals(Path.GetExtension(sourcePath), ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                return ConvertOszToOrtm(sourcePath, outputOrtmPath, PackageArchive.MaxUnpackedBytes);

            ChartImportResult imported = Directory.Exists(sourcePath)
                ? ImportDirectory(sourcePath)
                : ImportFile(sourcePath);

            return ChartImportUtilities.WriteDiskImportToOrtm(imported, outputOrtmPath, FormatId);
        }

        /// <summary>
        /// Imports a <c>.osz</c> archive while enforcing zip path-traversal, duplicate-entry, and cumulative
        /// unpacked-size bounds (up to <see cref="PackageArchive.MaxUnpackedBytes"/>).
        /// </summary>
        public ChartImportResult ImportOszArchive(string oszPath, long maxUnpackedBytes = PackageArchive.MaxUnpackedBytes)
        {
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > PackageArchive.MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_IMPORT_SIZE_EXCEEDED: limit must be 1 to {PackageArchive.MaxUnpackedBytes} bytes.");
            var warnings = new List<OrtmDiagnostic>();
            try
            {
                using var zip = ZipFile.OpenRead(oszPath);
                var validated = ValidateZipEntries(zip, maxUnpackedBytes);
                var osuEntries = validated
                    .Where(e => !e.IsDirectory && e.NormalizedName.EndsWith(ChartExtension, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.NormalizedName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.NormalizedName, StringComparer.Ordinal)
                    .ToList();

                if (osuEntries.Count == 0)
                    return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"Archive '{Path.GetFileName(oszPath)}' contains no .osu files.", FormatId, warnings);

                var parsedCharts = new List<ParsedOsuChart>();
                foreach (var entryInfo in osuEntries)
                {
                    string text = ReadEntryText(entryInfo.Entry, maxUnpackedBytes);
                    var parsed = ParseOsuText(text, Path.GetFileNameWithoutExtension(entryInfo.NormalizedName), warnings);
                    if (parsed != null)
                        parsedCharts.Add(parsed);
                }

                if (parsedCharts.Count == 0)
                    return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"Archive '{Path.GetFileName(oszPath)}' contains no mode-3 charts.", FormatId, warnings);

                var entryLookup = BuildZipEntryLookup(validated);
                var (map, assetMap) = BuildMapFromParsedCharts(
                    parsedCharts,
                    Path.GetFileNameWithoutExtension(oszPath),
                    resolveAsset: name => ResolveZipAsset(entryLookup, name),
                    findFallbackAudio: () => FindFirstZipAsset(validated, ChartImportUtilities.AudioExtensions),
                    findFallbackBg: () => FindFirstZipAsset(validated, ChartImportUtilities.ImageExtensions));

                return new ChartImportResult(map, assetMap, warnings, Array.Empty<OrtmDiagnostic>(), FormatId);
            }
            catch (InvalidDataException ex)
            {
                string code = ExtractErrorCode(ex.Message, "ERR_IMPORT_ARCHIVE_INVALID");
                return ChartImportResult.Failure(code, ex.Message, FormatId, warnings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_ARCHIVE_INVALID", $"Failed to read .osz archive: {ex.Message}", FormatId, warnings);
            }
        }

        /// <summary>
        /// Converts a <c>.osz</c> archive directly to an <c>.ortm</c> package via <see cref="OrtmPackage.Write"/>
        /// while enforcing zip path-traversal, duplicate-entry, and unpacked-size bounds.
        /// </summary>
        public ChartImportResult ConvertOszToOrtm(string oszPath, string outputOrtmPath, long maxUnpackedBytes = PackageArchive.MaxUnpackedBytes)
        {
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > PackageArchive.MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_IMPORT_SIZE_EXCEEDED: limit must be 1 to {PackageArchive.MaxUnpackedBytes} bytes.");
            var warnings = new List<OrtmDiagnostic>();
            try
            {
                using var zip = ZipFile.OpenRead(oszPath);
                var validated = ValidateZipEntries(zip, maxUnpackedBytes);
                var osuEntries = validated
                    .Where(e => !e.IsDirectory && e.NormalizedName.EndsWith(ChartExtension, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.NormalizedName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.NormalizedName, StringComparer.Ordinal)
                    .ToList();

                if (osuEntries.Count == 0)
                    return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"Archive '{Path.GetFileName(oszPath)}' contains no .osu files.", FormatId, warnings);

                var parsedCharts = new List<ParsedOsuChart>();
                foreach (var entryInfo in osuEntries)
                {
                    string text = ReadEntryText(entryInfo.Entry, maxUnpackedBytes);
                    var parsed = ParseOsuText(text, Path.GetFileNameWithoutExtension(entryInfo.NormalizedName), warnings);
                    if (parsed != null)
                        parsedCharts.Add(parsed);
                }

                if (parsedCharts.Count == 0)
                    return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"Archive '{Path.GetFileName(oszPath)}' contains no mode-3 charts.", FormatId, warnings);

                var entryLookup = BuildZipEntryLookup(validated);
                var (map, assetMap) = BuildMapFromParsedCharts(
                    parsedCharts,
                    Path.GetFileNameWithoutExtension(oszPath),
                    resolveAsset: name => ResolveZipAsset(entryLookup, name),
                    findFallbackAudio: () => FindFirstZipAsset(validated, ChartImportUtilities.AudioExtensions),
                    findFallbackBg: () => FindFirstZipAsset(validated, ChartImportUtilities.ImageExtensions));

                if (!assetMap.TryGetValue(map.Audio, out string? audioZipName) || !entryLookup.TryGetValue(audioZipName, out var audioEntry))
                    return ChartImportResult.Failure("ERR_IMPORT_AUDIO_MISSING", $"Referenced audio entry '{map.Audio}' was not found in .osz archive.", FormatId, warnings);

                using var assets = PackageArchive.Create();
                AddZipAsset(assets, map.Audio, audioEntry.Entry, maxUnpackedBytes);

                foreach (string bg in map.Backgrounds)
                {
                    if (assetMap.TryGetValue(bg, out string? bgZipName) && entryLookup.TryGetValue(bgZipName, out var bgEntry) && !assets.Contains(bg))
                        AddZipAsset(assets, bg, bgEntry.Entry, maxUnpackedBytes);
                }

                foreach (var chart in map.Charts)
                {
                    if (!string.IsNullOrEmpty(chart.Background)
                        && !assets.Contains(chart.Background)
                        && assetMap.TryGetValue(chart.Background, out string? chartBgZipName)
                        && entryLookup.TryGetValue(chartBgZipName, out var chartBgEntry))
                    {
                        AddZipAsset(assets, chart.Background, chartBgEntry.Entry, maxUnpackedBytes);
                    }
                }

                OrtmPackage.Write(outputOrtmPath, map, assets);
                return new ChartImportResult(map, assetMap, warnings, Array.Empty<OrtmDiagnostic>(), FormatId);
            }
            catch (InvalidDataException ex)
            {
                string code = ExtractErrorCode(ex.Message, "ERR_IMPORT_ARCHIVE_INVALID");
                return ChartImportResult.Failure(code, ex.Message, FormatId, warnings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_WRITE_FAILED", $"Failed to convert .osz archive: {ex.Message}", FormatId, warnings);
            }
        }

        private ChartImportResult ImportOsuFiles(IReadOnlyList<string> osuFiles, string baseDirectory)
        {
            var warnings = new List<OrtmDiagnostic>();
            var parsedCharts = new List<ParsedOsuChart>();

            foreach (string file in osuFiles)
            {
                try
                {
                    string text = File.ReadAllText(file, Encoding.UTF8);
                    var parsed = ParseOsuText(text, Path.GetFileNameWithoutExtension(file), warnings);
                    if (parsed != null)
                        parsedCharts.Add(parsed);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
                {
                    warnings.Add(new OrtmDiagnostic("ERR_IMPORT_FILE_UNREADABLE", $"Skipped unreadable chart '{Path.GetFileName(file)}': {ex.Message}"));
                }
            }

            if (parsedCharts.Count == 0)
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", "No mode-3 charts found.", FormatId, warnings);

            string fallbackTitle = Path.GetFileName(baseDirectory);
            if (string.IsNullOrWhiteSpace(fallbackTitle))
                fallbackTitle = Path.GetFileNameWithoutExtension(osuFiles[0]);

            try
            {
                var (map, assetMap) = BuildMapFromParsedCharts(
                    parsedCharts,
                    fallbackTitle,
                    resolveAsset: name => ChartImportUtilities.ResolveSafeDiskPath(baseDirectory, name),
                    findFallbackAudio: () => ChartImportUtilities.FindFirstFileWithExtensions(baseDirectory, ChartImportUtilities.AudioExtensions),
                    findFallbackBg: () => ChartImportUtilities.FindFirstFileWithExtensions(baseDirectory, ChartImportUtilities.ImageExtensions));

                return new ChartImportResult(map, assetMap, warnings, Array.Empty<OrtmDiagnostic>(), FormatId);
            }
            catch (Exception ex) when (ex is InvalidDataException or OverflowException)
            {
                string code = ExtractErrorCode(ex.Message, "ERR_IMPORT_CHART_INVALID");
                return ChartImportResult.Failure(code, ex.Message, FormatId, warnings);
            }
        }

        private readonly record struct ValidatedZipEntry(ZipArchiveEntry Entry, string NormalizedName, bool IsDirectory);

        private static List<ValidatedZipEntry> ValidateZipEntries(ZipArchive zip, long maxUnpackedBytes)
        {
            var result = new List<ValidatedZipEntry>(zip.Entries.Count);
            var seenExact = new HashSet<string>(StringComparer.Ordinal);
            var seenFolded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long declaredTotal = 0;
            long actualTotal = 0;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);

            try
            {
                foreach (var entry in zip.Entries)
                {
                    string rawName = entry.FullName;
                    ValidateZipEntryName(rawName, out string normalized, out bool isDirectory);

                    if (!seenExact.Add(rawName) || !seenFolded.Add(normalized))
                        throw new InvalidDataException($"ERR_IMPORT_DUPLICATE_ENTRY: duplicate archive entry '{rawName}'.");

                    if (entry.IsEncrypted)
                        throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: archive entry '{rawName}' is encrypted.");

                    if (entry.Length < 0 || entry.Length > maxUnpackedBytes || declaredTotal > maxUnpackedBytes - entry.Length)
                        throw new InvalidDataException($"ERR_IMPORT_SIZE_EXCEEDED: archive unpacks to more than {maxUnpackedBytes} bytes.");
                    declaredTotal += entry.Length;

                    using (var stream = entry.Open())
                    {
                        int read;
                        long entryActual = 0;
                        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            entryActual += read;
                            actualTotal += read;
                            if (actualTotal > maxUnpackedBytes)
                                throw new InvalidDataException($"ERR_IMPORT_SIZE_EXCEEDED: archive unpacked size exceeds {maxUnpackedBytes} bytes.");
                            if (isDirectory)
                                throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: directory entry '{rawName}' cannot contain data.");
                        }
                    }

                    result.Add(new ValidatedZipEntry(entry, normalized, isDirectory));
                }

                return result;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private static void ValidateZipEntryName(string rawName, out string normalized, out bool isDirectory)
        {
            if (string.IsNullOrEmpty(rawName))
                throw new InvalidDataException("ERR_IMPORT_PATH_TRAVERSAL: archive entry name cannot be empty.");
            if (rawName.IndexOf('\0') >= 0)
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{rawName}' contains a null byte.");
            if (rawName[0] == '/' || rawName[0] == '\\')
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{rawName}' uses an absolute path.");
            if (rawName.IndexOf('\\') >= 0)
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{rawName}' contains a backslash.");
            if (rawName.Length >= 2 && char.IsLetter(rawName[0]) && rawName[1] == ':')
                throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{rawName}' uses a drive-qualified path.");
            if (Encoding.UTF8.GetByteCount(rawName) > PackageArchive.MaxEntryNameBytes)
                throw new InvalidDataException($"ERR_IMPORT_ARCHIVE_INVALID: archive entry '{rawName}' exceeds {PackageArchive.MaxEntryNameBytes} UTF-8 bytes.");

            isDirectory = rawName.EndsWith('/');
            string trimmed = isDirectory ? rawName[..^1] : rawName;
            if (trimmed.Length == 0)
                throw new InvalidDataException("ERR_IMPORT_PATH_TRAVERSAL: archive entry cannot be root '/'.");

            string[] segments = trimmed.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (seg.Length == 0 || seg == "." || seg == "..")
                    throw new InvalidDataException($"ERR_IMPORT_PATH_TRAVERSAL: archive entry '{rawName}' contains an invalid path segment.");
            }

            normalized = rawName;
        }

        private static string ReadEntryText(ZipArchiveEntry entry, long maxBytes)
        {
            using var ms = new MemoryStream();
            using var stream = entry.Open();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long total = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        throw new InvalidDataException($"ERR_IMPORT_SIZE_EXCEEDED: entry '{entry.FullName}' exceeds {maxBytes} bytes.");
                    ms.Write(buffer, 0, read);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            ms.Position = 0;
            using var reader = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        private static void AddZipAsset(PackageArchive assets, string entryName, ZipArchiveEntry sourceEntry, long maxBytes)
        {
            using var ms = new MemoryStream();
            using var stream = sourceEntry.Open();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
            try
            {
                long total = 0;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > maxBytes)
                        throw new InvalidDataException($"ERR_IMPORT_SIZE_EXCEEDED: entry '{sourceEntry.FullName}' exceeds {maxBytes} bytes.");
                    ms.Write(buffer, 0, read);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            assets.SetEntry(entryName, ms.ToArray(), CompressionLevel.NoCompression);
        }

        private static Dictionary<string, ValidatedZipEntry> BuildZipEntryLookup(List<ValidatedZipEntry> entries)
        {
            var dict = new Dictionary<string, ValidatedZipEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
            {
                if (!e.IsDirectory)
                    dict[e.NormalizedName] = e;
            }
            return dict;
        }

        private static string? ResolveZipAsset(Dictionary<string, ValidatedZipEntry> lookup, string? requested)
        {
            string? safe = ChartImportUtilities.SanitizeRelativeEntryName(requested);
            if (safe == null) return null;
            if (lookup.TryGetValue(safe, out var exact))
                return exact.NormalizedName;
            string fileName = Path.GetFileName(safe);
            foreach (var kv in lookup)
            {
                if (string.Equals(Path.GetFileName(kv.Key), fileName, StringComparison.OrdinalIgnoreCase))
                    return kv.Value.NormalizedName;
            }
            return null;
        }

        private static string? FindFirstZipAsset(List<ValidatedZipEntry> entries, string[] extensions)
        {
            return entries
                .Where(e => !e.IsDirectory && extensions.Any(ext => e.NormalizedName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(e => e.NormalizedName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.NormalizedName, StringComparer.Ordinal)
                .Select(e => e.NormalizedName)
                .FirstOrDefault();
        }

        private static string ExtractErrorCode(string message, string fallback)
        {
            int colon = message.IndexOf(':');
            if (colon > 4 && message.StartsWith("ERR_", StringComparison.Ordinal))
                return message[..colon];
            return fallback;
        }

        private static (OrtmMap Map, Dictionary<string, string> AssetPaths) BuildMapFromParsedCharts(
            List<ParsedOsuChart> parsedCharts,
            string fallbackTitle,
            Func<string?, string?> resolveAsset,
            Func<string?> findFallbackAudio,
            Func<string?> findFallbackBg)
        {
            var primary = parsedCharts[0];
            var assetPaths = new Dictionary<string, string>(StringComparer.Ordinal);

            string? resolvedAudio = resolveAsset(primary.AudioFilename);
            if (resolvedAudio == null)
            {
                foreach (var c in parsedCharts)
                {
                    resolvedAudio = resolveAsset(c.AudioFilename);
                    if (resolvedAudio != null) break;
                }
            }
            resolvedAudio ??= findFallbackAudio();

            string audioEntryName = ChartImportUtilities.SanitizeRelativeEntryName(primary.AudioFilename)
                ?? (resolvedAudio != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(resolvedAudio)) : null)
                ?? "audio.mp3";
            if (resolvedAudio != null)
                assetPaths[audioEntryName] = resolvedAudio;

            var map = new OrtmMap
            {
                Title = !string.IsNullOrWhiteSpace(primary.TitleUnicode) ? primary.TitleUnicode : (!string.IsNullOrWhiteSpace(primary.Title) ? primary.Title : fallbackTitle),
                TitleRomanized = !string.IsNullOrWhiteSpace(primary.TitleUnicode) && !string.IsNullOrWhiteSpace(primary.Title) && !string.Equals(primary.TitleUnicode, primary.Title, StringComparison.Ordinal) ? primary.Title : null,
                Artist = !string.IsNullOrWhiteSpace(primary.ArtistUnicode) ? primary.ArtistUnicode : (!string.IsNullOrWhiteSpace(primary.Artist) ? primary.Artist : "Unknown Artist"),
                ArtistRomanized = !string.IsNullOrWhiteSpace(primary.ArtistUnicode) && !string.IsNullOrWhiteSpace(primary.Artist) && !string.Equals(primary.ArtistUnicode, primary.Artist, StringComparison.Ordinal) ? primary.Artist : null,
                Mapper = !string.IsNullOrWhiteSpace(primary.Creator) ? primary.Creator : "Unknown Mapper",
                Source = string.IsNullOrWhiteSpace(primary.Source) ? null : primary.Source,
                Tags = primary.Tags,
                OnlineId = primary.BeatmapSetId,
                Audio = audioEntryName,
                PreviewTimeTicks = primary.PreviewTimeTicks
            };

            var perChartTimings = new List<List<OrtmTimingPoint>>(parsedCharts.Count);
            var addedBackgrounds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var parsed in parsedCharts)
            {
                string? chartBgEntry = null;
                if (!string.IsNullOrWhiteSpace(parsed.BackgroundFilename))
                {
                    string? safeBg = ChartImportUtilities.SanitizeRelativeEntryName(parsed.BackgroundFilename);
                    string? resolvedBg = resolveAsset(parsed.BackgroundFilename);
                    if (safeBg != null)
                    {
                        chartBgEntry = safeBg;
                        if (resolvedBg != null)
                            assetPaths[safeBg] = resolvedBg;
                        if (addedBackgrounds.Add(safeBg))
                            map.Backgrounds.Add(safeBg);
                    }
                }

                var chart = new OrtmChart
                {
                    Name = parsed.Version,
                    OnlineId = parsed.BeatmapId,
                    Background = chartBgEntry,
                    OverallDifficulty = parsed.OverallDifficulty,
                    Mode = GameMode.Vsrg,
                    KeyCount = parsed.KeyCount,
                    ScratchMask = 0UL,
                    Notes = parsed.Notes,
                    ScrollVelocities = parsed.ScrollVelocities
                };

                map.Charts.Add(chart);
                perChartTimings.Add(parsed.TimingPoints);
            }

            if (map.Backgrounds.Count == 0)
            {
                string? fallbackBg = findFallbackBg();
                string? safeBg = fallbackBg != null ? ChartImportUtilities.SanitizeRelativeEntryName(Path.GetFileName(fallbackBg)) : null;
                if (fallbackBg != null && safeBg != null)
                {
                    map.Backgrounds.Add(safeBg);
                    assetPaths[safeBg] = fallbackBg;
                }
            }

            ChartImportUtilities.FinalizeMapIdentities(map, perChartTimings);
            return (map, assetPaths);
        }

        private sealed class ParsedOsuChart
        {
            public string AudioFilename { get; set; } = "";
            public long? PreviewTimeTicks { get; set; }
            public string Title { get; set; } = "";
            public string TitleUnicode { get; set; } = "";
            public string Artist { get; set; } = "";
            public string ArtistUnicode { get; set; } = "";
            public string Creator { get; set; } = "";
            public string Version { get; set; } = "Normal";
            public string Source { get; set; } = "";
            public List<string> Tags { get; set; } = new();
            public string? BeatmapSetId { get; set; }
            public string? BeatmapId { get; set; }
            public int KeyCount { get; set; } = 4;
            public double OverallDifficulty { get; set; } = 5.0;
            public string? BackgroundFilename { get; set; }
            public List<OrtmTimingPoint> TimingPoints { get; set; } = new();
            public List<OrtmScrollVelocity> ScrollVelocities { get; set; } = new();
            public List<OrtmNote> Notes { get; set; } = new();
        }

        private static ParsedOsuChart? ParseOsuText(string content, string fallbackVersion, List<OrtmDiagnostic> warnings)
        {
            var chart = new ParsedOsuChart { Version = string.IsNullOrWhiteSpace(fallbackVersion) ? "Normal" : fallbackVersion };
            int mode = 0;
            double circleSize = 4.0;
            bool hasCircleSize = false;
            string section = "";
            var rawHitObjects = new List<string>();

            using var reader = new StringReader(content);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                    continue;

                if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
                {
                    section = trimmed[1..^1].Trim();
                    continue;
                }

                switch (section)
                {
                    case "General":
                        if (TrySplitKeyValue(trimmed, out string gk, out string gv))
                        {
                            if (gk.Equals("AudioFilename", StringComparison.OrdinalIgnoreCase))
                                chart.AudioFilename = gv;
                            else if (gk.Equals("PreviewTime", StringComparison.OrdinalIgnoreCase)
                                && double.TryParse(gv, NumberStyles.Float, CultureInfo.InvariantCulture, out double previewMs)
                                && double.IsFinite(previewMs) && previewMs > 0)
                                chart.PreviewTimeTicks = ChartTime.FromMilliseconds(previewMs).Ticks;
                            else if (gk.Equals("Mode", StringComparison.OrdinalIgnoreCase)
                                && int.TryParse(gv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMode))
                                mode = parsedMode;
                        }
                        break;

                    case "Metadata":
                        if (TrySplitKeyValue(trimmed, out string mk, out string mv))
                        {
                            if (mk.Equals("Title", StringComparison.OrdinalIgnoreCase)) chart.Title = mv;
                            else if (mk.Equals("TitleUnicode", StringComparison.OrdinalIgnoreCase)) chart.TitleUnicode = mv;
                            else if (mk.Equals("Artist", StringComparison.OrdinalIgnoreCase)) chart.Artist = mv;
                            else if (mk.Equals("ArtistUnicode", StringComparison.OrdinalIgnoreCase)) chart.ArtistUnicode = mv;
                            else if (mk.Equals("Creator", StringComparison.OrdinalIgnoreCase)) chart.Creator = mv;
                            else if (mk.Equals("Version", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mv)) chart.Version = mv;
                            else if (mk.Equals("Source", StringComparison.OrdinalIgnoreCase)) chart.Source = mv;
                            else if (mk.Equals("Tags", StringComparison.OrdinalIgnoreCase))
                                chart.Tags = mv.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
                            else if (mk.Equals("BeatmapSetID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mv) && mv != "-1" && mv != "0")
                                chart.BeatmapSetId = mv;
                            else if (mk.Equals("BeatmapID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mv) && mv != "0")
                                chart.BeatmapId = mv;
                        }
                        break;

                    case "Difficulty":
                        if (TrySplitKeyValue(trimmed, out string dk, out string dv))
                        {
                            if (dk.Equals("CircleSize", StringComparison.OrdinalIgnoreCase)
                                && double.TryParse(dv, NumberStyles.Float, CultureInfo.InvariantCulture, out double cs)
                                && double.IsFinite(cs))
                            {
                                circleSize = cs;
                                hasCircleSize = true;
                            }
                            else if (dk.Equals("OverallDifficulty", StringComparison.OrdinalIgnoreCase)
                                && double.TryParse(dv, NumberStyles.Float, CultureInfo.InvariantCulture, out double od)
                                && double.IsFinite(od))
                            {
                                chart.OverallDifficulty = od;
                            }
                        }
                        break;

                    case "Events":
                        if (chart.BackgroundFilename == null)
                            chart.BackgroundFilename = TryParseEventBackground(trimmed);
                        break;

                    case "TimingPoints":
                        ParseTimingPointLine(trimmed, chart.TimingPoints, chart.ScrollVelocities);
                        break;

                    case "HitObjects":
                        rawHitObjects.Add(trimmed);
                        break;
                }
            }

            if (mode != 3)
            {
                warnings.Add(new OrtmDiagnostic("ERR_IMPORT_MODE_UNSUPPORTED", $"Skipped chart '{chart.Version}' with unsupported mode {mode} (only mode 3 is supported).", chart.Version));
                return null;
            }

            int keyCount = hasCircleSize ? (int)Math.Round(circleSize, MidpointRounding.AwayFromZero) : 4;
            if (!FormatKeys.IsValidVsrgKeyCount(keyCount))
            {
                warnings.Add(new OrtmDiagnostic("ERR_IMPORT_KEYCOUNT_UNSUPPORTED", $"Skipped chart '{chart.Version}' with unsupported key count {keyCount}.", chart.Version));
                return null;
            }
            chart.KeyCount = keyCount;

            for (int i = 0; i < rawHitObjects.Count; i++)
                ParseHitObjectLine(rawHitObjects[i], keyCount, chart.Notes);

            if (chart.TimingPoints.Count == 0)
                chart.TimingPoints.Add(new OrtmTimingPoint { TimeTicks = 0L, Bpm = 120.0 });
            else
                chart.TimingPoints = chart.TimingPoints.OrderBy(tp => tp.TimeTicks).ToList();

            if (chart.ScrollVelocities.Count > 1)
                chart.ScrollVelocities = chart.ScrollVelocities.OrderBy(sv => sv.TimeTicks).ToList();

            if (chart.Notes.Count > 1)
                chart.Notes = chart.Notes.OrderBy(n => n.StartTicks).ToList();

            return chart;
        }

        private static bool TrySplitKeyValue(string line, out string key, out string value)
        {
            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                key = "";
                value = "";
                return false;
            }
            key = line[..colon].Trim();
            value = line[(colon + 1)..].Trim();
            return key.Length > 0;
        }

        private static string? TryParseEventBackground(string line)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 3) return null;
            string typeToken = parts[0].Trim();
            if (!string.Equals(typeToken, "0", StringComparison.Ordinal)
                && !string.Equals(typeToken, "Background", StringComparison.OrdinalIgnoreCase))
                return null;

            string rawName = parts[2].Trim().Trim('"');
            return ChartImportUtilities.SanitizeRelativeEntryName(rawName);
        }

        private static void ParseTimingPointLine(string line, List<OrtmTimingPoint> timingPoints, List<OrtmScrollVelocity> scrollVelocities)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 2) return;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs) || !double.IsFinite(timeMs))
                return;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLength) || !double.IsFinite(beatLength))
                return;

            long ticks = ChartTime.FromMilliseconds(timeMs).Ticks;
            int meter = 4;
            if (parts.Length >= 3 && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMeter) && parsedMeter >= 1)
                meter = parsedMeter;

            bool uninherited = parts.Length >= 7
                ? (int.TryParse(parts[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int u) ? u != 0 : beatLength > 0)
                : beatLength > 0;

            if (uninherited)
            {
                if (beatLength <= 0.0) return;
                double bpm = 60_000.0 / beatLength;
                if (!double.IsFinite(bpm) || bpm <= 0.0) return;
                timingPoints.Add(new OrtmTimingPoint { TimeTicks = ticks, Bpm = bpm, MeterNumerator = meter, MeterDenominator = 4 });
            }
            else if (beatLength < 0.0)
            {
                double multiplier = Math.Clamp(-100.0 / beatLength, 0.01, 10.0);
                scrollVelocities.Add(new OrtmScrollVelocity(ticks, multiplier));
            }
        }

        private static void ParseHitObjectLine(string line, int keyCount, List<OrtmNote> notes)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 4) return;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) || !double.IsFinite(x))
                return;
            if (!double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs) || !double.IsFinite(timeMs))
                return;
            if (!int.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int typeFlags))
                return;

            int column = Math.Clamp((int)Math.Floor(x * keyCount / 512.0), 0, keyCount - 1);
            long startTicks = ChartTime.FromMilliseconds(timeMs).Ticks;

            if ((typeFlags & 128) != 0 && parts.Length >= 6)
            {
                string extras = parts[5].Trim();
                int colon = extras.IndexOf(':');
                string endToken = colon >= 0 ? extras[..colon] : extras;
                if (double.TryParse(endToken, NumberStyles.Float, CultureInfo.InvariantCulture, out double endMs) && double.IsFinite(endMs))
                {
                    long endTicks = ChartTime.FromMilliseconds(endMs).Ticks;
                    long holdLength = endTicks - startTicks;
                    if (holdLength > 0)
                    {
                        notes.Add(new OrtmNote(startTicks, (byte)column, OrtmNoteKind.Hold, holdLength));
                        return;
                    }
                }
            }

            notes.Add(new OrtmNote(startTicks, (byte)column, OrtmNoteKind.Tap));
        }
    }
}
