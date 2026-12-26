using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Library;

namespace OpenRT.Formats.Importers
{
    /// <summary>
    /// Imports mode-3 vertical-scrolling <c>.osu</c> chart files, folders of <c>.osu</c> charts, and
    /// <c>.osz</c> zip archives into OpenRT's canonical <see cref="OrtmMap"/> model and <c>.ortm</c> packages.
    /// Non-mode-3 charts are skipped cleanly.
    ///
    /// A chart's own sounds are the files it names: a note's in its extras, and the <c>Sample</c> lines of its events.
    /// Sounds chosen by sample set and number, the chart's own numbered files included, are not read.
    /// </summary>
    public sealed class ManiaChartImporter : IChartImporter
    {
        public const string ChartExtension = ".osu";
        public const string ArchiveExtension = ".osz";

        private static readonly string[] Extensions = { ChartExtension, ArchiveExtension };

        // What a chart writes as its song when it has none.
        private const string NoAudioFilename = "virtual";

        private const int FullVolume = 100;

        // osu! looks a note's sample volume up this long after the note, so that a section starting on it applies.
        private const double SampleLeniencyMs = 5.0;

        private const string ChartTooLarge = "ERR_IMPORT_CHART_TOO_LARGE";

        private const string VersionMagic = "osu file format v";

        // osu! adds this to the times of a file older than this version, because the game of that time played them late.
        private const int EarlyVersionOffsetMs = 24;
        private const int FirstVersionOnTime = 5;

        // The version osu! takes for a file whose first line names none.
        private const int LatestVersion = 14;

        // The longest line of a chart that is read, in UTF-8: splitting a longer one would take many times its size, and no
        // text in it is then too long for a package. Real osu!mania charts stay under 8,000 bytes.
        internal const int MaxLineBytes = OrtmPackage.MaxTextBytes;

        /// <summary>
        /// The most notes, timing points, scroll speed changes and background sounds the charts of one song may hold
        /// together. A song can hold any number of charts, each within its own limits; the fullest real sets hold under
        /// 400,000.
        /// </summary>
        internal long MaxSongParts { get; init; } = 2_000_000;

        /// <summary>
        /// The most characters the chart files of one song may have together, those of charts left out included. It bounds
        /// what is read of a song, and with it whatever is held of its charts, which grows with their text. The largest real
        /// set has under 40 million and nearly every other one under 4 million.
        /// </summary>
        internal long MaxSongText { get; init; } = 128L * 1024 * 1024;

        /// <summary>
        /// The most steps that measuring the slider paths of all charts of one song may take together, those of charts left
        /// out included.
        /// </summary>
        internal long MaxSongSteps { get; init; } = 4 * ManiaSliderPath.MaxSteps;

        public string FormatId => "mania";

        public IReadOnlyCollection<string> SupportedExtensions => Extensions;

        public bool Reads(string fileName) =>
            string.Equals(Path.GetExtension(fileName), ChartExtension, StringComparison.OrdinalIgnoreCase);

        public bool CanImportFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            return Reads(filePath)
                || string.Equals(Path.GetExtension(filePath), ArchiveExtension, StringComparison.OrdinalIgnoreCase);
        }

