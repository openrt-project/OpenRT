using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Library;
using OpenRT.Rating;
using OpenRT.Storage;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads, validates, encodes, and writes <c>.ortm</c> map packages (format versions <c>[1, 0]</c> and <c>[2, 0]</c>)
    /// as specified in <c>docs/formats/ortm.md</c>, and projects them onto OpenRT's <see cref="BeatmapSet"/> runtime models.
    /// </summary>
    public static class OrtmPackage
    {
        public const string Extension = ".ortm";
        public const string MapEntryName = "map.cbor";
        public const string StoryboardEntryName = "storyboard/storyboard.cbor";

        public const int SupportedMajorVersion = 1;
        public const int MaxSupportedMajorVersion = 2;
        public const int CurrentMinorVersion = 0;

        /// <summary>The minor version that defines map key 19.</summary>
        public const int AudioReaderMinorVersion = 1;

        /// <summary>
        /// The minor version that defines chart keys 6 (<c>halves</c>) and 7 (<c>layoutScratches</c>); a map with a chart
        /// that states either is written at it.
        /// </summary>
        public const int LaneLayoutMinorVersion = 2;

        /// <summary>The minor version that defines note kind 5, the roll; a map with a chart that has one is written at it.</summary>
        public const int RollMinorVersion = 3;

        public const int MaxMapCborBytes = 64 * 1024 * 1024;
        public const int MaxCharts = 64;
        public const int MaxNotesPerChart = 1_000_000;
        public const int MaxTypingSectionsPerChart = 10_000;
        /// <summary>
        /// Most timing points of a map or a chart override. Charts that change tempo for visual effect reach tens of
        /// thousands.
        /// </summary>
        public const int MaxTimingPoints = 100_000;
        public const int MaxScrollVelocitiesPerChart = 100_000;
        public const int MaxTextBytes = 65_536;
        public const int MaxEntryNameBytes = PackageArchive.MaxEntryNameBytes;
        public const int MaxCborDepth = DeterministicCbor.DefaultMaxDepth;
        private const int ChartSongKey = 12;
        public const long MaxTimeMagnitudeTicks = ChartTime.MaxMagnitudeTicks;

        private sealed class OrtmChartInvalidException : Exception
        {
            public OrtmChartInvalidException(string message) : base(message) { }
        }

        /// <summary>Opens and validates an <c>.ortm</c> package from disk.</summary>
        public static OrtmReadResult Read(string archivePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(archivePath));
            return Read(archive);
        }

        /// <summary>Opens and validates an <c>.ortm</c> package from a readable stream.</summary>
        public static OrtmReadResult Read(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(stream, leaveOpen: true));
            return Read(archive);
        }

        /// <summary>Reads and validates <c>map.cbor</c> and package assets from an open <see cref="PackageArchive"/>.</summary>
        public static OrtmReadResult Read(PackageArchive archive)
        {
            ArgumentNullException.ThrowIfNull(archive);
            if (!archive.Contains(MapEntryName))
                throw new InvalidDataException($"ERR_ORTM_MAP_MISSING: package is missing required entry '{MapEntryName}'.");

            byte[] mapBytes;
            try
            {
                mapBytes = archive.ReadAllBytes(MapEntryName, MaxMapCborBytes);
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {MapEntryName} exceeds {MaxMapCborBytes} bytes.", ex);
            }
            catch (InvalidDataException ex)
            {
                throw MapPackageException(ex);
            }

            return ParseMapCbor(mapBytes, archive.Contains);
        }

        /// <summary>
        /// Reads <c>map.cbor</c> from the files of an <c>.ortm</c> package and checks that the entries it names are there,
        /// without unpacking them.
        /// </summary>
        public static OrtmReadResult Read(ISongFiles files)
        {
            ArgumentNullException.ThrowIfNull(files);
            // A map names its entries exactly (docs/formats/ortm.md), so a name that differs in case is not the entry.
            SongFile? Entry(string name) => files.Find(name) is { } file && file.Name == name ? file : null;

            if (Entry(MapEntryName) is not { } mapFile)
                throw new InvalidDataException($"ERR_ORTM_MAP_MISSING: package is missing required entry '{MapEntryName}'.");
            if (mapFile.Length > MaxMapCborBytes)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {MapEntryName} exceeds {MaxMapCborBytes} bytes.");

            byte[] mapBytes;
            try
            {
                mapBytes = mapFile.ReadAll(MaxMapCborBytes);
            }
            catch (InvalidDataException ex)
            {
                throw MapPackageException(ex);
            }

            return ParseMapCbor(mapBytes, name => Entry(name) != null);
        }

        /// <summary>The files of the <c>.ortm</c> package at <paramref name="archivePath"/>, its list of entries checked.</summary>
        private static ISongFiles OpenFiles(string archivePath)
        {
            try { return SongFiles.OpenPackage(archivePath); }
            catch (InvalidDataException ex) { throw MapPackageException(ex); }
        }

        private static PackageArchive OpenArchiveMapped(Func<PackageArchive> open)
        {
            try { return open(); }
            catch (InvalidDataException ex) { throw MapPackageException(ex); }
        }

        private static InvalidDataException MapPackageException(InvalidDataException ex)
        {
            if (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal) ||
                ex.Message.StartsWith("ERR_PACKAGE_ENTRY_NAME_TOO_LONG", StringComparison.Ordinal))
                return new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {ex.Message}", ex);
            return new InvalidDataException($"ERR_ORTM_PACKAGE_INVALID: {ex.Message}", ex);
        }

        private static OrtmReadResult ParseMapCbor(byte[] mapBytes, Func<string, bool> contains)
        {
            try
            {
                DeterministicCbor.Validate(mapBytes, MaxCborDepth, requireCanonical: false);
            }
            catch (InvalidDataException ex) when (
                ex.Message.StartsWith("ERR_CBOR_DEPTH_EXCEEDED", StringComparison.Ordinal) ||
                ex.Message.StartsWith("ERR_CBOR_LIMIT_EXCEEDED", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {ex.Message}", ex);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"ERR_ORTM_CBOR_INVALID: {ex.Message}", ex);
            }

            var reader = DeterministicCbor.CreateReader(mapBytes, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new InvalidDataException($"ERR_ORTM_CBOR_INVALID: map.cbor root must be a CBOR map, found {reader.PeekState()}.");

            int fieldCount = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var known = new Dictionary<int, ReadOnlyMemory<byte>>(20);
            var unknownMapKeys = new Dictionary<int, byte[]>();
            List<CborRawEntry>? extraUnknown = null;

            for (int i = 0; i < fieldCount; i++)
            {
                if (reader.PeekState() == CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    var keyReader = DeterministicCbor.CreateReader(rawKey, requireCanonical: false);
                    ulong key = keyReader.ReadUInt64();
                    ReadOnlyMemory<byte> rawValue = reader.ReadEncodedValue();
                    if (key <= 19)
                        known[(int)key] = rawValue;
                    else if (key <= int.MaxValue)
                        unknownMapKeys[(int)key] = rawValue.ToArray();
                    else
                        (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawValue.ToArray()));
                }
                else
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawValue = reader.ReadEncodedValue();
                    (extraUnknown ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawValue.ToArray()));
                }
            }
            reader.ReadEndMap();

            if (!known.TryGetValue(0, out var versionBytes))
                throw new InvalidDataException("ERR_ORTM_VERSION_UNSUPPORTED: map.cbor is missing key 0 (version).");
            var (major, minor) = ParseVersion(versionBytes);
            if (major < SupportedMajorVersion || major > MaxSupportedMajorVersion)
                throw new InvalidDataException($"ERR_ORTM_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major versions are {SupportedMajorVersion}..{MaxSupportedMajorVersion}.");

            var map = new OrtmMap
            {
                FormatMajorVersion = major,
                FormatMinorVersion = minor,
                Title = ReadRequiredMapText(known, 1, "title", MaxTextBytes),
                TitleRomanized = ReadOptionalMapText(known, 2, "titleRomanized", MaxTextBytes),
                Artist = ReadRequiredMapText(known, 3, "artist", MaxTextBytes),
                ArtistRomanized = ReadOptionalMapText(known, 4, "artistRomanized", MaxTextBytes),
                Mapper = ReadRequiredMapText(known, 5, "mapper", MaxTextBytes),
                Source = ReadOptionalMapText(known, 6, "source", MaxTextBytes),
                Description = ReadOptionalMapText(known, 7, "description", MaxTextBytes),
                Tags = ReadOptionalMapTextArray(known, 8, "tags", MaxTextBytes),
                Language = ReadOptionalMapText(known, 9, "language", MaxTextBytes),
                Explicit = ReadOptionalMapBool(known, 10, "explicit"),
                OnlineId = ReadOptionalMapText(known, 11, "onlineId", MaxTextBytes),
                Audio = ReadRequiredMapText(known, 12, "audio", MaxEntryNameBytes),
                Backgrounds = ReadOptionalMapTextArray(known, 13, "backgrounds", MaxEntryNameBytes),
                Video = ReadOptionalMapText(known, 14, "video", MaxEntryNameBytes),
                VideoStartTicks = ReadOptionalMapTick(known, 15, "videoStart"),
                PreviewTimeTicks = ReadOptionalMapTick(known, 16, "previewTime"),
                AudioReader = (AudioReader)ReadOptionalMapUInt(known, 19, "audioReader"),
                ExtraUnknownMapEntries = extraUnknown
            };

            if (!known.TryGetValue(17, out var timingPointsRaw))
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map.cbor is missing key 17 (timingPoints).");
            map.TimingPoints = ParseTimingPoints(timingPointsRaw);

            var warnings = new List<OrtmDiagnostic>();
            var missingAssets = new HashSet<string>(StringComparer.Ordinal);
            foreach (string bg in map.Backgrounds)
            {
                if (!contains(bg))
                {
                    missingAssets.Add(bg);
                    warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Background entry '{bg}' is missing from package."));
                }
            }
            if (!string.IsNullOrEmpty(map.Video) && !contains(map.Video))
            {
                missingAssets.Add(map.Video);
                warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Video entry '{map.Video}' is missing from package."));
            }

            if (!known.TryGetValue(18, out var chartsRaw))
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map.cbor is missing key 18 (charts).");
            ParseCharts(chartsRaw, contains, map, warnings, missingAssets);

            if (map.Charts.Count == 0)
                throw new InvalidDataException("ERR_ORTM_CHART_INVALID: map contains no valid charts.");

            // A chart with a song of its own plays without the map's, so the map's alone being lost refuses nothing then.
            if (!contains(map.Audio))
            {
                if (!map.Charts.Any(chart => chart.Song?.AudioName is { Length: > 0 } own && contains(own)))
                    throw new InvalidDataException($"ERR_ORTM_ENTRY_MISSING: audio entry '{map.Audio}' is missing from package.");
                missingAssets.Add(map.Audio);
                warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Audio entry '{map.Audio}' is missing from package."));
            }

            bool hasStoryboard = contains(StoryboardEntryName);
            return new OrtmReadResult(map, warnings, unknownMapKeys, hasStoryboard) { MissingAssetNames = missingAssets };
        }

        private static (int Major, int Minor) ParseVersion(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException("ERR_ORTM_VERSION_UNSUPPORTED: map key 0 (version) must be an array of 2 unsigned integers.");
            int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (len != 2)
                throw new InvalidDataException($"ERR_ORTM_VERSION_UNSUPPORTED: map key 0 (version) must have 2 elements, found {len}.");
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException("ERR_ORTM_VERSION_UNSUPPORTED: major version must be an unsigned integer.");
            ulong major = reader.ReadUInt64();
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException("ERR_ORTM_VERSION_UNSUPPORTED: minor version must be an unsigned integer.");
            ulong minor = reader.ReadUInt64();
            reader.ReadEndArray();
            if (major > int.MaxValue || minor > int.MaxValue)
                throw new InvalidDataException($"ERR_ORTM_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major versions are {SupportedMajorVersion}..{MaxSupportedMajorVersion}.");
            return ((int)major, (int)minor);
        }

        private static List<OrtmTimingPoint> ParseTimingPoints(ReadOnlyMemory<byte> raw, bool chartLevel = false, string fieldName = "timingPoints")
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw TimingFieldError($"{fieldName} must be a CBOR array.", chartLevel);
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count == 0)
                throw TimingFieldError($"{fieldName} must contain at least one timing point.", chartLevel);
            if (count > MaxTimingPoints)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: timing point count {count} exceeds limit {MaxTimingPoints}.");

            var points = new List<OrtmTimingPoint>(count);
            for (int i = 0; i < count; i++)
            {
                var tp = ParseTimingPoint(reader, i, chartLevel, fieldName);
                if (i > 0 && tp.TimeTicks < points[i - 1].TimeTicks)
                    throw TimingFieldError($"{fieldName}[{i}] time {tp.TimeTicks} precedes previous point {points[i - 1].TimeTicks}.", chartLevel);
                points.Add(tp);
            }
            reader.ReadEndArray();
            return points;
        }

        private static Exception TimingFieldError(string message, bool chartLevel) =>
            chartLevel
                ? new OrtmChartInvalidException(message)
                : new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {message}");

        private static OrtmTimingPoint ParseTimingPoint(CborReader reader, int index, bool chartLevel, string fieldName)
        {
            if (reader.PeekState() != CborReaderState.StartMap)
                throw TimingFieldError($"{fieldName}[{index}] must be a CBOR map.", chartLevel);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var tp = new OrtmTimingPoint();
            bool hasTime = false, hasBpm = false;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (tp.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }

                ReadOnlyMemory<byte> keyBytes = reader.ReadEncodedValue();
                ulong key = DeterministicCbor.CreateReader(keyBytes, requireCanonical: false).ReadUInt64();
                switch (key)
                {
                    case 1:
                        tp.TimeTicks = ReadTickInt(reader, $"{fieldName}[{index}].time", chartLevel);
                        hasTime = true;
                        break;
                    case 2:
                        tp.Bpm = ReadFiniteFloatField(reader, $"{fieldName}[{index}].bpm", chartLevel);
                        if (tp.Bpm < 0.0)
                            throw TimingFieldError($"{fieldName}[{index}].bpm must be 0 or more, found {tp.Bpm}.", chartLevel);
                        hasBpm = true;
                        break;
                    case 3:
                        (tp.MeterNumerator, tp.MeterDenominator) = ReadMeter(reader, index, chartLevel, fieldName);
                        break;
                    case 4:
                        tp.ExactSeconds = ReadFiniteFloatField(reader, $"{fieldName}[{index}].exactSeconds", chartLevel);
                        break;
                    case 5:
                        if (reader.PeekState() != CborReaderState.Boolean)
                            throw TimingFieldError($"{fieldName}[{index}].secondsOnly must be a boolean.", chartLevel);
                        tp.SecondsOnly = reader.ReadBoolean();
                        break;
                    default:
                    {
                        ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                        if (key <= int.MaxValue)
                            tp.UnknownKeys[(int)key] = rawVal.ToArray();
                        else
                            (tp.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(keyBytes.ToArray(), rawVal.ToArray()));
                        break;
                    }
                }
            }
            reader.ReadEndMap();

            if (!hasTime)
                throw TimingFieldError($"{fieldName}[{index}] is missing required key 1 (time).", chartLevel);
            if (!hasBpm)
                throw TimingFieldError($"{fieldName}[{index}] is missing required key 2 (bpm).", chartLevel);
            return tp;
        }

        private static (int Num, int Den) ReadMeter(CborReader reader, int index, bool chartLevel, string fieldName)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw TimingFieldError($"{fieldName}[{index}].meter must be an array of 2 integers.", chartLevel);
            int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (len != 2)
                throw TimingFieldError($"{fieldName}[{index}].meter must have 2 elements, found {len}.", chartLevel);
            int num = ReadPositiveMeterInt(reader, index, 0, chartLevel, fieldName);
            int den = ReadPositiveMeterInt(reader, index, 1, chartLevel, fieldName);
            reader.ReadEndArray();
            return (num, den);
        }

        private static int ReadPositiveMeterInt(CborReader reader, int index, int pos, bool chartLevel, string fieldName)
        {
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw TimingFieldError($"{fieldName}[{index}].meter[{pos}] must be a positive unsigned integer.", chartLevel);
            ulong val = reader.ReadUInt64();
            if (val < 1 || val > int.MaxValue)
                throw TimingFieldError($"{fieldName}[{index}].meter[{pos}] must be 1 to {int.MaxValue}, found {val}.", chartLevel);
            return (int)val;
        }

        private static void ParseCharts(
            ReadOnlyMemory<byte> chartsRaw,
            Func<string, bool> contains,
            OrtmMap map,
            List<OrtmDiagnostic> warnings,
            HashSet<string> missingAssets)
        {
            var reader = DeterministicCbor.CreateReader(chartsRaw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map key 18 (charts) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count == 0)
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map.cbor must contain at least one chart.");
            if (count > MaxCharts)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart count {count} exceeds limit {MaxCharts}.");

            for (int i = 0; i < count; i++)
            {
                ReadOnlyMemory<byte> chartRaw = reader.ReadEncodedValue();
                string? chartName = TryPeekChartName(chartRaw);
                try
                {
                    var chart = ParseChart(chartRaw, i, map.FormatMajorVersion);
                    if (!string.IsNullOrEmpty(chart.Background) && !contains(chart.Background))
                    {
                        missingAssets.Add(chart.Background);
                        warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Chart background '{chart.Background}' is missing from package.", chart.Name));
                    }
                    if (chart.Song?.AudioName is { Length: > 0 } audio && !contains(audio))
                    {
                        missingAssets.Add(audio);
                        warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Chart audio '{audio}' is missing from package.", chart.Name));
                    }
                    if (chart.Song?.VideoName is { Length: > 0 } video && !contains(video))
                    {
                        missingAssets.Add(video);
                        warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Chart video '{video}' is missing from package.", chart.Name));
                    }
                    map.Charts.Add(chart);
                }
                catch (OrtmChartInvalidException ex)
                {
                    warnings.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", ex.Message, chartName ?? $"chart:{i}"));
                }
            }
            reader.ReadEndArray();
        }

        private static string? TryPeekChartName(ReadOnlyMemory<byte> chartRaw)
        {
            var reader = DeterministicCbor.CreateReader(chartRaw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap) return null;
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() == CborReaderState.UnsignedInteger)
                {
                    ulong key = reader.ReadUInt64();
                    if (key == 1)
                    {
                        if (reader.PeekState() == CborReaderState.TextString)
                        {
                            string text = reader.ReadTextString();
                            return Encoding.UTF8.GetByteCount(text) <= MaxTextBytes ? text : null;
                        }
                        return null;
                    }
                    reader.SkipValue();
                }
                else
                {
                    reader.SkipValue();
                    reader.SkipValue();
                }
            }
            return null;
        }

        private static OrtmChart ParseChart(ReadOnlyMemory<byte> chartRaw, int chartIndex, int formatMajorVersion)
        {
            var reader = DeterministicCbor.CreateReader(chartRaw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtmChartInvalidException($"chart[{chartIndex}] must be a CBOR map.");

            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var chart = new OrtmChart();
            bool hasName = false;
            ReadOnlyMemory<byte>? playRaw = null;
            ReadOnlyMemory<byte>? hitsoundsRaw = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (chart.ExtraUnknownChartEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }
                ReadOnlyMemory<byte> keyBytes = reader.ReadEncodedValue();
                ulong key = DeterministicCbor.CreateReader(keyBytes, requireCanonical: false).ReadUInt64();
                switch (key)
                {
                    case 1:
                        chart.Name = ReadTextField(reader, $"chart[{chartIndex}].name", MaxTextBytes, chartLevel: true);
                        hasName = true;
                        break;
                    case 2:
                        chart.OnlineId = ReadTextField(reader, $"chart[{chartIndex}].onlineId", MaxTextBytes, chartLevel: true);
                        break;
                    case 3:
                        chart.Background = ReadTextField(reader, $"chart[{chartIndex}].background", MaxEntryNameBytes, chartLevel: true);
                        break;
                    case 4:
                        if (reader.PeekState() != CborReaderState.StartMap)
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].play must be a CBOR map.");
                        playRaw = reader.ReadEncodedValue();
                        break;
                    case 5:
                        if (reader.PeekState() != CborReaderState.StartArray)
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].hitsounds must be a CBOR array.");
                        hitsoundsRaw = reader.ReadEncodedValue();
                        break;
                    case 6:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger || reader.ReadUInt64() != 2)
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].halves must be 2.");
                        chart.TwoHalves = true;
                        break;
                    case 7:
                        if (reader.PeekState() != CborReaderState.UnsignedInteger)
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].layoutScratches must be an unsigned integer.");
                        chart.LayoutScratchMask = reader.ReadUInt64();
                        break;
                    case 8:
                        string sourceSha = ReadTextField(reader, $"chart[{chartIndex}].sourceFileSha256", MaxTextBytes, chartLevel: true);
                        if (!NotesIdentity.IsValidHex(sourceSha))
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].sourceFileSha256 must be 64 lowercase hex characters.");
                        chart.SourceFileSha256 = sourceSha;
                        break;
                    case 9:
                        chart.ReadingVersion = ReadTextField(reader, $"chart[{chartIndex}].readingVersion", MaxTextBytes, chartLevel: true);
                        break;
                    case 10:
                        chart.SourceChart = ReadTextField(reader, $"chart[{chartIndex}].sourceChart", MaxTextBytes, chartLevel: true);
                        break;
                    case 11:
                        string bmsMd5 = ReadTextField(reader, $"chart[{chartIndex}].bmsMd5", MaxTextBytes, chartLevel: true);
                        if (!ChartReading.IsValidMd5Hex(bmsMd5))
                            throw new OrtmChartInvalidException($"chart[{chartIndex}].bmsMd5 must be 32 lowercase hex characters.");
                        chart.BmsMd5 = bmsMd5;
                        break;
                    case ChartSongKey:
                        ReadSong(reader, chart, chartIndex);
                        break;
                    default:
                    {
                        ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                        if (key <= int.MaxValue)
                            chart.UnknownChartKeys[(int)key] = rawVal.ToArray();
                        else
                            (chart.ExtraUnknownChartEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(keyBytes.ToArray(), rawVal.ToArray()));
                        break;
                    }
                }
            }
            reader.ReadEndMap();

            if (!hasName)
                throw new OrtmChartInvalidException($"chart[{chartIndex}] is missing required key 1 (name).");
            if (playRaw is null)
                throw new OrtmChartInvalidException($"chart[{chartIndex}] is missing required key 4 (play).");

            ParsePlayMap(playRaw.Value, chart, chartIndex, formatMajorVersion);
            if (chart.LayoutScratchMask != 0UL && !FitsAsLayoutScratches(chart))
                throw new OrtmChartInvalidException($"chart[{chartIndex}].layoutScratches does not fit the lanes of the chart.");
            if (chart.TwoHalves && !(chart.Mode == GameMode.Vsrg && chart.Keymode.IsDouble))
                throw new OrtmChartInvalidException($"chart[{chartIndex}].halves does not fit the lanes of the chart.");
            if (hitsoundsRaw is { } hsRaw)
                chart.Hitsounds = ParseHitsounds(hsRaw, chart.Notes.Count, chartIndex);

            NotesIdentity.Give(chart);
            return chart;
        }

        private static void ReadSong(CborReader reader, OrtmChart chart, int chartIndex)
        {
            string name = $"chart[{chartIndex}].song";
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtmChartInvalidException($"{name} must be a CBOR map.");

            var song = new DifficultySong();
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    reader.SkipValue();
                    reader.SkipValue();
                    continue;
                }
                ulong key = reader.ReadUInt64();
                switch (key)
                {
                    case 1: song.AudioName = ReadSongEntryName(reader, $"{name}.audio"); break;
                    case 2: song.PreviewTime = TimeSpan.FromTicks(ReadTickInt(reader, $"{name}.previewTime", chartLevel: true)); break;
                    case 3: song.Title = ReadTextField(reader, $"{name}.title", MaxTextBytes, chartLevel: true); break;
                    case 4: song.TitleRomanized = ReadTextField(reader, $"{name}.titleRomanized", MaxTextBytes, chartLevel: true); break;
                    case 5: song.Artist = ReadTextField(reader, $"{name}.artist", MaxTextBytes, chartLevel: true); break;
                    case 6: song.ArtistRomanized = ReadTextField(reader, $"{name}.artistRomanized", MaxTextBytes, chartLevel: true); break;
                    case 7: song.VideoName = ReadSongEntryName(reader, $"{name}.video"); break;
                    case 8: song.VideoStartTime = TimeSpan.FromTicks(ReadTickInt(reader, $"{name}.videoStart", chartLevel: true)); break;
                    default:
                    {
                        ReadOnlyMemory<byte> value = reader.ReadEncodedValue();
                        if (key <= int.MaxValue) chart.UnknownSongKeys[(int)key] = value.ToArray();
                        break;
                    }
                }
            }
            reader.ReadEndMap();
            chart.Song = song;
        }

        private static string ReadSongEntryName(CborReader reader, string fieldName)
        {
            string raw = ReadTextField(reader, fieldName, MaxEntryNameBytes, chartLevel: true);
            string? clean = ChartImportUtilities.SanitizeRelativeEntryName(raw);
            if (clean == null || !string.Equals(clean, raw, StringComparison.Ordinal) || raw.Any(char.IsControl))
                throw new OrtmChartInvalidException($"{fieldName} must be a valid relative entry name.");
            return clean;
        }

        private static void ParsePlayMap(ReadOnlyMemory<byte> playRaw, OrtmChart chart, int chartIndex, int formatMajorVersion)
        {
            var reader = DeterministicCbor.CreateReader(playRaw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);

            bool hasOd = false;
            long[]? noteStarts = null;
            byte[]? noteKeys = null;
            byte[]? noteKinds = null;
            long[]? holdLengths = null;
            byte[]? holdFlags = null;
            long[]? typingStarts = null;
            long[]? typingLengths = null;
            string[]? typingTexts = null;

            GameMode mode = GameMode.Typing;
            int? parsedKeyCount = null;
            List<OrtmScrollVelocity>? scrollVelocities = null;
            List<OrtmTimingPoint>? chartTimingPoints = null;
            LaneRole[]? laneRoles = null;

            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (chart.ExtraUnknownPlayEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                    continue;
                }
                ReadOnlyMemory<byte> keyBytes = reader.ReadEncodedValue();
                ulong key = DeterministicCbor.CreateReader(keyBytes, requireCanonical: false).ReadUInt64();
                switch (key)
                {
                    case 1:
                        chart.OverallDifficulty = ReadFiniteFloatField(reader, $"chart[{chartIndex}].play.overallDifficulty", chartLevel: true);
                        hasOd = true;
                        break;
                    case 2:
                        noteStarts = ReadDeltaTicksArray(reader, $"chart[{chartIndex}].play.noteStarts", MaxNotesPerChart);
                        break;
                    case 3:
                        noteKeys = ReadChartBytesField(reader, $"chart[{chartIndex}].play.noteKeys", MaxNotesPerChart);
                        break;
                    case 4:
                        noteKinds = ReadChartBytesField(reader, $"chart[{chartIndex}].play.noteKinds", MaxNotesPerChart);
                        break;
                    case 5:
                        holdLengths = ReadUIntTicksArray(reader, $"chart[{chartIndex}].play.holdLengths", MaxNotesPerChart, requirePositive: true);
                        break;
                    case 6:
                        holdFlags = ReadChartBytesField(reader, $"chart[{chartIndex}].play.holdFlags", MaxNotesPerChart);
                        break;
                    case 7:
                        typingStarts = ReadDeltaTicksArray(reader, $"chart[{chartIndex}].play.typingStarts", MaxTypingSectionsPerChart);
                        break;
                    case 8:
                        typingLengths = ReadUIntTicksArray(reader, $"chart[{chartIndex}].play.typingLengths", MaxTypingSectionsPerChart, requirePositive: false);
                        break;
                    case 9:
                        typingTexts = ReadChartTextArray(reader, $"chart[{chartIndex}].play.typingTexts", MaxTypingSectionsPerChart);
                        break;
                    case 10 when formatMajorVersion >= 2:
                        mode = ReadPlayMode(reader, $"chart[{chartIndex}].play.mode");
                        break;
                    case 11 when formatMajorVersion >= 2:
                        parsedKeyCount = ReadPlayKeyCount(reader, $"chart[{chartIndex}].play.keyCount");
                        break;
                    case 12 when formatMajorVersion >= 2:
                        scrollVelocities = ParseScrollVelocities(reader, $"chart[{chartIndex}].play.scrollVelocities");
                        break;
                    case 13 when formatMajorVersion >= 2:
                        chartTimingPoints = ParseTimingPoints(reader.ReadEncodedValue(), chartLevel: true, fieldName: $"chart[{chartIndex}].play.timingPoints");
                        break;
                    case 14 when formatMajorVersion >= 2:
                        laneRoles = ParseLaneRoles(reader, $"chart[{chartIndex}].play.laneRoles");
                        break;
                    default:
                    {
                        ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                        if (key <= int.MaxValue)
                            chart.UnknownPlayKeys[(int)key] = rawVal.ToArray();
                        else
                            (chart.ExtraUnknownPlayEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(keyBytes.ToArray(), rawVal.ToArray()));
                        break;
                    }
                }
            }
            reader.ReadEndMap();

            if (!hasOd)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play is missing required key 1 (overallDifficulty).");
            if (noteStarts is null)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play is missing required key 2 (noteStarts).");
            if (noteKeys is null)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play is missing required key 3 (noteKeys).");

            int effectiveKeyCount;
            ulong scratchMask = 0UL;
            if (mode == GameMode.Vsrg)
            {
                if (parsedKeyCount is null || !FormatKeys.IsValidVsrgKeyCount(parsedKeyCount.Value))
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play VSRG chart requires key 11 (keyCount) in {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}.");
                effectiveKeyCount = parsedKeyCount.Value;
                if (laneRoles != null)
                {
                    if (laneRoles.Length != effectiveKeyCount)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play laneRoles length {laneRoles.Length} does not match keyCount {effectiveKeyCount}.");
                    scratchMask = KeymodeKey.MaskFromRoles(laneRoles);
                }
            }
            else
            {
                if (parsedKeyCount is not null)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play key 11 (keyCount) is only allowed for VSRG charts.");
                if (laneRoles != null)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play key 14 (laneRoles) is only allowed for VSRG charts.");
                effectiveKeyCount = FormatKeys.KeyCount;
            }

            chart.Mode = mode;
            chart.KeyCount = effectiveKeyCount;
            chart.ScratchMask = scratchMask;
            chart.ScrollVelocities = scrollVelocities ?? new List<OrtmScrollVelocity>();
            chart.TimingPoints = chartTimingPoints;

            RebuildNotesAndTyping(chart, chartIndex, formatMajorVersion, noteStarts, noteKeys, noteKinds, holdLengths, holdFlags, typingStarts, typingLengths, typingTexts);
        }

        private static GameMode ReadPlayMode(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtmChartInvalidException($"{name} must be an unsigned integer.");
            ulong val = reader.ReadUInt64();
            return val switch
            {
                0 => GameMode.Typing,
                1 => GameMode.Vsrg,
                _ => throw new OrtmChartInvalidException($"{name} must be 0 (Typing) or 1 (VSRG), found {val}.")
            };
        }

        private static int ReadPlayKeyCount(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtmChartInvalidException($"{name} must be an unsigned integer.");
            ulong val = reader.ReadUInt64();
            if (val < KeymodeKey.MinVsrgKeyCount || val > KeymodeKey.MaxVsrgKeyCount)
                throw new OrtmChartInvalidException($"{name} must be {KeymodeKey.MinVsrgKeyCount} to {KeymodeKey.MaxVsrgKeyCount}, found {val}.");
            return (int)val;
        }

        private static List<OrtmScrollVelocity> ParseScrollVelocities(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtmChartInvalidException($"{name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count == 0)
                throw new OrtmChartInvalidException($"{name} must be non-empty when present.");
            if (count > MaxScrollVelocitiesPerChart)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} length {count} exceeds limit {MaxScrollVelocitiesPerChart}.");

            var list = new List<OrtmScrollVelocity>(count);
            Int128 cumulative = 0;
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.StartArray)
                    throw new OrtmChartInvalidException($"{name}[{i}] must be a 2-element CBOR array.");
                int elemCount = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
                if (elemCount != 2)
                    throw new OrtmChartInvalidException($"{name}[{i}] must have 2 elements, found {elemCount}.");

                if (i == 0)
                {
                    cumulative = ReadTickInt(reader, $"{name}[0][0]", chartLevel: true);
                }
                else
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                        throw new OrtmChartInvalidException($"{name}[{i}][0] delta must be a non-negative integer.");
                    cumulative += reader.ReadUInt64();
                    if (cumulative > MaxTimeMagnitudeTicks || cumulative < -MaxTimeMagnitudeTicks)
                        throw new OrtmChartInvalidException($"{name}[{i}][0] cumulative time exceeds allowed tick range.");
                }

                double mult = ReadFiniteFloatField(reader, $"{name}[{i}][1]", chartLevel: true);
                reader.ReadEndArray();
                list.Add(new OrtmScrollVelocity((long)cumulative, mult));
            }
            reader.ReadEndArray();
            return list;
        }

        private static LaneRole[] ParseLaneRoles(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtmChartInvalidException($"{name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count < KeymodeKey.MinVsrgKeyCount || count > KeymodeKey.MaxVsrgKeyCount)
                throw new OrtmChartInvalidException($"{name} length {count} must be {KeymodeKey.MinVsrgKeyCount} to {KeymodeKey.MaxVsrgKeyCount}.");

            var roles = new LaneRole[count];
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new OrtmChartInvalidException($"{name}[{i}] must be an unsigned integer (0 or 1).");
                ulong val = reader.ReadUInt64();
                if (val > 1)
                    throw new OrtmChartInvalidException($"{name}[{i}] must be 0 or 1, found {val}.");
                roles[i] = (LaneRole)val;
            }
            reader.ReadEndArray();
            return roles;
        }

        private static void RebuildNotesAndTyping(
            OrtmChart chart,
            int chartIndex,
            int formatMajorVersion,
            long[] noteStarts,
            byte[] noteKeys,
            byte[]? noteKinds,
            long[]? holdLengths,
            byte[]? holdFlags,
            long[]? typingStarts,
            long[]? typingLengths,
            string[]? typingTexts)
        {
            int noteCount = noteKeys.Length;
            if (noteStarts.Length != noteCount)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play noteStarts length {noteStarts.Length} does not match noteKeys length {noteCount}.");
            if (noteKinds != null && noteKinds.Length != noteCount)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play noteKinds length {noteKinds.Length} does not match noteKeys length {noteCount}.");

            byte maxKind = formatMajorVersion >= 2 ? (byte)OrtmNoteKind.Roll : (byte)OrtmNoteKind.Typing;
            // Holds and rolls share the two columns of long notes.
            int holdCount = 0;
            for (int i = 0; i < noteCount; i++)
            {
                if (!FormatKeys.IsValidKeyForMode(chart.Mode, chart.KeyCount, noteKeys[i]))
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play note {i} has invalid key number {noteKeys[i]} for {chart.Keymode.Label}.");
                if (noteKinds != null)
                {
                    if (noteKinds[i] > maxKind)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play note {i} has invalid kind {noteKinds[i]}.");
                    if (noteKinds[i] == (byte)OrtmNoteKind.Roll && chart.Mode != GameMode.Vsrg)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play note {i} is a roll, which only a VSRG chart can hold.");
                    if (((OrtmNoteKind)noteKinds[i]).HasLength())
                        holdCount++;
                }
            }

            if (holdCount == 0)
            {
                if (holdLengths != null || holdFlags != null)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play must omit holdLengths and holdFlags when there are no holds.");
            }
            else
            {
                if (holdLengths == null || holdLengths.Length != holdCount)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play holdLengths must have {holdCount} items.");
                if (holdFlags != null && holdFlags.Length != holdCount)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play holdFlags must have {holdCount} items.");
            }

            chart.Notes = new List<OrtmNote>(noteCount);
            int holdIdx = 0;
            for (int i = 0; i < noteCount; i++)
            {
                long start = noteStarts[i];
                var kind = noteKinds != null ? (OrtmNoteKind)noteKinds[i] : OrtmNoteKind.Tap;
                if (kind.HasLength())
                {
                    long len = holdLengths![holdIdx];
                    Int128 end = (Int128)start + len;
                    if (end > MaxTimeMagnitudeTicks || end < -MaxTimeMagnitudeTicks)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play hold {holdIdx} end time exceeds allowed tick range.");
                    byte flagByte = holdFlags != null ? holdFlags[holdIdx] : (byte)0;
                    if ((flagByte & ~0x03) != 0)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play hold {holdIdx} has reserved flag bits 0x{flagByte:X2}.");
                    if (kind == OrtmNoteKind.Roll && flagByte != 0)
                        throw new OrtmChartInvalidException($"chart[{chartIndex}].play hold {holdIdx} is a roll, which has no flags.");
                    chart.Notes.Add(new OrtmNote(start, noteKeys[i], kind, len, (OrtmHoldFlags)flagByte));
                    holdIdx++;
                }
                else
                {
                    chart.Notes.Add(new OrtmNote(start, noteKeys[i], kind));
                }
            }

            bool anyTyping = typingStarts != null || typingLengths != null || typingTexts != null;
            if (!anyTyping)
                return;

            if (typingStarts == null || typingLengths == null || typingTexts == null)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play typing columns (7, 8, 9) must be all present or all absent.");
            int tCount = typingStarts.Length;
            if (tCount == 0 || typingLengths.Length != tCount || typingTexts.Length != tCount)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].play typing columns must be non-empty and have matching lengths.");

            chart.TypingSections = new List<OrtmTypingSection>(tCount);
            for (int i = 0; i < tCount; i++)
            {
                Int128 end = (Int128)typingStarts[i] + typingLengths[i];
                if (end > MaxTimeMagnitudeTicks || end < -MaxTimeMagnitudeTicks)
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].play typing section {i} end time exceeds allowed tick range.");
                chart.TypingSections.Add(new OrtmTypingSection(typingStarts[i], typingLengths[i], typingTexts[i]));
            }
        }

        private static List<OrtmHitsoundEntry> ParseHitsounds(ReadOnlyMemory<byte> raw, int expectedNoteCount, int chartIndex)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > MaxNotesPerChart)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart[{chartIndex}].hitsounds length {count} exceeds limit {MaxNotesPerChart}.");
            if (count != expectedNoteCount)
                throw new OrtmChartInvalidException($"chart[{chartIndex}].hitsounds length {count} does not match note count {expectedNoteCount}.");

            var list = new List<OrtmHitsoundEntry>(count);
            for (int i = 0; i < count; i++)
            {
                try
                {
                    // Root map (1) -> charts (2) -> chart map (3) -> hitsounds (4).
                    list.Add(OrtmHitsoundEntry.ReadCbor(reader, currentDepth: 4, MaxCborDepth, MaxTextBytes));
                }
                catch (InvalidDataException ex) when (
                    ex.Message.StartsWith("ERR_ORTM_LIMIT_EXCEEDED", StringComparison.Ordinal) ||
                    ex.Message.StartsWith("ERR_CBOR_LIMIT_EXCEEDED", StringComparison.Ordinal) ||
                    ex.Message.StartsWith("ERR_CBOR_DEPTH_EXCEEDED", StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {ex.Message}", ex);
                }
                catch (Exception ex) when (ex is InvalidDataException or OverflowException)
                {
                    throw new OrtmChartInvalidException($"chart[{chartIndex}].hitsounds[{i}] is invalid: {ex.Message}");
                }
            }
            reader.ReadEndArray();
            return list;
        }

        private static string ReadRequiredMapText(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name, int maxBytes)
        {
            if (!known.TryGetValue(key, out var raw))
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map.cbor is missing required key {key} ({name}).");
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            return ReadTextField(reader, name, maxBytes, chartLevel: false);
        }

        private static string? ReadOptionalMapText(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name, int maxBytes)
        {
            if (!known.TryGetValue(key, out var raw)) return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            return ReadTextField(reader, name, maxBytes, chartLevel: false);
        }

        private static List<string> ReadOptionalMapTextArray(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name, int maxItemBytes)
        {
            if (!known.TryGetValue(key, out var raw)) return new List<string>();
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map key {key} ({name}) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<string>(count);
            for (int i = 0; i < count; i++)
                list.Add(ReadTextField(reader, $"{name}[{i}]", maxItemBytes, chartLevel: false));
            reader.ReadEndArray();
            return list;
        }

        private static bool ReadOptionalMapBool(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw)) return false;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.Boolean)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map key {key} ({name}) must be a boolean.");
            return reader.ReadBoolean();
        }

        private static ulong ReadOptionalMapUInt(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw)) return 0;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map key {key} ({name}) must be an unsigned integer.");
            return reader.ReadUInt64();
        }

        private static long? ReadOptionalMapTick(Dictionary<int, ReadOnlyMemory<byte>> known, int key, string name)
        {
            if (!known.TryGetValue(key, out var raw)) return null;
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            return ReadTickInt(reader, name, chartLevel: false);
        }

        private static string ReadTextField(CborReader reader, string name, int maxBytes, bool chartLevel)
        {
            if (reader.PeekState() != CborReaderState.TextString)
                throw chartLevel
                    ? new OrtmChartInvalidException($"{name} must be a CBOR text string.")
                    : new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {name} must be a CBOR text string.");
            string text = reader.ReadTextString();
            if (Encoding.UTF8.GetByteCount(text) > maxBytes)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} exceeds {maxBytes} UTF-8 bytes.");
            return text;
        }

        private static double ReadFiniteFloatField(CborReader reader, string name, bool chartLevel)
        {
            try { return DeterministicCbor.ReadFiniteDouble(reader); }
            catch (InvalidDataException ex)
            {
                throw chartLevel
                    ? new OrtmChartInvalidException($"{name} must be a finite CBOR float: {ex.Message}")
                    : new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {name} must be a finite CBOR float: {ex.Message}", ex);
            }
        }

        private static long ReadTickInt(CborReader reader, string name, bool chartLevel)
        {
            var state = reader.PeekState();
            if (state == CborReaderState.UnsignedInteger)
            {
                ulong u = reader.ReadUInt64();
                if (u > (ulong)MaxTimeMagnitudeTicks)
                    throw TickOutOfRange(name, chartLevel);
                return (long)u;
            }
            if (state == CborReaderState.NegativeInteger)
            {
                ulong neg = reader.ReadCborNegativeIntegerRepresentation();
                if (neg >= (ulong)MaxTimeMagnitudeTicks)
                    throw TickOutOfRange(name, chartLevel);
                return -1L - (long)neg;
            }
            throw chartLevel
                ? new OrtmChartInvalidException($"{name} must be a CBOR integer.")
                : new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {name} must be a CBOR integer.");
        }

        private static Exception TickOutOfRange(string name, bool chartLevel) =>
            chartLevel
                ? new OrtmChartInvalidException($"{name} exceeds tick range +/-{MaxTimeMagnitudeTicks}.")
                : new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {name} exceeds tick range +/-{MaxTimeMagnitudeTicks}.");

        private static long[] ReadDeltaTicksArray(CborReader reader, string name, int maxCount)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtmChartInvalidException($"{name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} length {count} exceeds limit {maxCount}.");

            var times = new long[count];
            Int128 cumulative = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == 0)
                {
                    cumulative = ReadTickInt(reader, $"{name}[0]", chartLevel: true);
                }
                else
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                        throw new OrtmChartInvalidException($"{name}[{i}] delta must be a non-negative integer.");
                    ulong delta = reader.ReadUInt64();
                    cumulative += delta;
                    if (cumulative > MaxTimeMagnitudeTicks || cumulative < -MaxTimeMagnitudeTicks)
                        throw new OrtmChartInvalidException($"{name}[{i}] cumulative time exceeds allowed tick range.");
                }
                times[i] = (long)cumulative;
            }
            reader.ReadEndArray();
            return times;
        }

        private static long[] ReadUIntTicksArray(CborReader reader, string name, int maxCount, bool requirePositive)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtmChartInvalidException($"{name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} length {count} exceeds limit {maxCount}.");

            var values = new long[count];
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    throw new OrtmChartInvalidException($"{name}[{i}] must be a non-negative integer.");
                ulong val = reader.ReadUInt64();
                if (requirePositive && val == 0)
                    throw new OrtmChartInvalidException($"{name}[{i}] must be greater than 0.");
                if (val > (ulong)MaxTimeMagnitudeTicks)
                    throw new OrtmChartInvalidException($"{name}[{i}] exceeds allowed tick range.");
                values[i] = (long)val;
            }
            reader.ReadEndArray();
            return values;
        }

        private static byte[] ReadChartBytesField(CborReader reader, string name, int maxLength)
        {
            if (reader.PeekState() != CborReaderState.ByteString)
                throw new OrtmChartInvalidException($"{name} must be a CBOR byte string.");
            byte[] bytes = reader.ReadByteString();
            if (bytes.Length > maxLength)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} length {bytes.Length} exceeds limit {maxLength}.");
            return bytes;
        }

        private static string[] ReadChartTextArray(CborReader reader, string name, int maxCount)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtmChartInvalidException($"{name} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > maxCount)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} length {count} exceeds limit {maxCount}.");

            var texts = new string[count];
            for (int i = 0; i < count; i++)
                texts[i] = ReadTextField(reader, $"{name}[{i}]", MaxTextBytes, chartLevel: true);
            reader.ReadEndArray();
            return texts;
        }

        /// <summary>
        /// Encodes <paramref name="map"/> into canonical deterministic <c>map.cbor</c> bytes, omitting empty/default/false
        /// optional keys, preserving unknown keys, and updating <see cref="OrtmChart.ChartHash"/> on every chart.
        /// </summary>
        public static byte[] EncodeMapCbor(OrtmMap map, IReadOnlyDictionary<int, byte[]>? unknownMapKeys = null)
        {
            ArgumentNullException.ThrowIfNull(map);
            ValidateTextForWrite(map.Title ?? "", "title", MaxTextBytes);
            ValidateTextForWrite(map.Artist ?? "", "artist", MaxTextBytes);
            ValidateTextForWrite(map.Mapper ?? "", "mapper", MaxTextBytes);
            if (string.IsNullOrEmpty(map.Audio))
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map audio entry name cannot be empty.");
            ValidateTextForWrite(map.Audio, "audio", MaxEntryNameBytes);
            if (map.TimingPoints.Count == 0)
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map must contain at least one timing point.");
            if (map.TimingPoints.Count > MaxTimingPoints)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: timing point count {map.TimingPoints.Count} exceeds limit {MaxTimingPoints}.");
            if (map.Charts.Count == 0)
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map must contain at least one chart.");
            if (map.Charts.Count > MaxCharts)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart count {map.Charts.Count} exceeds limit {MaxCharts}.");

            byte[] timingPointsBytes = EncodeTimingPoints(map.TimingPoints);
            var playMaps = new byte[map.Charts.Count][];
            bool requiresV2 = false;
            for (int i = 0; i < map.Charts.Count; i++)
            {
                var chart = map.Charts[i] ?? throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}] is null.");
                if (PlayRequiresV2(chart.Play))
                    requiresV2 = true;
                playMaps[i] = EncodePlayMap(chart.Play, i);
                NotesIdentity.Give(chart);
            }

            int majorToWrite = requiresV2 && map.FormatMajorVersion <= 1
                ? MaxSupportedMajorVersion
                : Math.Max(map.FormatMajorVersion, 0);
            int minorToWrite = requiresV2 && map.FormatMajorVersion <= 1
                ? CurrentMinorVersion
                : Math.Max(map.FormatMinorVersion, 0);
            if (map.AudioReader != AudioReader.Default)
                minorToWrite = Math.Max(minorToWrite, AudioReaderMinorVersion);
            if (map.Charts.Any(c => c.TwoHalves || c.LayoutScratchMask != 0UL))
                minorToWrite = Math.Max(minorToWrite, LaneLayoutMinorVersion);
            if (map.Charts.Any(c => c.Play.Notes.Any(n => n.Kind == OrtmNoteKind.Roll)))
                minorToWrite = Math.Max(minorToWrite, RollMinorVersion);

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(20)
            {
                (0, w => { w.WriteStartArray(2); w.WriteUInt64((ulong)majorToWrite); w.WriteUInt64((ulong)minorToWrite); w.WriteEndArray(); }),
                (1, w => w.WriteTextString(map.Title ?? "")),
                (3, w => w.WriteTextString(map.Artist ?? "")),
                (5, w => w.WriteTextString(map.Mapper ?? "")),
                (12, w => w.WriteTextString(map.Audio)),
                (17, w => w.WriteEncodedValue(timingPointsBytes)),
                (18, w => WriteChartsArray(w, map.Charts, playMaps))
            };

            AddOptionalText(fields, 2, map.TitleRomanized, "titleRomanized", MaxTextBytes);
            AddOptionalText(fields, 4, map.ArtistRomanized, "artistRomanized", MaxTextBytes);
            AddOptionalText(fields, 6, map.Source, "source", MaxTextBytes);
            AddOptionalText(fields, 7, map.Description, "description", MaxTextBytes);
            if (map.Tags is { Count: > 0 })
            {
                foreach (string t in map.Tags) ValidateTextForWrite(t ?? "", "tags", MaxTextBytes);
                fields.Add((8, w => WriteStringArray(w, map.Tags)));
            }
            AddOptionalText(fields, 9, map.Language, "language", MaxTextBytes);
            if (map.Explicit)
                fields.Add((10, w => w.WriteBoolean(true)));
            AddOptionalText(fields, 11, map.OnlineId, "onlineId", MaxTextBytes);
            if (map.Backgrounds is { Count: > 0 })
            {
                foreach (string bg in map.Backgrounds) ValidateTextForWrite(bg ?? "", "backgrounds", MaxEntryNameBytes);
                fields.Add((13, w => WriteStringArray(w, map.Backgrounds)));
            }
            if (!string.IsNullOrEmpty(map.Video))
            {
                ValidateTextForWrite(map.Video, "video", MaxEntryNameBytes);
                fields.Add((14, w => w.WriteTextString(map.Video)));
                if (map.VideoStartTicks is long vs)
                {
                    ValidateTickRange(vs, "videoStart");
                    fields.Add((15, w => w.WriteInt64(vs)));
                }
            }
            if (map.PreviewTimeTicks is long pt && pt > 0)
            {
                ValidateTickRange(pt, "previewTime");
                fields.Add((16, w => w.WriteInt64(pt)));
            }
            if (map.AudioReader != AudioReader.Default)
                fields.Add((19, w => w.WriteUInt64((ulong)map.AudioReader)));

            byte[] encoded = DeterministicCbor.Encode(w =>
                DeterministicCbor.WriteSortedUIntMap(w, fields, ToUIntUnknowns(unknownMapKeys), map.ExtraUnknownMapEntries));

            if (encoded.Length > MaxMapCborBytes)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: encoded {MapEntryName} size {encoded.Length} exceeds {MaxMapCborBytes} bytes.");
            return encoded;
        }

        /// <summary>
        /// Writes <paramref name="map"/> into <paramref name="assets"/> as <c>map.cbor</c> and saves the archive atomically
        /// to <paramref name="outputPath"/>, preserving untouched entries including <c>storyboard/*</c> and unknown entries.
        /// </summary>
        public static void Write(
            string outputPath,
            OrtmMap map,
            PackageArchive assets,
            IReadOnlyDictionary<int, byte[]>? unknownMapKeys = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            ArgumentNullException.ThrowIfNull(map);
            ArgumentNullException.ThrowIfNull(assets);

            byte[] mapCbor = EncodeMapCbor(map, unknownMapKeys);
            if (!assets.Contains(map.Audio))
                throw new InvalidDataException($"ERR_ORTM_ENTRY_MISSING: audio entry '{map.Audio}' is missing from assets package.");

            assets.SetEntry(MapEntryName, mapCbor, CompressionLevel.Optimal);
            assets.Save(outputPath);
        }

        internal static bool PlayRequiresV2(OrtmPlay play)
        {
            if (play.Mode != GameMode.Typing || play.ScratchMask != 0UL)
                return true;
            if (play.ScrollVelocities is { Count: > 0 })
                return true;
            if (play.TimingPoints != null)
                return true;
            var notes = play.Notes;
            for (int i = 0; i < notes.Count; i++)
            {
                if (notes[i].Kind is OrtmNoteKind.Mine or OrtmNoteKind.Roll)
                    return true;
            }
            return false;
        }

        internal static byte[] EncodeTimingPoints(IReadOnlyList<OrtmTimingPoint> points)
        {
            return DeterministicCbor.Encode(w =>
            {
                w.WriteStartArray(points.Count);
                for (int i = 0; i < points.Count; i++)
                {
                    var tp = points[i] ?? throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: timingPoints[{i}] is null.");
                    ValidateTickRange(tp.TimeTicks, $"timingPoints[{i}].time");
                    if (i > 0 && tp.TimeTicks < points[i - 1].TimeTicks)
                        throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: timingPoints[{i}].time precedes previous point.");
                    if (!double.IsFinite(tp.Bpm) || tp.Bpm < 0.0)
                        throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: timingPoints[{i}].bpm must be finite and >= 0.");
                    if (tp.MeterNumerator < 1 || tp.MeterDenominator < 1)
                        throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: timingPoints[{i}].meter values must be >= 1.");

                    var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(5)
                    {
                        (1, cw => cw.WriteInt64(tp.TimeTicks)),
                        (2, cw => DeterministicCbor.WriteFiniteDouble(cw, tp.Bpm))
                    };
                    if (tp.MeterNumerator != 4 || tp.MeterDenominator != 4)
                    {
                        int num = tp.MeterNumerator, den = tp.MeterDenominator;
                        fields.Add((3, cw => { cw.WriteStartArray(2); cw.WriteUInt64((ulong)num); cw.WriteUInt64((ulong)den); cw.WriteEndArray(); }));
                    }
                    if (tp.ExactSeconds is double exact)
                    {
                        if (!double.IsFinite(exact))
                            throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: timingPoints[{i}].exactSeconds must be finite.");
                        double normExact = DeterministicCbor.NormalizeFloat(exact);
                        if (normExact != tp.TimeTicks / (double)TimeSpan.TicksPerSecond)
                            fields.Add((4, cw => DeterministicCbor.WriteFiniteDouble(cw, normExact)));
                    }
                    if (tp.SecondsOnly)
                        fields.Add((5, cw => cw.WriteBoolean(true)));

                    DeterministicCbor.WriteSortedUIntMap(w, fields, ToUIntUnknowns(tp.UnknownKeys), tp.ExtraUnknownEntries);
                }
                w.WriteEndArray();
            });
        }

        private static void WriteChartsArray(CborWriter writer, List<OrtmChart> charts, byte[][] playMaps)
        {
            writer.WriteStartArray(charts.Count);
            for (int i = 0; i < charts.Count; i++)
            {
                var chart = charts[i] ?? throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}] is null.");
                ValidateTextForWrite(chart.Name ?? "", $"chart[{i}].name", MaxTextBytes);

                var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(5)
                {
                    (1, cw => cw.WriteTextString(chart.Name ?? "")),
                    (4, cw => cw.WriteEncodedValue(playMaps[i]))
                };
                AddOptionalText(fields, 2, chart.OnlineId, $"chart[{i}].onlineId", MaxTextBytes);
                AddOptionalText(fields, 3, chart.Background, $"chart[{i}].background", MaxEntryNameBytes);
                AddSong(fields, chart, i);

                if (chart.TwoHalves)
                {
                    if (chart.Mode != GameMode.Vsrg || !KeymodeKey.Double(chart.KeyCount, chart.ScratchMask | chart.LayoutScratchMask).IsDouble)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}] does not have two halves in its lanes.");
                    fields.Add((6, cw => cw.WriteUInt64(2)));
                }

                if (chart.LayoutScratchMask != 0UL)
                {
                    if (!FitsAsLayoutScratches(chart))
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}].layoutScratches does not fit the lanes of the chart.");
                    ulong scratches = chart.LayoutScratchMask;
                    fields.Add((7, cw => cw.WriteUInt64(scratches)));
                }

                if (!string.IsNullOrEmpty(chart.SourceFileSha256))
                {
                    if (!NotesIdentity.IsValidHex(chart.SourceFileSha256))
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}].sourceFileSha256 must be 64 lowercase hex characters.");
                    AddOptionalText(fields, 8, chart.SourceFileSha256, $"chart[{i}].sourceFileSha256", MaxTextBytes);
                }
                AddOptionalText(fields, 9, chart.ReadingVersion, $"chart[{i}].readingVersion", MaxTextBytes);
                AddOptionalText(fields, 10, chart.SourceChart, $"chart[{i}].sourceChart", MaxTextBytes);
                if (!string.IsNullOrEmpty(chart.BmsMd5))
                {
                    if (!ChartReading.IsValidMd5Hex(chart.BmsMd5))
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}].bmsMd5 must be 32 lowercase hex characters.");
                    AddOptionalText(fields, 11, chart.BmsMd5, $"chart[{i}].bmsMd5", MaxTextBytes);
                }

                if (chart.Hitsounds is { Count: > 0 } hs && hs.Any(h => h != null && h.Kind != OrtmHitsoundValueKind.Null))
                {
                    if (hs.Count != chart.Notes.Count)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{i}].hitsounds count {hs.Count} does not match note count {chart.Notes.Count}.");
                    fields.Add((5, cw =>
                    {
                        cw.WriteStartArray(hs.Count);
                        for (int j = 0; j < hs.Count; j++)
                            (hs[j] ?? OrtmHitsoundEntry.Null).WriteCbor(cw, currentDepth: 4, MaxCborDepth, MaxTextBytes);
                        cw.WriteEndArray();
                    }));
                }

                DeterministicCbor.WriteSortedUIntMap(writer, fields, ToUIntUnknowns(chart.UnknownChartKeys), chart.ExtraUnknownChartEntries);
            }
            writer.WriteEndArray();
        }

        // Left out when the chart has nothing of its own, so a map of one song is written as it always was.
        private static void AddSong(List<(ulong Key, Action<CborWriter> WriteValue)> fields, OrtmChart chart, int chartIndex)
        {
            if (chart.Song is not { } song) return;
            var own = new List<(ulong Key, Action<CborWriter> WriteValue)>(8);
            string name = $"chart[{chartIndex}].song";
            AddOptionalText(own, 1, song.AudioName, $"{name}.audio", MaxEntryNameBytes);
            // A preview point without a music file of its own has no song to be a place in.
            if (!string.IsNullOrEmpty(song.AudioName))
                AddOptionalTick(own, 2, song.PreviewTime > TimeSpan.Zero ? song.PreviewTime : null, $"{name}.previewTime");
            AddOptionalText(own, 3, song.Title, $"{name}.title", MaxTextBytes);
            AddOptionalText(own, 4, song.TitleRomanized, $"{name}.titleRomanized", MaxTextBytes);
            AddOptionalText(own, 5, song.Artist, $"{name}.artist", MaxTextBytes);
            AddOptionalText(own, 6, song.ArtistRomanized, $"{name}.artistRomanized", MaxTextBytes);
            AddOptionalText(own, 7, song.VideoName, $"{name}.video", MaxEntryNameBytes);
            if (!string.IsNullOrEmpty(song.VideoName))
                AddOptionalTick(own, 8, song.VideoStartTime, $"{name}.videoStart");
            if (own.Count == 0 && chart.UnknownSongKeys.Count == 0) return;

            fields.Add((ChartSongKey, cw => DeterministicCbor.WriteSortedUIntMap(cw, own, ToUIntUnknowns(chart.UnknownSongKeys), null)));
        }

        private static void AddOptionalTick(List<(ulong Key, Action<CborWriter> WriteValue)> fields, ulong key, TimeSpan? value, string name)
        {
            if (value is not TimeSpan time) return;
            ValidateTickRange(time.Ticks, name);
            fields.Add((key, w => w.WriteInt64(time.Ticks)));
        }

        // Scratches beside the play map stand only for a lane chart whose play map names none.
        private static bool FitsAsLayoutScratches(OrtmChart chart) =>
            chart.Mode == GameMode.Vsrg && chart.ScratchMask == 0UL && chart.Keymode.IsValid;

        internal static byte[] EncodePlayMap(OrtmPlay play, int chartIndex = 0)
        {
            if (play == null)
                throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].play is null.");
            if (!double.IsFinite(play.OverallDifficulty))
                throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].overallDifficulty must be finite.");
            if (play.Mode == GameMode.Typing)
            {
                if (play.KeyCount != FormatKeys.KeyCount)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}] typing chart must have keyCount {FormatKeys.KeyCount}, found {play.KeyCount}.");
                if (play.ScratchMask != 0UL)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}] typing chart cannot set scratchMask.");
            }
            else if (play.Mode == GameMode.Vsrg)
            {
                if (!play.Keymode.IsValid)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}] has invalid VSRG keymode (keyCount={play.KeyCount}, scratchMask=0x{play.ScratchMask:X}).");
            }
            else
            {
                throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}] has unknown game mode {(byte)play.Mode}.");
            }

            var notes = play.Notes ?? new List<OrtmNote>();
            var typingSections = play.TypingSections ?? new List<OrtmTypingSection>();
            if (notes.Count > MaxNotesPerChart)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart[{chartIndex}] note count {notes.Count} exceeds limit {MaxNotesPerChart}.");
            if (typingSections.Count > MaxTypingSectionsPerChart)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart[{chartIndex}] typing section count {typingSections.Count} exceeds limit {MaxTypingSectionsPerChart}.");

            int noteCount = notes.Count;
            var noteKeys = new byte[noteCount];
            var noteKinds = new byte[noteCount];
            bool anyNonTap = false;
            var holdLengths = new List<ulong>();
            var holdFlags = new List<byte>();
            bool anyHoldFlag = false;

            for (int i = 0; i < noteCount; i++)
            {
                var n = notes[i];
                ValidateTickRange(n.StartTicks, $"chart[{chartIndex}].notes[{i}].start");
                if (i > 0 && n.StartTicks < notes[i - 1].StartTicks)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] start time precedes previous note.");
                if (!FormatKeys.IsValidKeyForMode(play.Mode, play.KeyCount, n.Key))
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] has invalid key {n.Key} for {play.Keymode.Label}.");
                if ((byte)n.Kind > (byte)OrtmNoteKind.Roll)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] has invalid kind {n.Kind}.");
                if (n.Kind == OrtmNoteKind.Roll && play.Mode != GameMode.Vsrg)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] is a roll, which only a VSRG chart can hold.");
                if (n.Kind == OrtmNoteKind.Roll && n.HoldFlags != OrtmHoldFlags.None)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] is a roll, which has no flags.");

                noteKeys[i] = n.Key;
                noteKinds[i] = (byte)n.Kind;
                if (n.Kind != OrtmNoteKind.Tap) anyNonTap = true;
                if (n.Kind.HasLength())
                {
                    if (n.HoldLengthTicks <= 0)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] hold length must be > 0.");
                    Int128 end = (Int128)n.StartTicks + n.HoldLengthTicks;
                    if (end > MaxTimeMagnitudeTicks || end < -MaxTimeMagnitudeTicks)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] hold end exceeds tick range.");
                    byte flagByte = (byte)n.HoldFlags;
                    if ((flagByte & ~0x03) != 0)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].notes[{i}] has reserved hold flag bits.");
                    holdLengths.Add((ulong)n.HoldLengthTicks);
                    holdFlags.Add(flagByte);
                    if (flagByte != 0) anyHoldFlag = true;
                }
            }

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(14)
            {
                (1, w => DeterministicCbor.WriteFiniteDouble(w, play.OverallDifficulty)),
                (2, w => WriteNoteStartDeltas(w, notes)),
                (3, w => w.WriteByteString(noteKeys))
            };
            if (anyNonTap) fields.Add((4, w => w.WriteByteString(noteKinds)));
            if (holdLengths.Count > 0)
            {
                fields.Add((5, w => { w.WriteStartArray(holdLengths.Count); foreach (ulong hl in holdLengths) w.WriteUInt64(hl); w.WriteEndArray(); }));
                if (anyHoldFlag)
                    fields.Add((6, w => w.WriteByteString(holdFlags.ToArray())));
            }
            if (typingSections.Count > 0)
                AddTypingPlayFields(fields, typingSections, chartIndex);

            if (play.Mode == GameMode.Vsrg)
            {
                fields.Add((10, w => w.WriteUInt64((byte)GameMode.Vsrg)));
                fields.Add((11, w => w.WriteUInt64((ulong)play.KeyCount)));
            }

            if (play.ScrollVelocities is { Count: > 0 } svs)
            {
                if (svs.Count > MaxScrollVelocitiesPerChart)
                    throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart[{chartIndex}] scroll velocity count {svs.Count} exceeds limit {MaxScrollVelocitiesPerChart}.");
                for (int i = 0; i < svs.Count; i++)
                {
                    ValidateTickRange(svs[i].TimeTicks, $"chart[{chartIndex}].scrollVelocities[{i}].time");
                    if (i > 0 && svs[i].TimeTicks < svs[i - 1].TimeTicks)
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].scrollVelocities[{i}] time precedes previous point.");
                    if (!double.IsFinite(svs[i].Multiplier))
                        throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].scrollVelocities[{i}].multiplier must be finite.");
                }
                fields.Add((12, w => WriteScrollVelocities(w, svs)));
            }

            if (play.TimingPoints is { } chartTiming)
            {
                if (chartTiming.Count == 0)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].timingPoints must contain at least one timing point when present.");
                if (chartTiming.Count > MaxTimingPoints)
                    throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: chart[{chartIndex}] timing point count {chartTiming.Count} exceeds limit {MaxTimingPoints}.");
                byte[] chartTimingBytes = EncodeTimingPoints(chartTiming);
                fields.Add((13, w => w.WriteEncodedValue(chartTimingBytes)));
            }

            if (play.Mode == GameMode.Vsrg && play.ScratchMask != 0UL)
            {
                LaneRole[] roles = KeymodeKey.RolesFromMask(play.KeyCount, play.ScratchMask);
                fields.Add((14, w =>
                {
                    w.WriteStartArray(roles.Length);
                    for (int i = 0; i < roles.Length; i++)
                        w.WriteUInt64((byte)roles[i]);
                    w.WriteEndArray();
                }));
            }

            return DeterministicCbor.Encode(w =>
                DeterministicCbor.WriteSortedUIntMap(w, fields, ToUIntUnknowns(play.UnknownPlayKeys), play.ExtraUnknownPlayEntries));
        }

        private static void WriteScrollVelocities(CborWriter writer, IReadOnlyList<OrtmScrollVelocity> points)
        {
            writer.WriteStartArray(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                writer.WriteStartArray(2);
                if (i == 0)
                    writer.WriteInt64(points[0].TimeTicks);
                else
                    writer.WriteUInt64((ulong)((Int128)points[i].TimeTicks - points[i - 1].TimeTicks));
                DeterministicCbor.WriteFiniteDouble(writer, points[i].Multiplier);
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }

        private static void WriteNoteStartDeltas(CborWriter writer, List<OrtmNote> notes)
        {
            writer.WriteStartArray(notes.Count);
            for (int i = 0; i < notes.Count; i++)
            {
                if (i == 0)
                    writer.WriteInt64(notes[0].StartTicks);
                else
                    writer.WriteUInt64((ulong)((Int128)notes[i].StartTicks - notes[i - 1].StartTicks));
            }
            writer.WriteEndArray();
        }

        private static void AddTypingPlayFields(
            List<(ulong Key, Action<CborWriter> WriteValue)> fields,
            List<OrtmTypingSection> sections,
            int chartIndex)
        {
            for (int i = 0; i < sections.Count; i++)
            {
                var s = sections[i];
                ValidateTickRange(s.StartTicks, $"chart[{chartIndex}].typingSections[{i}].start");
                if (i > 0 && s.StartTicks < sections[i - 1].StartTicks)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].typingSections[{i}] start precedes previous section.");
                if (s.LengthTicks < 0)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].typingSections[{i}] length cannot be negative.");
                Int128 end = (Int128)s.StartTicks + s.LengthTicks;
                if (end > MaxTimeMagnitudeTicks || end < -MaxTimeMagnitudeTicks)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart[{chartIndex}].typingSections[{i}] end exceeds tick range.");
                ValidateTextForWrite(s.Text ?? "", $"chart[{chartIndex}].typingSections[{i}].text", MaxTextBytes);
            }

            fields.Add((7, w =>
            {
                w.WriteStartArray(sections.Count);
                for (int i = 0; i < sections.Count; i++)
                {
                    if (i == 0) w.WriteInt64(sections[0].StartTicks);
                    else w.WriteUInt64((ulong)((Int128)sections[i].StartTicks - sections[i - 1].StartTicks));
                }
                w.WriteEndArray();
            }));
            fields.Add((8, w =>
            {
                w.WriteStartArray(sections.Count);
                for (int i = 0; i < sections.Count; i++) w.WriteUInt64((ulong)sections[i].LengthTicks);
                w.WriteEndArray();
            }));
            fields.Add((9, w =>
            {
                w.WriteStartArray(sections.Count);
                for (int i = 0; i < sections.Count; i++) w.WriteTextString(sections[i].Text ?? "");
                w.WriteEndArray();
            }));
        }

        private static void AddOptionalText(
            List<(ulong Key, Action<CborWriter> WriteValue)> fields,
            ulong key,
            string? value,
            string name,
            int maxBytes)
        {
            if (string.IsNullOrEmpty(value)) return;
            ValidateTextForWrite(value, name, maxBytes);
            fields.Add((key, w => w.WriteTextString(value)));
        }

        private static void WriteStringArray(CborWriter writer, IReadOnlyList<string> values)
        {
            writer.WriteStartArray(values.Count);
            for (int i = 0; i < values.Count; i++)
                writer.WriteTextString(values[i] ?? "");
            writer.WriteEndArray();
        }

        private static void ValidateTextForWrite(string value, string name, int maxBytes)
        {
            if (Encoding.UTF8.GetByteCount(value) > maxBytes)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: {name} exceeds {maxBytes} UTF-8 bytes.");
        }

        private static void ValidateTickRange(long ticks, string name)
        {
            if (ticks > MaxTimeMagnitudeTicks || ticks < -MaxTimeMagnitudeTicks)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: {name} exceeds tick range +/-{MaxTimeMagnitudeTicks}.");
        }

        private static Dictionary<ulong, ReadOnlyMemory<byte>>? ToUIntUnknowns(IReadOnlyDictionary<int, byte[]>? unknowns)
        {
            if (unknowns == null || unknowns.Count == 0) return null;
            var dict = new Dictionary<ulong, ReadOnlyMemory<byte>>(unknowns.Count);
            foreach (var (k, v) in unknowns)
            {
                if (k < 0)
                    throw new ArgumentException($"ERR_ORTM_FIELD_INVALID: unknown key {k} cannot be negative.");
                dict[(ulong)k] = v;
            }
            return dict;
        }

        /// <summary>
        /// Projects a validated <see cref="OrtmReadResult"/> onto OpenRT's <see cref="BeatmapSet"/> runtime model.
        /// When <paramref name="loadNotes"/> is false, difficulty summaries (counts and length) are populated while
        /// note and typing-section lists are cleared to match lazy archive loading.
        /// </summary>
        public static BeatmapSet ToBeatmapSet(OrtmReadResult result, string archivePath, bool loadNotes = false)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);

            var map = result.Map;
            string fullPath = Path.GetFullPath(archivePath);
            var missing = result.MissingAssetNames;
            var timingPoints = BuildBeatmapTimingPoints(map.TimingPoints);
            string? resolvedMapBg = map.Backgrounds.FirstOrDefault(bg => !string.IsNullOrEmpty(bg) && !missing.Contains(bg));

            var meta = new BeatmapMeta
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

            var set = new BeatmapSet
            {
                ArchivePath = fullPath,
                FolderPath = Path.GetDirectoryName(fullPath) ?? "",
                SourceKind = 1,
                HasStoryboard = result.HasStoryboard,
                Meta = meta,
                SetKey = string.IsNullOrEmpty(map.OnlineId) ? Path.GetFileNameWithoutExtension(fullPath) : map.OnlineId,
                AudioEntryName = !string.IsNullOrEmpty(map.Audio) && !missing.Contains(map.Audio) ? map.Audio : null,
                BackgroundEntryName = resolvedMapBg,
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
                set.Difficulties.Add(BuildBeatmapDifficulty(chart, i, set, timingPoints, resolvedMapBg, missing, loadNotes));
            }

            return set;
        }

        /// <summary>
        /// Loads one chart from an <c>.ortm</c> package with full notes, typing sections, and timing points, unpacking only
        /// <c>map.cbor</c>.
        /// </summary>
        public static BeatmapDifficulty? LoadDifficulty(string archivePath, int chartIndex, BeatmapSet? parentSet = null)
        {
            if (string.IsNullOrWhiteSpace(archivePath) || chartIndex < 0)
                return null;
            try
            {
                using var files = OpenFiles(archivePath);
                var result = Read(files);
                if (chartIndex >= result.Map.Charts.Count)
                    return null;

                var timingPoints = parentSet is { TimingPoints.Count: > 0 }
                    ? new List<TimingPoint>(parentSet.TimingPoints)
                    : BuildBeatmapTimingPoints(result.Map.TimingPoints);
                var missing = result.MissingAssetNames;
                string? fallbackBg = parentSet?.BackgroundEntryName
                    ?? result.Map.Backgrounds.FirstOrDefault(bg => !string.IsNullOrEmpty(bg) && !missing.Contains(bg));

                // The map is read here anyway, so loading the set's music need not read it again.
                if (parentSet != null) parentSet.AudioReader ??= new(result.Map.AudioReader);

                return BuildBeatmapDifficulty(result.Map.Charts[chartIndex], chartIndex, parentSet, timingPoints, fallbackBg, missing, loadNotes: true);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_LOAD_DIFFICULTY_FAILED: failed to load chart {chartIndex} from {archivePath}: {ex.Message}");
                return null;
            }
        }

        /// <summary>Extracts a single named entry from an <c>.ortm</c> package atomically to <paramref name="destinationPath"/>.</summary>
        public static bool TryExtractAsset(string archivePath, string entryName, string destinationPath)
        {
            if (string.IsNullOrWhiteSpace(archivePath) || string.IsNullOrEmpty(entryName) || string.IsNullOrWhiteSpace(destinationPath))
                return false;

            try
            {
                using var files = SongFiles.OpenPackage(archivePath);
                return TryExtractAsset(files, entryName, destinationPath);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_EXTRACT_ASSET_FAILED: failed to extract '{entryName}' from {archivePath}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// <see cref="TryExtractAsset(string, string, string)"/> from a package that is open already, for several entries of
        /// one package.
        /// </summary>
        internal static bool TryExtractAsset(ISongFiles files, string entryName, string destinationPath)
        {
            if (string.IsNullOrEmpty(entryName) || string.IsNullOrWhiteSpace(destinationPath))
                return false;

            try
            {
                string fullDest = Path.GetFullPath(destinationPath);
                if (files.Find(entryName) is not { } file || file.Name != entryName)
                    return false;

                string? directory = Path.GetDirectoryName(fullDest);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                SongFiles.Extract(file, fullDest, PackageArchive.MaxUnpackedBytes, flushToDisk: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Console.WriteLine($"[WARN] ERR_ORTM_EXTRACT_ASSET_FAILED: failed to extract '{entryName}' from {files.Name}: {ex.Message}");
                return false;
            }
        }

        internal static List<TimingPoint> BuildBeatmapTimingPoints(IReadOnlyList<OrtmTimingPoint> points)
        {
            var result = new List<TimingPoint>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                var tp = points[i];
                var time = TimeSpan.FromTicks(tp.TimeTicks);
                result.Add(new TimingPoint
                {
                    Time = time,
                    Offset = tp.SecondsOnly ? null : time,
                    TimeSeconds = tp.ExactSeconds ?? (tp.TimeTicks / (double)TimeSpan.TicksPerSecond),
                    Bpm = tp.Bpm,
                    TimeSignature = new[] { tp.MeterNumerator, tp.MeterDenominator }
                });
            }
            return result;
        }

        internal static BeatmapDifficulty BuildBeatmapDifficulty(
            OrtmChart chart,
            int chartIndex,
            BeatmapSet? parentSet,
            List<TimingPoint> timingPoints,
            string? fallbackBg,
            HashSet<string> missingAssets,
            bool loadNotes)
        {
            bool isVsrg = chart.Mode == GameMode.Vsrg;
            string? chartBg = !string.IsNullOrEmpty(chart.Background) && !missingAssets.Contains(chart.Background)
                ? chart.Background
                : fallbackBg;

            var effectiveTiming = chart.TimingPoints != null ? BuildBeatmapTimingPoints(chart.TimingPoints) : timingPoints;
            // The paths belong to the set the difficulty goes into, so it gets a copy.
            var song = chart.Song?.Copy();
            // Naming the map's own file is not a song of the chart's own.
            string? setAudio = parentSet?.AudioEntryName ?? parentSet?.Meta.AudioFile;
            if (song != null && song.AudioName is { Length: > 0 } && song.AudioName == setAudio)
                song.AudioName = null;
            if (song != null && song.AudioName is { Length: > 0 } ownAudio && missingAssets.Contains(ownAudio))
                song.AudioMissing = true;
            if (song != null && song.Id.Length > 0 && timingPoints.Count > 0 && effectiveTiming.Count > 0
                && effectiveTiming[0].Bpm != timingPoints[0].Bpm)
                song.Bpm = effectiveTiming[0].Bpm;

            var diff = new BeatmapDifficulty
            {
                Song = song,
                DiffId = chart.OnlineId ?? "",
                ChartHash = chart.ChartHash,
                FirstTicks = chart.FirstTicks,
                SourceFileSha256 = chart.SourceFileSha256 ?? "",
                ReadingVersion = chart.ReadingVersion ?? "",
                SourceChart = chart.SourceChart ?? "",
                BmsMd5 = chart.BmsMd5 ?? "",
                // The rating takes the timing from the set.
                RatingHash = RatingHash.Of(chart, parentSet?.Meta ?? new BeatmapMeta { TimingPoints = timingPoints }),
                HasNoIdentity = chart.ChartHash.Length == 0,
                Name = chart.Name,
                OverallDifficulty = chart.OverallDifficulty,
                BgFile = chart.Background,
                CustomKeysEnabled = false,
                Mode = chart.Mode,
                KeyCount = isVsrg ? chart.KeyCount : FormatKeys.KeyCount,
                ScratchMask = isVsrg ? chart.ScratchMask | chart.LayoutScratchMask : 0UL,
                TwoHalves = isVsrg && chart.TwoHalves,
                HasUnknownPlayData = chart.Play.HasUnknownKeys,
                ParentSet = parentSet,
                EntryName = $"chart:{chartIndex}",
                BackgroundEntryName = chartBg
            };
            if (!isVsrg)
            {
                foreach (var n in chart.Notes)
                {
                    if (n.Key >= 30 && n.Key <= 39) diff.NumberRowEnabled = true;
                    else if (n.Key == FormatKeys.SpaceKey) diff.SpacebarEnabled = true;
                }
            }

            if (loadNotes) LoadNotes(diff, chart, timingPoints);
            else SummarizeListed(diff, chart);
            return diff;
        }

        private static void LoadNotes(BeatmapDifficulty diff, OrtmChart chart, List<TimingPoint> timingPoints)
        {
            bool isVsrg = chart.Mode == GameMode.Vsrg;
            var notes = new List<HitNote>(chart.Notes.Count);
            int[]? ranks = NotesIdentity.RanksOf(JudgedChart.From(chart.Play));
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var n = chart.Notes[i];
                var hit = new HitNote
                {
                    Column = n.Key,
                    JudgingRank = ranks?[i] ?? 0,
                    Key = isVsrg ? "" : FormatKeys.ToRtmKey(n.Key),
                    TypeString = NoteKindToRtmType(n.Kind),
                    Sound = n.Sound,
                    Hitsound = chart.Hitsounds != null && i < chart.Hitsounds.Count ? ToNoteHitsound(chart.Hitsounds[i]) : null
                };
                if (n.Kind.HasLength())
                {
                    hit.RawStartTime = TimeSpan.FromTicks(n.StartTicks);
                    hit.EndTime = TimeSpan.FromTicks(n.EndTicks);
                    hit.CatchStart = (n.HoldFlags & OrtmHoldFlags.CatchStart) != 0;
                    hit.CatchEnd = (n.HoldFlags & OrtmHoldFlags.CatchEnd) != 0;
                }
                else
                {
                    hit.Time = TimeSpan.FromTicks(n.StartTicks);
                }
                notes.Add(hit);
            }

            var sections = new List<TypingSection>(chart.TypingSections.Count);
            for (int i = 0; i < chart.TypingSections.Count; i++)
            {
                var s = chart.TypingSections[i];
                sections.Add(new TypingSection
                {
                    Text = s.Text,
                    StartTime = TimeSpan.FromTicks(s.StartTicks),
                    EndTime = TimeSpan.FromTicks(s.EndTicks)
                });
            }

            var scrollVelocities = new List<ScrollVelocityPoint>(chart.ScrollVelocities.Count);
            for (int i = 0; i < chart.ScrollVelocities.Count; i++)
            {
                var sv = chart.ScrollVelocities[i];
                scrollVelocities.Add(new ScrollVelocityPoint(sv.TimeTicks, sv.Multiplier));
            }

            diff.ChartTimingPoints = chart.TimingPoints != null ? BuildBeatmapTimingPoints(chart.TimingPoints) : null;
            diff.TimingPoints = new List<TimingPoint>(diff.ChartTimingPoints ?? timingPoints);
            diff.ScrollVelocities = scrollVelocities;
            diff.BeatAnchors = chart.BeatAnchors;
            diff.Notes = notes;
            diff.TypingSections = sections;
            diff.Sounds = chart.Sounds;
            diff.BackgroundSounds = chart.BackgroundSounds;
            diff.PlaysNoMusic = chart.PlaysNoMusic;
            diff.Summarize();
            diff.IsLoaded = true;
        }

        /// <summary>
        /// The counts and length of a chart that is only listed, the same as <see cref="BeatmapDifficulty.Summarize"/> gives
        /// its loaded notes, without making them: a library lists every chart, and keeps nothing of its notes.
        /// </summary>
        private static void SummarizeListed(BeatmapDifficulty diff, OrtmChart chart)
        {
            bool isVsrg = chart.Mode == GameMode.Vsrg;
            int taps = 0, holds = 0, catches = 0, mines = 0, rolls = 0;
            long end = 0;
            foreach (var n in chart.Notes)
            {
                // A key no chart can have is refused here as when the notes are loaded.
                if (!isVsrg) FormatKeys.ToRtmKey(n.Key);
                switch (n.Kind)
                {
                    case OrtmNoteKind.Hold: holds++; break;
                    case OrtmNoteKind.Catch: catches++; break;
                    case OrtmNoteKind.Mine: mines++; break;
                    case OrtmNoteKind.Roll: rolls++; break;
                    default: taps++; break;
                }
                end = Math.Max(end, n.EndTicks);
            }
            foreach (var section in chart.TypingSections) end = Math.Max(end, section.EndTicks);

            diff.NoteCount = chart.Notes.Count;
            diff.TapCount = taps;
            diff.HoldCount = holds;
            diff.CatchCount = catches;
            diff.MineCount = mines;
            diff.RollCount = rolls;
            diff.TypingSectionCount = chart.TypingSections.Count;
            diff.Length = TimeSpan.FromTicks(end);
            diff.IsLoaded = false;
        }

        internal static string NoteKindToRtmType(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Hold => "hold",
            OrtmNoteKind.Catch => "catch",
            OrtmNoteKind.Typing => "typing",
            OrtmNoteKind.Mine => "mine",
            OrtmNoteKind.Roll => "roll",
            _ => "tap"
        };

        private static NoteHitsound? ToNoteHitsound(OrtmHitsoundEntry? entry)
        {
            if (entry == null || entry.Kind != OrtmHitsoundValueKind.Map)
                return null;

            var hs = new NoteHitsound
            {
                SampleSet = TryGetString(entry, "sampleSet"),
                Volume = TryGetDouble(entry, "volume"),
                Sounds = entry.TryGetProperty("sounds", out var sounds) ? ToSounds(sounds) : null,
                Start = entry.TryGetProperty("start", out var start) ? ToSample(start) : null,
                Hold = entry.TryGetProperty("hold", out var hold) ? ToHoldLoop(hold) : null,
                End = entry.TryGetProperty("end", out var end) ? ToSample(end) : null,
                Index = TryGetDouble(entry, "index")
            };
            return hs;
        }

        private static HitsoundSample? ToSample(OrtmHitsoundEntry entry) =>
            entry.Kind != OrtmHitsoundValueKind.Map ? null : new HitsoundSample
            {
                Volume = TryGetDouble(entry, "volume"),
                Sounds = entry.TryGetProperty("sounds", out var sounds) ? ToSounds(sounds) : null,
                Index = TryGetDouble(entry, "index")
            };

        private static HoldLoopSound? ToHoldLoop(OrtmHitsoundEntry entry) =>
            entry.Kind != OrtmHitsoundValueKind.Map ? null : new HoldLoopSound
            {
                Volume = TryGetDouble(entry, "volume"),
                Loop = TryGetString(entry, "loop")
            };

        private static HitsoundSounds? ToSounds(OrtmHitsoundEntry entry) =>
            entry.Kind != OrtmHitsoundValueKind.Map ? null : new HitsoundSounds
            {
                HitNormal = TryGetBool(entry, "hitnormal"),
                HitClap = TryGetBool(entry, "hitclap"),
                HitWhistle = TryGetBool(entry, "hitwhistle"),
                HitFinish = TryGetBool(entry, "hitfinish")
            };

        private static string? TryGetString(OrtmHitsoundEntry map, string key) =>
            map.TryGetProperty(key, out var v) && v.Kind == OrtmHitsoundValueKind.String ? v.StringValue : null;

        private static bool TryGetBool(OrtmHitsoundEntry map, string key) =>
            map.TryGetProperty(key, out var v) && v.Kind == OrtmHitsoundValueKind.Boolean && v.BooleanValue;

        private static double? TryGetDouble(OrtmHitsoundEntry map, string key)
        {
            if (!map.TryGetProperty(key, out var v)) return null;
            return v.Kind switch
            {
                OrtmHitsoundValueKind.Integer => v.IntegerValue,
                OrtmHitsoundValueKind.UnsignedInteger => v.UnsignedIntegerValue,
                OrtmHitsoundValueKind.Float => v.FloatValue,
                _ => null
            };
        }
    }
}
