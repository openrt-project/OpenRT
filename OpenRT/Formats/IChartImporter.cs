using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using OpenRT.Beatmaps;
using OpenRT.Library;

namespace OpenRT.Formats
{
    /// <summary>
    /// Outcome of importing one external chart file, archive, or folder into OpenRT's canonical
    /// <see cref="OrtmMap"/> model.
    /// </summary>
    public sealed record ChartImportResult(
        OrtmMap? Map,
        IReadOnlyDictionary<string, string> AssetPaths,
        IReadOnlyList<OrtmDiagnostic> Warnings,
        IReadOnlyList<OrtmDiagnostic> Errors,
        string? FormatId = null)
    {
        /// <summary>
        /// Whether the audio of <see cref="Map"/> is only one of the sounds a key-sounded chart is assembled from, not a
        /// recording of the song.
        /// </summary>
        public bool AudioIsKeySound { get; init; }

        /// <summary>Whether import produced a map with at least one valid chart and no fatal errors.</summary>
        public bool Succeeded => Map != null && Errors.Count == 0 && Map.Charts.Count > 0;

        public static ChartImportResult Failure(
            string code,
            string message,
            string? formatId = null,
            IReadOnlyList<OrtmDiagnostic>? warnings = null) =>
            new(
                null,
                EmptyAssetPaths,
                warnings ?? Array.Empty<OrtmDiagnostic>(),
                new[] { new OrtmDiagnostic(code, message) },
                formatId);

        internal static readonly IReadOnlyDictionary<string, string> EmptyAssetPaths =
            new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>Reads the charts of one format from the files of a song, wherever those files lie.</summary>
    public interface IChartReader
    {
        /// <summary>Whether a file of this name is a chart of this format.</summary>
        bool Reads(string fileName);

        /// <summary>
        /// Reads every chart of this format among <paramref name="files"/> into one <see cref="OrtmMap"/>. The values of
        /// <see cref="ChartImportResult.AssetPaths"/> are names in <paramref name="files"/>. A file that cannot be read
        /// is reported in the result.
        /// </summary>
        /// <exception cref="OperationCanceledException"><paramref name="stop"/> is cancelled.</exception>
        ChartImportResult ReadSong(ISongFiles files, CancellationToken stop = default);
    }

    /// <summary>
    /// Contract for external rhythm-chart importers that decode third-party chart files, archives, or folders, given by
    /// path, into OpenRT's canonical <see cref="OrtmMap"/> model and optional <c>.ortm</c> packages.
    /// </summary>
    public interface IChartImporter : IChartReader
    {
        /// <summary>Stable lowercase format identifier (for example <c>"mania"</c>, <c>"step"</c>, <c>"measure"</c>).</summary>
        string FormatId { get; }

        /// <summary>Lowercase file extensions (including leading dot) recognized by this importer.</summary>
        IReadOnlyCollection<string> SupportedExtensions { get; }

        /// <summary>Whether this importer can read the file or archive at <paramref name="filePath"/>.</summary>
        bool CanImportFile(string filePath);

        /// <summary>Whether <paramref name="directoryPath"/> directly contains chart files handled by this importer.</summary>
        bool CanImportDirectory(string directoryPath);

        /// <summary>Imports a single chart file or supported archive without mutating the source.</summary>
        ChartImportResult ImportFile(string filePath);

        /// <summary>Imports all matching chart files in <paramref name="directoryPath"/> into one <see cref="OrtmMap"/>.</summary>
        ChartImportResult ImportDirectory(string directoryPath);

        /// <summary>
        /// Converts a supported chart file, archive, or folder at <paramref name="sourcePath"/> into an
        /// <c>.ortm</c> package at <paramref name="outputOrtmPath"/> via <see cref="OrtmPackage.Write"/>.
        /// </summary>
        ChartImportResult ConvertToOrtm(string sourcePath, string outputOrtmPath);
    }

    /// <summary>
    /// Dispatches external chart files, archives, and folders across registered <see cref="IChartImporter"/>
    /// implementations in deterministic priority order.
    /// </summary>
    public sealed class ChartImporterRegistry
    {
        private readonly IChartImporter[] importers;

        /// <summary>Default registry containing the built-in <c>.osu</c>/<c>.osz</c>, <c>.sm</c>/<c>.ssc</c>, and <c>.bms</c>/<c>.bme</c>/<c>.bml</c>/<c>.pms</c> importers.</summary>
        public static ChartImporterRegistry Default { get; } = new(new IChartImporter[]
        {
            new Importers.ManiaChartImporter(),
            new Importers.StepChartImporter(),
            new Importers.MeasureChartImporter()
        });

        public ChartImporterRegistry(IEnumerable<IChartImporter> importers)
        {
            ArgumentNullException.ThrowIfNull(importers);
            this.importers = importers.Where(i => i != null).ToArray();
        }

        public IReadOnlyList<IChartImporter> Importers => importers;

        public IChartImporter? FindForFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return null;
            for (int i = 0; i < importers.Length; i++)
            {
                if (importers[i].CanImportFile(filePath))
                    return importers[i];
            }
            return null;
        }

        public IChartImporter? FindForDirectory(string directoryPath)
        {
            if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
                return null;
            for (int i = 0; i < importers.Length; i++)
            {
                if (importers[i].CanImportDirectory(directoryPath))
                    return importers[i];
            }
            return null;
        }

        public bool IsSupportedFile(string filePath) => FindForFile(filePath) != null;

        public ChartImportResult ImportFile(string filePath)
        {
            var importer = FindForFile(filePath);
            if (importer == null)
                return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"No chart importer supports '{Path.GetFileName(filePath)}'.");
            return importer.ImportFile(filePath);
        }