        public bool CanImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return false;
            return Directory.EnumerateFiles(directoryPath).Any(Reads);
        }

        public ChartImportResult ImportFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart file '{filePath}' does not exist.", FormatId);

            string ext = Path.GetExtension(filePath);
            if (string.Equals(ext, ArchiveExtension, StringComparison.OrdinalIgnoreCase))
                return ImportOszArchive(filePath, PackageArchive.MaxUnpackedBytes);
            if (!string.Equals(ext, ChartExtension, StringComparison.OrdinalIgnoreCase))
                return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"Unsupported file extension '{ext}'.", FormatId);

            string fullPath = Path.GetFullPath(filePath);
            string baseDirectory = Path.GetDirectoryName(fullPath) ?? "";
            using var files = SongFiles.OpenFolder(baseDirectory);
            return ChartImportUtilities.OnDisk(Read(files, new[] { Path.GetFileName(fullPath) }, default), baseDirectory);
        }

        public ChartImportResult ImportDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", $"Chart directory '{directoryPath}' does not exist.", FormatId);

            string fullDir = Path.GetFullPath(directoryPath);
            using var files = SongFiles.OpenFolder(fullDir);
            if (!files.Names.Any(Reads))
                return ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", $"No .osu charts found in '{fullDir}'.", FormatId);

            return ChartImportUtilities.OnDisk(ReadSong(files), fullDir);
        }

        public ChartImportResult ReadSong(ISongFiles files, CancellationToken stop = default)
        {
            ArgumentNullException.ThrowIfNull(files);
            var charts = files.Names
                .Where(Reads)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(name => name, StringComparer.Ordinal)
                .ToList();
            return Read(files, charts, stop);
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
        /// Imports a <c>.osz</c> archive, refusing what <see cref="SongFiles.OpenArchive"/> refuses of one. Only the charts
        /// are unpacked.
        /// </summary>
        public ChartImportResult ImportOszArchive(string oszPath, long maxUnpackedBytes = PackageArchive.MaxUnpackedBytes)
        {
            CheckLimit(maxUnpackedBytes);
            try
            {
                using var files = SongFiles.OpenArchive(oszPath, maxUnpackedBytes: maxUnpackedBytes);
                return ReadSong(files);
            }
            catch (InvalidDataException ex)
            {
                return ChartImportResult.Failure(ExtractErrorCode(ex.Message, "ERR_IMPORT_ARCHIVE_INVALID"), ex.Message, FormatId);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_ARCHIVE_INVALID", $"Failed to read .osz archive: {ex.Message}", FormatId)
                    .Because(ImportFaultKind.Unreadable, ex.Message);
            }
        }

        /// <summary>
        /// Converts a <c>.osz</c> archive directly to an <c>.ortm</c> package via <see cref="OrtmPackage.Write"/>,
        /// refusing what <see cref="SongFiles.OpenArchive"/> refuses of one.
        /// </summary>
        public ChartImportResult ConvertOszToOrtm(string oszPath, string outputOrtmPath, long maxUnpackedBytes = PackageArchive.MaxUnpackedBytes)
        {
            CheckLimit(maxUnpackedBytes);
            IReadOnlyList<OrtmDiagnostic> warnings = Array.Empty<OrtmDiagnostic>();
            try
            {
                using var files = SongFiles.OpenArchive(oszPath, maxUnpackedBytes: maxUnpackedBytes);
                var imported = ReadSong(files);
                if (!imported.Succeeded || imported.Map == null)
                    return imported;
                var map = imported.Map;
                var assetMap = imported.AssetPaths;
                warnings = imported.Warnings;

                if (!assetMap.TryGetValue(map.Audio, out string? audioName) || files.Find(audioName) is not { } audio)
                    return ChartImportResult.Failure("ERR_IMPORT_AUDIO_MISSING", $"Referenced audio entry '{map.Audio}' was not found in .osz archive.", FormatId, warnings)
                        .Because(ImportFaultKind.AudioMissing, map.Audio);

                using var assets = PackageArchive.Create();
                AddAsset(assets, map.Audio, audio, maxUnpackedBytes);

                foreach (string bg in map.Backgrounds)
                {
                    if (assetMap.TryGetValue(bg, out string? bgName) && files.Find(bgName) is { } bgFile && !assets.Contains(bg))
                        AddAsset(assets, bg, bgFile, maxUnpackedBytes);
                }

                foreach (var chart in map.Charts)
                {
                    if (!string.IsNullOrEmpty(chart.Background)
                        && !assets.Contains(chart.Background)
                        && assetMap.TryGetValue(chart.Background, out string? chartBgName)
                        && files.Find(chartBgName) is { } chartBgFile)
                    {
                        AddAsset(assets, chart.Background, chartBgFile, maxUnpackedBytes);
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
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_WRITE_FAILED", $"Failed to convert .osz archive: {ex.Message}", FormatId, warnings)
                    .Because(ImportFaultKind.Unwritable, ex.Message);
            }
        }

        private static void CheckLimit(long maxUnpackedBytes)
        {
            if (maxUnpackedBytes <= 0 || maxUnpackedBytes > PackageArchive.MaxUnpackedBytes)
                throw new ArgumentOutOfRangeException(nameof(maxUnpackedBytes), maxUnpackedBytes, $"ERR_IMPORT_SIZE_EXCEEDED: limit must be 1 to {PackageArchive.MaxUnpackedBytes} bytes.");
        }

        // A chart of a song folder that cannot be read is left out. An archive is one download, so a broken chart in it
        // refuses the whole of it. A chart that is too large is left out of both.
        private ChartImportResult Read(ISongFiles files, IReadOnlyList<string> charts, CancellationToken stop)
        {
            string songName = files.Name;
            if (charts.Count == 0)
            {
                string nothing = files.IsPacked ? $"Archive '{songName}' contains no .osu files." : $"No .osu charts found in '{songName}'.";
                var empty = ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", nothing, FormatId);
                return files.IsPacked ? empty.Because(ImportFaultKind.NoCharts, songName) : empty;
            }

            var warnings = new List<OrtmDiagnostic>();
            var parsedCharts = new List<ParsedOsuChart>();
            long songText = 0, songParts = 0, songSteps = 0;
            try
            {
                foreach (string name in charts)
                {
                    stop.ThrowIfCancellationRequested();
                    try
                    {
                        var file = files.Find(name) ?? throw new FileNotFoundException($"'{name}' is not a file of the song.");
                        if (file.Length > ChartImportUtilities.MaxChartFileBytes)
                        {
                            warnings.Add(new OrtmDiagnostic(
                                ChartTooLarge, $"Skipped chart '{name}': it has more than {ChartImportUtilities.MaxChartFileBytes} bytes."));
                            continue;
                        }
                        string text = ChartImportUtilities.ReadChartText(file);
                        songText += text.Length;
                        var parsed = songText > MaxSongText
                            ? null
                            : ParseOsuText(text, Path.GetFileNameWithoutExtension(name), warnings, ref songSteps, FolderOf(name));
                        if (parsed != null)
                        {
                            parsedCharts.Add(parsed);
                            // A chart is held as it reads now and as an earlier build read it, and loading the song makes
                            // notes of both.
                            songParts += Math.Max(parsed.Notes.Count, parsed.Earlier.Notes.Count) + parsed.TimingPoints.Count
                                + Math.Max(parsed.ScrollVelocities.Count, parsed.Earlier.ScrollVelocities.Count)
                                + parsed.BackgroundSounds.Count;
                        }
                    }
                    catch (Exception ex) when (!files.IsPacked
                        && (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is OverflowException))
                    {
                        warnings.Add(new OrtmDiagnostic("ERR_IMPORT_FILE_UNREADABLE", $"Skipped unreadable chart '{name}': {ex.Message}"));
                    }

                    // Asked after every chart, so that the rest of a song too large to hold is not read.
                    if (songText > MaxSongText || songParts > MaxSongParts || songSteps > MaxSongSteps)
                    {
                        var tooLarge = ChartImportResult.Failure(
                            "ERR_IMPORT_SONG_TOO_LARGE", $"'{songName}' holds more text, notes, timing or longer slider paths than a song may.", FormatId, warnings);
                        return files.IsPacked ? tooLarge.Because(ImportFaultKind.TooLarge, songName) : tooLarge;
                    }
                }

                if (parsedCharts.Count == 0 && warnings.Any(warning => warning.Code == ChartTooLarge))
                {
                    var tooLarge = ChartImportResult.Failure(
                        ChartTooLarge, $"'{songName}' has no chart left beside those that are too large.", FormatId, warnings);
                    return files.IsPacked ? tooLarge.Because(ImportFaultKind.TooLarge, songName) : tooLarge;
                }

                if (parsedCharts.Count == 0)
                {
                    string message = files.IsPacked ? $"Archive '{songName}' contains no mode-3 charts." : "No mode-3 charts found.";
                    var none = ChartImportResult.Failure("ERR_IMPORT_NO_SUPPORTED_CHARTS", message, FormatId, warnings);
                    return files.IsPacked ? none.Because(ImportFaultKind.NoPlayableCharts, songName) : none;
                }

                string fallbackTitle = files.IsPacked ? Path.GetFileNameWithoutExtension(files.Name) : files.Name;
                if (string.IsNullOrWhiteSpace(fallbackTitle))
                    fallbackTitle = Path.GetFileNameWithoutExtension(charts[0]);

                var (map, assetMap, earlierHashes, earlierCharts) = BuildMapFromParsedCharts(
                    parsedCharts,
                    fallbackTitle,
                    resolveAsset: name => ResolveAsset(files, name),
                    findFallbackAudio: () => files.FirstWithExtensions(ChartImportUtilities.AudioExtensions),
                    findFallbackBg: () => files.FirstWithExtensions(ChartImportUtilities.ImageExtensions));

                return new ChartImportResult(map, assetMap, warnings, Array.Empty<OrtmDiagnostic>(), FormatId)
                {
                    EarlierChartHashes = earlierHashes,
                    EarlierCharts = earlierCharts
                };
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is OverflowException)
            {
                string code = ExtractErrorCode(ex.Message, files.IsPacked ? "ERR_IMPORT_ARCHIVE_INVALID" : "ERR_IMPORT_CHART_INVALID");
                return ChartImportResult.Failure(code, ex.Message, FormatId, warnings);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                var unread = ChartImportResult.Failure("ERR_IMPORT_ARCHIVE_INVALID", $"Failed to read .osz archive: {ex.Message}", FormatId, warnings);
                return files.IsPacked ? unread.Because(ImportFaultKind.Unreadable, ex.Message) : unread;
            }
        }

        private static string? ResolveAsset(ISongFiles files, string? requested)
        {
            string? safe = ChartImportUtilities.SanitizeRelativeEntryName(requested);
            return safe == null ? null : (files.Find(safe) ?? files.FindByFileName(safe))?.Name;
        }

        // The folder of an archive entry, with its closing slash, or empty at the top. A chart names its files from its own
        // folder: osu! takes only the charts at the top of a song and reads their files from there, so this is that place
        // for every chart it loads, and the right one for a song zipped together with its folder.
        private static string FolderOf(string entryName) => entryName[..(entryName.LastIndexOf('/') + 1)];

        private static void AddAsset(PackageArchive assets, string entryName, SongFile source, long maxBytes) =>
            assets.SetEntry(entryName, source.ReadAll(maxBytes), CompressionLevel.NoCompression);

        private static string ExtractErrorCode(string message, string fallback)
        {
            int colon = message.IndexOf(':');
            if (colon > 4 && message.StartsWith("ERR_", StringComparison.Ordinal))
                return message[..colon];
            return fallback;
        }

        private static (OrtmMap Map, Dictionary<string, string> AssetPaths, string?[] EarlierHashes, OrtmChart?[] EarlierCharts)
            BuildMapFromParsedCharts(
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
                Tags = primary.Tags.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList(),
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
                    LayoutScratchMask = parsed.SpecialStyleScratches,
                    Notes = parsed.Notes,
                    ScrollVelocities = parsed.ScrollVelocities
                };
                chart.Sounds = parsed.Sounds;
                chart.BackgroundSounds = parsed.BackgroundSounds;
                // With no song file found, any other file would be one of the chart's sounds or another chart's song. A
                // chart without sounds that names a file still takes what is there.
                chart.PlaysNoMusic = resolveAsset(parsed.AudioFilename) == null
                    && (parsed.Sounds.Count > 0 || parsed.AudioFilename.Equals(NoAudioFilename, StringComparison.OrdinalIgnoreCase));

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
            var (earlierHashes, earlierCharts) = EarlierIdentities(map, parsedCharts);
            return (map, assetPaths, earlierHashes, earlierCharts);
        }

        // The identities the charts of this map have when read as EarlierReading says, for the plays saved under them, and
        // the charts read that way where their notes differ, which is what such a play is judged and watched on. Both are
        // empty when the map reads the same either way.
        private static (string?[] Hashes, OrtmChart?[] Charts) EarlierIdentities(OrtmMap map, List<ParsedOsuChart> parsedCharts)
        {
            bool anyDiffers = parsedCharts.Any(now => !SamePlayedNotes(now.Notes, now.Earlier.Notes)
                || !ChartImportUtilities.TimingPointsEqual(now.TimingPoints, now.Earlier.TimingPoints)
                || !now.ScrollVelocities.SequenceEqual(now.Earlier.ScrollVelocities));
            if (!anyDiffers)
                return (Array.Empty<string?>(), Array.Empty<OrtmChart?>());

            // One chart with other times can change the identity of every chart, because the first one's timing is the map's.
            var earlierMap = new OrtmMap();
            for (int i = 0; i < parsedCharts.Count; i++)
            {
                var chart = map.Charts[i];
                earlierMap.Charts.Add(new OrtmChart
                {
                    Name = chart.Name,
                    OnlineId = chart.OnlineId,
                    Background = chart.Background,
                    OverallDifficulty = chart.OverallDifficulty,
                    Mode = chart.Mode,
                    KeyCount = chart.KeyCount,
                    ScratchMask = chart.ScratchMask,
                    LayoutScratchMask = chart.LayoutScratchMask,
                    Notes = parsedCharts[i].Earlier.Notes,
                    ScrollVelocities = parsedCharts[i].Earlier.ScrollVelocities
                });
            }
            ChartImportUtilities.FinalizeMapIdentities(earlierMap, parsedCharts.Select(parsed => parsed.Earlier.TimingPoints).ToList());

            var hashes = new string?[parsedCharts.Count];
            var charts = new OrtmChart?[parsedCharts.Count];
            for (int i = 0; i < parsedCharts.Count; i++)
            {
                var (chart, was, parsed) = (map.Charts[i], earlierMap.Charts[i], parsedCharts[i]);
                hashes[i] = string.Equals(was.ChartHash, chart.ChartHash, StringComparison.Ordinal) ? null : was.ChartHash;
                if (SamePlayedNotes(parsed.Notes, parsed.Earlier.Notes)) continue;

                // Set after the identity, as for the map's own charts: a chart is played by its own timing where the map's
                // differs.
                was.Play.TimingPoints = ChartImportUtilities.TimingPointsEqual(map.TimingPoints, parsed.Earlier.TimingPoints)
                    ? null
                    : parsed.Earlier.TimingPoints;
                was.Sounds = chart.Sounds;
                was.BackgroundSounds = chart.BackgroundSounds;
                was.PlaysNoMusic = chart.PlaysNoMusic;
                charts[i] = was;
            }
            return (hashes, charts);
        }

        // Whether a replay sees the same notes: a note's sound is heard and not judged.
        private static bool SamePlayedNotes(List<OrtmNote> a, List<OrtmNote> b) =>
            a.Count == b.Count && a.Zip(b).All(pair => pair.First with { Sound = null } == pair.Second with { Sound = null });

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
            // As written: a list of every tag would take many times its text, and only the first chart's are used.
            public string Tags { get; set; } = "";
            public string? BeatmapSetId { get; set; }
            public string? BeatmapId { get; set; }
            public int KeyCount { get; set; } = 4;
            public ulong SpecialStyleScratches { get; set; }
            public double OverallDifficulty { get; set; } = 5.0;
            public string? BackgroundFilename { get; set; }
            public List<OrtmTimingPoint> TimingPoints { get; set; } = new();
            public List<OrtmScrollVelocity> ScrollVelocities { get; set; } = new();
            public List<OrtmNote> Notes { get; set; } = new();
            public IReadOnlyList<ChartSound> Sounds { get; set; } = Array.Empty<ChartSound>();
            public IReadOnlyList<BackgroundSound> BackgroundSounds { get; set; } = Array.Empty<BackgroundSound>();
            public EarlierReading Earlier { get; } = new();
        }

        // A chart as builds up to 0.1.0-alpha.1 read it, which gives the identity its saved plays are filed under: no
        // time offset for an old file version, a slider or spinner as a single note where the file writes it, and the
        // green lines alone as the scroll speed.
        private sealed class EarlierReading
        {
            public List<OrtmTimingPoint> TimingPoints { get; set; } = new();
            public List<OrtmScrollVelocity> ScrollVelocities { get; set; } = new();
            public List<OrtmNote> Notes { get; set; } = new();
        }

        // The sounds of one chart, numbered as its lines name them, and the sample volume of its timing sections.
        private sealed class ManiaSounds
        {
            private readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);
            private readonly List<ChartSound> sounds = new();
            private readonly string folder;
            private readonly Dictionary<(int Id, float Volume), NoteSound> shared = new();
            private (double TimeMs, int Volume)[] sections = Array.Empty<(double, int)>();

            /// <param name="folder">The folder of the chart inside its archive, as <see cref="FolderOf"/> gives it.</param>
            public ManiaSounds(string folder) => this.folder = folder;

            /// <summary>The volume of a timing line that writes none.</summary>
            public int DefaultSectionVolume { get; set; } = FullVolume;

            public List<(double TimeMs, int Volume)> SectionLines { get; } = new();

            public List<BackgroundSound> Background { get; } = new();

            public IReadOnlyList<ChartSound> All => sounds;

            public int Number(string name)
            {
                if (!numbers.TryGetValue(name, out int number))
                {
                    number = sounds.Count + 1;
                    numbers.Add(name, number);
                    sounds.Add(new ChartSound(number, name, folder));
                }
                return number;
            }

            /// <summary>Puts the sections in time order, the later line of one time last; call before asking for a volume.</summary>
            public void SortSections() => sections = SectionLines.OrderBy(section => section.TimeMs).ToArray();

            /// <summary>
            /// The volume of the last section that has started at <paramref name="timeMs"/>, else of the first one.
            /// </summary>
            public int SectionVolume(double timeMs)
            {
                if (sections.Length == 0) return DefaultSectionVolume;
                int low = 0, high = sections.Length;
                while (low < high)
                {
                    int middle = low + (high - low) / 2;
                    if (sections[middle].TimeMs <= timeMs) low = middle + 1;
                    else high = middle;
                }
                return sections[Math.Max(0, low - 1)].Volume;
            }

            public NoteSound Note(string name, float volume)
            {
                int number = Number(name);
                if (!shared.TryGetValue((number, volume), out var sound))
                {
                    sound = new NoteSound(number, volume);
                    shared.Add((number, volume), sound);
                }
                return sound;
            }
        }

        // songSteps grows by the steps the chart's slider paths took, or asked for when they are too large.
        private static ParsedOsuChart? ParseOsuText(
            string content,
            string fallbackVersion,
            List<OrtmDiagnostic> warnings,
            ref long songSteps,
            string soundFolder = "")
        {
            var chart = new ParsedOsuChart { Version = string.IsNullOrWhiteSpace(fallbackVersion) ? "Normal" : fallbackVersion };
            int mode = 0;
            bool specialStyle = false;
            double circleSize = 4.0;
            bool hasCircleSize = false;
            string section = "";
            var rawHitObjects = new List<string>();
            var sounds = new ManiaSounds(soundFolder);
            int version = FormatVersion(content);
            int offsetMs = version < FirstVersionOnTime ? EarlyVersionOffsetMs : 0;
            var controlPoints = new ManiaControlPoints(offsetMs);
            var difficulty = new ManiaLongObjects.Difficulty();

            using var reader = new StringReader(content);
            string? line;
            int timingLines = 0;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                    continue;
                if (Encoding.UTF8.GetByteCount(trimmed) > MaxLineBytes)
                    return TooLarge($"a line has more than {MaxLineBytes} bytes.");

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
                            // -1 says that there is none, so it is not moved.
                            else if (gk.Equals("PreviewTime", StringComparison.OrdinalIgnoreCase)
                                && double.TryParse(gv, NumberStyles.Float, CultureInfo.InvariantCulture, out double previewMs)
                                && double.IsFinite(previewMs) && previewMs != -1 && previewMs + offsetMs > 0)
                                chart.PreviewTimeTicks = ChartTime.FromMilliseconds(previewMs + offsetMs).Ticks;
                            else if (gk.Equals("Mode", StringComparison.OrdinalIgnoreCase)
                                && int.TryParse(gv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedMode))
                                mode = parsedMode;
                            else if (gk.Equals("SpecialStyle", StringComparison.OrdinalIgnoreCase))
                                specialStyle = gv == "1";
                            else if (gk.Equals("SampleVolume", StringComparison.OrdinalIgnoreCase)
                                && int.TryParse(gv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sampleVolume))
                                sounds.DefaultSectionVolume = Math.Clamp(sampleVolume, 0, FullVolume);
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
                            else if (mk.Equals("Tags", StringComparison.OrdinalIgnoreCase)) chart.Tags = mv;
                            else if (mk.Equals("BeatmapSetID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mv) && mv != "-1" && mv != "0")
                                chart.BeatmapSetId = mv;
                            else if (mk.Equals("BeatmapID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(mv) && mv != "0")
                                chart.BeatmapId = mv;
                        }
                        break;

                    case "Difficulty":
                        if (TrySplitKeyValue(trimmed, out string dk, out string dv))
                        {
                            difficulty.Read(dk, dv);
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
                        ParseEventSample(trimmed, sounds);
                        if (sounds.Background.Count > ChartImportUtilities.MaxBackgroundSounds)
                            return TooLarge("it has too many background sounds.");
                        break;

                    case "TimingPoints":
                        // Counted before anything is made of them, those that give neither kind included: what a package
                        // may hold of both kinds together.
                        if (++timingLines > OrtmPackage.MaxTimingPoints + OrtmPackage.MaxScrollVelocitiesPerChart)
                            return TooLarge("it has too many timing lines.");
                        ParseTimingPointLine(trimmed, offsetMs, chart.TimingPoints, chart.ScrollVelocities);
                        // The earlier reading has as many of each.
                        if (chart.TimingPoints.Count > OrtmPackage.MaxTimingPoints || chart.ScrollVelocities.Count > OrtmPackage.MaxScrollVelocitiesPerChart)
                            return TooLarge("it has too many timing points or scroll speeds.");
                        ParseTimingPointLine(trimmed, 0, chart.Earlier.TimingPoints, chart.Earlier.ScrollVelocities);
                        ParseSampleSection(trimmed, offsetMs, sounds);
                        controlPoints.Read(trimmed);
                        break;

                    case "HitObjects":
                        if (rawHitObjects.Count >= OrtmPackage.MaxNotesPerChart)
                            return TooLarge("it has too many notes.");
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
            chart.SpecialStyleScratches = specialStyle ? ScratchesOfSpecialStyle(keyCount) : 0UL;

            sounds.SortSections();
            controlPoints.Complete();
            long stepsLeft = ManiaSliderPath.MaxSteps;
            Dictionary<int, ManiaLongObjects.LongObject> longObjects;
            try
            {
                longObjects = ManiaLongObjects.Read(rawHitObjects, version, offsetMs, keyCount, difficulty, controlPoints, ref stepsLeft);
            }
            catch (InvalidDataException ex)
            {
                return TooLarge(ex.Message);
            }
            finally
            {
                songSteps += Math.Min(ManiaSliderPath.MaxSteps, ManiaSliderPath.MaxSteps - stepsLeft);
            }
            for (int i = 0; i < rawHitObjects.Count; i++)
            {
                ManiaLongObjects.LongObject? longObject = longObjects.TryGetValue(i, out var found) ? found : null;
                ParseHitObjectLine(rawHitObjects[i], keyCount, offsetMs, longObject, chart.Notes, sounds);
                // The sample volume sections stand at moved times, so the earlier note looks its volume up moved too.
                ParseHitObjectLine(rawHitObjects[i], keyCount, 0, longObject: null, chart.Earlier.Notes, sounds, soundShiftMs: offsetMs);
            }
            chart.Sounds = sounds.All;
            chart.BackgroundSounds = sounds.Background.OrderBy(sound => sound.TimeTicks).ToArray();

            chart.TimingPoints = InTimeOrder(chart.TimingPoints);
            chart.Earlier.TimingPoints = InTimeOrder(chart.Earlier.TimingPoints);
            chart.ScrollVelocities = InTimeOrder(chart.ScrollVelocities);
            chart.Earlier.ScrollVelocities = InTimeOrder(chart.Earlier.ScrollVelocities);
            chart.Notes = InTimeOrder(chart.Notes);
            chart.Earlier.Notes = InTimeOrder(chart.Earlier.Notes);
            chart.ScrollVelocities = ManiaScrollSpeed.Points(controlPoints, chart.ScrollVelocities, chart.Notes);
            // Tempo and green lines each within their limit can change the speed more often than a package holds.
            if (chart.ScrollVelocities.Count > OrtmPackage.MaxScrollVelocitiesPerChart)
                return TooLarge("its scroll speed changes too often.");

            return chart;

            // Left out as a chart of another mode is, so that the song keeps its other charts, packed or not.
            ParsedOsuChart? TooLarge(string why)
            {
                warnings.Add(new OrtmDiagnostic(ChartTooLarge, $"Skipped chart '{chart.Version}': {why}", chart.Version));
                return null;
            }
        }

        private static int FormatVersion(string content)
        {
            using var reader = new StringReader(content);
            string? line;
            do line = reader.ReadLine()?.Trim();
            while (line is { Length: 0 });

            return line != null && line.StartsWith(VersionMagic, StringComparison.Ordinal)
                && int.TryParse(line[(line.LastIndexOf('v') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int version)
                    ? version
                    : LatestVersion;
        }

        // A map holds at least one timing point.
        private static List<OrtmTimingPoint> InTimeOrder(List<OrtmTimingPoint> points) => points.Count == 0
            ? new List<OrtmTimingPoint> { new() { TimeTicks = 0L, Bpm = 120.0 } }
            : points.OrderBy(point => point.TimeTicks).ToList();

        private static List<OrtmScrollVelocity> InTimeOrder(List<OrtmScrollVelocity> points) =>
            points.Count > 1 ? points.OrderBy(point => point.TimeTicks).ToList() : points;

        // A stable order: notes at one time keep their file order.
        private static List<OrtmNote> InTimeOrder(List<OrtmNote> notes) =>
            notes.Count > 1 ? notes.OrderBy(note => note.StartTicks).ToList() : notes;

        // osu!'s special style is the N+1 layout of 5K+1 and 7K+1, with the first lane as the scratch. osu! reads a chart of
        // more than 10 keys as two stages, so 12 and 16 keys are two of 5K+1 and two of 7K+1, with a scratch at each edge.
        // The game names no scratch layout for other numbers of keys, and the mark says nothing there.
        private static ulong ScratchesOfSpecialStyle(int keys) => keys switch
        {
            6 or 8 => 1UL,
            12 or 16 => KeymodeKey.EdgeScratches(keys),
            _ => 0UL
        };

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

        // Sample,time,layer,"file",volume, or 5 for the word. The layer of a failed play is left out: there is no failing.
        // These times are not moved for an old file version, as osu! does not move them.
        private static void ParseEventSample(string line, ManiaSounds sounds)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 4) return;
            string type = parts[0].Trim();
            if (type != "5" && !type.Equals("Sample", StringComparison.OrdinalIgnoreCase)) return;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs) || !double.IsFinite(timeMs))
                return;
            string layer = parts[2].Trim();
            if (layer == "1" || layer.Equals("Fail", StringComparison.OrdinalIgnoreCase)) return;
            // As osu! reads it, a doubled backslash in the path stands for one.
            string name = parts[3].Trim().Trim('"').Replace(@"\\", @"\");
            if (name.Length == 0) return;

            double volume = FullVolume;
            if (parts.Length > 4 && double.TryParse(parts[4].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double written)
                && double.IsFinite(written))
                volume = Math.Clamp(written, 0.0, FullVolume);
            if (volume <= 0.0) return;

            sounds.Background.Add(new BackgroundSound(
                ChartTime.FromMilliseconds(timeMs).Ticks, sounds.Number(name), (float)(volume / FullVolume)));
        }

        // Every timing line, red or green, sets the sample volume from its time on: its sixth value.
        private static void ParseSampleSection(string line, int offsetMs, ManiaSounds sounds)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 2) return;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs) || !double.IsFinite(timeMs))
                return;
            int volume = parts.Length >= 6 && int.TryParse(parts[5].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int written)
                ? Math.Clamp(written, 0, FullVolume)
                : sounds.DefaultSectionVolume;
            sounds.SectionLines.Add((timeMs + offsetMs, volume));
        }

        // A note's extras end in volume:file; a hold's have its end time ahead of them. A volume of 0 takes the volume of
        // the timing section at the end of the object, as osu! does.
        private static NoteSound? ReadNoteSound(string[] extras, int volumeAt, double objectEndMs, ManiaSounds sounds)
        {
            if (extras.Length <= volumeAt + 1) return null;
            string name = extras[volumeAt + 1].Trim();
            if (name.Length == 0) return null;

            int volume = int.TryParse(extras[volumeAt].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int written) && written > 0
                ? Math.Min(written, FullVolume)
                : sounds.SectionVolume(objectEndMs + SampleLeniencyMs);
            return sounds.Note(name, volume / (float)FullVolume);
        }

        private static void ParseTimingPointLine(
            string line,
            int offsetMs,
            List<OrtmTimingPoint> timingPoints,
            List<OrtmScrollVelocity> scrollVelocities)
        {
            string[] parts = line.Split(',');
            if (parts.Length < 2) return;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double timeMs) || !double.IsFinite(timeMs))
                return;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLength) || !double.IsFinite(beatLength))
                return;

            long ticks = ChartTime.FromMilliseconds(timeMs + offsetMs).Ticks;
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

        // longObject is the slider or spinner the line holds, or null to read it as a note or a hold.
        private static void ParseHitObjectLine(
            string line,
            int keyCount,
            int offsetMs,
            ManiaLongObjects.LongObject? longObject,
            List<OrtmNote> notes,
            ManiaSounds sounds,
            int soundShiftMs = 0)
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
            double startMs = timeMs + offsetMs;
            long startTicks = ChartTime.FromMilliseconds(startMs).Ticks;

            if (longObject is { } shaped)
            {
                if (shaped.EndMs is not { } shapedEndMs) return;
                NoteSound? heard = ReadNoteSound(shaped.Extras, volumeAt: 3, shaped.SoundMs, sounds);
                AddNote(notes, startTicks, shaped.Column, ChartTime.FromMilliseconds(shapedEndMs).Ticks, heard);
                return;
            }

            bool hold = (typeFlags & 128) != 0;
            // Only circles and holds have their extras here; a slider's sixth value is its path.
            string[] extras = parts.Length >= 6 && (hold || (typeFlags & 1) != 0) ? parts[5].Trim().Split(':') : Array.Empty<string>();

            if (hold && extras.Length > 0
                && double.TryParse(extras[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double endMs) && double.IsFinite(endMs))
            {
                // osu! takes the later of the end as written and the moved start, and moves that.
                if (offsetMs != 0) endMs = Math.Max(startMs, endMs) + offsetMs;
                NoteSound? held = ReadNoteSound(extras, volumeAt: 4, Math.Max(startMs, endMs) + soundShiftMs, sounds);
                AddNote(notes, startTicks, column, ChartTime.FromMilliseconds(endMs).Ticks, held);
                return;
            }

            NoteSound? sound = hold ? null : ReadNoteSound(extras, volumeAt: 3, startMs + soundShiftMs, sounds);
            notes.Add(new OrtmNote(startTicks, (byte)column, OrtmNoteKind.Tap, Sound: sound));
        }

        // A hold of no length, which a package cannot keep, is a single note.
        private static void AddNote(List<OrtmNote> notes, long startTicks, int column, long endTicks, NoteSound? sound) =>
            notes.Add(endTicks > startTicks
                ? new OrtmNote(startTicks, (byte)column, OrtmNoteKind.Hold, endTicks - startTicks, Sound: sound)
                : new OrtmNote(startTicks, (byte)column, OrtmNoteKind.Tap, Sound: sound));
    }
}
