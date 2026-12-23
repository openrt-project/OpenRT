using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OpenRT.Gameplay;

namespace OpenRT.Formats
{
    /// <summary>
    /// Bidirectional converter between Rhythm Typer <c>.rts</c> archives/folders and OpenRT <c>.orts</c> packages
    /// following the mapping and preservation rules in <c>docs/formats/orts.md</c>.
    /// </summary>
    public static class OrtsConverter
    {
        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        private static readonly JsonDocumentOptions RtsJsonOptions = new()
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        };
        private static readonly JsonSerializerOptions WriteJsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private sealed record RtsSource(byte[] SkinJsonBytes, Dictionary<string, byte[]> ExtraEntries);

        /// <summary>Converts a Rhythm Typer <c>.rts</c> archive or skin folder into an <c>.orts</c> package on disk.</summary>
        public static OrtsConvertResult ConvertRtsToOrts(string rtsPath, string ortsPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rtsPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(ortsPath);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();

            RtsSource? source;
            string fallbackName;
            if (Directory.Exists(rtsPath))
            {
                string trimmed = rtsPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                fallbackName = Path.GetFileName(trimmed);
                source = LoadRtsFolder(rtsPath, warnings, errors);
            }
            else if (File.Exists(rtsPath))
            {
                fallbackName = Path.GetFileNameWithoutExtension(rtsPath);
                source = LoadRtsZipFile(rtsPath, warnings, errors);
            }
            else
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_RTS_NOT_FOUND", $"Source path '{rtsPath}' does not exist."));
                return new OrtsConvertResult(false, null, warnings, errors);
            }