        public ChartImportResult ImportDirectory(string directoryPath)
        {
            var importer = FindForDirectory(directoryPath);
            if (importer == null)
                return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"No supported chart files found in '{directoryPath}'.");
            return importer.ImportDirectory(directoryPath);
        }

        public ChartImportResult ConvertToOrtm(string sourcePath, string outputOrtmPath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return ChartImportResult.Failure("ERR_IMPORT_SOURCE_MISSING", "Import source path cannot be empty.");

            IChartImporter? importer = Directory.Exists(sourcePath)
                ? FindForDirectory(sourcePath)
                : FindForFile(sourcePath);

            if (importer == null)
                return ChartImportResult.Failure("ERR_IMPORT_FORMAT_UNSUPPORTED", $"No chart importer supports '{sourcePath}'.");

            return importer.ConvertToOrtm(sourcePath, outputOrtmPath);
        }
    }

    internal static class ChartImportUtilities
    {
        internal static readonly string[] AudioExtensions = { ".ogg", ".mp3", ".wav", ".flac" };
        internal static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };

        // One chart file, packed or not, can stand for tens of millions of background sounds, all of which playback would
        // have to hold and mix. Real charts place under a tenth of this.
        internal const int MaxBackgroundSounds = 1_000_000;

        // A chart is text, read whole into memory. Real ones stay under 40 MB, nearly all of them under 4 MB.
        internal const long MaxChartFileBytes = 64 * 1024 * 1024;

        // A Rhythm Typer chart is JSON that spells out every note, and real ones reach tens of megabytes.
        internal const long MaxRhythmTyperFileBytes = 256 * 1024 * 1024;

        internal static byte[] ReadChartBytes(SongFile file, long limit = MaxChartFileBytes)
        {
            long length = file.Length;
            if (length > limit)
                throw new InvalidDataException($"ERR_IMPORT_CHART_TOO_LARGE: {length} bytes exceed the limit of {limit}.");
            return file.ReadAll(limit);
        }

        /// <summary>The text of a chart that is UTF-8 unless a byte order mark says otherwise.</summary>
        internal static string ReadChartText(SongFile file, long limit = MaxChartFileBytes) =>
            DecodeChartText(ReadChartBytes(file, limit));

        /// <summary>Decodes UTF-8 (or BOM-marked) chart text from raw bytes.</summary>
        internal static string DecodeChartText(byte[] rawBytes)
        {
            using var reader = new StreamReader(new MemoryStream(rawBytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        /// <summary>Turns the asset names of a result read from a song folder into the paths of the files.</summary>
        internal static ChartImportResult OnDisk(ChartImportResult imported, string folder) =>
            imported with
            {
                AssetPaths = imported.AssetPaths.ToDictionary(
                    asset => asset.Key,
                    asset => Path.Combine(folder, asset.Value.Replace('/', Path.DirectorySeparatorChar)),
                    StringComparer.Ordinal)
            };

        internal static string? SanitizeRelativeEntryName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string cleaned = raw.Trim().Trim('"').Replace('\\', '/');
            while (cleaned.StartsWith("./", StringComparison.Ordinal))
                cleaned = cleaned[2..];
            if (cleaned.Length == 0 || cleaned.IndexOf('\0') >= 0) return null;
            if (cleaned[0] == '/' || cleaned.EndsWith('/')) return null;
            if (cleaned.Length >= 2 && char.IsLetter(cleaned[0]) && cleaned[1] == ':') return null;

            string[] segments = cleaned.Split('/');
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                if (seg.Length == 0 || seg == "." || seg == "..")
                    return null;
            }
            if (Encoding.UTF8.GetByteCount(cleaned) > PackageArchive.MaxEntryNameBytes)
                return null;
            return cleaned;
        }

        /// <summary>A name as charts write it, in its own script and in Latin letters, as a map stores the two.</summary>
        internal static (string? Name, string? Romanized) Names(string original, string latin)
        {
            if (string.IsNullOrWhiteSpace(original)) return (string.IsNullOrWhiteSpace(latin) ? null : latin, null);
            bool both = !string.IsNullOrWhiteSpace(latin) && !string.Equals(original, latin, StringComparison.Ordinal);
            return (original, both ? latin : null);
        }

        /// <summary>
        /// Gives <paramref name="song"/> the title and artist a chart names, where they are not the map's.
        /// </summary>
        internal static DifficultySong Named(
            this DifficultySong song, OrtmMap map, (string? Name, string? Romanized) title, (string? Name, string? Romanized) artist)
        {
            if (title.Name != null && title != (map.Title, map.TitleRomanized)) (song.Title, song.TitleRomanized) = title;
            if (artist.Name != null && artist != (map.Artist, map.ArtistRomanized)) (song.Artist, song.ArtistRomanized) = artist;
            return song;
        }

        internal static bool TimingPointsEqual(IReadOnlyList<OrtmTimingPoint> a, IReadOnlyList<OrtmTimingPoint> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].TimeTicks != b[i].TimeTicks) return false;
                if (DeterministicCbor.NormalizeFloat(a[i].Bpm) != DeterministicCbor.NormalizeFloat(b[i].Bpm)) return false;
                if (a[i].MeterNumerator != b[i].MeterNumerator) return false;
                if (a[i].MeterDenominator != b[i].MeterDenominator) return false;
            }
            return true;
        }

        internal static void FinalizeMapIdentities(OrtmMap map, IReadOnlyList<List<OrtmTimingPoint>> perChartTimings)
        {
            if (map.TimingPoints.Count == 0)
            {
                if (perChartTimings.Count > 0 && perChartTimings[0].Count > 0)
                    map.TimingPoints = new List<OrtmTimingPoint>(perChartTimings[0]);
                else
                    map.TimingPoints.Add(new OrtmTimingPoint { TimeTicks = 0L, Bpm = 120.0 });
            }

            for (int i = 0; i < map.Charts.Count; i++)
            {
                var chart = map.Charts[i];
                if (i < perChartTimings.Count && perChartTimings[i].Count > 0)
                {
                    chart.Play.TimingPoints = TimingPointsEqual(map.TimingPoints, perChartTimings[i])
                        ? null
                        : new List<OrtmTimingPoint>(perChartTimings[i]);
                }
                NotesIdentity.Give(chart);
            }
        }

        internal static ChartImportResult WriteDiskImportToOrtm(
            ChartImportResult imported,
            string outputOrtmPath,
            string formatId)
        {
            if (!imported.Succeeded || imported.Map == null)
                return imported;

            var warnings = new List<OrtmDiagnostic>(imported.Warnings);
            var map = imported.Map;
            try
            {
                using var assets = PackageArchive.Create();
                if (!imported.AssetPaths.TryGetValue(map.Audio, out string? audioDiskPath) || !File.Exists(audioDiskPath))
                {
                    return new ChartImportResult(
                        null,
                        ChartImportResult.EmptyAssetPaths,
                        warnings,
                        new[] { new OrtmDiagnostic("ERR_IMPORT_AUDIO_MISSING", $"Referenced audio file '{map.Audio}' was not found on disk.") },
                        formatId);
                }

                AddDiskAsset(assets, map.Audio, audioDiskPath);

                foreach (string bg in map.Backgrounds)
                {
                    if (imported.AssetPaths.TryGetValue(bg, out string? bgPath) && File.Exists(bgPath))
                        AddDiskAsset(assets, bg, bgPath);
                }

                foreach (var chart in map.Charts)
                {
                    // One that cannot be packed leaves the package without it, and only its charts without their song.
                    if (chart.Song?.AudioName is { } own && !assets.Contains(own)
                        && imported.AssetPaths.TryGetValue(own, out string? ownPath) && File.Exists(ownPath))
                    {
                        try
                        {
                            AddDiskAsset(assets, own, ownPath);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                        {
                            warnings.Add(new OrtmDiagnostic("ERR_IMPORT_AUDIO_MISSING", $"Audio file '{own}' could not be read: {ex.Message}", chart.Name));
                        }
                    }

                    if (!string.IsNullOrEmpty(chart.Background)
                        && !assets.Contains(chart.Background)
                        && imported.AssetPaths.TryGetValue(chart.Background, out string? chartBgPath)
                        && File.Exists(chartBgPath))
                    {
                        AddDiskAsset(assets, chart.Background, chartBgPath);
                    }
                }

                OrtmPackage.Write(outputOrtmPath, map, assets);
                return new ChartImportResult(map, imported.AssetPaths, warnings, Array.Empty<OrtmDiagnostic>(), formatId);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                return ChartImportResult.Failure("ERR_IMPORT_WRITE_FAILED", $"Failed to write .ortm package: {ex.Message}", formatId, warnings);
            }
        }

        private static void AddDiskAsset(PackageArchive assets, string entryName, string diskPath)
        {
            using var fs = SongFiles.OpenShared(diskPath);
            assets.SetEntry(entryName, fs, System.IO.Compression.CompressionLevel.NoCompression);
        }
    }
}
