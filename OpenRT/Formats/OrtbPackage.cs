using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Text;
using OpenRT.Graphics;
using OpenRT.Storage;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads, validates, encodes, and writes <c>.ortb</c> storyboard packages, embedded <c>.ortm</c>
    /// <c>storyboard/</c> folders, and unpacked storyboard directories (<c>docs/formats/ortb.md</c>).
    /// </summary>
    public static class OrtbPackage
    {
        public const string Extension = ".ortb";
        public const string EntryName = "storyboard.cbor";
        public const string OrtmPrefix = "storyboard/";
        public const string CachePrefix = "cache/";
        public const int SupportedMajorVersion = 1;
        public const int CurrentMinorVersion = 0;
        public const int SupportedApiVersion = 1;
        public const int MaxCborDepth = DeterministicCbor.DefaultMaxDepth;
        public const int MaxEntryNameBytes = PackageArchive.MaxEntryNameBytes;

        private const ulong MaxReservedTargetKind = 31;
        private const ulong MaxReservedChannelId = 63;
        private const ulong MaxReservedEaseId = 255;

        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private sealed class OrtbInvalidException : Exception
        {
            public string Code { get; }
            public OrtbInvalidException(string code, string message) : base(message) { Code = code; }
        }

        /// <summary>Creates an <see cref="IOrtbFileSource"/> backed by an open <see cref="PackageArchive"/>.</summary>
        public static IOrtbFileSource CreateArchiveSource(PackageArchive archive, string prefix = "")
        {
            ArgumentNullException.ThrowIfNull(archive);
            return new ArchiveOrtbFileSource(archive, prefix ?? "");
        }

        /// <summary>Creates an <see cref="IOrtbFileSource"/> backed by an unpacked storyboard directory.</summary>
        public static IOrtbFileSource CreateDirectorySource(string directoryPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            return new DirectoryOrtbFileSource(Path.GetFullPath(directoryPath));
        }

        /// <summary>Checks whether <paramref name="path"/> conforms to OpenRT's package relative entry rules.</summary>
        public static bool IsValidRelativePath(string? path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path.IndexOf('\0') >= 0 || path[0] == '/' || path[^1] == '/' || path.IndexOf('\\') >= 0) return false;
            if (StrictUtf8.GetByteCount(path) > MaxEntryNameBytes) return false;
            ReadOnlySpan<char> span = path.AsSpan();
            while (!span.IsEmpty)
            {
                int slash = span.IndexOf('/');
                ReadOnlySpan<char> seg = slash >= 0 ? span[..slash] : span;
                if (seg.IsEmpty || seg.SequenceEqual("..") || seg.SequenceEqual(".")) return false;
                if (slash < 0) break;
                span = span[(slash + 1)..];
            }
            return true;
        }

        private sealed class ArchiveOrtbFileSource : IOrtbFileSource
        {
            private readonly PackageArchive archive;
            private readonly string prefix;
            public ArchiveOrtbFileSource(PackageArchive archive, string prefix) { this.archive = archive; this.prefix = prefix; }

            public bool Contains(string relativePath) =>
                IsValidRelativePath(relativePath) && archive.Contains(prefix + relativePath);

            public bool TryReadAllBytes(string relativePath, out byte[] data, long maxBytes = PackageArchive.MaxUnpackedBytes)
            {
                if (!IsValidRelativePath(relativePath)) { data = Array.Empty<byte>(); return false; }
                return archive.TryReadAllBytes(prefix + relativePath, out data, maxBytes);
            }
        }

        private sealed class DirectoryOrtbFileSource : IOrtbFileSource
        {
            private readonly string rootFull;
            private readonly string rootPrefix;

            public DirectoryOrtbFileSource(string rootFull)
            {
                this.rootFull = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                rootPrefix = this.rootFull + Path.DirectorySeparatorChar;
            }

            private bool TryResolve(string relativePath, out string fullPath)
            {
                fullPath = "";
                if (!IsValidRelativePath(relativePath)) return false;
                string candidate = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
                var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (!candidate.StartsWith(rootPrefix, cmp)) return false;
                fullPath = candidate;
                return true;
            }

            public bool Contains(string relativePath) =>
                TryResolve(relativePath, out string full) && File.Exists(full);

            public bool TryReadAllBytes(string relativePath, out byte[] data, long maxBytes = PackageArchive.MaxUnpackedBytes)
            {
                if (!TryResolve(relativePath, out string full) || !File.Exists(full))
                {
                    data = Array.Empty<byte>();
                    return false;
                }
                var info = new FileInfo(full);
                if (info.Length > maxBytes)
                    throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: entry '{relativePath}' exceeds {maxBytes} bytes.");
                data = File.ReadAllBytes(full);
                return true;
            }
        }

        public static OrtbLoadResult Read(string ortbArchivePath, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ortbArchivePath);
            try
            {
                using var archive = PackageArchive.Open(ortbArchivePath);
                return Read(archive, limits);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Fail("format.package", ex.Message);
            }
        }

        public static OrtbLoadResult Read(Stream ortbArchiveStream, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(ortbArchiveStream);
            try
            {
                using var archive = PackageArchive.Open(ortbArchiveStream, leaveOpen: true);
                return Read(archive, limits);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
            {
                return Fail("format.package", ex.Message);
            }
        }

        public static OrtbLoadResult Read(PackageArchive ortbArchive, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(ortbArchive);
            return Read(CreateArchiveSource(ortbArchive, ""), limits);
        }

        public static OrtbLoadResult ReadFromOrtm(string ortmArchivePath, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ortmArchivePath);
            try
            {
                using var archive = PackageArchive.Open(ortmArchivePath);
                return ReadFromOrtm(archive, limits);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return Fail("format.package", ex.Message);
            }
        }

        public static OrtbLoadResult ReadFromOrtm(PackageArchive ortmArchive, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(ortmArchive);
            if (!ortmArchive.Contains(OrtmPackage.StoryboardEntryName))
                return Fail("format.missing", $"ERR_ORTB_MISSING: package is missing '{OrtmPackage.StoryboardEntryName}'.");
            return Read(CreateArchiveSource(ortmArchive, OrtmPrefix), limits);
        }

        public static OrtbLoadResult ReadFromDirectory(string directoryPath, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            if (!Directory.Exists(directoryPath))
                return Fail("format.missing", $"ERR_ORTB_MISSING: directory '{directoryPath}' does not exist.");
            return Read(CreateDirectorySource(directoryPath), limits);
        }

        public static OrtbLoadResult Read(IOrtbFileSource source, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();
            if (!source.Contains(EntryName))
                return Fail("format.missing", $"ERR_ORTB_MISSING: storyboard is missing required entry '{EntryName}'.");

            byte[] cborBytes;
            try
            {
                if (!source.TryReadAllBytes(EntryName, out cborBytes, eff.MaxStoryboardCborBytes))
                    return Fail("format.missing", $"ERR_ORTB_MISSING: storyboard is missing required entry '{EntryName}'.");
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal))
            {
                return Fail("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: {EntryName} exceeds {eff.MaxStoryboardCborBytes} bytes.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                return Fail("format.package", ex.Message);
            }

            return ReadCbor(cborBytes, source, eff);
        }

        /// <summary>Parses and validates raw <c>storyboard.cbor</c> bytes (or cached timeline bytes).</summary>
        public static OrtbLoadResult ReadCbor(
            ReadOnlyMemory<byte> cborBytes,
            IOrtbFileSource? assetSource = null,
            OrtbLimits? limits = null,
            bool rejectScripts = false)
        {
            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();
            var warnings = new List<OrtbDiagnostic>();
            if (cborBytes.Length > eff.MaxStoryboardCborBytes)
                return Fail("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: storyboard CBOR exceeds {eff.MaxStoryboardCborBytes} bytes.");

            try
            {
                DeterministicCbor.Validate(cborBytes, MaxCborDepth, requireCanonical: false);
            }
            catch (InvalidDataException ex) when (
                ex.Message.StartsWith("ERR_CBOR_DEPTH_EXCEEDED", StringComparison.Ordinal) ||
                ex.Message.StartsWith("ERR_CBOR_LIMIT_EXCEEDED", StringComparison.Ordinal))
            {
                return Fail("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: {ex.Message}");
            }
            catch (InvalidDataException ex)
            {
                return Fail("format.cbor", $"ERR_ORTB_CBOR_INVALID: {ex.Message}");
            }

            try
            {
                var sb = ParseStoryboardCbor(cborBytes, assetSource, eff, rejectScripts, warnings);
                return new OrtbLoadResult(sb, null, warnings);
            }
            catch (OrtbInvalidException ex)
            {
                return new OrtbLoadResult(null, new OrtbError(ex.Code, ex.Message), warnings);
            }
            catch (InvalidDataException ex)
            {
                return new OrtbLoadResult(null, new OrtbError("format.invalid", ex.Message), warnings);
            }
        }

        private static OrtbLoadResult Fail(string code, string message) =>
            new(null, new OrtbError(code, message), Array.Empty<OrtbDiagnostic>());

        private static OrtbStoryboard ParseStoryboardCbor(
            ReadOnlyMemory<byte> cborBytes,
            IOrtbFileSource? assetSource,
            OrtbLimits limits,
            bool rejectScripts,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(cborBytes, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtbInvalidException("format.cbor", $"ERR_ORTB_CBOR_INVALID: root must be a CBOR map, found {reader.PeekState()}.");

            int fieldCount = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var known = new Dictionary<int, ReadOnlyMemory<byte>>(13);
            var sb = new OrtbStoryboard();
            for (int i = 0; i < fieldCount; i++)
            {
                if (reader.PeekState() == CborReaderState.UnsignedInteger)
                {
                    ulong key = reader.ReadUInt64();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    if (key <= 12) known[(int)key] = rawVal;
                    else sb.UnknownKeys[key] = rawVal.ToArray();
                }
                else
                {
                    ReadOnlyMemory<byte> rawKey = reader.ReadEncodedValue();
                    ReadOnlyMemory<byte> rawVal = reader.ReadEncodedValue();
                    (sb.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rawKey.ToArray(), rawVal.ToArray()));
                }
            }
            reader.ReadEndMap();
            return PopulateStoryboard(sb, known, assetSource, limits, rejectScripts, warnings);
        }

        private static OrtbStoryboard PopulateStoryboard(
            OrtbStoryboard sb,
            Dictionary<int, ReadOnlyMemory<byte>> known,
            IOrtbFileSource? assetSource,
            OrtbLimits limits,
            bool rejectScripts,
            List<OrtbDiagnostic> warnings)
        {
            if (!known.TryGetValue(0, out var versionRaw))
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_VERSION_MISSING: storyboard.cbor is missing required key 0 (version).");
            var (major, minor) = ParseVersion(versionRaw);
            if (major != SupportedMajorVersion)
                throw new OrtbInvalidException("format.version", $"ERR_ORTB_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major version is {SupportedMajorVersion}.");
            sb.FormatMajorVersion = major;
            sb.FormatMinorVersion = minor;

            if (known.TryGetValue(1, out var apiRaw))
            {
                ulong api = ReadStandaloneUInt(apiRaw, "apiVersion");
                if (api == 0 || api > int.MaxValue)
                    throw new OrtbInvalidException("format.api_version", $"ERR_ORTB_API_VERSION_INVALID: invalid apiVersion {api}, supported is {SupportedApiVersion}.");
                sb.ApiVersion = (int)api;
            }
            if (known.TryGetValue(2, out var nameRaw))
                sb.Name = ReadStandaloneText(nameRaw, "name", OrtbLimits.DefaultMaxNameUtf8Bytes);
            if (known.TryGetValue(3, out var chartsRaw))
                sb.Charts = ParseCharts(chartsRaw);
            if (known.TryGetValue(4, out var seedRaw))
                sb.Seed = ReadStandaloneUInt(seedRaw, "seed");
            if (known.TryGetValue(5, out var assetsRaw))
                sb.Assets = ParseAssets(assetsRaw, assetSource, limits, warnings);
            if (known.TryGetValue(6, out var scriptsRaw))
            {
                sb.Scripts = ParseScripts(scriptsRaw);
                if (rejectScripts && sb.Scripts.Count > 0)
                    throw new OrtbInvalidException("format.invalid", "ERR_ORTB_CACHE_SCRIPTS: cached timeline cannot declare scripts (key 6).");
            }
            if (known.TryGetValue(7, out var objectsRaw))
                sb.Objects = ParseObjects(objectsRaw, sb.Assets, limits, warnings);
            if (known.TryGetValue(8, out var tracksRaw))
                sb.Tracks = ParseTracks(tracksRaw, sb.Objects, limits, warnings);
            if (known.TryGetValue(9, out var reactionsRaw))
                sb.Reactions = ParseReactions(reactionsRaw, sb.Objects, minor, limits, warnings);
            if (known.TryGetValue(10, out var typingRaw))
                sb.TypingStyles = ParseTypingStyles(typingRaw, sb.Assets, limits);
            if (known.TryGetValue(11, out var shadersRaw))
            {
                sb.UnknownKeys[11] = shadersRaw.ToArray();
                warnings.Add(new OrtbDiagnostic("format.reserved_shaders", "Key 11 (shaders) is reserved and was ignored."));
            }
            if (known.TryGetValue(12, out var firstTimesRaw))
            {
                sb.FirstTimes = ParseFirstTimes(firstTimesRaw);
                RequireOneFirstTimePerChart(sb);
            }

            return sb;
        }

        private static (int Major, int Minor) ParseVersion(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_VERSION_INVALID: key 0 (version) must be [major, minor].");
            int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (len != 2)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_VERSION_INVALID: key 0 (version) must have 2 items, found {len}.");
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_VERSION_INVALID: major version must be an unsigned integer.");
            ulong major = reader.ReadUInt64();
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_VERSION_INVALID: minor version must be an unsigned integer.");
            ulong minor = reader.ReadUInt64();
            reader.ReadEndArray();
            if (major > int.MaxValue || minor > int.MaxValue)
                throw new OrtbInvalidException("format.version", $"ERR_ORTB_VERSION_UNSUPPORTED: found version [{major}, {minor}], supported major version is {SupportedMajorVersion}.");
            return ((int)major, (int)minor);
        }

        private static List<byte[]> ParseCharts(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 3 (charts) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<byte[]>(count);
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.ByteString)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: charts[{i}] must be a 32-byte string.");
                byte[] hash = reader.ReadByteString();
                if (hash.Length != NotesIdentity.DigestByteLength)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: charts[{i}] must be 32 bytes, found {hash.Length}.");
                list.Add(hash);
            }
            reader.ReadEndArray();
            return list;
        }

        private static void RequireOneFirstTimePerChart(OrtbStoryboard sb)
        {
            int charts = sb.Charts?.Count ?? 0;
            if (sb.FirstTimes != null && sb.FirstTimes.Count != charts)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: key 12 (firstTimes) holds {sb.FirstTimes.Count} times for {charts} charts.");
        }

        private static List<long> ParseFirstTimes(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 12 (firstTimes) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<long>(count);
            for (int i = 0; i < count; i++)
                list.Add(ReadTick(reader, $"firstTimes[{i}]"));
            reader.ReadEndArray();
            return list;
        }

        private static List<OrtbAsset> ParseAssets(
            ReadOnlyMemory<byte> raw,
            IOrtbFileSource? assetSource,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 5 (assets) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxAssets)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: asset count {count} exceeds limit {limits.MaxAssets}.");

            var assets = new List<OrtbAsset>(count);
            int fontCount = 0;
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.StartMap)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}] must be a CBOR map.");
                int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
                var asset = new OrtbAsset();
                bool hasKind = false, hasPath = false;
                for (int j = 0; j < mapLen; j++)
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    {
                        var rk = reader.ReadEncodedValue().ToArray();
                        var rv = reader.ReadEncodedValue().ToArray();
                        (asset.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                        continue;
                    }
                    ulong key = reader.ReadUInt64();
                    switch (key)
                    {
                        case 0:
                            ulong kind = ReadUInt(reader, $"assets[{i}].kind");
                            if (kind > 2)
                                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}].kind {kind} is out of range (0..2).");
                            asset.Kind = (OrtbAssetKind)kind;
                            hasKind = true;
                            break;
                        case 1:
                            asset.Path = ReadText(reader, $"assets[{i}].path", MaxEntryNameBytes);
                            if (!IsValidRelativePath(asset.Path))
                                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}].path '{asset.Path}' is not a valid package path.");
                            hasPath = true;
                            break;
                        default:
                            asset.UnknownKeys[key] = reader.ReadEncodedValue().ToArray();
                            break;
                    }
                }
                reader.ReadEndMap();
                if (!hasKind)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}] is missing required key 0 (kind).");
                if (!hasPath)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}] is missing required key 1 (path).");

                if (asset.Kind == OrtbAssetKind.Font && ++fontCount > limits.MaxFonts)
                    throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: font asset count {fontCount} exceeds limit {limits.MaxFonts}.");
                if (asset.Kind == OrtbAssetKind.Shader)
                    warnings.Add(new OrtbDiagnostic("format.reserved_shader_asset", $"Asset '{asset.Path}' has reserved kind 2 (shader) and will not be executed."));

                if (assetSource != null)
                {
                    if (!assetSource.Contains(asset.Path))
                        throw new OrtbInvalidException("asset.missing", $"ERR_ORTB_ASSET_MISSING: asset '{asset.Path}' is missing from package.");
                    if (asset.Kind == OrtbAssetKind.Image)
                        CheckImageAssetBounds(assetSource, asset.Path, limits);
                }
                assets.Add(asset);
            }
            reader.ReadEndArray();
            return assets;
        }

        internal static void CheckImageAssetBounds(IOrtbFileSource source, string path, OrtbLimits limits)
        {
            if (!source.TryReadAllBytes(path, out byte[] bytes))
                throw new OrtbInvalidException("asset.missing", $"ERR_ORTB_ASSET_MISSING: image asset '{path}' is missing from package.");
            // The declared size of a PNG or JPEG is a limit violation whether or not the file carries the pixel data the decoder
            // needs, so it is read from the header bytes alone. A header the walk cannot read is left to the decoder's own reading
            // of a PNG or JPEG. A header neither can read is not reported here: the decode path that uses the asset refuses it
            // with its own error.
            if (!ImageDecoding.TryReadDeclaredSize(bytes, out ImageHeader header)
                && !(ImageDecoding.TryDetectFormat(bytes, out ImageFileFormat format)
                    && format is ImageFileFormat.Png or ImageFileFormat.Jpeg
                    && ImageDecoding.Identify(bytes, out header) == ImageReadStatus.Ok))
                return;

            if (header.Width > limits.MaxImageDimension || header.Height > limits.MaxImageDimension)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: image '{path}' dimensions {header.Width}x{header.Height} exceed {limits.MaxImageDimension}x{limits.MaxImageDimension}.");
        }

        private static List<string> ParseScripts(ReadOnlyMemory<byte> raw)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 6 (scripts) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                string path = ReadText(reader, $"scripts[{i}]", MaxEntryNameBytes);
                if (!IsValidRelativePath(path))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: scripts[{i}] '{path}' is not a valid package path.");
                list.Add(path);
            }
            reader.ReadEndArray();
            return list;
        }

        private static List<OrtbObject> ParseObjects(
            ReadOnlyMemory<byte> raw,
            List<OrtbAsset> assets,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 7 (objects) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxObjects)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: object count {count} exceeds limit {limits.MaxObjects}.");

            var objects = new List<OrtbObject>(count);
            for (int i = 0; i < count; i++)
                objects.Add(ParseObject(reader, i, assets, limits, warnings));
            reader.ReadEndArray();
            return objects;
        }

        private static OrtbObject ParseObject(
            CborReader reader,
            int index,
            List<OrtbAsset> assets,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}] must be a CBOR map.");
            int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var rawFields = new Dictionary<ulong, ReadOnlyMemory<byte>>(mapLen);
            var obj = new OrtbObject();

            for (int j = 0; j < mapLen; j++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    var rk = reader.ReadEncodedValue().ToArray();
                    var rv = reader.ReadEncodedValue().ToArray();
                    (obj.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                    continue;
                }
                ulong key = reader.ReadUInt64();
                rawFields[key] = reader.ReadEncodedValue();
            }
            reader.ReadEndMap();

            if (!rawFields.TryGetValue(0, out var kindRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}] is missing required key 0 (kind).");
            ulong rawKind = ReadStandaloneUInt(kindRaw, $"objects[{index}].kind");
            obj.RawKind = rawKind;
            if (rawKind > 2)
            {
                foreach (var (k, v) in rawFields)
                    if (k != 0) obj.UnknownKeys[k] = v.ToArray();
                warnings.Add(new OrtbDiagnostic("format.unknown_object", $"objects[{index}] has unknown kind {rawKind}; skipped while preserving index."));
                return obj;
            }
            obj.Kind = (OrtbObjectKind)rawKind;
            return PopulateKnownObject(obj, index, rawFields, assets, limits, warnings);
        }

        private static OrtbObject PopulateKnownObject(
            OrtbObject obj,
            int index,
            Dictionary<ulong, ReadOnlyMemory<byte>> rawFields,
            List<OrtbAsset> assets,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            bool hasStart = false, hasEnd = false, hasAsset = false, hasText = false, hasWidth = false, hasHeight = false;
            foreach (var (key, val) in rawFields)
            {
                switch (key)
                {
                    case 0: break;
                    case 1:
                        ulong layer = ReadStandaloneUInt(val, $"objects[{index}].layer");
                        if (layer > 3) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}].layer {layer} is out of range (0..3).");
                        obj.Layer = (OrtbLayer)layer;
                        break;
                    case 2: obj.Z = ReadStandaloneInt64(val, $"objects[{index}].z"); break;
                    case 3:
                        ulong anchor = ReadStandaloneUInt(val, $"objects[{index}].anchor");
                        if (anchor > 8) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}].anchor {anchor} is out of range (0..8).");
                        obj.Anchor = (OrtbAnchor)anchor;
                        break;
                    case 4:
                        ulong origin = ReadStandaloneUInt(val, $"objects[{index}].origin");
                        if (origin > 8) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}].origin {origin} is out of range (0..8).");
                        obj.Origin = (OrtbAnchor)origin;
                        break;
                    case 5: obj.StartTicks = ReadStandaloneTick(val, $"objects[{index}].start"); hasStart = true; break;
                    case 6: obj.EndTicks = ReadStandaloneTick(val, $"objects[{index}].end"); hasEnd = true; break;
                    case 7: obj.AssetIndex = ReadStandaloneIndex(val, $"objects[{index}].asset"); hasAsset = true; break;
                    case 8:
                        obj.Text = ReadStandaloneText(val, $"objects[{index}].text", limits.MaxTextLength * 4);
                        if (obj.Text.Length > limits.MaxTextLength)
                            throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: objects[{index}].text length {obj.Text.Length} exceeds limit {limits.MaxTextLength}.");
                        hasText = true;
                        break;
                    case 9: obj.FontSize = ReadStandaloneIndex(val, $"objects[{index}].fontSize"); break;
                    case 10: obj.Bold = ReadStandaloneBool(val, $"objects[{index}].bold"); break;
                    case 11:
                        ulong align = ReadStandaloneUInt(val, $"objects[{index}].align");
                        if (align > 2) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}].align {align} is out of range (0..2).");
                        obj.Align = (OrtbTextAlign)align;
                        break;
                    case 12: obj.Width = ReadStandaloneIndex(val, $"objects[{index}].width"); hasWidth = true; break;
                    case 13: obj.Height = ReadStandaloneIndex(val, $"objects[{index}].height"); hasHeight = true; break;
                    case 14:
                        ulong shape = ReadStandaloneUInt(val, $"objects[{index}].shape");
                        if (shape < 1 || shape > 9) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}].shape {shape} is out of range (1..9).");
                        obj.Shape = (OrtbShapeKind)shape;
                        break;
                    default:
                        obj.UnknownKeys[key] = val.ToArray();
                        if (key == 15)
                            warnings.Add(new OrtbDiagnostic("format.reserved_parenting", $"objects[{index}] key 15 (parenting) is reserved and was ignored."));
                        break;
                }
            }

            if (!hasStart) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}] is missing required key 5 (start).");
            if (!hasEnd) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: objects[{index}] is missing required key 6 (end).");

            if (obj.Kind == OrtbObjectKind.Sprite)
            {
                if (!hasAsset || obj.AssetIndex is null || obj.AssetIndex.Value >= assets.Count)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: sprite objects[{index}] requires a valid image asset index.");
                if (assets[obj.AssetIndex.Value].Kind != OrtbAssetKind.Image)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: sprite objects[{index}] asset {obj.AssetIndex.Value} is not an image asset.");
            }
            else if (obj.Kind == OrtbObjectKind.Text)
            {
                if (!hasText) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: text objects[{index}] is missing required key 8 (text).");
                if (hasAsset)
                {
                    if (obj.AssetIndex is null || obj.AssetIndex.Value >= assets.Count)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: text objects[{index}] font asset index is out of range.");
                    if (assets[obj.AssetIndex.Value].Kind != OrtbAssetKind.Font)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: text objects[{index}] asset {obj.AssetIndex.Value} is not a font asset.");
                }
            }
            else if (obj.Kind == OrtbObjectKind.Shape)
            {
                if (!hasWidth) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: shape objects[{index}] is missing required key 12 (width).");
                if (!hasHeight) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: shape objects[{index}] is missing required key 13 (height).");
            }
            return obj;
        }

        private static (OrtbTargetRef Target, bool IsReserved) ParseTargetRef(
            ReadOnlyMemory<byte> raw,
            string fieldName,
            int objectCount,
            bool allowEventKey)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} must be a CBOR array [kind] or [kind, index].");
            int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (len is not (1 or 2))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} must have 1 or 2 items, found {len}.");
            ulong kindVal = ReadUInt(reader, $"{fieldName}[0]");
            if (kindVal > MaxReservedTargetKind)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} target kind {kindVal} is out of range.");
            if (kindVal >= 9)
            {
                if (len == 2) ReadInt64(reader, $"{fieldName}[1]");
                reader.ReadEndArray();
                return (new OrtbTargetRef(OrtbTargetKind.Shader, null), true);
            }

            var kind = (OrtbTargetKind)kindVal;
            int? index = null;
            if (kind is OrtbTargetKind.Playfield or OrtbTargetKind.Camera or OrtbTargetKind.Background or OrtbTargetKind.Hud)
            {
                if (len != 1)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} target kind {kind} does not accept an index.");
            }
            else if (kind is OrtbTargetKind.Key or OrtbTargetKind.Note or OrtbTargetKind.Ring)
            {
                if (len == 2)
                {
                    if (allowEventKey && reader.PeekState() == CborReaderState.NegativeInteger)
                    {
                        long neg = ReadInt64(reader, $"{fieldName}[1]");
                        if (neg != -1)
                            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} key index {neg} is out of range.");
                        index = -1;
                    }
                    else
                    {
                        ulong keyIdx = ReadUInt(reader, $"{fieldName}[1]");
                        if (keyIdx >= FormatKeys.KeyCount)
                            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} key index {keyIdx} is out of range (0..40).");
                        index = (int)keyIdx;
                    }
                }
            }
            else if (kind == OrtbTargetKind.Typing)
            {
                if (len == 2)
                    index = ReadIndex(reader, $"{fieldName}[1]");
            }
            else if (kind == OrtbTargetKind.Object)
            {
                if (len != 2)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} object target requires an index.");
                int objIdx = ReadIndex(reader, $"{fieldName}[1]");
                if (objIdx >= objectCount)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} object index {objIdx} is out of range (count {objectCount}).");
                index = objIdx;
            }
            reader.ReadEndArray();
            return (new OrtbTargetRef(kind, index), false);
        }

        private static List<OrtbTrack> ParseTracks(
            ReadOnlyMemory<byte> raw,
            List<OrtbObject> objects,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 8 (tracks) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxTracks)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: track count {count} exceeds limit {limits.MaxTracks}.");

            var tracks = new List<OrtbTrack>(count);
            int totalKeyframes = 0;
            for (int i = 0; i < count; i++)
            {
                OrtbTrack? track = ParseTrack(reader, i, objects, limits, ref totalKeyframes, warnings);
                if (track != null) tracks.Add(track);
            }
            reader.ReadEndArray();
            return tracks;
        }

        private static OrtbTrack? ParseTrack(
            CborReader reader,
            int index,
            List<OrtbObject> objects,
            OrtbLimits limits,
            ref int totalKeyframes,
            List<OrtbDiagnostic> warnings)
        {
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}] must be a CBOR map.");
            int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var rawFields = new Dictionary<ulong, ReadOnlyMemory<byte>>(mapLen);
            var track = new OrtbTrack();
            for (int j = 0; j < mapLen; j++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    var rk = reader.ReadEncodedValue().ToArray();
                    var rv = reader.ReadEncodedValue().ToArray();
                    (track.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                    continue;
                }
                ulong key = reader.ReadUInt64();
                rawFields[key] = reader.ReadEncodedValue();
            }
            reader.ReadEndMap();

            if (!rawFields.TryGetValue(0, out var targetRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}] is missing required key 0 (target).");
            if (!rawFields.TryGetValue(1, out var channelRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}] is missing required key 1 (channel).");
            if (!rawFields.TryGetValue(3, out var kfRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}] is missing required key 3 (keyframes).");

            var (target, targetReserved) = ParseTargetRef(targetRaw, $"tracks[{index}].target", objects.Count, allowEventKey: false);
            ulong channelId = ReadStandaloneUInt(channelRaw, $"tracks[{index}].channel");
            if (channelId > MaxReservedChannelId)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}].channel {channelId} is out of range.");
            bool channelReserved = !OrtbChannelInfo.TryGet(channelId, out OrtbChannelInfo? chInfo);

            OrtbTrackMode mode = OrtbTrackMode.Set;
            if (rawFields.TryGetValue(2, out var modeRaw))
            {
                ulong m = ReadStandaloneUInt(modeRaw, $"tracks[{index}].mode");
                if (m > 1) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{index}].mode {m} must be 0 or 1.");
                mode = (OrtbTrackMode)m;
            }

            foreach (var (k, v) in rawFields)
                if (k > 3) track.UnknownKeys[k] = v.ToArray();

            if (targetReserved || channelReserved)
            {
                CountRawKeyframes(kfRaw, index, limits, ref totalKeyframes);
                warnings.Add(new OrtbDiagnostic(
                    targetReserved ? "format.reserved_target" : "format.reserved_channel",
                    $"tracks[{index}] uses a reserved target or channel (channel {channelId}) and was skipped."));
                return null;
            }

            if (!chInfo!.AcceptsTarget(target.Kind))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: target {target.Kind} does not accept channel '{chInfo.Name}' ({channelId}).");
            if (chInfo.IsColor && mode == OrtbTrackMode.Add)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: add mode is not allowed on color channel '{chInfo.Name}'.");

            track.Target = target;
            track.Channel = chInfo.Channel;
            track.Mode = mode;
            track.Keyframes = ParseKeyframes(kfRaw, index, chInfo, mode, limits, ref totalKeyframes, warnings);
            if (target.Kind == OrtbTargetKind.Object && target.Index is int oi && objects[oi].IsUnknown)
            {
                warnings.Add(new OrtbDiagnostic("format.unknown_object", $"tracks[{index}] targets skipped unknown object {oi} and was skipped."));
                return null;
            }
            return track;
        }

        private static void CountRawKeyframes(ReadOnlyMemory<byte> raw, int trackIndex, OrtbLimits limits, ref int totalKeyframes)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{trackIndex}].keyframes must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxKeyframesPerTrack)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: tracks[{trackIndex}] keyframe count {count} exceeds limit {limits.MaxKeyframesPerTrack}.");
            totalKeyframes += count;
            if (totalKeyframes > limits.MaxTotalKeyframes)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: total keyframe count {totalKeyframes} exceeds limit {limits.MaxTotalKeyframes}.");
        }

        private static List<OrtbKeyframe> ParseKeyframes(
            ReadOnlyMemory<byte> raw,
            int trackIndex,
            OrtbChannelInfo chInfo,
            OrtbTrackMode mode,
            OrtbLimits limits,
            ref int totalKeyframes,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{trackIndex}].keyframes must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxKeyframesPerTrack)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: tracks[{trackIndex}] keyframe count {count} exceeds limit {limits.MaxKeyframesPerTrack}.");
            totalKeyframes += count;
            if (totalKeyframes > limits.MaxTotalKeyframes)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: total keyframe count {totalKeyframes} exceeds limit {limits.MaxTotalKeyframes}.");

            var list = new List<OrtbKeyframe>(count);
            Int128 cumulative = 0;
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.StartArray)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{trackIndex}].keyframes[{i}] must be a CBOR array.");
                int len = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
                if (len is not (3 or 4))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{trackIndex}].keyframes[{i}] must have 3 or 4 items, found {len}.");

                long start;
                if (i == 0)
                {
                    start = ReadTick(reader, $"tracks[{trackIndex}].keyframes[0].delta");
                    cumulative = start;
                }
                else
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{trackIndex}].keyframes[{i}].delta must be 0 or more.");
                    ulong delta = reader.ReadUInt64();
                    cumulative += delta;
                    if (cumulative > OrtbLimits.MaxTimeMagnitudeTicks || cumulative < -OrtbLimits.MaxTimeMagnitudeTicks)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_TIME_OUT_OF_RANGE: tracks[{trackIndex}].keyframes[{i}] start exceeds tick bounds.");
                    start = (long)cumulative;
                }

                long duration = ReadNonNegativeTick(reader, $"tracks[{trackIndex}].keyframes[{i}].duration");
                long? value = ReadChannelValue(reader, chInfo, mode, duration, $"tracks[{trackIndex}].keyframes[{i}].value");
                OrtbEase ease = len == 4
                    ? ParseEaseId(ReadUInt(reader, $"tracks[{trackIndex}].keyframes[{i}].ease"), $"tracks[{trackIndex}].keyframes[{i}]", warnings)
                    : OrtbEase.Linear;
                reader.ReadEndArray();
                list.Add(new OrtbKeyframe(start, duration, value, ease));
            }
            reader.ReadEndArray();
            return list;
        }

        private static long? ReadChannelValue(CborReader reader, OrtbChannelInfo chInfo, OrtbTrackMode mode, long duration, string fieldName)
        {
            var state = reader.PeekState();
            if (chInfo.IsColor)
            {
                if (state == CborReaderState.Null)
                {
                    if (mode != OrtbTrackMode.Set || duration != 0)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_NULL_INVALID: {fieldName} cannot be null when mode is {mode} or duration is {duration}.");
                    reader.ReadNull();
                    return null;
                }
                ulong color = ReadUInt(reader, fieldName);
                if (color > uint.MaxValue)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_INVALID: {fieldName} value {color} exceeds 0xFFFFFFFF.");
                return (long)color;
            }
            return ReadInt64(reader, fieldName);
        }

        private static OrtbEase ParseEaseId(ulong easeId, string context, List<OrtbDiagnostic> warnings)
        {
            if (easeId <= 15) return (OrtbEase)easeId;
            if (easeId <= MaxReservedEaseId)
            {
                warnings.Add(new OrtbDiagnostic("format.unknown_ease", $"{context} uses unknown ease id {easeId}; treated as linear."));
                return OrtbEase.Linear;
            }
            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_EASE_INVALID: {context} ease id {easeId} is out of range (0..255).");
        }

        private static List<OrtbReaction> ParseReactions(
            ReadOnlyMemory<byte> raw,
            List<OrtbObject> objects,
            int minorVersion,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 9 (reactions) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxReactions)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: reaction count {count} exceeds limit {limits.MaxReactions}.");

            var list = new List<OrtbReaction>(count);
            for (int i = 0; i < count; i++)
            {
                OrtbReaction? r = ParseReaction(reader, i, objects, minorVersion, limits, warnings);
                if (r != null) list.Add(r);
            }
            reader.ReadEndArray();
            return list;
        }

        private static OrtbReaction? ParseReaction(
            CborReader reader,
            int index,
            List<OrtbObject> objects,
            int minorVersion,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{index}] must be a CBOR map.");
            int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var rawFields = new Dictionary<ulong, ReadOnlyMemory<byte>>(mapLen);
            var reaction = new OrtbReaction();
            for (int j = 0; j < mapLen; j++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    var rk = reader.ReadEncodedValue().ToArray();
                    var rv = reader.ReadEncodedValue().ToArray();
                    (reaction.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                    continue;
                }
                ulong key = reader.ReadUInt64();
                rawFields[key] = reader.ReadEncodedValue();
            }
            reader.ReadEndMap();

            if (!rawFields.TryGetValue(0, out var trigRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{index}] is missing required key 0 (trigger).");
            if (!rawFields.TryGetValue(4, out var effectsRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{index}] is missing required key 4 (effects).");

            ulong trigId = ReadStandaloneUInt(trigRaw, $"reactions[{index}].trigger");
            if (trigId > 6)
            {
                if (minorVersion > 0)
                {
                    warnings.Add(new OrtbDiagnostic("format.unknown_trigger", $"reactions[{index}] has unknown trigger {trigId}; skipped."));
                    return null;
                }
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{index}].trigger {trigId} is out of range (0..6).");
            }
            reaction.Trigger = (OrtbTrigger)trigId;

            if (rawFields.TryGetValue(1, out var keysRaw))
                reaction.Keys = ParseBoundedByteList(keysRaw, $"reactions[{index}].keys", 40);
            if (rawFields.TryGetValue(2, out var typesRaw))
                reaction.NoteTypes = ParseNoteTypesList(typesRaw, $"reactions[{index}].types");
            if (rawFields.TryGetValue(3, out var judgRaw))
                reaction.Judgments = ParseBoundedByteList(judgRaw, $"reactions[{index}].judgments", 5);
            if (rawFields.TryGetValue(5, out var fromRaw))
                reaction.FromTicks = ReadStandaloneTick(fromRaw, $"reactions[{index}].from");
            if (rawFields.TryGetValue(6, out var untilRaw))
                reaction.UntilTicks = ReadStandaloneTick(untilRaw, $"reactions[{index}].until");
            foreach (var (k, v) in rawFields)
                if (k > 6) reaction.UnknownKeys[k] = v.ToArray();

            reaction.Effects = ParseEffects(effectsRaw, index, objects, limits, warnings);
            return reaction.Effects.Count > 0 ? reaction : null;
        }

        private static List<OrtbEffect> ParseEffects(
            ReadOnlyMemory<byte> raw,
            int reactionIndex,
            List<OrtbObject> objects,
            OrtbLimits limits,
            List<OrtbDiagnostic> warnings)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{reactionIndex}].effects must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count == 0)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{reactionIndex}].effects must contain at least one effect.");
            if (count > limits.MaxEffectsPerReaction)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: reactions[{reactionIndex}] effect count {count} exceeds limit {limits.MaxEffectsPerReaction}.");

            var list = new List<OrtbEffect>(count);
            for (int i = 0; i < count; i++)
            {
                OrtbEffect? eff = ParseEffect(reader, reactionIndex, i, objects, warnings);
                if (eff != null) list.Add(eff);
            }
            reader.ReadEndArray();
            return list;
        }

        private static OrtbEffect? ParseEffect(
            CborReader reader,
            int reactionIndex,
            int effectIndex,
            List<OrtbObject> objects,
            List<OrtbDiagnostic> warnings)
        {
            string ctx = $"reactions[{reactionIndex}].effects[{effectIndex}]";
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {ctx} must be a CBOR map.");
            int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
            var rawFields = new Dictionary<ulong, ReadOnlyMemory<byte>>(mapLen);
            var effect = new OrtbEffect();
            for (int j = 0; j < mapLen; j++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    var rk = reader.ReadEncodedValue().ToArray();
                    var rv = reader.ReadEncodedValue().ToArray();
                    (effect.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                    continue;
                }
                ulong key = reader.ReadUInt64();
                rawFields[key] = reader.ReadEncodedValue();
            }
            reader.ReadEndMap();

            if (!rawFields.TryGetValue(0, out var targetRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {ctx} is missing required key 0 (target).");
            if (!rawFields.TryGetValue(1, out var chRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {ctx} is missing required key 1 (channel).");
            if (!rawFields.TryGetValue(2, out var amtRaw))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {ctx} is missing required key 2 (amount).");

            var (target, targetReserved) = ParseTargetRef(targetRaw, $"{ctx}.target", objects.Count, allowEventKey: true);
            ulong chId = ReadStandaloneUInt(chRaw, $"{ctx}.channel");
            if (chId > MaxReservedChannelId)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {ctx}.channel {chId} is out of range.");
            bool chReserved = !OrtbChannelInfo.TryGet(chId, out OrtbChannelInfo? chInfo);

            if (rawFields.TryGetValue(3, out var atkRaw)) effect.AttackTicks = ReadStandaloneNonNegativeTick(atkRaw, $"{ctx}.attack");
            if (rawFields.TryGetValue(4, out var holdRaw)) effect.HoldTicks = ReadStandaloneNonNegativeTick(holdRaw, $"{ctx}.hold");
            if (rawFields.TryGetValue(5, out var relRaw)) effect.ReleaseTicks = ReadStandaloneNonNegativeTick(relRaw, $"{ctx}.release");
            if (rawFields.TryGetValue(6, out var easeRaw)) effect.Ease = ParseEaseId(ReadStandaloneUInt(easeRaw, $"{ctx}.ease"), ctx, warnings);
            foreach (var (k, v) in rawFields)
                if (k > 6) effect.UnknownKeys[k] = v.ToArray();

            if (targetReserved || chReserved)
            {
                warnings.Add(new OrtbDiagnostic(
                    targetReserved ? "format.reserved_target" : "format.reserved_channel",
                    $"{ctx} uses a reserved target or channel (channel {chId}) and was skipped."));
                return null;
            }
            if (!chInfo!.AcceptsTarget(target.Kind))
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: {ctx} target {target.Kind} does not accept channel '{chInfo.Name}'.");

            var amtReader = DeterministicCbor.CreateReader(amtRaw, requireCanonical: false);
            if (chInfo.IsColor)
            {
                ulong col = ReadUInt(amtReader, $"{ctx}.amount");
                if (col > uint.MaxValue)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_INVALID: {ctx}.amount {col} exceeds 0xFFFFFFFF.");
                effect.Amount = (long)col;
            }
            else
            {
                effect.Amount = ReadInt64(amtReader, $"{ctx}.amount");
            }

            effect.Target = target;
            effect.Channel = chInfo.Channel;
            if (target.Kind == OrtbTargetKind.Object && target.Index is int oi && objects[oi].IsUnknown)
            {
                warnings.Add(new OrtbDiagnostic("format.unknown_object", $"{ctx} targets skipped unknown object {oi} and was skipped."));
                return null;
            }
            return effect;
        }

        private static List<byte> ParseBoundedByteList(ReadOnlyMemory<byte> raw, string fieldName, byte maxVal)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName} must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            var list = new List<byte>(count);
            for (int i = 0; i < count; i++)
            {
                ulong v = ReadUInt(reader, $"{fieldName}[{i}]");
                if (v > maxVal)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {fieldName}[{i}] value {v} exceeds {maxVal}.");
                list.Add((byte)v);
            }
            reader.ReadEndArray();
            return list;
        }

        private static List<OrtmNoteKind> ParseNoteTypesList(ReadOnlyMemory<byte> raw, string fieldName)
        {
            var bytes = ParseBoundedByteList(raw, fieldName, 3);
            var list = new List<OrtmNoteKind>(bytes.Count);
            foreach (byte b in bytes) list.Add((OrtmNoteKind)b);
            return list;
        }

        private static List<OrtbTypingStyle> ParseTypingStyles(ReadOnlyMemory<byte> raw, List<OrtbAsset> assets, OrtbLimits limits)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new OrtbInvalidException("format.invalid", "ERR_ORTB_FIELD_INVALID: key 10 (typing) must be a CBOR array.");
            int count = DeterministicCbor.ReadDefiniteArrayLength(reader, MaxCborDepth);
            if (count > limits.MaxTypingStyles)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: typing style count {count} exceeds limit {limits.MaxTypingStyles}.");

            var list = new List<OrtbTypingStyle>(count);
            for (int i = 0; i < count; i++)
            {
                if (reader.PeekState() != CborReaderState.StartMap)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}] must be a CBOR map.");
                int mapLen = DeterministicCbor.ReadDefiniteMapLength(reader, MaxCborDepth);
                var style = new OrtbTypingStyle();
                for (int j = 0; j < mapLen; j++)
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    {
                        var rk = reader.ReadEncodedValue().ToArray();
                        var rv = reader.ReadEncodedValue().ToArray();
                        (style.ExtraUnknownEntries ??= new List<CborRawEntry>()).Add(new CborRawEntry(rk, rv));
                        continue;
                    }
                    ulong key = reader.ReadUInt64();
                    switch (key)
                    {
                        case 0: style.Section = ReadIndex(reader, $"typing[{i}].section"); break;
                        case 1:
                            int fontIdx = ReadIndex(reader, $"typing[{i}].font");
                            if (fontIdx >= assets.Count || assets[fontIdx].Kind != OrtbAssetKind.Font)
                                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}].font {fontIdx} is not a valid font asset index.");
                            style.FontAssetIndex = fontIdx;
                            break;
                        case 2: style.FontSize = ReadIndex(reader, $"typing[{i}].size"); break;
                        case 3:
                            if (reader.PeekState() != CborReaderState.Boolean)
                                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}].bold must be a boolean.");
                            style.Bold = reader.ReadBoolean();
                            break;
                        case 4:
                            ulong align = ReadUInt(reader, $"typing[{i}].align");
                            if (align > 2)
                                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}].align {align} is out of range (0..2).");
                            style.Align = (OrtbTextAlign)align;
                            break;
                        default:
                            style.UnknownKeys[key] = reader.ReadEncodedValue().ToArray();
                            break;
                    }
                }
                reader.ReadEndMap();
                list.Add(style);
            }
            reader.ReadEndArray();
            return list;
        }

        private static ulong ReadUInt(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} must be an unsigned integer.");
            return reader.ReadUInt64();
        }

        private static long ReadInt64(CborReader reader, string name)
        {
            var state = reader.PeekState();
            if (state == CborReaderState.UnsignedInteger)
            {
                ulong u = reader.ReadUInt64();
                if (u > long.MaxValue)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} exceeds 64-bit signed integer range.");
                return (long)u;
            }
            if (state == CborReaderState.NegativeInteger)
            {
                ulong neg = reader.ReadCborNegativeIntegerRepresentation();
                if (neg > long.MaxValue)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} exceeds 64-bit signed integer range.");
                return -1L - (long)neg;
            }
            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} must be an integer.");
        }

        private static long ReadTick(CborReader reader, string name)
        {
            long val = ReadInt64(reader, name);
            if (val > OrtbLimits.MaxTimeMagnitudeTicks || val < -OrtbLimits.MaxTimeMagnitudeTicks)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_TIME_OUT_OF_RANGE: {name} exceeds tick range +/-{OrtbLimits.MaxTimeMagnitudeTicks}.");
            return val;
        }

        private static long ReadNonNegativeTick(CborReader reader, string name)
        {
            if (reader.PeekState() != CborReaderState.UnsignedInteger)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} must be a non-negative tick duration.");
            ulong val = reader.ReadUInt64();
            if (val > (ulong)OrtbLimits.MaxTimeMagnitudeTicks)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_TIME_OUT_OF_RANGE: {name} exceeds tick range.");
            return (long)val;
        }

        private static int ReadIndex(CborReader reader, string name)
        {
            ulong val = ReadUInt(reader, name);
            if (val > int.MaxValue)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} exceeds 32-bit index range.");
            return (int)val;
        }

        private static string ReadText(CborReader reader, string name, int maxUtf8Bytes)
        {
            if (reader.PeekState() != CborReaderState.TextString)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} must be a CBOR text string.");
            string text = reader.ReadTextString();
            if (StrictUtf8.GetByteCount(text) > maxUtf8Bytes)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: {name} exceeds {maxUtf8Bytes} UTF-8 bytes.");
            return text;
        }

        private static ulong ReadStandaloneUInt(ReadOnlyMemory<byte> raw, string name) =>
            ReadUInt(DeterministicCbor.CreateReader(raw, requireCanonical: false), name);

        private static long ReadStandaloneInt64(ReadOnlyMemory<byte> raw, string name) =>
            ReadInt64(DeterministicCbor.CreateReader(raw, requireCanonical: false), name);

        private static long ReadStandaloneTick(ReadOnlyMemory<byte> raw, string name) =>
            ReadTick(DeterministicCbor.CreateReader(raw, requireCanonical: false), name);

        private static long ReadStandaloneNonNegativeTick(ReadOnlyMemory<byte> raw, string name) =>
            ReadNonNegativeTick(DeterministicCbor.CreateReader(raw, requireCanonical: false), name);

        private static int ReadStandaloneIndex(ReadOnlyMemory<byte> raw, string name) =>
            ReadIndex(DeterministicCbor.CreateReader(raw, requireCanonical: false), name);

        private static string ReadStandaloneText(ReadOnlyMemory<byte> raw, string name, int maxUtf8Bytes) =>
            ReadText(DeterministicCbor.CreateReader(raw, requireCanonical: false), name, maxUtf8Bytes);

        private static bool ReadStandaloneBool(ReadOnlyMemory<byte> raw, string name)
        {
            var reader = DeterministicCbor.CreateReader(raw, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.Boolean)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} must be a boolean.");
            return reader.ReadBoolean();
        }

        /// <summary>Validates an in-memory <see cref="OrtbStoryboard"/> against all format rules and limits.</summary>
        public static OrtbError? Validate(OrtbStoryboard sb, IOrtbFileSource? assetSource = null, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(sb);
            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();
            try
            {
                ValidateOrThrow(sb, assetSource, eff);
                return null;
            }
            catch (OrtbInvalidException ex)
            {
                return new OrtbError(ex.Code, ex.Message);
            }
        }

        private static void ValidateOrThrow(OrtbStoryboard sb, IOrtbFileSource? assetSource, OrtbLimits limits)
        {
            if (sb.FormatMajorVersion != SupportedMajorVersion || sb.FormatMinorVersion < 0)
                throw new OrtbInvalidException("format.version", $"ERR_ORTB_VERSION_UNSUPPORTED: found version [{sb.FormatMajorVersion}, {sb.FormatMinorVersion}], supported major version is {SupportedMajorVersion}.");
            if (sb.ApiVersion < 1)
                throw new OrtbInvalidException("format.api_version", $"ERR_ORTB_API_VERSION_INVALID: invalid apiVersion {sb.ApiVersion}.");
            if (sb.Name != null && StrictUtf8.GetByteCount(sb.Name) > OrtbLimits.DefaultMaxNameUtf8Bytes)
                throw new OrtbInvalidException("limit.timeline", "ERR_ORTB_LIMIT_EXCEEDED: storyboard name exceeds max UTF-8 length.");
            if (sb.Charts != null)
            {
                for (int i = 0; i < sb.Charts.Count; i++)
                    if (sb.Charts[i] is null || sb.Charts[i].Length != NotesIdentity.DigestByteLength)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: charts[{i}] must be 32 bytes.");
            }
            RequireOneFirstTimePerChart(sb);
            for (int i = 0; i < (sb.FirstTimes?.Count ?? 0); i++)
                ValidateTickBounds(sb.FirstTimes![i], $"firstTimes[{i}]");
            if (sb.Assets.Count > limits.MaxAssets)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: asset count {sb.Assets.Count} exceeds limit {limits.MaxAssets}.");
            int fontCount = 0;
            for (int i = 0; i < sb.Assets.Count; i++)
            {
                var a = sb.Assets[i];
                if ((byte)a.Kind > 2)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}].kind is invalid.");
                if (!IsValidRelativePath(a.Path))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: assets[{i}].path '{a.Path}' is invalid.");
                if (a.Kind == OrtbAssetKind.Font && ++fontCount > limits.MaxFonts)
                    throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: font count {fontCount} exceeds limit {limits.MaxFonts}.");
                if (assetSource != null)
                {
                    if (!assetSource.Contains(a.Path))
                        throw new OrtbInvalidException("asset.missing", $"ERR_ORTB_ASSET_MISSING: asset '{a.Path}' is missing.");
                    if (a.Kind == OrtbAssetKind.Image)
                        CheckImageAssetBounds(assetSource, a.Path, limits);
                }
            }
            for (int i = 0; i < sb.Scripts.Count; i++)
                if (!IsValidRelativePath(sb.Scripts[i]))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: scripts[{i}] '{sb.Scripts[i]}' is invalid.");

            ValidateObjectsAndTimeline(sb, limits);
        }

        private static void ValidateObjectsAndTimeline(OrtbStoryboard sb, OrtbLimits limits)
        {
            if (sb.Objects.Count > limits.MaxObjects)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: object count {sb.Objects.Count} exceeds limit {limits.MaxObjects}.");
            for (int i = 0; i < sb.Objects.Count; i++)
            {
                var o = sb.Objects[i];
                if (o.IsUnknown) continue;
                ValidateTickBounds(o.StartTicks, $"objects[{i}].start");
                ValidateTickBounds(o.EndTicks, $"objects[{i}].end");
                if (o.Kind == OrtbObjectKind.Sprite)
                {
                    if (o.AssetIndex is null || o.AssetIndex.Value < 0 || o.AssetIndex.Value >= sb.Assets.Count || sb.Assets[o.AssetIndex.Value].Kind != OrtbAssetKind.Image)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: sprite objects[{i}] requires a valid image asset.");
                }
                else if (o.Kind == OrtbObjectKind.Text)
                {
                    if (o.Text is null) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: text objects[{i}] requires text.");
                    if (o.Text.Length > limits.MaxTextLength)
                        throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: objects[{i}].text exceeds {limits.MaxTextLength} characters.");
                    if (o.AssetIndex is int fi && (fi < 0 || fi >= sb.Assets.Count || sb.Assets[fi].Kind != OrtbAssetKind.Font))
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: text objects[{i}] font asset is invalid.");
                }
                else if (o.Kind == OrtbObjectKind.Shape)
                {
                    if (o.Width < 0 || o.Height < 0 || (byte)o.Shape < 1 || (byte)o.Shape > 9)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: shape objects[{i}] has invalid dimensions or shape.");
                }
            }
            ValidateTracksReactionsTyping(sb, limits);
        }

        private static void ValidateTracksReactionsTyping(OrtbStoryboard sb, OrtbLimits limits)
        {
            if (sb.Tracks.Count > limits.MaxTracks)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: track count {sb.Tracks.Count} exceeds limit {limits.MaxTracks}.");
            int totalKf = 0;
            for (int i = 0; i < sb.Tracks.Count; i++)
            {
                var tr = sb.Tracks[i];
                ValidateTargetRef(tr.Target, $"tracks[{i}].target", sb.Objects.Count, allowEventKey: false);
                if (!OrtbChannelInfo.TryGet((ulong)tr.Channel, out var ch))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: tracks[{i}] unknown channel {tr.Channel}.");
                if (!ch.AcceptsTarget(tr.Target.Kind))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: target {tr.Target.Kind} does not accept channel '{ch.Name}'.");
                if (ch.IsColor && tr.Mode == OrtbTrackMode.Add)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: add mode not allowed on color channel '{ch.Name}'.");
                if (tr.Keyframes.Count > limits.MaxKeyframesPerTrack)
                    throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: tracks[{i}] keyframe count {tr.Keyframes.Count} exceeds {limits.MaxKeyframesPerTrack}.");
                totalKf += tr.Keyframes.Count;
                if (totalKf > limits.MaxTotalKeyframes)
                    throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: total keyframe count {totalKf} exceeds {limits.MaxTotalKeyframes}.");
                for (int j = 0; j < tr.Keyframes.Count; j++)
                {
                    var kf = tr.Keyframes[j];
                    ValidateTickBounds(kf.StartTicks, $"tracks[{i}].keyframes[{j}].start");
                    if (kf.DurationTicks < 0 || kf.DurationTicks > OrtbLimits.MaxTimeMagnitudeTicks)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: tracks[{i}].keyframes[{j}].duration is invalid.");
                    if (ch.IsColor)
                    {
                        if (kf.Value is null && (tr.Mode != OrtbTrackMode.Set || kf.DurationTicks != 0))
                            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_NULL_INVALID: null color requires set mode and duration 0.");
                        if (kf.Value is long cv && (cv < 0 || cv > uint.MaxValue))
                            throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_INVALID: color value {cv} out of range.");
                    }
                    else if (kf.Value is null)
                    {
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: numeric channel '{ch.Name}' cannot have null value.");
                    }
                }
            }
            if (sb.Reactions.Count > limits.MaxReactions)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: reaction count {sb.Reactions.Count} exceeds {limits.MaxReactions}.");
            for (int i = 0; i < sb.Reactions.Count; i++)
            {
                var r = sb.Reactions[i];
                if (r.Effects.Count == 0)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reactions[{i}] must have at least one effect.");
                if (r.Effects.Count > limits.MaxEffectsPerReaction)
                    throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: reactions[{i}] effect count exceeds {limits.MaxEffectsPerReaction}.");
                if (r.FromTicks is long ft) ValidateTickBounds(ft, $"reactions[{i}].from");
                if (r.UntilTicks is long ut) ValidateTickBounds(ut, $"reactions[{i}].until");
                foreach (var eff in r.Effects)
                {
                    ValidateTargetRef(eff.Target, $"reactions[{i}].effect.target", sb.Objects.Count, allowEventKey: true);
                    if (!OrtbChannelInfo.TryGet((ulong)eff.Channel, out var ch) || !ch.AcceptsTarget(eff.Target.Kind))
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_CHANNEL_INVALID: reaction effect target/channel pair invalid.");
                    if (ch.IsColor && (eff.Amount < 0 || eff.Amount > uint.MaxValue))
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_COLOR_INVALID: reaction color amount out of range.");
                    if (eff.AttackTicks < 0 || eff.HoldTicks < 0 || eff.ReleaseTicks < 0 ||
                        eff.AttackTicks > OrtbLimits.MaxTimeMagnitudeTicks || eff.HoldTicks > OrtbLimits.MaxTimeMagnitudeTicks || eff.ReleaseTicks > OrtbLimits.MaxTimeMagnitudeTicks)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: reaction effect duration invalid.");
                }
            }
            if (sb.TypingStyles.Count > limits.MaxTypingStyles)
                throw new OrtbInvalidException("limit.timeline", $"ERR_ORTB_LIMIT_EXCEEDED: typing style count {sb.TypingStyles.Count} exceeds {limits.MaxTypingStyles}.");
            for (int i = 0; i < sb.TypingStyles.Count; i++)
            {
                var ts = sb.TypingStyles[i];
                if (ts.Section is int sec && sec < 0)
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}].section cannot be negative.");
                if (ts.FontAssetIndex is int fi && (fi < 0 || fi >= sb.Assets.Count || sb.Assets[fi].Kind != OrtbAssetKind.Font))
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: typing[{i}].font is invalid.");
            }
        }

        private static void ValidateTargetRef(OrtbTargetRef target, string name, int objectCount, bool allowEventKey)
        {
            switch (target.Kind)
            {
                case OrtbTargetKind.Playfield or OrtbTargetKind.Camera or OrtbTargetKind.Background or OrtbTargetKind.Hud:
                    if (target.Index != null) throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} cannot carry an index.");
                    break;
                case OrtbTargetKind.Key or OrtbTargetKind.Note or OrtbTargetKind.Ring:
                    if (target.Index is int ki && !FormatKeys.IsValidKey(ki) && !(allowEventKey && ki == -1))
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} key index {ki} out of range.");
                    break;
                case OrtbTargetKind.Typing:
                    if (target.Index is int ti && ti < 0)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} typing index {ti} out of range.");
                    break;
                case OrtbTargetKind.Object:
                    if (target.Index is null || target.Index.Value < 0 || target.Index.Value >= objectCount)
                        throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} object index out of range.");
                    break;
                default:
                    throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_FIELD_INVALID: {name} target kind {target.Kind} is not writable.");
            }
        }

        private static void ValidateTickBounds(long ticks, string name)
        {
            if (ticks > OrtbLimits.MaxTimeMagnitudeTicks || ticks < -OrtbLimits.MaxTimeMagnitudeTicks)
                throw new OrtbInvalidException("format.invalid", $"ERR_ORTB_TIME_OUT_OF_RANGE: {name} exceeds tick range.");
        }

        /// <summary>
        /// Groups tracks by <c>(target, channel, mode)</c>, stably sorts keyframes by start time, and orders tracks
        /// by <c>(target.kind, target.index, channel, mode)</c>.
        /// </summary>
        public static List<OrtbTrack> CanonicalizeTracks(IReadOnlyList<OrtbTrack> tracks)
        {
            ArgumentNullException.ThrowIfNull(tracks);
            var groups = new Dictionary<(OrtbTargetRef Target, OrtbChannel Channel, OrtbTrackMode Mode), OrtbTrack>();
            foreach (var tr in tracks)
            {
                var key = (tr.Target, tr.Channel, tr.Mode);
                if (!groups.TryGetValue(key, out var merged))
                {
                    merged = new OrtbTrack { Target = tr.Target, Channel = tr.Channel, Mode = tr.Mode };
                    foreach (var kv in tr.UnknownKeys) merged.UnknownKeys[kv.Key] = kv.Value;
                    if (tr.ExtraUnknownEntries != null) merged.ExtraUnknownEntries = new List<CborRawEntry>(tr.ExtraUnknownEntries);
                    groups[key] = merged;
                }
                merged.Keyframes.AddRange(tr.Keyframes);
            }

            var result = new List<OrtbTrack>(groups.Count);
            foreach (var tr in groups.Values)
            {
                // OrderBy is guaranteed stable in .NET, preserving track/file tie order.
                var sorted = new List<OrtbKeyframe>(tr.Keyframes.Count);
                foreach (var kf in System.Linq.Enumerable.OrderBy(tr.Keyframes, k => k.StartTicks))
                    sorted.Add(kf);
                tr.Keyframes = sorted;
                result.Add(tr);
            }
            result.Sort((a, b) =>
            {
                int cmp = a.Target.CompareTo(b.Target);
                if (cmp != 0) return cmp;
                cmp = a.Channel.CompareTo(b.Channel);
                return cmp != 0 ? cmp : a.Mode.CompareTo(b.Mode);
            });
            return result;
        }

        /// <summary>
        /// Encodes <paramref name="sb"/> into canonical deterministic CBOR, omitting default keys and trailing default
        /// array items, and ordering tracks by <c>(target.kind, target.index, channel, mode)</c>.
        /// </summary>
        public static byte[] EncodeStoryboardCbor(OrtbStoryboard sb, bool omitScripts = false, OrtbLimits? limits = null)
        {
            ArgumentNullException.ThrowIfNull(sb);
            var eff = (limits ?? OrtbLimits.Default).ClampToDefaults();
            var canonicalTracks = CanonicalizeTracks(sb.Tracks);
            var checkCopy = new OrtbStoryboard
            {
                FormatMajorVersion = sb.FormatMajorVersion,
                FormatMinorVersion = sb.FormatMinorVersion,
                ApiVersion = sb.ApiVersion,
                Name = sb.Name,
                Charts = sb.Charts,
                FirstTimes = sb.FirstTimes,
                Seed = sb.Seed,
                Assets = sb.Assets,
                Scripts = omitScripts ? new List<string>() : sb.Scripts,
                Objects = sb.Objects,
                Tracks = canonicalTracks,
                Reactions = sb.Reactions,
                TypingStyles = sb.TypingStyles
            };
            OrtbError? err = Validate(checkCopy, assetSource: null, eff);
            if (err != null)
                throw new InvalidDataException($"{err.Code}: {err.Message}");

            var fields = new List<(ulong Key, Action<CborWriter> WriteValue)>(12)
            {
                (0, w => { w.WriteStartArray(2); w.WriteUInt64((ulong)sb.FormatMajorVersion); w.WriteUInt64((ulong)sb.FormatMinorVersion); w.WriteEndArray(); })
            };
            if (sb.ApiVersion != SupportedApiVersion)
                fields.Add((1, w => w.WriteUInt64((ulong)sb.ApiVersion)));
            if (!string.IsNullOrEmpty(sb.Name))
                fields.Add((2, w => w.WriteTextString(sb.Name)));
            if (sb.Charts is { Count: > 0 })
                fields.Add((3, w => { w.WriteStartArray(sb.Charts.Count); foreach (var c in sb.Charts) w.WriteByteString(c); w.WriteEndArray(); }));
            if (sb.Seed != 0)
                fields.Add((4, w => w.WriteUInt64(sb.Seed)));
            if (sb.Assets.Count > 0)
                fields.Add((5, w => WriteAssets(w, sb.Assets)));
            if (!omitScripts && sb.Scripts.Count > 0)
                fields.Add((6, w => { w.WriteStartArray(sb.Scripts.Count); foreach (var s in sb.Scripts) w.WriteTextString(s); w.WriteEndArray(); }));
            if (sb.Objects.Count > 0)
                fields.Add((7, w => WriteObjects(w, sb.Objects)));
            if (canonicalTracks.Count > 0)
                fields.Add((8, w => WriteTracks(w, canonicalTracks)));
            if (sb.Reactions.Count > 0)
                fields.Add((9, w => WriteReactions(w, sb.Reactions)));
            if (sb.TypingStyles.Count > 0)
                fields.Add((10, w => WriteTypingStyles(w, sb.TypingStyles)));
            if (sb.FirstTimes is { Count: > 0 })
                fields.Add((12, w => { w.WriteStartArray(sb.FirstTimes.Count); foreach (long t in sb.FirstTimes) w.WriteInt64(t); w.WriteEndArray(); }));

            byte[] encoded = DeterministicCbor.Encode(w =>
                DeterministicCbor.WriteSortedUIntMap(w, fields, ToReadOnlyUnknowns(sb.UnknownKeys), sb.ExtraUnknownEntries));
            if (encoded.Length > eff.MaxStoryboardCborBytes)
                throw new InvalidDataException($"ERR_ORTB_LIMIT_EXCEEDED: encoded storyboard.cbor exceeds {eff.MaxStoryboardCborBytes} bytes.");
            return encoded;
        }

        /// <summary>Writes <paramref name="sb"/> into <paramref name="archive"/> as <c>storyboard.cbor</c> and saves atomically.</summary>
        public static void Write(string outputPath, OrtbStoryboard sb, PackageArchive? archive = null, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            byte[] cbor = EncodeStoryboardCbor(sb, omitScripts: false, limits);
            if (archive != null)
            {
                archive.SetEntry(EntryName, cbor, CompressionLevel.Optimal);
                archive.Save(outputPath);
                return;
            }
            using var fresh = PackageArchive.Create();
            fresh.SetEntry(EntryName, cbor, CompressionLevel.Optimal);
            fresh.Save(outputPath);
        }

        /// <summary>Writes <paramref name="sb"/> into an <c>.ortm</c> archive under <see cref="OrtmPackage.StoryboardEntryName"/>.</summary>
        public static void WriteToOrtm(string outputPath, OrtbStoryboard sb, PackageArchive ortmArchive, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
            ArgumentNullException.ThrowIfNull(ortmArchive);
            byte[] cbor = EncodeStoryboardCbor(sb, omitScripts: false, limits);
            ortmArchive.SetEntry(OrtmPackage.StoryboardEntryName, cbor, CompressionLevel.Optimal);
            ortmArchive.Save(outputPath);
        }

        /// <summary>Writes <c>storyboard.cbor</c> atomically into an unpacked directory.</summary>
        public static void WriteToDirectory(string directoryPath, OrtbStoryboard sb, OrtbLimits? limits = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
            byte[] cbor = EncodeStoryboardCbor(sb, omitScripts: false, limits);
            Directory.CreateDirectory(directoryPath);
            string target = Path.Combine(Path.GetFullPath(directoryPath), EntryName);
            WriteFileAtomic(target, cbor);
        }

        internal static void WriteFileAtomic(string fullPath, byte[] data)
        {
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = fullPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(flushToDisk: true);
                }
                FileReplacement.Move(tmp, fullPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
                throw;
            }
        }

        private static void WriteAssets(CborWriter writer, List<OrtbAsset> assets)
        {
            writer.WriteStartArray(assets.Count);
            foreach (var a in assets)
            {
                var f = new (ulong, Action<CborWriter>)[]
                {
                    (0, w => w.WriteUInt64((ulong)a.Kind)),
                    (1, w => w.WriteTextString(a.Path))
                };
                DeterministicCbor.WriteSortedUIntMap(writer, f, ToReadOnlyUnknowns(a.UnknownKeys), a.ExtraUnknownEntries);
            }
            writer.WriteEndArray();
        }

        private static void WriteObjects(CborWriter writer, List<OrtbObject> objects)
        {
            writer.WriteStartArray(objects.Count);
            foreach (var o in objects)
            {
                var f = new List<(ulong, Action<CborWriter>)>(12);
                if (o.IsUnknown)
                {
                    f.Add((0, w => w.WriteUInt64(o.RawKind)));
                }
                else
                {
                    f.Add((0, w => w.WriteUInt64((ulong)o.Kind)));
                    if (o.Layer != OrtbLayer.Foreground) f.Add((1, w => w.WriteUInt64((ulong)o.Layer)));
                    if (o.Z != 0) f.Add((2, w => w.WriteInt64(o.Z)));
                    if (o.Anchor != OrtbAnchor.Center) f.Add((3, w => w.WriteUInt64((ulong)o.Anchor)));
                    if (o.Origin != OrtbAnchor.Center) f.Add((4, w => w.WriteUInt64((ulong)o.Origin)));
                    f.Add((5, w => w.WriteInt64(o.StartTicks)));
                    f.Add((6, w => w.WriteInt64(o.EndTicks)));
                    if (o.Kind == OrtbObjectKind.Sprite)
                        f.Add((7, w => w.WriteUInt64((ulong)o.AssetIndex!.Value)));
                    else if (o.Kind == OrtbObjectKind.Text)
                    {
                        if (o.AssetIndex is int fi) f.Add((7, w => w.WriteUInt64((ulong)fi)));
                        f.Add((8, w => w.WriteTextString(o.Text!)));
                        if (o.FontSize != 32) f.Add((9, w => w.WriteUInt64((ulong)o.FontSize)));
                        if (o.Bold) f.Add((10, w => w.WriteBoolean(true)));
                        if (o.Align != OrtbTextAlign.Left) f.Add((11, w => w.WriteUInt64((ulong)o.Align)));
                    }
                    else if (o.Kind == OrtbObjectKind.Shape)
                    {
                        f.Add((12, w => w.WriteUInt64((ulong)o.Width)));
                        f.Add((13, w => w.WriteUInt64((ulong)o.Height)));
                        if (o.Shape != OrtbShapeKind.Square) f.Add((14, w => w.WriteUInt64((ulong)o.Shape)));
                    }
                }
                DeterministicCbor.WriteSortedUIntMap(writer, f, ToReadOnlyUnknowns(o.UnknownKeys), o.ExtraUnknownEntries);
            }
            writer.WriteEndArray();
        }

        private static void WriteTargetRef(CborWriter writer, OrtbTargetRef target)
        {
            if (target.Index is int idx)
            {
                writer.WriteStartArray(2);
                writer.WriteUInt64((ulong)target.Kind);
                writer.WriteInt64(idx);
                writer.WriteEndArray();
            }
            else
            {
                writer.WriteStartArray(1);
                writer.WriteUInt64((ulong)target.Kind);
                writer.WriteEndArray();
            }
        }

        private static void WriteTracks(CborWriter writer, List<OrtbTrack> tracks)
        {
            writer.WriteStartArray(tracks.Count);
            foreach (var tr in tracks)
            {
                var ch = OrtbChannelInfo.Get(tr.Channel);
                var f = new List<(ulong, Action<CborWriter>)>(4)
                {
                    (0, w => WriteTargetRef(w, tr.Target)),
                    (1, w => w.WriteUInt64((ulong)tr.Channel))
                };
                if (tr.Mode != OrtbTrackMode.Set) f.Add((2, w => w.WriteUInt64((ulong)tr.Mode)));
                f.Add((3, w =>
                {
                    w.WriteStartArray(tr.Keyframes.Count);
                    long prev = 0;
                    for (int i = 0; i < tr.Keyframes.Count; i++)
                    {
                        var kf = tr.Keyframes[i];
                        bool writeEase = kf.Ease != OrtbEase.Linear;
                        w.WriteStartArray(writeEase ? 4 : 3);
                        if (i == 0) w.WriteInt64(kf.StartTicks);
                        else w.WriteUInt64((ulong)(kf.StartTicks - prev));
                        prev = kf.StartTicks;
                        w.WriteUInt64((ulong)kf.DurationTicks);
                        if (kf.Value is null) w.WriteNull();
                        else if (ch.IsColor) w.WriteUInt64((ulong)kf.Value.Value);
                        else w.WriteInt64(kf.Value.Value);
                        if (writeEase) w.WriteUInt64((ulong)kf.Ease);
                        w.WriteEndArray();
                    }
                    w.WriteEndArray();
                }));
                DeterministicCbor.WriteSortedUIntMap(writer, f, ToReadOnlyUnknowns(tr.UnknownKeys), tr.ExtraUnknownEntries);
            }
            writer.WriteEndArray();
        }

        private static void WriteReactions(CborWriter writer, List<OrtbReaction> reactions)
        {
            writer.WriteStartArray(reactions.Count);
            foreach (var r in reactions)
            {
                var f = new List<(ulong, Action<CborWriter>)>(7) { (0, w => w.WriteUInt64((ulong)r.Trigger)) };
                if (r.Keys != null)
                    f.Add((1, w => { w.WriteStartArray(r.Keys.Count); foreach (byte k in r.Keys) w.WriteUInt64(k); w.WriteEndArray(); }));
                if (r.NoteTypes != null)
                    f.Add((2, w => { w.WriteStartArray(r.NoteTypes.Count); foreach (var t in r.NoteTypes) w.WriteUInt64((ulong)t); w.WriteEndArray(); }));
                if (r.Judgments != null)
                    f.Add((3, w => { w.WriteStartArray(r.Judgments.Count); foreach (byte j in r.Judgments) w.WriteUInt64(j); w.WriteEndArray(); }));
                f.Add((4, w =>
                {
                    w.WriteStartArray(r.Effects.Count);
                    foreach (var e in r.Effects)
                    {
                        var ch = OrtbChannelInfo.Get(e.Channel);
                        var ef = new List<(ulong, Action<CborWriter>)>(7)
                        {
                            (0, ew => WriteTargetRef(ew, e.Target)),
                            (1, ew => ew.WriteUInt64((ulong)e.Channel)),
                            (2, ew => { if (ch.IsColor) ew.WriteUInt64((ulong)e.Amount); else ew.WriteInt64(e.Amount); })
                        };
                        if (e.AttackTicks != 0) ef.Add((3, ew => ew.WriteUInt64((ulong)e.AttackTicks)));
                        if (e.HoldTicks != 0) ef.Add((4, ew => ew.WriteUInt64((ulong)e.HoldTicks)));
                        if (e.ReleaseTicks != 0) ef.Add((5, ew => ew.WriteUInt64((ulong)e.ReleaseTicks)));
                        if (e.Ease != OrtbEase.Linear) ef.Add((6, ew => ew.WriteUInt64((ulong)e.Ease)));
                        DeterministicCbor.WriteSortedUIntMap(w, ef, ToReadOnlyUnknowns(e.UnknownKeys), e.ExtraUnknownEntries);
                    }
                    w.WriteEndArray();
                }));
                if (r.FromTicks is long ft) f.Add((5, w => w.WriteInt64(ft)));
                if (r.UntilTicks is long ut) f.Add((6, w => w.WriteInt64(ut)));
                DeterministicCbor.WriteSortedUIntMap(writer, f, ToReadOnlyUnknowns(r.UnknownKeys), r.ExtraUnknownEntries);
            }
            writer.WriteEndArray();
        }

        private static void WriteTypingStyles(CborWriter writer, List<OrtbTypingStyle> styles)
        {
            writer.WriteStartArray(styles.Count);
            foreach (var s in styles)
            {
                var f = new List<(ulong, Action<CborWriter>)>(5);
                if (s.Section is int sec) f.Add((0, w => w.WriteUInt64((ulong)sec)));
                if (s.FontAssetIndex is int fi) f.Add((1, w => w.WriteUInt64((ulong)fi)));
                if (s.FontSize is int sz) f.Add((2, w => w.WriteUInt64((ulong)sz)));
                if (s.Bold is bool b) f.Add((3, w => w.WriteBoolean(b)));
                if (s.Align is OrtbTextAlign a) f.Add((4, w => w.WriteUInt64((ulong)a)));
                DeterministicCbor.WriteSortedUIntMap(writer, f, ToReadOnlyUnknowns(s.UnknownKeys), s.ExtraUnknownEntries);
            }
            writer.WriteEndArray();
        }

        private static Dictionary<ulong, ReadOnlyMemory<byte>>? ToReadOnlyUnknowns(Dictionary<ulong, byte[]> unknowns)
        {
            if (unknowns.Count == 0) return null;
            var dict = new Dictionary<ulong, ReadOnlyMemory<byte>>(unknowns.Count);
            foreach (var (k, v) in unknowns) dict[k] = v;
            return dict;
        }
    }
}