            if (source == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            var skin = ConvertRtsSource(source, fallbackName, warnings, errors);
            if (skin == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            try
            {
                OrtsPackage.Write(skin, ortsPath);
                return new OrtsConvertResult(true, skin, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_WRITE_FAILED", $"Failed to write .orts package: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
        }

        /// <summary>Converts a Rhythm Typer <c>.rts</c> archive stream into an <c>.orts</c> package stream.</summary>
        public static OrtsConvertResult ConvertRtsToOrts(Stream rtsStream, Stream ortsOutputStream, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(rtsStream);
            ArgumentNullException.ThrowIfNull(ortsOutputStream);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();

            var source = LoadRtsZipStream(rtsStream, leaveOpen: true, warnings, errors);
            if (source == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            var skin = ConvertRtsSource(source, fallbackName ?? "", warnings, errors);
            if (skin == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            try
            {
                OrtsPackage.Write(skin, ortsOutputStream);
                return new OrtsConvertResult(true, skin, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_WRITE_FAILED", $"Failed to write .orts package: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
        }

        /// <summary>Converts an opened <see cref="PackageArchive"/> containing an <c>.rts</c> skin into an <c>.orts</c> package on disk.</summary>
        public static OrtsConvertResult ConvertRtsToOrts(PackageArchive rtsArchive, string ortsPath, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(rtsArchive);
            ArgumentException.ThrowIfNullOrWhiteSpace(ortsPath);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();

            var source = LoadRtsPackageArchive(rtsArchive, errors);
            if (source == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            var skin = ConvertRtsSource(source, fallbackName ?? Path.GetFileNameWithoutExtension(ortsPath), warnings, errors);
            if (skin == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            try
            {
                OrtsPackage.Write(skin, ortsPath);
                return new OrtsConvertResult(true, skin, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_WRITE_FAILED", $"Failed to write .orts package: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
        }

        /// <summary>Converts an opened <see cref="PackageArchive"/> containing an <c>.rts</c> skin into an <c>.orts</c> package stream.</summary>
        public static OrtsConvertResult ConvertRtsToOrts(PackageArchive rtsArchive, Stream ortsOutputStream, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(rtsArchive);
            ArgumentNullException.ThrowIfNull(ortsOutputStream);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();

            var source = LoadRtsPackageArchive(rtsArchive, errors);
            if (source == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            var skin = ConvertRtsSource(source, fallbackName ?? "", warnings, errors);
            if (skin == null || errors.Count > 0)
                return new OrtsConvertResult(false, null, warnings, errors);

            try
            {
                OrtsPackage.Write(skin, ortsOutputStream);
                return new OrtsConvertResult(true, skin, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_WRITE_FAILED", $"Failed to write .orts package: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
        }

        /// <summary>Converts an OpenRT <c>.orts</c> package on disk into a Rhythm Typer <c>.rts</c> archive on disk.</summary>
        public static OrtsConvertResult ConvertOrtsToRts(string ortsPath, string rtsPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ortsPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(rtsPath);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();
            OrtsReadResult read;
            try
            {
                read = OrtsPackage.Read(ortsPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_PACKAGE_INVALID", ex.Message));
                return new OrtsConvertResult(false, null, warnings, errors);
            }

            warnings.AddRange(read.Warnings);
            return ExportSkinToRts(read.Skin, archive => archive.Save(rtsPath), warnings, errors);
        }

        /// <summary>Converts an OpenRT <c>.orts</c> stream into a Rhythm Typer <c>.rts</c> archive stream.</summary>
        public static OrtsConvertResult ConvertOrtsToRts(Stream ortsStream, Stream rtsOutputStream, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(ortsStream);
            ArgumentNullException.ThrowIfNull(rtsOutputStream);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();
            OrtsReadResult read;
            try
            {
                read = OrtsPackage.Read(ortsStream, fallbackName);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_PACKAGE_INVALID", ex.Message));
                return new OrtsConvertResult(false, null, warnings, errors);
            }

            warnings.AddRange(read.Warnings);
            return ExportSkinToRts(read.Skin, archive => archive.Save(rtsOutputStream), warnings, errors);
        }

        /// <summary>Converts an opened <c>.orts</c> <see cref="PackageArchive"/> into an <c>.rts</c> archive on disk.</summary>
        public static OrtsConvertResult ConvertOrtsToRts(PackageArchive ortsArchive, string rtsPath, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(ortsArchive);
            ArgumentException.ThrowIfNullOrWhiteSpace(rtsPath);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();
            OrtsReadResult read;
            try
            {
                read = OrtsPackage.Read(ortsArchive, fallbackName);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_PACKAGE_INVALID", ex.Message));
                return new OrtsConvertResult(false, null, warnings, errors);
            }

            warnings.AddRange(read.Warnings);
            return ExportSkinToRts(read.Skin, archive => archive.Save(rtsPath), warnings, errors);
        }

        /// <summary>Converts an opened <c>.orts</c> <see cref="PackageArchive"/> into an <c>.rts</c> archive stream.</summary>
        public static OrtsConvertResult ConvertOrtsToRts(PackageArchive ortsArchive, Stream rtsOutputStream, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(ortsArchive);
            ArgumentNullException.ThrowIfNull(rtsOutputStream);

            var warnings = new List<OrtsDiagnostic>();
            var errors = new List<OrtsDiagnostic>();
            OrtsReadResult read;
            try
            {
                read = OrtsPackage.Read(ortsArchive, fallbackName);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_PACKAGE_INVALID", ex.Message));
                return new OrtsConvertResult(false, null, warnings, errors);
            }

            warnings.AddRange(read.Warnings);
            return ExportSkinToRts(read.Skin, archive => archive.Save(rtsOutputStream), warnings, errors);
        }

        private static RtsSource? LoadRtsFolder(string folderPath, List<OrtsDiagnostic> warnings, List<OrtsDiagnostic> errors)
        {
            string rootFull = Path.GetFullPath(folderPath);
            string skinJsonPath = Path.Combine(rootFull, OrtsPackage.SkinEntryName);
            if (!File.Exists(skinJsonPath))
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_SKIN_MISSING", $"Folder '{folderPath}' is missing '{OrtsPackage.SkinEntryName}'."));
                return null;
            }

            try
            {
                var skinInfo = new FileInfo(skinJsonPath);
                if (skinInfo.Length > OrtsPackage.MaxSkinJsonBytes)
                {
                    errors.Add(new OrtsDiagnostic("ERR_ORTS_LIMIT_EXCEEDED", $"{OrtsPackage.SkinEntryName} exceeds {OrtsPackage.MaxSkinJsonBytes} bytes."));
                    return null;
                }
                byte[] skinBytes = File.ReadAllBytes(skinJsonPath);
                long totalBytes = skinBytes.Length;
                var extra = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;

                foreach (string file in Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories))
                {
                    string full = Path.GetFullPath(file);
                    if (!full.StartsWith(rootPrefix, StringComparison.Ordinal))
                        continue;
                    string rel = Path.GetRelativePath(rootFull, full).Replace('\\', '/');
                    if (string.Equals(rel, OrtsPackage.SkinEntryName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!OrtsPackage.IsValidAssetPath(rel))
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Skipping folder entry with invalid archive path '{rel}'.", rel));
                        continue;
                    }
                    long len = new FileInfo(full).Length;
                    totalBytes += len;
                    if (totalBytes > PackageArchive.MaxUnpackedBytes)
                    {
                        errors.Add(new OrtsDiagnostic("ERR_ORTS_LIMIT_EXCEEDED", $"Skin folder exceeds {PackageArchive.MaxUnpackedBytes} unpacked bytes."));
                        return null;
                    }
                    extra[rel] = File.ReadAllBytes(full);
                }
                return new RtsSource(skinBytes, extra);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_RTS_INVALID", $"Failed to read skin folder '{folderPath}': {ex.Message}"));
                return null;
            }
        }

        private static RtsSource? LoadRtsZipFile(string rtsPath, List<OrtsDiagnostic> warnings, List<OrtsDiagnostic> errors)
        {
            try
            {
                using var stream = new FileStream(rtsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return LoadRtsZipStream(stream, leaveOpen: true, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_RTS_INVALID", $"Failed to open .rts archive '{rtsPath}': {ex.Message}"));
                return null;
            }
        }

        private static RtsSource? LoadRtsPackageArchive(PackageArchive archive, List<OrtsDiagnostic> errors)
        {
            if (!archive.Contains(OrtsPackage.SkinEntryName))
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_SKIN_MISSING", $"Archive is missing '{OrtsPackage.SkinEntryName}'."));
                return null;
            }
            try
            {
                byte[] skinBytes = archive.ReadAllBytes(OrtsPackage.SkinEntryName, OrtsPackage.MaxSkinJsonBytes);
                var extra = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (string name in archive.EntryNames)
                {
                    if (string.Equals(name, OrtsPackage.SkinEntryName, StringComparison.Ordinal))
                        continue;
                    extra[name] = archive.ReadAllBytes(name);
                }
                return new RtsSource(skinBytes, extra);
            }
            catch (InvalidDataException ex)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_LIMIT_EXCEEDED", ex.Message));
                return null;
            }
        }

        private static RtsSource? LoadRtsZipStream(Stream stream, bool leaveOpen, List<OrtsDiagnostic> warnings, List<OrtsDiagnostic> errors)
        {
            try
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen);
                byte[]? skinBytes = null;
                var extra = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                long totalUnpacked = 0;

                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                        continue;

                    string normalized = entry.FullName.Replace('\\', '/');
                    if (string.Equals(normalized, OrtsPackage.SkinEntryName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (skinBytes != null)
                        {
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_RTS_DUPLICATE_ENTRY", $"Duplicate '{OrtsPackage.SkinEntryName}' entry ignored.", normalized));
                            continue;
                        }
                        using var s = entry.Open();
                        skinBytes = ReadBounded(s, OrtsPackage.MaxSkinJsonBytes, ref totalUnpacked);
                        continue;
                    }

                    if (!OrtsPackage.IsValidAssetPath(normalized))
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Skipping unsafe archive entry '{entry.FullName}'.", entry.FullName));
                        continue;
                    }
                    if (extra.ContainsKey(normalized))
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_RTS_DUPLICATE_ENTRY", $"Skipping duplicate archive entry '{normalized}'.", normalized));
                        continue;
                    }
                    using var entryStream = entry.Open();
                    extra[normalized] = ReadBounded(entryStream, PackageArchive.MaxUnpackedBytes - totalUnpacked, ref totalUnpacked);
                }

                if (skinBytes == null)
                {
                    errors.Add(new OrtsDiagnostic("ERR_ORTS_SKIN_MISSING", $"Archive is missing '{OrtsPackage.SkinEntryName}'."));
                    return null;
                }
                return new RtsSource(skinBytes, extra);
            }
            catch (InvalidDataException ex)
            {
                string code = ex.Message.StartsWith("ERR_ORTS_LIMIT_EXCEEDED", StringComparison.Ordinal)
                    ? "ERR_ORTS_LIMIT_EXCEEDED"
                    : "ERR_ORTS_RTS_INVALID";
                errors.Add(new OrtsDiagnostic(code, ex.Message));
                return null;
            }
            catch (IOException ex)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_RTS_INVALID", $"Failed to read .rts zip stream: {ex.Message}"));
                return null;
            }
        }

        private static byte[] ReadBounded(Stream stream, long maxEntryBytes, ref long totalUnpacked)
        {
            using var ms = new MemoryStream();
            byte[] buf = new byte[65536];
            long entryBytes = 0;
            int read;
            while ((read = stream.Read(buf, 0, buf.Length)) > 0)
            {
                entryBytes += read;
                totalUnpacked += read;
                if (entryBytes > maxEntryBytes || totalUnpacked > PackageArchive.MaxUnpackedBytes)
                    throw new InvalidDataException($"ERR_ORTS_LIMIT_EXCEEDED: archive entry exceeds allowed size bounds.");
                ms.Write(buf, 0, read);
            }
            return ms.ToArray();
        }

        private static OrtsSkin? ConvertRtsSource(RtsSource source, string fallbackName, List<OrtsDiagnostic> warnings, List<OrtsDiagnostic> errors)
        {
            try
            {
                return ConvertRtsSourceCore(source, fallbackName, warnings, errors);
            }
            catch (Exception ex) when (ex is InvalidOperationException or EncoderFallbackException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_JSON_INVALID", $"skin.json contains invalid UTF-16 text: {ex.Message}"));
                return null;
            }
        }

        private static OrtsSkin? ConvertRtsSourceCore(RtsSource source, string fallbackName, List<OrtsDiagnostic> warnings, List<OrtsDiagnostic> errors)
        {
            string jsonText;
            try
            {
                ReadOnlySpan<byte> span = source.SkinJsonBytes;
                if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
                    span = span[3..];
                jsonText = StrictUtf8.GetString(span);
            }
            catch (DecoderFallbackException ex)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_JSON_INVALID", $"skin.json is not valid UTF-8: {ex.Message}"));
                return null;
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(jsonText, RtsJsonOptions);
            }
            catch (JsonException ex)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_JSON_INVALID", $"skin.json is not valid JSON: {ex.Message}"));
                return null;
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    errors.Add(new OrtsDiagnostic("ERR_ORTS_JSON_INVALID", "skin.json root must be a JSON object."));
                    return null;
                }

                OrtsPackage.ValidateJsonUtf16Strings(doc.RootElement);

                var skin = new OrtsSkin
                {
                    FormatMajorVersion = OrtsPackage.SupportedMajorVersion,
                    FormatMinorVersion = OrtsPackage.CurrentMinorVersion
                };
                foreach (var (k, v) in source.ExtraEntries)
                    skin.ExtraEntries[k] = v;

                JsonElement? colorsEl = null;
                JsonElement? creatorEl = null;
                JsonElement? snapEnabledEl = null;
                JsonElement? snapColorsEl = null;

                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    switch (prop.Name)
                    {
                        case "name":
                            if (prop.Value.ValueKind == JsonValueKind.String) skin.Name = prop.Value.GetString() ?? "";
                            else { warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'name'; kept in rhythmTyper.", "name")); skin.RhythmTyper["name"] = prop.Value.Clone(); }
                            break;
                        case "author":
                            if (prop.Value.ValueKind == JsonValueKind.String) skin.Author = prop.Value.GetString() ?? "";
                            else { warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'author'; kept in rhythmTyper.", "author")); skin.RhythmTyper["author"] = prop.Value.Clone(); }
                            break;
                        case "version":
                            if (prop.Value.ValueKind == JsonValueKind.String) skin.SkinVersion = prop.Value.GetString() ?? "";
                            else { warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'version'; kept in rhythmTyper.", "version")); skin.RhythmTyper["version"] = prop.Value.Clone(); }
                            break;
                        case "description":
                            if (prop.Value.ValueKind == JsonValueKind.String) skin.Description = prop.Value.GetString() ?? "";
                            else { warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'description'; kept in rhythmTyper.", "description")); skin.RhythmTyper["description"] = prop.Value.Clone(); }
                            break;
                        case "creator": creatorEl = prop.Value; break;
                        case "colors": colorsEl = prop.Value; break;
                        case "keys": ImportRtsKeyImages(prop.Value, source.ExtraEntries, skin, warnings); break;
                        case "judgments": ImportRtsJudgmentImages(prop.Value, source.ExtraEntries, skin, warnings); break;
                        case "sounds": ImportRtsAudioMap(prop.Value, "sounds", OrtsDefaults.SoundNameSet, skin.Sounds.Entries, source.ExtraEntries, skin, warnings); break;
                        case "hitsounds": ImportRtsAudioMap(prop.Value, "hitsounds", OrtsDefaults.HitsoundNameSet, skin.Hitsounds.Entries, source.ExtraEntries, skin, warnings); break;
                        case "snapColoringEnabled": snapEnabledEl = prop.Value; break;
                        case "snapColors": snapColorsEl = prop.Value; break;
                        case "keyboard": ImportRtsKeyboard(prop.Value, skin, warnings); break;
                        case "visual": ImportRtsVisual(prop.Value, skin, warnings); break;
                        default:
                            skin.RhythmTyper[prop.Name] = prop.Value.Clone();
                            break;
                    }
                }

                if (string.IsNullOrEmpty(skin.Name) && !string.IsNullOrEmpty(fallbackName))
                    skin.Name = fallbackName;

                ImportRtsCreator(creatorEl, skin);
                ImportRtsColors(colorsEl, skin, warnings);
                ImportRtsSnap(snapEnabledEl, snapColorsEl, skin, warnings);
                return skin;
            }
        }

        // Rhythm Typer's skin files name their maker "creator". It fills the author when the file has none; one that says
        // something else than the author is kept.
        private static void ImportRtsCreator(JsonElement? creatorEl, OrtsSkin skin)
        {
            if (creatorEl is not { } creator) return;
            string? name = creator.ValueKind == JsonValueKind.String ? creator.GetString() : null;
            if (name != null && string.IsNullOrEmpty(skin.Author))
                skin.Author = name;
            else if (name == null || !string.Equals(name, skin.Author, StringComparison.Ordinal))
                skin.RhythmTyper["creator"] = creator.Clone();
        }

        private static void ImportRtsColors(JsonElement? colorsEl, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (colorsEl == null)
            {
                // Missing colors object means legacy per-key mode with Rhythm Typer defaults.
                ApplyLegacyKeyDefaults(skin);
                return;
            }
            if (colorsEl.Value.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'colors'; kept in rhythmTyper.", "colors"));
                skin.RhythmTyper["colors"] = colorsEl.Value.Clone();
                ApplyLegacyKeyDefaults(skin);
                return;
            }

            var props = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var p in colorsEl.Value.EnumerateObject())
                props[p.Name] = p.Value;

            bool customMode = props.TryGetValue("keyColor", out var kcEl) && kcEl.ValueKind != JsonValueKind.Null;

            if (props.TryGetValue("accent", out var accentEl))
                skin.Accent = ImportColor(accentEl, "colors.accent", OrtsDefaults.Accent, skin, warnings);
            if (props.TryGetValue("judgmentMarvelous", out var jmEl))
                skin.Judgments.Colors.Marvelous = ImportColor(jmEl, "colors.judgmentMarvelous", OrtsDefaults.JudgmentMarvelous, skin, warnings);
            if (props.TryGetValue("judgment300", out var j300El))
                skin.Judgments.Colors.Perfect = ImportColor(j300El, "colors.judgment300", OrtsDefaults.JudgmentPerfect, skin, warnings);
            if (props.TryGetValue("judgment200", out var j200El))
                skin.Judgments.Colors.Great = ImportColor(j200El, "colors.judgment200", OrtsDefaults.JudgmentGreat, skin, warnings);
            if (props.TryGetValue("judgment100", out var j100El))
                skin.Judgments.Colors.Good = ImportColor(j100El, "colors.judgment100", OrtsDefaults.JudgmentGood, skin, warnings);
            if (props.TryGetValue("judgment50", out var j50El))
                skin.Judgments.Colors.Bad = ImportColor(j50El, "colors.judgment50", OrtsDefaults.JudgmentBad, skin, warnings);
            if (props.TryGetValue("judgmentMiss", out var jMissEl))
                skin.Judgments.Colors.Miss = ImportColor(jMissEl, "colors.judgmentMiss", OrtsDefaults.JudgmentMiss, skin, warnings);

            if (customMode)
            {
                skin.Keys.Fill = ImportColor(props["keyColor"], "colors.keyColor", "#1F1F33", skin, warnings);
                skin.Keys.PressedFill = props.TryGetValue("keyPressedColor", out var kpc)
                    ? ImportColor(kpc, "colors.keyPressedColor", "#3B82F6", skin, warnings)
                    : "#3B82F6";
                skin.Keys.Border = props.TryGetValue("keyBorderColor", out var kbc)
                    ? ImportColor(kbc, "colors.keyBorderColor", "#47475B", skin, warnings)
                    : "#47475B";
                skin.Labels.Color = props.TryGetValue("keyLabelColor", out var klc)
                    ? ImportColor(klc, "colors.keyLabelColor", "#E2E8F0", skin, warnings)
                    : "#E2E8F0";
                skin.Labels.PressedColor = props.TryGetValue("keyLabelPressedColor", out var klpc)
                    ? ImportColor(klpc, "colors.keyLabelPressedColor", "#FFFFFF", skin, warnings)
                    : "#FFFFFF";
                skin.Labels.Size = props.TryGetValue("keyLabelSize", out var kls)
                    ? ImportNumber(kls, "colors.keyLabelSize", 0.0, 50.0, 28.0, skin, warnings)
                    : 28.0;
                skin.Labels.PressedSize = null;

                KeepIfPresent(props, "border", "colors.border", skin);
                KeepIfPresent(props, "label", "colors.label", skin);
                KeepIfPresent(props, "labelSize", "colors.labelSize", skin);
                ImportPerKeyKeyColors(props, skin, warnings);
                // An export writes keyColor into keyColors for every key without a colour of its own, so such an entry
                // says nothing beyond keys.fill.
                foreach (var key in skin.Keys.Fills.Where(f => f.Value == skin.Keys.Fill).Select(f => f.Key).ToList())
                    skin.Keys.Fills.Remove(key);
            }
            else
            {
                skin.Keys.Fill = "#2A2A3E";
                skin.Keys.PressedFill = props.TryGetValue("keyPressedColor", out var kpc)
                    ? ImportColor(kpc, "colors.keyPressedColor", "#6366F1", skin, warnings)
                    : "#6366F1";
                skin.Keys.Border = props.TryGetValue("border", out var bEl)
                    ? ImportColor(bEl, "colors.border", "#444444", skin, warnings)
                    : "#444444";
                skin.Labels.Color = props.TryGetValue("label", out var lEl)
                    ? ImportColor(lEl, "colors.label", "#FFFFFF", skin, warnings)
                    : "#FFFFFF";
                skin.Labels.PressedColor = skin.Labels.Color;
                skin.Labels.Size = props.TryGetValue("labelSize", out var lsEl)
                    ? ImportNumber(lsEl, "colors.labelSize", 0.0, 50.0, 18.0, skin, warnings)
                    : 18.0;
                skin.Labels.PressedSize = skin.Labels.Size;
                ImportPerKeyKeyColors(props, skin, warnings);

                KeepIfPresent(props, "keyColor", "colors.keyColor", skin);
                KeepIfPresent(props, "keyBorderColor", "colors.keyBorderColor", skin);
                KeepIfPresent(props, "keyLabelColor", "colors.keyLabelColor", skin);
                KeepIfPresent(props, "keyLabelSize", "colors.keyLabelSize", skin);
                KeepIfPresent(props, "keyLabelPressedColor", "colors.keyLabelPressedColor", skin);
            }

            ImportRtsColorsShared(props, skin, warnings);
        }

        // Rhythm Typer draws a skin file's keys from these tables whether or not the file also has keyColor.
        private static void ImportPerKeyKeyColors(Dictionary<string, JsonElement> props, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (props.TryGetValue("keyColors", out var fills)) ImportPerKeyColorMap(fills, "colors.keyColors", skin.Keys.Fills, skin, warnings);
            if (props.TryGetValue("keyPressedColors", out var pressed)) ImportPerKeyColorMap(pressed, "colors.keyPressedColors", skin.Keys.PressedFills, skin, warnings);
            if (props.TryGetValue("keyBorderColors", out var borders)) ImportPerKeyColorMap(borders, "colors.keyBorderColors", skin.Keys.Borders, skin, warnings);
            if (props.TryGetValue("keyLabelColors", out var labels)) ImportPerKeyColorMap(labels, "colors.keyLabelColors", skin.Labels.Colors, skin, warnings);
        }

        private static void ApplyLegacyKeyDefaults(OrtsSkin skin)
        {
            skin.Keys.Fill = "#2A2A3E";
            skin.Keys.PressedFill = "#6366F1";
            skin.Keys.Border = "#444444";
            skin.Labels.Color = "#FFFFFF";
            skin.Labels.PressedColor = "#FFFFFF";
            skin.Labels.Size = 18.0;
            skin.Labels.PressedSize = 18.0;
            skin.Approach.Color = "#00D9FF";
        }

        private static readonly HashSet<string> KnownRtsColorKeys = new(StringComparer.Ordinal)
        {
            "accent", "judgmentMarvelous", "judgment300", "judgment200", "judgment100", "judgment50", "judgmentMiss",
            "keyColor", "keyPressedColor", "keyBorderColor", "keyLabelColor", "keyLabelPressedColor", "keyLabelSize",
            "border", "label", "labelSize", "keyBorderThickness", "keyLabelEnabled",
            "keyColors", "keyPressedColors", "keyBorderColors", "keyLabelColors",
            "approachCircle", "approachCircleColor", "approachCircleThickness", "keyApproachCircles",
            "holdNote", "holdNoteColor", "holdNoteBorderColor", "holdNoteActive", "holdNoteActiveColor",
            "holdNoteOpacity", "keyHoldNotes", "keyHoldNotesActive",
            "simultaneousNotesEnabled", "simultaneousNoteColor",
            "typingTextSize", "typingPadding", "typingBackgroundColor", "typingBorderColor",
            "correctCharColor", "incorrectCharColor", "currentCharColor", "pendingCharColor",
            "progressBarColor", "progressBarBackgroundColor"
        };

        private static void ImportRtsColorsShared(Dictionary<string, JsonElement> props, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (props.TryGetValue("keyBorderThickness", out var kbt))
                skin.Keys.BorderWidth = ImportNumber(kbt, "colors.keyBorderThickness", 0.0, 10.0, OrtsDefaults.KeyBorderWidth, skin, warnings);
            if (props.TryGetValue("keyLabelEnabled", out var kle))
                skin.Labels.Shown = ImportBool(kle, "colors.keyLabelEnabled", OrtsDefaults.LabelsShown, skin, warnings);

            skin.Approach.Color = ImportPriorityColor(props, new[] { "approachCircle", "approachCircleColor" }, "#00D9FF", skin, warnings) ?? "#00D9FF";
            if (props.TryGetValue("approachCircleThickness", out var act))
                skin.Approach.Thickness = ImportNumber(act, "colors.approachCircleThickness", 1.0, 20.0, OrtsDefaults.ApproachThickness, skin, warnings);
            if (props.TryGetValue("keyApproachCircles", out var kac))
                ImportPerKeyColorMap(kac, "colors.keyApproachCircles", skin.Approach.Colors, skin, warnings);

            skin.Hold.Color = ImportPriorityColor(props, new[] { "holdNote", "holdNoteColor", "holdNoteBorderColor" }, null, skin, warnings);
            skin.Hold.HeldColor = ImportPriorityColor(props, new[] { "holdNoteActive", "holdNoteActiveColor" }, null, skin, warnings);
            if (props.TryGetValue("holdNoteOpacity", out var hno))
                skin.Hold.Opacity = ImportNumber(hno, "colors.holdNoteOpacity", 0.0, 1.0, OrtsDefaults.HoldOpacity, skin, warnings);
            if (props.TryGetValue("keyHoldNotes", out var khn))
                ImportPerKeyColorMap(khn, "colors.keyHoldNotes", skin.Hold.Colors, skin, warnings);
            if (props.TryGetValue("keyHoldNotesActive", out var khna))
                ImportPerKeyColorMap(khna, "colors.keyHoldNotesActive", skin.Hold.HeldColors, skin, warnings);

            bool? simEnabled = props.TryGetValue("simultaneousNotesEnabled", out var sne)
                ? ImportOptionalBool(sne, "colors.simultaneousNotesEnabled", skin, warnings)
                : null;
            string? simColor = props.TryGetValue("simultaneousNoteColor", out var snc)
                ? ImportOptionalColor(snc, "colors.simultaneousNoteColor", skin, warnings)
                : null;
            if (simEnabled != null || simColor != null)
                skin.NoteColoring.Simultaneous = new OrtsSimultaneousColoring { Enabled = simEnabled, Color = simColor };

            if (props.TryGetValue("typingTextSize", out var tts)) skin.Typing.TextSize = ImportOptionalNumber(tts, "colors.typingTextSize", 12.0, 120.0, skin, warnings);
            if (props.TryGetValue("typingPadding", out var tp)) skin.Typing.Padding = ImportOptionalNumber(tp, "colors.typingPadding", 0.0, 100.0, skin, warnings);
            if (props.TryGetValue("typingBackgroundColor", out var tbg)) skin.Typing.BoxFill = ImportOptionalColor(tbg, "colors.typingBackgroundColor", skin, warnings);
            if (props.TryGetValue("typingBorderColor", out var tbd)) skin.Typing.BoxBorder = ImportOptionalColor(tbd, "colors.typingBorderColor", skin, warnings);
            if (props.TryGetValue("correctCharColor", out var tcc)) skin.Typing.TypedColor = ImportOptionalColor(tcc, "colors.correctCharColor", skin, warnings);
            if (props.TryGetValue("incorrectCharColor", out var tic)) skin.Typing.WrongColor = ImportOptionalColor(tic, "colors.incorrectCharColor", skin, warnings);
            if (props.TryGetValue("currentCharColor", out var tcur)) skin.Typing.CurrentColor = ImportOptionalColor(tcur, "colors.currentCharColor", skin, warnings);
            if (props.TryGetValue("pendingCharColor", out var tpen)) skin.Typing.UntypedColor = ImportOptionalColor(tpen, "colors.pendingCharColor", skin, warnings);
            if (props.TryGetValue("progressBarColor", out var tpb)) skin.Typing.TimeBarColor = ImportOptionalColor(tpb, "colors.progressBarColor", skin, warnings);
            if (props.TryGetValue("progressBarBackgroundColor", out var tpbg)) skin.Typing.TimeBarTrack = ImportOptionalColor(tpbg, "colors.progressBarBackgroundColor", skin, warnings);

            // Preserve all .rts-only fields (holdNoteThickness, simultaneousNoteGlowColor, ignoreSimultaneousForHoldNotes,
            // noteOpacity, background, keyboardBackground, keyDefault, keyPressed, noteDefault) and any unknown color fields.
            foreach (var (k, v) in props)
            {
                if (!KnownRtsColorKeys.Contains(k))
                    skin.RhythmTyper[$"colors.{k}"] = v.Clone();
            }
        }

        private static string? ImportPriorityColor(
            Dictionary<string, JsonElement> props,
            string[] candidates,
            string? fallback,
            OrtsSkin skin,
            List<OrtsDiagnostic> warnings)
        {
            string? winner = null;
            bool found = false;
            foreach (string name in candidates)
            {
                if (!props.TryGetValue(name, out var el) || el.ValueKind == JsonValueKind.Null)
                    continue;
                string rtsPath = $"colors.{name}";
                if (!found)
                {
                    found = true;
                    winner = fallback != null
                        ? ImportColor(el, rtsPath, fallback, skin, warnings)
                        : ImportOptionalColor(el, rtsPath, skin, warnings);
                }
                else
                {
                    skin.RhythmTyper[rtsPath] = el.Clone();
                }
            }
            return found ? winner : fallback;
        }

        private static void ImportRtsSnap(JsonElement? snapEnabledEl, JsonElement? snapColorsEl, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (snapEnabledEl == null ||
                (snapEnabledEl.Value.ValueKind != JsonValueKind.True && snapEnabledEl.Value.ValueKind != JsonValueKind.False))
            {
                if (snapEnabledEl != null && snapEnabledEl.Value.ValueKind != JsonValueKind.Null)
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'snapColoringEnabled'; kept in rhythmTyper.", "snapColoringEnabled"));
                    skin.RhythmTyper["snapColoringEnabled"] = snapEnabledEl.Value.Clone();
                }
                if (snapColorsEl != null)
                    skin.RhythmTyper["snapColors"] = snapColorsEl.Value.Clone();
                return;
            }

            // A skin that names no mode snaps forward in Rhythm Typer, which is not this format's default.
            var snap = new OrtsSnapColoring { Enabled = snapEnabledEl.Value.GetBoolean(), Mode = RelativeSnapModes.ForwardName };
            skin.NoteColoring.Snap = snap;
            if (snapColorsEl == null) return;
            if (snapColorsEl.Value.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected object for 'snapColors'; kept in rhythmTyper.", "snapColors"));
                skin.RhythmTyper["snapColors"] = snapColorsEl.Value.Clone();
                return;
            }

            foreach (var prop in snapColorsEl.Value.EnumerateObject())
            {
                string path = $"snapColors.{prop.Name}";
                if (prop.Name == "relativeSnapMode")
                {
                    if (prop.Value.ValueKind == JsonValueKind.String && OrtsDefaults.ValidSnapModes.Contains(prop.Value.GetString()!))
                        snap.Mode = prop.Value.GetString()!;
                    else if (prop.Value.ValueKind != JsonValueKind.Null)
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", "Unknown 'snapColors.relativeSnapMode'; using 'global', as Rhythm Typer does.", path));
                        snap.Mode = RelativeSnapModes.GlobalName;
                        skin.RhythmTyper[path] = prop.Value.Clone();
                    }
                }
                else if (prop.Name == "holdNoteSnapColoringEnabled")
                {
                    snap.HoldRings = ImportBool(prop.Value, path, OrtsDefaults.SnapHoldRings, skin, warnings);
                }
                else if (OrtsDefaults.SnapDivisionSet.Contains(prop.Name))
                {
                    if (ImportOptionalColor(prop.Value, path, skin, warnings) is string col)
                        snap.Colors[prop.Name] = col;
                }
                else
                {
                    skin.RhythmTyper[path] = prop.Value.Clone();
                }
            }
        }

        private static void ImportRtsKeyboard(JsonElement el, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'keyboard'; kept in rhythmTyper.", "keyboard"));
                skin.RhythmTyper["keyboard"] = el.Clone();
                return;
            }
            var kb = skin.Keyboard;
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"keyboard.{prop.Name}";
                switch (prop.Name)
                {
                    case "size": kb.Size = ImportNumber(prop.Value, path, 0.2, 3.0, OrtsDefaults.KeyboardSize, skin, warnings); break;
                    case "spacing": kb.Spacing = ImportNumber(prop.Value, path, 0.2, 3.0, OrtsDefaults.KeyboardSpacing, skin, warnings); break;
                    case "rowSpacing": kb.RowSpacing = ImportNumber(prop.Value, path, 0.2, 3.0, OrtsDefaults.KeyboardRowSpacing, skin, warnings); break;
                    case "offsetX": kb.OffsetX = ImportNumber(prop.Value, path, -500.0, 500.0, OrtsDefaults.KeyboardOffsetX, skin, warnings); break;
                    case "offsetY": kb.OffsetY = ImportNumber(prop.Value, path, -500.0, 500.0, OrtsDefaults.KeyboardOffsetY, skin, warnings); break;
                    case "rowOffsets":
                        if (prop.Value.ValueKind != JsonValueKind.Array)
                        {
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected array for 'keyboard.rowOffsets'; kept in rhythmTyper.", path));
                            skin.RhythmTyper[path] = prop.Value.Clone();
                        }
                        else
                        {
                            double[] rows = (double[])OrtsDefaults.KeyboardRowOffsets.Clone();
                            int count = Math.Min(3, prop.Value.GetArrayLength());
                            for (int i = 0; i < count; i++)
                            {
                                if (OrtsPackage.TryReadFiniteDouble(prop.Value[i], out double v)) rows[i] = v;
                                else warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid number at '{path}[{i}]'; using default.", $"{path}[{i}]"));
                            }
                            kb.RowOffsets = rows;
                        }
                        break;
                    case "split": kb.Split = ImportNumber(prop.Value, path, 0.0, 200.0, OrtsDefaults.KeyboardSplit, skin, warnings); break;
                    case "layout":
                        if (prop.Value.ValueKind == JsonValueKind.String) kb.Layout = prop.Value.GetString() ?? OrtsDefaults.KeyboardLayout;
                        else { warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'keyboard.layout'; using default.", path)); skin.RhythmTyper[path] = prop.Value.Clone(); }
                        break;
                    case "urBarScale": kb.UrBarScale = ImportNumber(prop.Value, path, 0.0, 2.0, OrtsDefaults.KeyboardUrBarScale, skin, warnings); break;
                    default: skin.RhythmTyper[path] = prop.Value.Clone(); break;
                }
            }
        }

        private static void ImportRtsVisual(JsonElement el, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'visual'; kept in rhythmTyper.", "visual"));
                skin.RhythmTyper["visual"] = el.Clone();
                return;
            }
            var v = skin.Visual;
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"visual.{prop.Name}";
                switch (prop.Name)
                {
                    case "shapeType":
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            string raw = prop.Value.GetString() ?? "";
                            string normalized = raw.ToLowerInvariant() switch
                            {
                                "rectangle" => "square",
                                "rounded_rect" => "rounded_square",
                                var other => other
                            };
                            if (OrtsDefaults.ValidShapeTypes.Contains(normalized))
                                v.ShapeType = normalized;
                            else
                            {
                                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", $"Unknown shape '{raw}'; using default '{OrtsDefaults.VisualShapeType}'.", path));
                                skin.RhythmTyper[path] = prop.Value.Clone();
                            }
                        }
                        else
                        {
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Invalid 'visual.shapeType'; kept in rhythmTyper.", path));
                            skin.RhythmTyper[path] = prop.Value.Clone();
                        }
                        break;
                    case "particlesEnabled": v.ParticlesEnabled = ImportBool(prop.Value, path, OrtsDefaults.VisualParticlesEnabled, skin, warnings); break;
                    case "keyPressAnimation": v.KeyPressAnimation = ImportBool(prop.Value, path, OrtsDefaults.VisualKeyPressAnimation, skin, warnings); break;
                    case "keyPressGlowIntensity": v.KeyPressGlowIntensity = ImportNumber(prop.Value, path, 0.0, 100.0, OrtsDefaults.VisualKeyPressGlowIntensity, skin, warnings); break;
                    case "hitGlowIntensity": v.HitGlowIntensity = ImportNumber(prop.Value, path, 0.0, 100.0, OrtsDefaults.VisualHitGlowIntensity, skin, warnings); break;
                    default: skin.RhythmTyper[path] = prop.Value.Clone(); break;
                }
            }
        }

        private static void ImportRtsKeyImages(JsonElement el, Dictionary<string, byte[]> entries, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'keys'; kept in rhythmTyper.", "keys"));
                skin.RhythmTyper["keys"] = el.Clone();
                return;
            }
            var kept = new JsonObject();
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"keys.{prop.Name}";
                Action<OrtsAssetRef<OrtsImage>>? assign = KeyImageTarget(prop.Name, el, skin.Keys);
                if (assign != null && prop.Value.ValueKind == JsonValueKind.String &&
                    TryValidateImportedImage(prop.Value.GetString(), entries, path, warnings, out string normPath))
                {
                    assign(OrtsAssetRef<OrtsImage>.Present(new OrtsImage(normPath, 1.0)));
                }
                else
                {
                    if (assign != null && prop.Value.ValueKind != JsonValueKind.String)
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Missing image path at '{path}'.", path));
                    kept[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
                }
            }
            if (kept.Count > 0)
                skin.RhythmTyper["keys"] = ToJsonElement(kept);
        }

        // Where the image of the keys entry called name goes, or null for a name no key is looked up by. A bare key name
        // ("a") counts only when the table has no "key-a", which is the name Rhythm Typer reads.
        private static Action<OrtsAssetRef<OrtsImage>>? KeyImageTarget(string name, JsonElement table, OrtsKeys keys)
        {
            if (name == RtsKeyImages.All) return image => keys.Image = image;
            if (name == RtsKeyImages.PressedAll) return image => keys.PressedImage = image;
            if (RtsKeyImages.TryParse(name, out byte named, out bool pressed))
                return image => (pressed ? keys.PressedImages : keys.Images)[named] = image;
            if (FormatKeys.TryFromRhythmTyper(name, out byte bare) && !table.TryGetProperty(RtsKeyImages.NameOf(bare, pressed: false), out _))
                return image => keys.Images[bare] = image;
            return null;
        }

        private static void ImportRtsJudgmentImages(JsonElement el, Dictionary<string, byte[]> entries, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'judgments'; kept in rhythmTyper.", "judgments"));
                skin.RhythmTyper["judgments"] = el.Clone();
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"judgments.{prop.Name}";
                if (!OrtsDefaults.JudgmentImageNameSet.Contains(prop.Name))
                {
                    skin.RhythmTyper[path] = prop.Value.Clone();
                    continue;
                }
                string? rawFile = null;
                double scale = 1.0;
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    rawFile = prop.Value.GetString();
                }
                else if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.TryGetProperty("image", out var imgEl) && imgEl.ValueKind == JsonValueKind.String)
                        rawFile = imgEl.GetString();
                    if (prop.Value.TryGetProperty("scale", out var scaleEl))
                        scale = ImportNumber(scaleEl, $"{path}.scale", 0.1, 3.0, 1.0, skin, warnings);
                }

                if (TryValidateImportedImage(rawFile, entries, path, warnings, out string normPath))
                    skin.Judgments.Images.Entries[prop.Name] = OrtsAssetRef<OrtsImage>.Present(new OrtsImage(normPath, scale));
                else
                    skin.RhythmTyper[path] = prop.Value.Clone();
            }
        }

        private static void ImportRtsAudioMap(
            JsonElement el,
            string groupName,
            IReadOnlySet<string> allowedNames,
            Dictionary<string, OrtsAssetRef<string>> target,
            Dictionary<string, byte[]> entries,
            OrtsSkin skin,
            List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON object for '{groupName}'; kept in rhythmTyper.", groupName));
                skin.RhythmTyper[groupName] = el.Clone();
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"{groupName}.{prop.Name}";
                if (!allowedNames.Contains(prop.Name))
                {
                    skin.RhythmTyper[path] = prop.Value.Clone();
                    continue;
                }
                if (prop.Value.ValueKind == JsonValueKind.String &&
                    TryValidateImportedAudio(prop.Value.GetString(), entries, path, warnings, out string normPath))
                {
                    target[prop.Name] = OrtsAssetRef<string>.Present(normPath);
                }
                else
                {
                    skin.RhythmTyper[path] = prop.Value.Clone();
                }
            }
        }

        private static void ImportPerKeyColorMap(
            JsonElement el,
            string rtsPath,
            Dictionary<byte, string> target,
            OrtsSkin skin,
            List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON object for '{rtsPath}'; kept in rhythmTyper.", rtsPath));
                skin.RhythmTyper[rtsPath] = el.Clone();
                return;
            }
            // Rhythm Typer looks the space bar up under " " only, so that entry wins over one named "space".
            bool hasSpaceEntry = el.TryGetProperty(" ", out _);
            var kept = new JsonObject();
            foreach (var prop in el.EnumerateObject())
            {
                if (!FormatKeys.TryFromRhythmTyper(prop.Name, out byte keyNum) || (hasSpaceEntry && keyNum == FormatKeys.SpaceKey && prop.Name != " "))
                {
                    kept[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
                    continue;
                }
                if (TryParseRtsColor(prop.Value, out string hex, out bool lossy))
                {
                    target[keyNum] = hex;
                    if (lossy)
                        kept[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
                }
                else
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_RTS_COLOR_INVALID", $"Unreadable color for '{rtsPath}.{prop.Name}'; kept in rhythmTyper.", $"{rtsPath}.{prop.Name}"));
                    kept[prop.Name] = JsonNode.Parse(prop.Value.GetRawText());
                }
            }
            if (kept.Count > 0)
                skin.RhythmTyper[rtsPath] = ToJsonElement(kept);
        }

        private static bool TryValidateImportedImage(
            string? rawPath,
            Dictionary<string, byte[]> entries,
            string diagPath,
            List<OrtsDiagnostic> warnings,
            out string normalized)
        {
            normalized = "";
            if (string.IsNullOrEmpty(rawPath))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Missing image path at '{diagPath}'.", diagPath));
                return false;
            }
            string candidate = rawPath.Replace('\\', '/');
            if (!OrtsPackage.IsValidAssetPath(candidate))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Invalid image path '{rawPath}' at '{diagPath}'.", diagPath));
                return false;
            }
            if (!OrtsPackage.IsValidImageExtension(candidate))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Unsupported image extension for '{candidate}' at '{diagPath}'.", diagPath));
                return false;
            }
            if (!entries.TryGetValue(candidate, out byte[]? bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_MISSING", $"Image '{candidate}' at '{diagPath}' is missing from source.", diagPath));
                return false;
            }
            if (!OrtsPackage.TryValidateImageBytes(candidate, bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Image '{candidate}' at '{diagPath}' could not be decoded.", diagPath));
                return false;
            }
            normalized = candidate;
            return true;
        }

        private static bool TryValidateImportedAudio(
            string? rawPath,
            Dictionary<string, byte[]> entries,
            string diagPath,
            List<OrtsDiagnostic> warnings,
            out string normalized)
        {
            normalized = "";
            if (string.IsNullOrEmpty(rawPath))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_AUDIO_INVALID", $"Missing audio path at '{diagPath}'.", diagPath));
                return false;
            }
            string candidate = rawPath.Replace('\\', '/');
            if (!OrtsPackage.IsValidAssetPath(candidate))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Invalid audio path '{rawPath}' at '{diagPath}'.", diagPath));
                return false;
            }
            if (!OrtsPackage.IsValidAudioExtension(candidate))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_AUDIO_INVALID", $"Unsupported audio extension for '{candidate}' at '{diagPath}'.", diagPath));
                return false;
            }
            if (!entries.TryGetValue(candidate, out byte[]? bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_MISSING", $"Audio '{candidate}' at '{diagPath}' is missing from source.", diagPath));
                return false;
            }
            if (!OrtsPackage.TryValidateAudioBytes(candidate, bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_AUDIO_INVALID", $"Audio '{candidate}' at '{diagPath}' has an invalid format header.", diagPath));
                return false;
            }
            normalized = candidate;
            return true;
        }

        private static string ImportColor(JsonElement el, string rtsPath, string fallback, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (TryParseRtsColor(el, out string hex, out bool lossy))
            {
                if (lossy)
                    skin.RhythmTyper[rtsPath] = el.Clone();
                return hex;
            }
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_RTS_COLOR_INVALID", $"Unreadable color at '{rtsPath}'; using default '{fallback}' and preserving original.", rtsPath));
            skin.RhythmTyper[rtsPath] = el.Clone();
            return fallback;
        }

        private static string? ImportOptionalColor(JsonElement el, string rtsPath, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null)
                return null;
            if (TryParseRtsColor(el, out string hex, out bool lossy))
            {
                if (lossy)
                    skin.RhythmTyper[rtsPath] = el.Clone();
                return hex;
            }
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_RTS_COLOR_INVALID", $"Unreadable color at '{rtsPath}'; leaving unset and preserving original.", rtsPath));
            skin.RhythmTyper[rtsPath] = el.Clone();
            return null;
        }

        private static double ImportNumber(JsonElement el, string rtsPath, double min, double max, double fallback, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (!OrtsPackage.TryReadFiniteDouble(el, out double val))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid number at '{rtsPath}'; using default and preserving original.", rtsPath));
                skin.RhythmTyper[rtsPath] = el.Clone();
                return fallback;
            }
            if (val < min || val > max)
            {
                double clamped = Math.Clamp(val, min, max);
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_NUMBER_OUT_OF_RANGE", $"Value {val} at '{rtsPath}' is outside [{min}, {max}]; clamped to {clamped}.", rtsPath));
                return clamped;
            }
            return val;
        }

        private static double? ImportOptionalNumber(JsonElement el, string rtsPath, double min, double max, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null) return null;
            if (!OrtsPackage.TryReadFiniteDouble(el, out double val))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid number at '{rtsPath}'; ignoring and preserving original.", rtsPath));
                skin.RhythmTyper[rtsPath] = el.Clone();
                return null;
            }
            if (val < min || val > max)
            {
                double clamped = Math.Clamp(val, min, max);
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_NUMBER_OUT_OF_RANGE", $"Value {val} at '{rtsPath}' is outside [{min}, {max}]; clamped to {clamped}.", rtsPath));
                return clamped;
            }
            return val;
        }

        private static bool ImportBool(JsonElement el, string rtsPath, bool fallback, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid boolean at '{rtsPath}'; using default and preserving original.", rtsPath));
            skin.RhythmTyper[rtsPath] = el.Clone();
            return fallback;
        }

        private static bool? ImportOptionalBool(JsonElement el, string rtsPath, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid boolean at '{rtsPath}'; ignoring and preserving original.", rtsPath));
            skin.RhythmTyper[rtsPath] = el.Clone();
            return null;
        }

        private static void KeepIfPresent(Dictionary<string, JsonElement> props, string name, string rtsPath, OrtsSkin skin)
        {
            if (props.TryGetValue(name, out var el))
                skin.RhythmTyper[rtsPath] = el.Clone();
        }

        private static JsonElement ToJsonElement(JsonNode node)
        {
            using var doc = JsonDocument.Parse(node.ToJsonString());
            return doc.RootElement.Clone();
        }

        /// <summary>
        /// Parses any Rhythm Typer color representation (<c>#RGB</c>, <c>#RGBA</c>, <c>#RRGGBB</c>, <c>#RRGGBBAA</c>,
        /// <c>rgb(r,g,b)</c>, <c>rgba(r,g,b,a)</c>, or <c>{r,g,b,a}</c>) into canonical uppercase <c>.orts</c> hex,
        /// using half-away-from-zero alpha rounding and reporting whether alpha rounding lost precision.
        /// </summary>
        public static bool TryParseRtsColor(JsonElement el, out string hex, out bool lossyAlpha)
        {
            hex = "";
            lossyAlpha = false;
            if (el.ValueKind == JsonValueKind.String)
                return TryParseRtsColorString(el.GetString(), out hex, out lossyAlpha);
            if (el.ValueKind == JsonValueKind.Object)
                return TryParseRtsColorObject(el, out hex, out lossyAlpha);
            return false;
        }

        private static bool TryParseRtsColorString(string? raw, out string hex, out bool lossyAlpha)
        {
            hex = "";
            lossyAlpha = false;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();

            if (s[0] == '#')
            {
                ReadOnlySpan<char> body = s.AsSpan(1);
                if (body.Length is not (3 or 4 or 6 or 8)) return false;
                for (int i = 0; i < body.Length; i++)
                    if (!Uri.IsHexDigit(body[i])) return false;

                byte r, g, b, a = 255;
                if (body.Length == 3 || body.Length == 4)
                {
                    r = ExpandNibble(body[0]);
                    g = ExpandNibble(body[1]);
                    b = ExpandNibble(body[2]);
                    if (body.Length == 4) a = ExpandNibble(body[3]);
                }
                else
                {
                    r = byte.Parse(body.Slice(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    g = byte.Parse(body.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    b = byte.Parse(body.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    if (body.Length == 8) a = byte.Parse(body.Slice(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                }
                hex = FormatOrtsHex(r, g, b, a);
                return true;
            }

            bool isRgba = s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase);
            bool isRgb = !isRgba && s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase);
            if ((!isRgb && !isRgba) || !s.EndsWith(')'))
                return false;

            int open = s.IndexOf('(');
            string[] parts = s.Substring(open + 1, s.Length - open - 2).Split(',');
            int expected = isRgba ? 4 : 3;
            if (parts.Length != expected) return false;

            double[] values = new double[expected];
            for (int i = 0; i < expected; i++)
            {
                if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i]))
                    return false;
            }

            byte cr = ClampRoundChannel(values[0]);
            byte cg = ClampRoundChannel(values[1]);
            byte cb = ClampRoundChannel(values[2]);
            double alpha = isRgba ? Math.Clamp(values[3], 0.0, 1.0) : 1.0;
            byte ca = RoundAlphaAwayFromZero(alpha, out lossyAlpha);
            hex = FormatOrtsHex(cr, cg, cb, ca);
            return true;
        }

        private static bool TryParseRtsColorObject(JsonElement el, out string hex, out bool lossyAlpha)
        {
            hex = "";
            lossyAlpha = false;
            if (!el.TryGetProperty("r", out var rEl) || !OrtsPackage.TryReadFiniteDouble(rEl, out double r) ||
                !el.TryGetProperty("g", out var gEl) || !OrtsPackage.TryReadFiniteDouble(gEl, out double g) ||
                !el.TryGetProperty("b", out var bEl) || !OrtsPackage.TryReadFiniteDouble(bEl, out double b))
                return false;

            double a = 1.0;
            if (el.TryGetProperty("a", out var aEl))
            {
                if (!OrtsPackage.TryReadFiniteDouble(aEl, out a))
                    return false;
                a = Math.Clamp(a, 0.0, 1.0);
            }

            byte ca = RoundAlphaAwayFromZero(a, out lossyAlpha);
            hex = FormatOrtsHex(ClampRoundChannel(r), ClampRoundChannel(g), ClampRoundChannel(b), ca);
            return true;
        }

        private static byte ExpandNibble(char c)
        {
            int v = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => 0
            };
            return (byte)((v << 4) | v);
        }

        private static byte ClampRoundChannel(double value) =>
            (byte)Math.Round(Math.Clamp(value, 0.0, 255.0), MidpointRounding.AwayFromZero);

        private static byte RoundAlphaAwayFromZero(double alpha, out bool lossy)
        {
            byte alphaByte = (byte)Math.Round(alpha * 255.0, MidpointRounding.AwayFromZero);
            double roundTripped = Math.Round(alphaByte / 255.0, 3, MidpointRounding.AwayFromZero);
            lossy = Math.Abs(roundTripped - alpha) > 1e-9;
            return alphaByte;
        }

        private static string FormatOrtsHex(byte r, byte g, byte b, byte a) =>
            a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}{a:X2}";

        private static (byte R, byte G, byte B, byte A) ParseOrtsHexRgba(string hex)
        {
            if (!OrtsPackage.TryNormalizeStrictColor(hex, out string norm))
                return (255, 255, 255, 255);
            byte r = byte.Parse(norm.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte g = byte.Parse(norm.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte b = byte.Parse(norm.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte a = norm.Length == 9 ? byte.Parse(norm.AsSpan(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : (byte)255;
            return (r, g, b, a);
        }

        private static JsonObject MakeRtsRgbaNode(string ortsHex)
        {
            var (r, g, b, a) = ParseOrtsHexRgba(ortsHex);
            return new JsonObject
            {
                ["r"] = r,
                ["g"] = g,
                ["b"] = b,
                ["a"] = Math.Round(a / 255.0, 3, MidpointRounding.AwayFromZero)
            };
        }

        private static JsonNode MakeRtsPerKeyColorNode(string ortsHex)
        {
            var (r, g, b, a) = ParseOrtsHexRgba(ortsHex);
            return JsonValue.Create(FormatOrtsHex(r, g, b, a))!;
        }

        // Run over the finished document, so that values kept from the source are written for the game too: text where it
        // hands a color to its canvas as it is, and a key's entry under the one name it looks up.
        private static void WriteColorsForTheGame(JsonObject root)
        {
            if (root["snapColors"] is JsonObject snap)
            {
                foreach (string division in OrtsDefaults.SnapDivisions)
                    WriteColorAsText(snap, division);
            }
            if (root["colors"] is not JsonObject colors) return;
            foreach (string name in RtsColorText.Names)
                WriteColorAsText(colors, name);
            foreach (string table in RtsColorText.KeyTables)
            {
                if (colors[table] is not JsonObject entries) continue;
                foreach (string name in entries.Select(entry => entry.Key).ToList())
                {
                    if (RtsColorText.LookedUpName(name) is not { } lookedUp) continue;
                    string written = name;
                    if (name != lookedUp && !entries.ContainsKey(lookedUp))
                    {
                        var value = entries[name];
                        entries.Remove(name);
                        entries[lookedUp] = value;
                        written = lookedUp;
                    }
                    WriteColorAsText(entries, written);
                }
            }
        }

        private static void WriteColorAsText(JsonObject target, string name)
        {
            if (target[name] is not JsonObject color) return;
            var element = JsonSerializer.SerializeToElement(color);
            if (!element.TryGetProperty("r", out var rEl) || !OrtsPackage.TryReadFiniteDouble(rEl, out double r) ||
                !element.TryGetProperty("g", out var gEl) || !OrtsPackage.TryReadFiniteDouble(gEl, out double g) ||
                !element.TryGetProperty("b", out var bEl) || !OrtsPackage.TryReadFiniteDouble(bEl, out double b))
                return;
            double a = 1.0;
            if (element.TryGetProperty("a", out var aEl) && !OrtsPackage.TryReadFiniteDouble(aEl, out a)) return;
            target[name] = RtsColorText.Of(r, g, b, a);
        }

        private static OrtsConvertResult ExportSkinToRts(
            OrtsSkin skin,
            Action<PackageArchive> saveAction,
            List<OrtsDiagnostic> warnings,
            List<OrtsDiagnostic> errors)
        {
            try
            {
                JsonObject root = BuildRtsDocument(skin, warnings);
                byte[] jsonBytes = StrictUtf8.GetBytes(root.ToJsonString(WriteJsonOptions));

                using var outArchive = PackageArchive.Create();
                outArchive.SetEntry(OrtsPackage.SkinEntryName, jsonBytes, CompressionLevel.Optimal);
                foreach (var (name, data) in skin.ExtraEntries)
                {
                    if (string.Equals(name, OrtsPackage.SkinEntryName, StringComparison.Ordinal))
                        continue;
                    outArchive.SetEntry(name, data, CompressionLevel.Optimal);
                }
                saveAction(outArchive);
                return new OrtsConvertResult(true, skin, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_WRITE_FAILED", $"Failed to write .rts archive: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
            catch (Exception ex) when (ex is InvalidOperationException or EncoderFallbackException)
            {
                errors.Add(new OrtsDiagnostic("ERR_ORTS_JSON_INVALID", $"skin.json contains invalid UTF-16 text: {ex.Message}"));
                return new OrtsConvertResult(false, null, warnings, errors);
            }
        }

        private static JsonObject BuildRtsDocument(OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            var root = new JsonObject();

            // Write rhythmTyper preserved entries first so every .orts field overrides them except matching kept colors.
            foreach (var (dotPath, val) in skin.RhythmTyper)
                SetDotPath(root, dotPath, JsonNode.Parse(val.GetRawText()));

            root["name"] = skin.Name;
            root["author"] = skin.Author;
            if (!string.IsNullOrEmpty(skin.Author) && !skin.RhythmTyper.ContainsKey("creator"))
                root["creator"] = skin.Author;
            root["version"] = string.IsNullOrEmpty(skin.SkinVersion) ? "1.0" : skin.SkinVersion;
            root["description"] = skin.Description;

            var colors = EnsureObject(root, "colors");
            WriteRtsSingleColor(colors, "accent", "colors.accent", skin.Accent, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgmentMarvelous", "colors.judgmentMarvelous", skin.Judgments.Colors.Marvelous, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgment300", "colors.judgment300", skin.Judgments.Colors.Perfect, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgment200", "colors.judgment200", skin.Judgments.Colors.Great, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgment100", "colors.judgment100", skin.Judgments.Colors.Good, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgment50", "colors.judgment50", skin.Judgments.Colors.Bad, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "judgmentMiss", "colors.judgmentMiss", skin.Judgments.Colors.Miss, skin.RhythmTyper);

            WriteRtsSingleColor(colors, "keyColor", "colors.keyColor", skin.Keys.Fill, skin.RhythmTyper);
            WriteRtsKeyColorsWithBaseFill(colors, skin.Keys.Fills, skin.Keys.Fill, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "keyPressedColor", "colors.keyPressedColor", skin.Keys.PressedFill, skin.RhythmTyper);
            MergePerKeyColorMap(colors, "keyPressedColors", "colors.keyPressedColors", skin.Keys.PressedFills, skin.RhythmTyper);

            WriteRtsSingleColor(colors, "keyBorderColor", "colors.keyBorderColor", skin.Keys.Border, skin.RhythmTyper);
            WriteRtsMapEntryColor(colors, "border", "colors.border", skin.Keys.Border, skin.RhythmTyper);
            MergePerKeyColorMap(colors, "keyBorderColors", "colors.keyBorderColors", skin.Keys.Borders, skin.RhythmTyper);
            colors["keyBorderThickness"] = skin.Keys.BorderWidth;

            colors["keyLabelEnabled"] = skin.Labels.Shown;
            colors["keyLabelSize"] = skin.Labels.Size;
            colors["labelSize"] = skin.Labels.Size;
            WriteRtsSingleColor(colors, "keyLabelColor", "colors.keyLabelColor", skin.Labels.Color, skin.RhythmTyper);
            WriteRtsMapEntryColor(colors, "label", "colors.label", skin.Labels.Color, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "keyLabelPressedColor", "colors.keyLabelPressedColor", skin.Labels.PressedColor, skin.RhythmTyper);
            MergePerKeyColorMap(colors, "keyLabelColors", "colors.keyLabelColors", skin.Labels.Colors, skin.RhythmTyper);
            if (skin.Labels.PressedSize is double pressedSize && Math.Abs(pressedSize - (skin.Labels.Size + 2.0)) > 1e-6)
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_PRESSED_LABEL_SIZE",
                    $"Rhythm Typer draws pressed labels at size + 2; custom labels.pressedSize ({pressedSize}) cannot be represented in .rts.",
                    "labels.pressedSize"));

            WriteRtsMapEntryColor(colors, "approachCircle", "colors.approachCircle", skin.Approach.Color, skin.RhythmTyper);
            WriteRtsSingleColor(colors, "approachCircleColor", "colors.approachCircleColor", skin.Approach.Color, skin.RhythmTyper);
            colors["approachCircleThickness"] = skin.Approach.Thickness;
            MergePerKeyColorMap(colors, "keyApproachCircles", "colors.keyApproachCircles", skin.Approach.Colors, skin.RhythmTyper);

            if (skin.Hold.Color != null)
            {
                WriteRtsMapEntryColor(colors, "holdNote", "colors.holdNote", skin.Hold.Color, skin.RhythmTyper);
                WriteRtsSingleColor(colors, "holdNoteColor", "colors.holdNoteColor", skin.Hold.Color, skin.RhythmTyper);
                WriteRtsSingleColor(colors, "holdNoteBorderColor", "colors.holdNoteBorderColor", skin.Hold.Color, skin.RhythmTyper);
            }
            else
            {
                colors.Remove("holdNote");
                colors.Remove("holdNoteColor");
                colors.Remove("holdNoteBorderColor");
            }

            if (skin.Hold.HeldColor != null)
            {
                WriteRtsMapEntryColor(colors, "holdNoteActive", "colors.holdNoteActive", skin.Hold.HeldColor, skin.RhythmTyper);
                WriteRtsSingleColor(colors, "holdNoteActiveColor", "colors.holdNoteActiveColor", skin.Hold.HeldColor, skin.RhythmTyper);
            }
            else
            {
                colors.Remove("holdNoteActive");
                colors.Remove("holdNoteActiveColor");
            }

            colors["holdNoteOpacity"] = skin.Hold.Opacity;
            MergePerKeyColorMap(colors, "keyHoldNotes", "colors.keyHoldNotes", skin.Hold.Colors, skin.RhythmTyper);
            MergePerKeyColorMap(colors, "keyHoldNotesActive", "colors.keyHoldNotesActive", skin.Hold.HeldColors, skin.RhythmTyper);

            WriteRtsExtraSections(root, colors, skin, warnings);
            WriteColorsForTheGame(root);
            return root;
        }

        private static void WriteRtsExtraSections(JsonObject root, JsonObject colors, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            if (skin.NoteColoring.Simultaneous is { } sim)
            {
                if (sim.Enabled is bool enabled)
                    colors["simultaneousNotesEnabled"] = enabled;
                if (sim.Color != null)
                {
                    WriteRtsSingleColor(colors, "simultaneousNoteColor", "colors.simultaneousNoteColor", sim.Color, skin.RhythmTyper);
                    if (!skin.RhythmTyper.ContainsKey("colors.simultaneousNoteGlowColor"))
                        colors["simultaneousNoteGlowColor"] = MakeRtsRgbaNode(sim.Color);
                }
            }

            if (skin.Typing.TextSize is double tts) colors["typingTextSize"] = tts;
            if (skin.Typing.Padding is double tp) colors["typingPadding"] = tp;
            if (skin.Typing.BoxFill != null) WriteRtsSingleColor(colors, "typingBackgroundColor", "colors.typingBackgroundColor", skin.Typing.BoxFill, skin.RhythmTyper);
            if (skin.Typing.BoxBorder != null) WriteRtsSingleColor(colors, "typingBorderColor", "colors.typingBorderColor", skin.Typing.BoxBorder, skin.RhythmTyper);
            if (skin.Typing.TypedColor != null) WriteRtsSingleColor(colors, "correctCharColor", "colors.correctCharColor", skin.Typing.TypedColor, skin.RhythmTyper);
            if (skin.Typing.WrongColor != null) WriteRtsSingleColor(colors, "incorrectCharColor", "colors.incorrectCharColor", skin.Typing.WrongColor, skin.RhythmTyper);
            if (skin.Typing.CurrentColor != null) WriteRtsSingleColor(colors, "currentCharColor", "colors.currentCharColor", skin.Typing.CurrentColor, skin.RhythmTyper);
            if (skin.Typing.UntypedColor != null) WriteRtsSingleColor(colors, "pendingCharColor", "colors.pendingCharColor", skin.Typing.UntypedColor, skin.RhythmTyper);
            if (skin.Typing.TimeBarColor != null) WriteRtsSingleColor(colors, "progressBarColor", "colors.progressBarColor", skin.Typing.TimeBarColor, skin.RhythmTyper);
            if (skin.Typing.TimeBarTrack != null) WriteRtsSingleColor(colors, "progressBarBackgroundColor", "colors.progressBarBackgroundColor", skin.Typing.TimeBarTrack, skin.RhythmTyper);
            if (skin.Typing.CurrentGlow != null)
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_TYPING_GLOW_DROPPED", "Rhythm Typer has no typing.currentGlow field; omitted from .rts export.", "typing.currentGlow"));

            if (skin.NoteColoring.Snap is { } snap)
            {
                root["snapColoringEnabled"] = snap.Enabled;
                var snapObj = EnsureObject(root, "snapColors");
                snapObj["relativeSnapMode"] = snap.Mode;
                snapObj["holdNoteSnapColoringEnabled"] = snap.HoldRings;
                foreach (string div in OrtsDefaults.SnapDivisions)
                {
                    if (!snap.Colors.TryGetValue(div, out string? col))
                        continue;
                    WriteRtsMapEntryColor(snapObj, div, $"snapColors.{div}", col, skin.RhythmTyper);
                }
            }

            WriteRtsAssetSections(root, skin, warnings);

            var kb = EnsureObject(root, "keyboard");
            kb["size"] = skin.Keyboard.Size;
            kb["spacing"] = skin.Keyboard.Spacing;
            kb["rowSpacing"] = skin.Keyboard.RowSpacing;
            kb["offsetX"] = skin.Keyboard.OffsetX;
            kb["offsetY"] = skin.Keyboard.OffsetY;
            var rowOffsets = new JsonArray();
            for (int i = 0; i < 3; i++)
                rowOffsets.Add(skin.Keyboard.RowOffsets is { Length: > 0 } && i < skin.Keyboard.RowOffsets.Length
                    ? skin.Keyboard.RowOffsets[i]
                    : OrtsDefaults.KeyboardRowOffsets[i]);
            kb["rowOffsets"] = rowOffsets;
            kb["split"] = skin.Keyboard.Split;
            kb["layout"] = skin.Keyboard.Layout;
            kb["urBarScale"] = skin.Keyboard.UrBarScale;

            var vis = EnsureObject(root, "visual");
            if (string.Equals(skin.Visual.ShapeType, "triangle_flipped", StringComparison.Ordinal))
            {
                vis["shapeType"] = "triangle";
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_SHAPE_MAPPED", "Rhythm Typer does not support 'triangle_flipped'; exported as 'triangle'.", "visual.shapeType"));
            }
            else
            {
                vis["shapeType"] = skin.Visual.ShapeType;
            }
            vis["particlesEnabled"] = skin.Visual.ParticlesEnabled;
            vis["keyPressAnimation"] = skin.Visual.KeyPressAnimation;
            vis["keyPressGlowIntensity"] = skin.Visual.KeyPressGlowIntensity;
            vis["hitGlowIntensity"] = skin.Visual.HitGlowIntensity;
        }

        private static void WriteRtsAssetSections(JsonObject root, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            foreach (var (keyNum, assetRef) in skin.Keys.Images.OrderBy(kv => kv.Key))
                WriteRtsKeyImage(root, RtsKeyImages.NameOf(keyNum, pressed: false), FormatKeys.ToRtsKey(keyNum), $"keys.images.{keyNum}", assetRef, warnings);
            foreach (var (keyNum, assetRef) in skin.Keys.PressedImages.OrderBy(kv => kv.Key))
                WriteRtsKeyImage(root, RtsKeyImages.NameOf(keyNum, pressed: true), null, $"keys.pressedImages.{keyNum}", assetRef, warnings);
            WriteRtsKeyImage(root, RtsKeyImages.All, null, "keys.image", skin.Keys.Image, warnings);
            WriteRtsKeyImage(root, RtsKeyImages.PressedAll, null, "keys.pressedImage", skin.Keys.PressedImage, warnings);

            if (skin.Judgments.Images.Entries.Count > 0)
            {
                var jObj = EnsureObject(root, "judgments");
                foreach (var (name, assetRef) in skin.Judgments.Images.Entries)
                {
                    if (assetRef.IsNull)
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_NULL_UNSUPPORTED", $"Null suppression at 'judgments.images.{name}' has no .rts form and is omitted.", $"judgments.images.{name}"));
                        jObj.Remove(name);
                        continue;
                    }
                    if (!assetRef.TryGetValue(out var img)) continue;
                    jObj[name] = Math.Abs(img.Scale - 1.0) <= 1e-9
                        ? JsonValue.Create(img.File)
                        : new JsonObject { ["image"] = img.File, ["scale"] = img.Scale };
                }
            }

            WriteRtsAudioSection(root, "sounds", skin.Sounds.Entries, warnings);
            WriteRtsAudioSection(root, "hitsounds", skin.Hitsounds.Entries, warnings);
        }

        // bareName is the key's name without the "key-" prefix, which a hidden image must not leave behind.
        private static void WriteRtsKeyImage(
            JsonObject root,
            string name,
            string? bareName,
            string ortsPath,
            OrtsAssetRef<OrtsImage> assetRef,
            List<OrtsDiagnostic> warnings)
        {
            if (assetRef.IsMissing) return;
            var keys = EnsureObject(root, "keys");
            if (!assetRef.TryGetValue(out var img))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_NULL_UNSUPPORTED", $"Null suppression at '{ortsPath}' has no .rts form and is omitted.", ortsPath));
                keys.Remove(name);
                if (bareName != null) keys.Remove(bareName);
                return;
            }
            keys[name] = img.File;
            if (Math.Abs(img.Scale - 1.0) > 1e-9)
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_KEY_IMAGE_SCALE_DROPPED", $"Key image scale ({img.Scale}) at '{ortsPath}' is dropped on .rts export.", ortsPath));
        }

        private static void WriteRtsAudioSection(
            JsonObject root,
            string groupName,
            Dictionary<string, OrtsAssetRef<string>> entries,
            List<OrtsDiagnostic> warnings)
        {
            if (entries.Count == 0) return;
            var obj = EnsureObject(root, groupName);
            foreach (var (name, assetRef) in entries)
            {
                if (assetRef.IsNull)
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_EXPORT_NULL_UNSUPPORTED", $"Null suppression at '{groupName}.{name}' has no .rts form and is omitted.", $"{groupName}.{name}"));
                    obj.Remove(name);
                    continue;
                }
                if (assetRef.TryGetValue(out string file))
                    obj[name] = file;
            }
        }

        private static void WriteRtsSingleColor(
            JsonObject target,
            string propName,
            string rtsPath,
            string ortsColor,
            Dictionary<string, JsonElement> rhythmTyper)
        {
            if (rhythmTyper.TryGetValue(rtsPath, out JsonElement kept) &&
                TryParseRtsColor(kept, out string keptHex, out _) &&
                string.Equals(keptHex, ortsColor, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            target[propName] = MakeRtsRgbaNode(ortsColor);
        }

        private static void WriteRtsMapEntryColor(
            JsonObject target,
            string propName,
            string rtsPath,
            string ortsColor,
            Dictionary<string, JsonElement> rhythmTyper)
        {
            if (rhythmTyper.TryGetValue(rtsPath, out JsonElement kept) &&
                TryParseRtsColor(kept, out string keptHex, out _) &&
                string.Equals(keptHex, ortsColor, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            target[propName] = MakeRtsPerKeyColorNode(ortsColor);
        }

        private static void WriteRtsKeyColorsWithBaseFill(
            JsonObject colors,
            Dictionary<byte, string> fills,
            string baseFill,
            Dictionary<string, JsonElement> rhythmTyper)
        {
            var mapObj = EnsureObject(colors, "keyColors");
            MergePerKeyIntoObject(mapObj, fills, "colors.keyColors", rhythmTyper);

            for (int k = 0; k < FormatKeys.KeyCount; k++)
            {
                if (FindKeyEntry(mapObj, k) != null)
                    continue;
                mapObj[FormatKeys.ToRtmKey(k)] = MakeRtsPerKeyColorNode(baseFill);
            }
        }

        private static void MergePerKeyColorMap(
            JsonObject colors,
            string propName,
            string rtsPath,
            Dictionary<byte, string> source,
            Dictionary<string, JsonElement> rhythmTyper)
        {
            if (source.Count == 0)
                return;
            var mapObj = EnsureObject(colors, propName);
            MergePerKeyIntoObject(mapObj, source, rtsPath, rhythmTyper);
        }

        private static void MergePerKeyIntoObject(
            JsonObject mapObj,
            Dictionary<byte, string> source,
            string rtsPath,
            Dictionary<string, JsonElement> rhythmTyper)
        {
            rhythmTyper.TryGetValue(rtsPath, out JsonElement keptMap);
            foreach (var (keyNum, ortsColor) in source.OrderBy(kv => kv.Key))
            {
                // " " for the space bar, the one name the game looks it up by.
                string rtsKey = FormatKeys.ToRtmKey(keyNum);
                string? existingKey = FindKeyEntry(mapObj, keyNum);
                if (keptMap.ValueKind == JsonValueKind.Object &&
                    TryGetKeptKeyEntry(keptMap, keyNum, out JsonElement keptVal) &&
                    TryParseRtsColor(keptVal, out string keptHex, out _) &&
                    string.Equals(keptHex, ortsColor, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (existingKey != null && !string.Equals(existingKey, rtsKey, StringComparison.Ordinal))
                    mapObj.Remove(existingKey);
                mapObj[rtsKey] = MakeRtsPerKeyColorNode(ortsColor);
            }
        }

        private static bool TryGetKeptKeyEntry(JsonElement keptMap, byte keyNum, out JsonElement value)
        {
            if (keptMap.TryGetProperty(FormatKeys.ToRtmKey(keyNum), out value))
                return true;
            foreach (var prop in keptMap.EnumerateObject())
            {
                if (FormatKeys.TryFromRhythmTyper(prop.Name, out byte k) && k == keyNum)
                {
                    value = prop.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        // The name of the table's entry for a key, the one the game looks up before any other spelling.
        private static string? FindKeyEntry(JsonObject obj, int keyNum)
        {
            string lookedUp = FormatKeys.ToRtmKey(keyNum);
            if (obj.ContainsKey(lookedUp)) return lookedUp;
            return obj.Select(entry => entry.Key).FirstOrDefault(name => FormatKeys.TryFromRhythmTyper(name, out byte k) && k == keyNum);
        }

        private static void SetDotPath(JsonObject root, string dotPath, JsonNode? value)
        {
            if (string.IsNullOrEmpty(dotPath)) return;
            string[] parts = dotPath.Split('.');
            JsonObject current = root;
            for (int i = 0; i < parts.Length - 1; i++)
                current = EnsureObject(current, parts[i]);
            current[parts[^1]] = value;
        }

        private static JsonObject EnsureObject(JsonObject parent, string key)
        {
            if (parent[key] is JsonObject existing)
                return existing;
            var created = new JsonObject();
            parent[key] = created;
            return created;
        }
    }
}
