using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Formats
{
    /// <summary>
    /// Reads, validates, encodes, and writes <c>.orts</c> skin packages (format versions <c>[1, 0]</c> to <c>[1, 2]</c>)
    /// according to <c>docs/formats/orts.md</c>, and projects them onto OpenRT's runtime <see cref="SkinData"/> model.
    /// </summary>
    public static class OrtsPackage
    {
        public const string Extension = ".orts";
        public const string SkinEntryName = "skin.json";
        public const int SupportedMajorVersion = 1;
        public const int CurrentMinorVersion = 0;
        public const int VsrgMinorVersion = 1;
        public const int KeyImageMinorVersion = 2;
        public const int KeymodeSizeMinorVersion = 3;
        public const int MaxSkinJsonBytes = 1024 * 1024;

        private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        private static readonly JsonDocumentOptions StrictJsonOptions = new()
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow
        };
        private static readonly JsonWriterOptions WriterOptions = new()
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>Opens and validates an <c>.orts</c> package from disk.</summary>
        public static OrtsReadResult Read(string archivePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(archivePath));
            return Read(archive, Path.GetFileNameWithoutExtension(archivePath));
        }

        /// <summary>Opens and validates an <c>.orts</c> package from a readable stream.</summary>
        public static OrtsReadResult Read(Stream stream, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            using var archive = OpenArchiveMapped(() => PackageArchive.Open(stream, leaveOpen: true));
            return Read(archive, fallbackName);
        }

        /// <summary>Reads and validates <c>skin.json</c> and package assets from an open <see cref="PackageArchive"/>.</summary>
        public static OrtsReadResult Read(PackageArchive archive, string? fallbackName = null)
        {
            ArgumentNullException.ThrowIfNull(archive);
            if (!archive.Contains(SkinEntryName))
                throw new InvalidDataException($"ERR_ORTS_SKIN_MISSING: package is missing required entry '{SkinEntryName}'.");

            byte[] rawBytes;
            try
            {
                rawBytes = archive.ReadAllBytes(SkinEntryName, MaxSkinJsonBytes);
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_PACKAGE_SIZE_EXCEEDED", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"ERR_ORTS_LIMIT_EXCEEDED: {SkinEntryName} exceeds {MaxSkinJsonBytes} bytes.", ex);
            }
            catch (InvalidDataException ex)
            {
                throw MapPackageException(ex);
            }

            string jsonText = DecodeStrictUtf8WithOptionalBom(rawBytes);
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(jsonText, StrictJsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"ERR_ORTS_JSON_INVALID: {SkinEntryName} is not valid JSON: {ex.Message}", ex);
            }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"ERR_ORTS_JSON_INVALID: {SkinEntryName} root must be a JSON object.");

                try
                {
                    ValidateJsonUtf16Strings(document.RootElement);
                    var (major, minor) = ParseAndValidateVersion(document.RootElement);
                    var warnings = new List<OrtsDiagnostic>();
                    var skin = new OrtsSkin
                    {
                        FormatMajorVersion = major,
                        FormatMinorVersion = minor
                    };

                    ReadRootFields(document.RootElement, archive, skin, warnings);

                    if (string.IsNullOrEmpty(skin.Name) && !string.IsNullOrEmpty(fallbackName))
                        skin.Name = fallbackName;

                    foreach (string entryName in archive.EntryNames)
                    {
                        if (string.Equals(entryName, SkinEntryName, StringComparison.Ordinal))
                            continue;
                        skin.ExtraEntries[entryName] = archive.ReadAllBytes(entryName);
                    }

                    return new OrtsReadResult(skin, warnings);
                }
                catch (Exception ex) when (ex is InvalidOperationException or EncoderFallbackException)
                {
                    throw new InvalidDataException($"ERR_ORTS_JSON_INVALID: {SkinEntryName} contains invalid UTF-16 surrogate text: {ex.Message}", ex);
                }
            }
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
                return new InvalidDataException($"ERR_ORTS_LIMIT_EXCEEDED: {ex.Message}", ex);
            return new InvalidDataException($"ERR_ORTS_PACKAGE_INVALID: {ex.Message}", ex);
        }

        private static string DecodeStrictUtf8WithOptionalBom(byte[] rawBytes)
        {
            ReadOnlySpan<byte> span = rawBytes;
            if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
                span = span[3..];
            try
            {
                return StrictUtf8.GetString(span);
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException($"ERR_ORTS_JSON_INVALID: {SkinEntryName} is not valid UTF-8: {ex.Message}", ex);
            }
        }

        internal static void ValidateJsonUtf16Strings(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    _ = element.GetString();
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        ValidateJsonUtf16Strings(item);
                    break;
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        _ = prop.Name;
                        ValidateJsonUtf16Strings(prop.Value);
                    }
                    break;
            }
        }

        private static (int Major, int Minor) ParseAndValidateVersion(JsonElement root)
        {
            if (!root.TryGetProperty("version", out JsonElement verEl))
                throw new InvalidDataException("ERR_ORTS_VERSION_INVALID: missing required 'version' field.");
            if (verEl.ValueKind != JsonValueKind.Array || verEl.GetArrayLength() != 2)
                throw new InvalidDataException("ERR_ORTS_VERSION_INVALID: 'version' must be a list of two whole numbers [major, minor].");

            JsonElement majorEl = verEl[0];
            JsonElement minorEl = verEl[1];
            if (!TryReadNonNegativeWholeInt(majorEl, out int major) || !TryReadNonNegativeWholeInt(minorEl, out int minor))
                throw new InvalidDataException("ERR_ORTS_VERSION_INVALID: 'version' entries must be non-negative whole numbers.");

            if (major != SupportedMajorVersion)
                throw new InvalidDataException(
                    $"ERR_ORTS_VERSION_UNSUPPORTED: unsupported .orts format version [{major}, {minor}]; supported major version is {SupportedMajorVersion}.");

            return (major, minor);
        }

        private static bool TryReadNonNegativeWholeInt(JsonElement el, out int value)
        {
            value = 0;
            if (el.ValueKind != JsonValueKind.Number)
                return false;
            return el.TryGetInt32(out value) && value >= 0;
        }

        private static void ReadRootFields(JsonElement root, PackageArchive archive, OrtsSkin skin, List<OrtsDiagnostic> warnings)
        {
            foreach (var prop in root.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "version":
                        break;
                    case "name":
                        skin.Name = ReadStringOrDefault(prop.Value, "", "name", warnings);
                        break;
                    case "author":
                        skin.Author = ReadStringOrDefault(prop.Value, "", "author", warnings);
                        break;
                    case "skinVersion":
                        skin.SkinVersion = ReadStringOrDefault(prop.Value, "", "skinVersion", warnings);
                        break;
                    case "description":
                        skin.Description = ReadStringOrDefault(prop.Value, "", "description", warnings);
                        break;
                    case "accent":
                        skin.Accent = ReadColorOrDefault(prop.Value, OrtsDefaults.Accent, "accent", warnings);
                        break;
                    case "keys":
                        ReadKeys(prop.Value, archive, skin.Keys, warnings);
                        break;
                    case "labels":
                        ReadLabels(prop.Value, skin.Labels, warnings);
                        break;
                    case "approach":
                        ReadApproach(prop.Value, skin.Approach, warnings);
                        break;
                    case "hold":
                        ReadHold(prop.Value, skin.Hold, warnings);
                        break;
                    case "judgments":
                        ReadJudgments(prop.Value, archive, skin.Judgments, warnings);
                        break;
                    case "sounds":
                        ReadAudioGroup(prop.Value, archive, "sounds", OrtsDefaults.SoundNameSet, skin.Sounds.Entries, skin.Sounds.UnknownFields, warnings);
                        break;
                    case "hitsounds":
                        ReadAudioGroup(prop.Value, archive, "hitsounds", OrtsDefaults.HitsoundNameSet, skin.Hitsounds.Entries, skin.Hitsounds.UnknownFields, warnings);
                        break;
                    case "noteColoring":
                        ReadNoteColoring(prop.Value, skin.NoteColoring, warnings);
                        break;
                    case "typing":
                        ReadTyping(prop.Value, skin.Typing, warnings);
                        break;
                    case "keyboard":
                        ReadKeyboard(prop.Value, skin.Keyboard, warnings);
                        break;
                    case "visual":
                        ReadVisual(prop.Value, skin.Visual, warnings);
                        break;
                    case "vsrg":
                        skin.Vsrg = ReadVsrg(prop.Value, archive, warnings);
                        break;
                    case "rhythmTyper":
                        ReadRhythmTyper(prop.Value, skin.RhythmTyper, warnings);
                        break;
                    default:
                        skin.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadKeys(JsonElement el, PackageArchive archive, OrtsKeys keys, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'keys'.", "keys"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "fill":
                        keys.Fill = ReadColorOrDefault(prop.Value, OrtsDefaults.KeyFill, "keys.fill", warnings);
                        break;
                    case "pressedFill":
                        keys.PressedFill = ReadColorOrDefault(prop.Value, OrtsDefaults.KeyPressedFill, "keys.pressedFill", warnings);
                        break;
                    case "border":
                        keys.Border = ReadColorOrDefault(prop.Value, OrtsDefaults.KeyBorder, "keys.border", warnings);
                        break;
                    case "borderWidth":
                        keys.BorderWidth = ReadNumberClamped(prop.Value, 0.0, 10.0, OrtsDefaults.KeyBorderWidth, "keys.borderWidth", warnings);
                        break;
                    case "fills":
                        ReadPerKeyColorMap(prop.Value, keys.Fills, "keys.fills", warnings);
                        break;
                    case "pressedFills":
                        ReadPerKeyColorMap(prop.Value, keys.PressedFills, "keys.pressedFills", warnings);
                        break;
                    case "borders":
                        ReadPerKeyColorMap(prop.Value, keys.Borders, "keys.borders", warnings);
                        break;
                    case "images":
                        ReadPerKeyImageMap(prop.Value, archive, keys.Images, "keys.images", warnings);
                        break;
                    case "pressedImages":
                        ReadPerKeyImageMap(prop.Value, archive, keys.PressedImages, "keys.pressedImages", warnings);
                        break;
                    case "image":
                        keys.Image = ReadImageRef(prop.Value, archive, "keys.image", warnings);
                        break;
                    case "pressedImage":
                        keys.PressedImage = ReadImageRef(prop.Value, archive, "keys.pressedImage", warnings);
                        break;
                    default:
                        keys.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadLabels(JsonElement el, OrtsLabels labels, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'labels'.", "labels"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "shown":
                        labels.Shown = ReadBoolOrDefault(prop.Value, OrtsDefaults.LabelsShown, "labels.shown", warnings);
                        break;
                    case "size":
                        labels.Size = ReadNumberClamped(prop.Value, 0.0, 50.0, OrtsDefaults.LabelSize, "labels.size", warnings);
                        break;
                    case "pressedSize":
                        labels.PressedSize = ReadOptionalNumberClamped(prop.Value, 0.0, 52.0, "labels.pressedSize", warnings);
                        break;
                    case "color":
                        labels.Color = ReadColorOrDefault(prop.Value, OrtsDefaults.LabelColor, "labels.color", warnings);
                        break;
                    case "pressedColor":
                        labels.PressedColor = ReadColorOrDefault(prop.Value, OrtsDefaults.LabelPressedColor, "labels.pressedColor", warnings);
                        break;
                    case "colors":
                        ReadPerKeyColorMap(prop.Value, labels.Colors, "labels.colors", warnings);
                        break;
                    default:
                        labels.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadApproach(JsonElement el, OrtsApproach approach, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'approach'.", "approach"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "color":
                        approach.Color = ReadColorOrDefault(prop.Value, OrtsDefaults.ApproachColor, "approach.color", warnings);
                        break;
                    case "thickness":
                        approach.Thickness = ReadNumberClamped(prop.Value, 1.0, 20.0, OrtsDefaults.ApproachThickness, "approach.thickness", warnings);
                        break;
                    case "colors":
                        ReadPerKeyColorMap(prop.Value, approach.Colors, "approach.colors", warnings);
                        break;
                    default:
                        approach.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadHold(JsonElement el, OrtsHold hold, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'hold'.", "hold"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "color":
                        hold.Color = ReadOptionalColor(prop.Value, "hold.color", warnings);
                        break;
                    case "heldColor":
                        hold.HeldColor = ReadOptionalColor(prop.Value, "hold.heldColor", warnings);
                        break;
                    case "opacity":
                        hold.Opacity = ReadNumberClamped(prop.Value, 0.0, 1.0, OrtsDefaults.HoldOpacity, "hold.opacity", warnings);
                        break;
                    case "colors":
                        ReadPerKeyColorMap(prop.Value, hold.Colors, "hold.colors", warnings);
                        break;
                    case "heldColors":
                        ReadPerKeyColorMap(prop.Value, hold.HeldColors, "hold.heldColors", warnings);
                        break;
                    default:
                        hold.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadJudgments(JsonElement el, PackageArchive archive, OrtsJudgments judgments, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'judgments'.", "judgments"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "colors":
                        ReadJudgmentColors(prop.Value, judgments.Colors, warnings);
                        break;
                    case "images":
                        ReadJudgmentImages(prop.Value, archive, judgments.Images, warnings);
                        break;
                    default:
                        judgments.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadJudgmentColors(JsonElement el, OrtsJudgmentColors colors, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'judgments.colors'.", "judgments.colors"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "marvelous": colors.Marvelous = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentMarvelous, "judgments.colors.marvelous", warnings); break;
                    case "perfect": colors.Perfect = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentPerfect, "judgments.colors.perfect", warnings); break;
                    case "great": colors.Great = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentGreat, "judgments.colors.great", warnings); break;
                    case "good": colors.Good = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentGood, "judgments.colors.good", warnings); break;
                    case "bad": colors.Bad = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentBad, "judgments.colors.bad", warnings); break;
                    case "miss": colors.Miss = ReadColorOrDefault(prop.Value, OrtsDefaults.JudgmentMiss, "judgments.colors.miss", warnings); break;
                    default: colors.UnknownFields[prop.Name] = prop.Value.Clone(); break;
                }
            }
        }

        private static void ReadJudgmentImages(JsonElement el, PackageArchive archive, OrtsJudgmentImages images, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'judgments.images'.", "judgments.images"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                if (!OrtsDefaults.JudgmentImageNameSet.Contains(prop.Name))
                {
                    images.UnknownFields[prop.Name] = prop.Value.Clone();
                    continue;
                }
                var parsed = ReadImageRef(prop.Value, archive, $"judgments.images.{prop.Name}", warnings);
                if (!parsed.IsMissing)
                    images.Entries[prop.Name] = parsed;
            }
        }

        private static void ReadAudioGroup(
            JsonElement el,
            PackageArchive archive,
            string groupPath,
            IReadOnlySet<string> allowedNames,
            Dictionary<string, OrtsAssetRef<string>> entries,
            Dictionary<string, JsonElement> unknownFields,
            List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON object for '{groupPath}'.", groupPath));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                if (!allowedNames.Contains(prop.Name))
                {
                    unknownFields[prop.Name] = prop.Value.Clone();
                    continue;
                }
                var parsed = ReadAudioRef(prop.Value, archive, $"{groupPath}.{prop.Name}", warnings);
                if (!parsed.IsMissing)
                    entries[prop.Name] = parsed;
            }
        }

        private static void ReadNoteColoring(JsonElement el, OrtsNoteColoring noteColoring, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'noteColoring'.", "noteColoring"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "snap":
                        noteColoring.Snap = ReadSnapColoring(prop.Value, warnings);
                        break;
                    case "simultaneous":
                        noteColoring.Simultaneous = ReadSimultaneousColoring(prop.Value, warnings);
                        break;
                    default:
                        noteColoring.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static OrtsSnapColoring? ReadSnapColoring(JsonElement el, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'noteColoring.snap'.", "noteColoring.snap"));
                return null;
            }
            if (!el.TryGetProperty("enabled", out JsonElement enabledEl) ||
                (enabledEl.ValueKind != JsonValueKind.True && enabledEl.ValueKind != JsonValueKind.False))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", "'noteColoring.snap' is missing a boolean 'enabled' field and is ignored.", "noteColoring.snap.enabled"));
                return null;
            }

            var snap = new OrtsSnapColoring { Enabled = enabledEl.GetBoolean() };
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "enabled":
                        break;
                    case "mode":
                        if (prop.Value.ValueKind == JsonValueKind.String && OrtsDefaults.ValidSnapModes.Contains(prop.Value.GetString()!))
                            snap.Mode = prop.Value.GetString()!;
                        else
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", "Invalid 'noteColoring.snap.mode'; using default 'nearest'.", "noteColoring.snap.mode"));
                        break;
                    case "holdRings":
                        snap.HoldRings = ReadBoolOrDefault(prop.Value, OrtsDefaults.SnapHoldRings, "noteColoring.snap.holdRings", warnings);
                        break;
                    case "colors":
                        ReadSnapColorsMap(prop.Value, snap, warnings);
                        break;
                    default:
                        snap.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
            return snap;
        }

        private static void ReadSnapColorsMap(JsonElement el, OrtsSnapColoring snap, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'noteColoring.snap.colors'.", "noteColoring.snap.colors"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                if (!OrtsDefaults.SnapDivisionSet.Contains(prop.Name))
                {
                    snap.UnknownColorFields[prop.Name] = prop.Value.Clone();
                    continue;
                }
                if (prop.Value.ValueKind == JsonValueKind.String && TryNormalizeStrictColor(prop.Value.GetString(), out string normalized))
                    snap.Colors[prop.Name] = normalized;
                else
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_COLOR_INVALID", $"Invalid color for 'noteColoring.snap.colors.{prop.Name}'; using default.", $"noteColoring.snap.colors.{prop.Name}"));
            }
        }

        private static OrtsSimultaneousColoring? ReadSimultaneousColoring(JsonElement el, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'noteColoring.simultaneous'.", "noteColoring.simultaneous"));
                return null;
            }
            var sim = new OrtsSimultaneousColoring();
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "enabled":
                        sim.Enabled = ReadOptionalBool(prop.Value, "noteColoring.simultaneous.enabled", warnings);
                        break;
                    case "color":
                        sim.Color = ReadOptionalColor(prop.Value, "noteColoring.simultaneous.color", warnings);
                        break;
                    default:
                        sim.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
            return sim;
        }

        private static void ReadTyping(JsonElement el, OrtsTyping typing, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'typing'.", "typing"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "textSize": typing.TextSize = ReadOptionalNumberClamped(prop.Value, 12.0, 120.0, "typing.textSize", warnings); break;
                    case "padding": typing.Padding = ReadOptionalNumberClamped(prop.Value, 0.0, 100.0, "typing.padding", warnings); break;
                    case "boxFill": typing.BoxFill = ReadOptionalColor(prop.Value, "typing.boxFill", warnings); break;
                    case "boxBorder": typing.BoxBorder = ReadOptionalColor(prop.Value, "typing.boxBorder", warnings); break;
                    case "typedColor": typing.TypedColor = ReadOptionalColor(prop.Value, "typing.typedColor", warnings); break;
                    case "wrongColor": typing.WrongColor = ReadOptionalColor(prop.Value, "typing.wrongColor", warnings); break;
                    case "currentColor": typing.CurrentColor = ReadOptionalColor(prop.Value, "typing.currentColor", warnings); break;
                    case "untypedColor": typing.UntypedColor = ReadOptionalColor(prop.Value, "typing.untypedColor", warnings); break;
                    case "currentGlow": typing.CurrentGlow = ReadOptionalColor(prop.Value, "typing.currentGlow", warnings); break;
                    case "timeBarColor": typing.TimeBarColor = ReadOptionalColor(prop.Value, "typing.timeBarColor", warnings); break;
                    case "timeBarTrack": typing.TimeBarTrack = ReadOptionalColor(prop.Value, "typing.timeBarTrack", warnings); break;
                    default: typing.UnknownFields[prop.Name] = prop.Value.Clone(); break;
                }
            }
        }

        private static void ReadKeyboard(JsonElement el, OrtsKeyboard keyboard, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'keyboard'.", "keyboard"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "size": keyboard.Size = ReadNumberClamped(prop.Value, 0.2, 3.0, OrtsDefaults.KeyboardSize, "keyboard.size", warnings); break;
                    case "spacing": keyboard.Spacing = ReadNumberClamped(prop.Value, 0.2, 3.0, OrtsDefaults.KeyboardSpacing, "keyboard.spacing", warnings); break;
                    case "rowSpacing": keyboard.RowSpacing = ReadNumberClamped(prop.Value, 0.2, 3.0, OrtsDefaults.KeyboardRowSpacing, "keyboard.rowSpacing", warnings); break;
                    case "offsetX": keyboard.OffsetX = ReadNumberClamped(prop.Value, -500.0, 500.0, OrtsDefaults.KeyboardOffsetX, "keyboard.offsetX", warnings); break;
                    case "offsetY": keyboard.OffsetY = ReadNumberClamped(prop.Value, -500.0, 500.0, OrtsDefaults.KeyboardOffsetY, "keyboard.offsetY", warnings); break;
                    case "rowOffsets": keyboard.RowOffsets = ReadRowOffsets(prop.Value, warnings); break;
                    case "split": keyboard.Split = ReadNumberClamped(prop.Value, 0.0, 200.0, OrtsDefaults.KeyboardSplit, "keyboard.split", warnings); break;
                    case "layout": keyboard.Layout = ReadStringOrDefault(prop.Value, OrtsDefaults.KeyboardLayout, "keyboard.layout", warnings); break;
                    case "urBarScale": keyboard.UrBarScale = ReadNumberClamped(prop.Value, 0.0, 2.0, OrtsDefaults.KeyboardUrBarScale, "keyboard.urBarScale", warnings); break;
                    default: keyboard.UnknownFields[prop.Name] = prop.Value.Clone(); break;
                }
            }
        }

        private static double[] ReadRowOffsets(JsonElement el, List<OrtsDiagnostic> warnings)
        {
            double[] result = (double[])OrtsDefaults.KeyboardRowOffsets.Clone();
            if (el.ValueKind != JsonValueKind.Array)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON array for 'keyboard.rowOffsets'; using default.", "keyboard.rowOffsets"));
                return result;
            }
            int len = el.GetArrayLength();
            if (len != 3)
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", $"Expected 3 entries in 'keyboard.rowOffsets', found {len}; using defaults for missing rows.", "keyboard.rowOffsets"));

            int count = Math.Min(3, len);
            for (int i = 0; i < count; i++)
            {
                if (TryReadFiniteDouble(el[i], out double val))
                    result[i] = val;
                else
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Invalid number at 'keyboard.rowOffsets[{i}]'; using default.", $"keyboard.rowOffsets[{i}]"));
            }
            return result;
        }

        private static void ReadVisual(JsonElement el, OrtsVisual visual, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'visual'.", "visual"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "shapeType":
                        if (prop.Value.ValueKind == JsonValueKind.String && OrtsDefaults.ValidShapeTypes.Contains(prop.Value.GetString()!))
                            visual.ShapeType = prop.Value.GetString()!;
                        else
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", $"Invalid 'visual.shapeType'; using default '{OrtsDefaults.VisualShapeType}'.", "visual.shapeType"));
                        break;
                    case "particlesEnabled":
                        visual.ParticlesEnabled = ReadBoolOrDefault(prop.Value, OrtsDefaults.VisualParticlesEnabled, "visual.particlesEnabled", warnings);
                        break;
                    case "keyPressAnimation":
                        visual.KeyPressAnimation = ReadBoolOrDefault(prop.Value, OrtsDefaults.VisualKeyPressAnimation, "visual.keyPressAnimation", warnings);
                        break;
                    case "keyPressGlowIntensity":
                        visual.KeyPressGlowIntensity = ReadNumberClamped(prop.Value, 0.0, 100.0, OrtsDefaults.VisualKeyPressGlowIntensity, "visual.keyPressGlowIntensity", warnings);
                        break;
                    case "hitGlowIntensity":
                        visual.HitGlowIntensity = ReadNumberClamped(prop.Value, 0.0, 100.0, OrtsDefaults.VisualHitGlowIntensity, "visual.hitGlowIntensity", warnings);
                        break;
                    default:
                        visual.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }
        }

        private static void ReadRhythmTyper(JsonElement el, Dictionary<string, JsonElement> map, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'rhythmTyper'.", "rhythmTyper"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
                map[prop.Name] = prop.Value.Clone();
        }

        private static OrtsVsrgSkin? ReadVsrg(JsonElement el, PackageArchive archive, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null)
                return null;
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'vsrg'.", "vsrg"));
                return null;
            }

            var vsrg = new OrtsVsrgSkin();
            bool columnWidthByKeymode = false, noteHeightByKeymode = false;
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "columnWidthByKeymode":
                        columnWidthByKeymode = ReadBoolOrDefault(prop.Value, false, "vsrg.columnWidthByKeymode", warnings);
                        break;
                    case "noteHeightByKeymode":
                        noteHeightByKeymode = ReadBoolOrDefault(prop.Value, false, "vsrg.noteHeightByKeymode", warnings);
                        break;
                    case "scrollDirection":
                        if (prop.Value.ValueKind == JsonValueKind.String && OrtsDefaults.ValidVsrgScrollDirections.Contains(prop.Value.GetString()!))
                            vsrg.ScrollDirection = prop.Value.GetString()!;
                        else
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", $"Invalid 'vsrg.scrollDirection'; using default '{OrtsDefaults.VsrgScrollDirection}'.", "vsrg.scrollDirection"));
                        break;
                    case "receptorPosition":
                        vsrg.ReceptorPosition = ReadNumberClamped(prop.Value, 0.0, 1.0, OrtsDefaults.VsrgReceptorPosition, "vsrg.receptorPosition", warnings);
                        break;
                    case "columnWidth":
                        vsrg.ColumnWidth = ReadNumberClamped(prop.Value, 20.0, 300.0, OrtsDefaults.VsrgColumnWidth, "vsrg.columnWidth", warnings);
                        break;
                    case "columnSpacing":
                        vsrg.ColumnSpacing = ReadNumberClamped(prop.Value, 0.0, 64.0, OrtsDefaults.VsrgColumnSpacing, "vsrg.columnSpacing", warnings);
                        break;
                    case "noteHeight":
                        vsrg.NoteHeight = ReadNumberClamped(prop.Value, 8.0, 120.0, OrtsDefaults.VsrgNoteHeight, "vsrg.noteHeight", warnings);
                        break;
                    case "noteShape":
                        if (prop.Value.ValueKind == JsonValueKind.String && OrtsDefaults.ValidVsrgNoteShapes.Contains(prop.Value.GetString()!))
                            vsrg.NoteShape = prop.Value.GetString()!;
                        else
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_INVALID", $"Invalid 'vsrg.noteShape'; using default '{OrtsDefaults.VsrgNoteShape}'.", "vsrg.noteShape"));
                        break;
                    case "receptorColor":
                        vsrg.ReceptorColor = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgReceptorColor, "vsrg.receptorColor", warnings);
                        break;
                    case "receptorPressedColor":
                        vsrg.ReceptorPressedColor = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgReceptorPressedColor, "vsrg.receptorPressedColor", warnings);
                        break;
                    case "laneBackground":
                        vsrg.LaneBackground = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgLaneBackground, "vsrg.laneBackground", warnings);
                        break;
                    case "laneDividerColor":
                        vsrg.LaneDividerColor = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgLaneDividerColor, "vsrg.laneDividerColor", warnings);
                        break;
                    case "laneDividerWidth":
                        vsrg.LaneDividerWidth = ReadNumberClamped(prop.Value, 0.0, 10.0, OrtsDefaults.VsrgLaneDividerWidth, "vsrg.laneDividerWidth", warnings);
                        break;
                    case "mineColor":
                        vsrg.MineColor = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgMineColor, "vsrg.mineColor", warnings);
                        break;
                    case "scratchColor":
                        vsrg.ScratchColor = ReadColorOrDefault(prop.Value, OrtsDefaults.VsrgScratchColor, "vsrg.scratchColor", warnings);
                        break;
                    case "holdBodyColor":
                        vsrg.HoldBodyColor = ReadOptionalColor(prop.Value, "vsrg.holdBodyColor", warnings);
                        break;
                    case "holdTailColor":
                        vsrg.HoldTailColor = ReadOptionalColor(prop.Value, "vsrg.holdTailColor", warnings);
                        break;
                    case "columnColors":
                        ReadVsrgColumnColors(prop.Value, vsrg.ColumnColors, warnings);
                        break;
                    case "noteImage":
                        vsrg.NoteImage = ReadImageRef(prop.Value, archive, "vsrg.noteImage", warnings);
                        break;
                    case "holdBodyImage":
                        vsrg.HoldBodyImage = ReadImageRef(prop.Value, archive, "vsrg.holdBodyImage", warnings);
                        break;
                    case "holdTailImage":
                        vsrg.HoldTailImage = ReadImageRef(prop.Value, archive, "vsrg.holdTailImage", warnings);
                        break;
                    case "mineImage":
                        vsrg.MineImage = ReadImageRef(prop.Value, archive, "vsrg.mineImage", warnings);
                        break;
                    case "receptorImage":
                        vsrg.ReceptorImage = ReadImageRef(prop.Value, archive, "vsrg.receptorImage", warnings);
                        break;
                    case "receptorPressedImage":
                        vsrg.ReceptorPressedImage = ReadImageRef(prop.Value, archive, "vsrg.receptorPressedImage", warnings);
                        break;
                    default:
                        vsrg.UnknownFields[prop.Name] = prop.Value.Clone();
                        break;
                }
            }

            // A size the file names wins over the word that the keymode decides it.
            if (columnWidthByKeymode && !el.TryGetProperty("columnWidth", out _))
                vsrg.ColumnWidth = null;
            if (noteHeightByKeymode && !el.TryGetProperty("noteHeight", out _))
                vsrg.NoteHeight = null;
            return vsrg;
        }

        private static void ReadVsrgColumnColors(JsonElement el, Dictionary<string, List<string>> target, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", "Expected JSON object for 'vsrg.columnColors'.", "vsrg.columnColors"));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                string path = $"vsrg.columnColors.{prop.Name}";
                if (prop.Value.ValueKind != JsonValueKind.Array)
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON array of colors for '{path}'; ignoring entry.", path));
                    continue;
                }
                int len = prop.Value.GetArrayLength();
                if (len == 0)
                    continue;
                var colors = new List<string>(len);
                bool valid = true;
                for (int i = 0; i < len; i++)
                {
                    if (prop.Value[i].ValueKind == JsonValueKind.String && TryNormalizeStrictColor(prop.Value[i].GetString(), out string norm))
                    {
                        colors.Add(norm);
                    }
                    else
                    {
                        warnings.Add(new OrtsDiagnostic("ERR_ORTS_COLOR_INVALID", $"Invalid color at '{path}[{i}]'; ignoring palette entry.", $"{path}[{i}]"));
                        valid = false;
                        break;
                    }
                }
                if (valid)
                    target[prop.Name] = colors;
            }
        }

        private static void ReadPerKeyColorMap(JsonElement el, Dictionary<byte, string> target, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON object for '{path}'.", path));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                string entryPath = $"{path}.{prop.Name}";
                if (!TryParseCanonicalKey(prop.Name, out byte keyNumber))
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_KEY_INVALID", $"Invalid per-key number '{prop.Name}' in '{path}'; ignoring entry.", entryPath));
                    continue;
                }
                if (prop.Value.ValueKind == JsonValueKind.String && TryNormalizeStrictColor(prop.Value.GetString(), out string normalized))
                    target[keyNumber] = normalized;
                else
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_COLOR_INVALID", $"Invalid color for '{entryPath}'; ignoring entry.", entryPath));
            }
        }

        private static void ReadPerKeyImageMap(JsonElement el, PackageArchive archive, Dictionary<byte, OrtsAssetRef<OrtsImage>> target, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected JSON object for '{path}'.", path));
                return;
            }
            foreach (var prop in el.EnumerateObject())
            {
                string entryPath = $"{path}.{prop.Name}";
                if (!TryParseCanonicalKey(prop.Name, out byte keyNumber))
                {
                    warnings.Add(new OrtsDiagnostic("ERR_ORTS_KEY_INVALID", $"Invalid per-key number '{prop.Name}' in '{path}'; ignoring entry.", entryPath));
                    continue;
                }
                var imageRef = ReadImageRef(prop.Value, archive, entryPath, warnings);
                if (!imageRef.IsMissing)
                    target[keyNumber] = imageRef;
            }
        }

        private static OrtsAssetRef<OrtsImage> ReadImageRef(JsonElement el, PackageArchive archive, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null)
                return OrtsAssetRef<OrtsImage>.Null;
            if (el.ValueKind != JsonValueKind.Object)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected image object or null for '{path}'.", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }

            string? file = null;
            double scale = 1.0;
            var unknown = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var prop in el.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case "file":
                        if (prop.Value.ValueKind == JsonValueKind.String)
                            file = prop.Value.GetString();
                        else
                            warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Expected string 'file' in '{path}'.", $"{path}.file"));
                        break;
                    case "scale":
                        scale = ReadNumberClamped(prop.Value, 0.1, 3.0, 1.0, $"{path}.scale", warnings);
                        break;
                    default:
                        unknown[prop.Name] = prop.Value.Clone();
                        break;
                }
            }

            if (string.IsNullOrEmpty(file))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Image object at '{path}' is missing required 'file'.", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }
            if (!IsValidAssetPath(file))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Image path '{file}' at '{path}' is not allowed.", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }
            if (!IsValidImageExtension(file))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Image '{file}' at '{path}' does not have a supported image extension (.png, .jpg, .jpeg).", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }
            if (!archive.TryReadAllBytes(file, out byte[] bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_MISSING", $"Image entry '{file}' referenced by '{path}' does not exist in package.", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }
            if (!TryValidateImageBytes(file, bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_IMAGE_INVALID", $"Image entry '{file}' referenced by '{path}' could not be decoded as a valid PNG/JPEG image.", path));
                return OrtsAssetRef<OrtsImage>.Missing;
            }

            return OrtsAssetRef<OrtsImage>.Present(new OrtsImage(file, scale) { UnknownFields = unknown });
        }

        private static OrtsAssetRef<string> ReadAudioRef(JsonElement el, PackageArchive archive, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.Null)
                return OrtsAssetRef<string>.Null;
            if (el.ValueKind != JsonValueKind.String)
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected audio path string or null for '{path}'.", path));
                return OrtsAssetRef<string>.Missing;
            }
            string file = el.GetString() ?? "";
            if (!IsValidAssetPath(file))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_PATH_INVALID", $"Audio path '{file}' at '{path}' is not allowed.", path));
                return OrtsAssetRef<string>.Missing;
            }
            if (!IsValidAudioExtension(file))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_AUDIO_INVALID", $"Audio '{file}' at '{path}' does not have a supported extension (.wav, .ogg, .mp3).", path));
                return OrtsAssetRef<string>.Missing;
            }
            if (!archive.TryReadAllBytes(file, out byte[] bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_ASSET_MISSING", $"Audio entry '{file}' referenced by '{path}' does not exist in package.", path));
                return OrtsAssetRef<string>.Missing;
            }
            if (!TryValidateAudioBytes(file, bytes))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_AUDIO_INVALID", $"Audio entry '{file}' referenced by '{path}' does not match its declared audio format header.", path));
                return OrtsAssetRef<string>.Missing;
            }
            return OrtsAssetRef<string>.Present(file);
        }

        private static string ReadStringOrDefault(JsonElement el, string defaultValue, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.String)
                return el.GetString() ?? defaultValue;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected string for '{path}'; using default.", path));
            return defaultValue;
        }

        private static bool ReadBoolOrDefault(JsonElement el, bool defaultValue, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected boolean for '{path}'; using default.", path));
            return defaultValue;
        }

        private static bool? ReadOptionalBool(JsonElement el, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected boolean for '{path}'; ignoring.", path));
            return null;
        }

        private static double ReadNumberClamped(JsonElement el, double min, double max, double defaultValue, string path, List<OrtsDiagnostic> warnings)
        {
            if (!TryReadFiniteDouble(el, out double value))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected finite number for '{path}'; using default.", path));
                return defaultValue;
            }
            if (value < min || value > max)
            {
                double clamped = Math.Clamp(value, min, max);
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_NUMBER_OUT_OF_RANGE", $"Value {value} for '{path}' is outside [{min}, {max}]; clamped to {clamped}.", path));
                return clamped;
            }
            return value;
        }

        private static double? ReadOptionalNumberClamped(JsonElement el, double min, double max, string path, List<OrtsDiagnostic> warnings)
        {
            if (!TryReadFiniteDouble(el, out double value))
            {
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_FIELD_TYPE", $"Expected finite number for '{path}'; ignoring.", path));
                return null;
            }
            if (value < min || value > max)
            {
                double clamped = Math.Clamp(value, min, max);
                warnings.Add(new OrtsDiagnostic("ERR_ORTS_NUMBER_OUT_OF_RANGE", $"Value {value} for '{path}' is outside [{min}, {max}]; clamped to {clamped}.", path));
                return clamped;
            }
            return value;
        }

        private static string ReadColorOrDefault(JsonElement el, string defaultValue, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.String && TryNormalizeStrictColor(el.GetString(), out string normalized))
                return normalized;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_COLOR_INVALID", $"Invalid color for '{path}'; using default '{defaultValue}'.", path));
            return defaultValue;
        }

        private static string? ReadOptionalColor(JsonElement el, string path, List<OrtsDiagnostic> warnings)
        {
            if (el.ValueKind == JsonValueKind.String && TryNormalizeStrictColor(el.GetString(), out string normalized))
                return normalized;
            warnings.Add(new OrtsDiagnostic("ERR_ORTS_COLOR_INVALID", $"Invalid color for '{path}'; ignoring.", path));
            return null;
        }

        internal static bool TryReadFiniteDouble(JsonElement el, out double value)
        {
            value = 0.0;
            return el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out value) && double.IsFinite(value);
        }

        /// <summary>Validates a strict <c>.orts</c> hex color (<c>#RRGGBB</c> or <c>#RRGGBBAA</c>) and normalizes it to uppercase.</summary>
        public static bool TryNormalizeStrictColor(string? text, out string normalized)
        {
            normalized = "";
            if (string.IsNullOrEmpty(text) || text[0] != '#' || (text.Length != 7 && text.Length != 9))
                return false;
            for (int i = 1; i < text.Length; i++)
            {
                if (!Uri.IsHexDigit(text[i]))
                    return false;
            }
            normalized = text.ToUpperInvariant();
            return true;
        }

        /// <summary>Parses a canonical decimal key number string (<c>"0"</c> through <c>"40"</c>, no leading zeros).</summary>
        public static bool TryParseCanonicalKey(string? key, out byte keyNumber)
        {
            keyNumber = 0;
            if (string.IsNullOrEmpty(key) || key.Length > 2)
                return false;
            if (key.Length == 1)
            {
                char c = key[0];
                if (c < '0' || c > '9') return false;
                keyNumber = (byte)(c - '0');
                return true;
            }
            char c0 = key[0];
            char c1 = key[1];
            if (c0 < '1' || c0 > '4' || c1 < '0' || c1 > '9')
                return false;
            int value = (c0 - '0') * 10 + (c1 - '0');
            if (value > FormatKeys.SpaceKey)
                return false;
            keyNumber = (byte)value;
            return true;
        }

        /// <summary>Checks whether <paramref name="path"/> is an allowed <c>.orts</c> archive asset path.</summary>
        public static bool IsValidAssetPath(string? path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path[0] == '/' || path[^1] == '/') return false;
            if (path.IndexOf('\\') >= 0 || path.IndexOf('\0') >= 0) return false;
            try
            {
                if (StrictUtf8.GetByteCount(path) > PackageArchive.MaxEntryNameBytes) return false;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
            if (string.Equals(path, SkinEntryName, StringComparison.OrdinalIgnoreCase)) return false;

            ReadOnlySpan<char> span = path.AsSpan();
            while (!span.IsEmpty)
            {
                int slash = span.IndexOf('/');
                ReadOnlySpan<char> segment = slash >= 0 ? span[..slash] : span;
                if (segment.IsEmpty || segment.SequenceEqual(".."))
                    return false;
                if (slash < 0)
                    break;
                span = span[(slash + 1)..];
            }
            return true;
        }

        public static bool IsValidImageExtension(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsValidAudioExtension(string path)
        {
            string ext = Path.GetExtension(path);
            return ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool TryValidateImageBytes(string path, ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty || !IsValidImageExtension(path))
                return false;
            if (!ImageDecoding.TryDetectFormat(bytes, out ImageFileFormat format))
                return false;
            string ext = Path.GetExtension(path);
            ImageFileFormat expected = ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ? ImageFileFormat.Png : ImageFileFormat.Jpeg;
            if (format != expected)
                return false;
            // Identify reports a header over the decode limits as it claims, without the decoder reading the file, so a cut-off
            // file that declares too large a picture also passes it; every decode refuses such a picture, so validation does too.
            return ImageDecoding.Identify(bytes, out ImageHeader header) == ImageReadStatus.Ok
                && header.Width is > 0 and <= ImageDecoding.MaxSide
                && header.Height is > 0 and <= ImageDecoding.MaxSide
                && (long)header.Width * header.Height <= ImageDecoding.MaxPixels;
        }

        internal static bool TryValidateAudioBytes(string path, ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length < 4)
                return false;
            string ext = Path.GetExtension(path);
            if (ext.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                return bytes.Length >= 12
                    && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
                    && bytes[8] == (byte)'W' && bytes[9] == (byte)'A' && bytes[10] == (byte)'V' && bytes[11] == (byte)'E';
            if (ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                return bytes[0] == (byte)'O' && bytes[1] == (byte)'g' && bytes[2] == (byte)'g' && bytes[3] == (byte)'S';
            if (ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            {
                if (bytes.Length >= 10 && bytes[0] == (byte)'I' && bytes[1] == (byte)'D' && bytes[2] == (byte)'3')
                    return true;
                return bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0 && (bytes[1] & 0x18) != 0x08 && (bytes[1] & 0x06) != 0x00;
            }
            return false;
        }

        /// <summary>
        /// Writes <paramref name="skin"/> atomically to <paramref name="outputPath"/>, preserving untouched entries from
        /// <paramref name="baseArchive"/> (when provided), all <see cref="OrtsSkin.ExtraEntries"/>, and unknown JSON fields.
        /// </summary>
        public static void Write(OrtsSkin skin, string outputPath, PackageArchive? baseArchive = null)
        {
            ArgumentNullException.ThrowIfNull(skin);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

            byte[] jsonBytes = EncodeSkinJson(skin);
            if (baseArchive != null)
            {
                ApplyEntries(baseArchive, skin, jsonBytes);
                baseArchive.Save(outputPath);
                return;
            }

            using var archive = PackageArchive.Create();
            ApplyEntries(archive, skin, jsonBytes);
            archive.Save(outputPath);
        }

        /// <summary>
        /// Writes <paramref name="skin"/> to <paramref name="destination"/>, preserving untouched entries from
        /// <paramref name="baseArchive"/> (when provided), all <see cref="OrtsSkin.ExtraEntries"/>, and unknown JSON fields.
        /// </summary>
        public static void Write(OrtsSkin skin, Stream destination, PackageArchive? baseArchive = null)
        {
            ArgumentNullException.ThrowIfNull(skin);
            ArgumentNullException.ThrowIfNull(destination);

            byte[] jsonBytes = EncodeSkinJson(skin);
            if (baseArchive != null)
            {
                ApplyEntries(baseArchive, skin, jsonBytes);
                baseArchive.Save(destination);
                return;
            }

            using var archive = PackageArchive.Create();
            ApplyEntries(archive, skin, jsonBytes);
            archive.Save(destination);
        }

        private static void ApplyEntries(PackageArchive archive, OrtsSkin skin, byte[] jsonBytes)
        {
            archive.SetEntry(SkinEntryName, jsonBytes, CompressionLevel.Optimal);
            foreach (var (name, data) in skin.ExtraEntries)
            {
                if (string.Equals(name, SkinEntryName, StringComparison.Ordinal))
                    continue;
                archive.SetEntry(name, data, CompressionLevel.Optimal);
            }
        }

        /// <summary>Encodes <paramref name="skin"/> as BOM-less UTF-8 JSON for <c>skin.json</c>.</summary>
        public static byte[] EncodeSkinJson(OrtsSkin skin)
        {
            ArgumentNullException.ThrowIfNull(skin);

            int majorToWrite = skin.FormatMajorVersion;
            int minorToWrite = skin.FormatMinorVersion;
            if (majorToWrite == SupportedMajorVersion)
            {
                if (skin.Vsrg != null)
                    minorToWrite = Math.Max(minorToWrite, VsrgMinorVersion);
                if (UsesKeyImageFields(skin.Keys))
                    minorToWrite = Math.Max(minorToWrite, KeyImageMinorVersion);
                if (skin.Vsrg is { } lanes && (lanes.ColumnWidth is null || lanes.NoteHeight is null))
                    minorToWrite = Math.Max(minorToWrite, KeymodeSizeMinorVersion);
            }

            using var ms = new MemoryStream();
            using (var writer = new Utf8JsonWriter(ms, WriterOptions))
            {
                writer.WriteStartObject();

                writer.WritePropertyName("version");
                writer.WriteStartArray();
                writer.WriteNumberValue(majorToWrite);
                writer.WriteNumberValue(minorToWrite);
                writer.WriteEndArray();

                if (!string.IsNullOrEmpty(skin.Name))
                    writer.WriteString("name", skin.Name);
                if (!string.IsNullOrEmpty(skin.Author))
                    writer.WriteString("author", skin.Author);
                if (!string.IsNullOrEmpty(skin.SkinVersion))
                    writer.WriteString("skinVersion", skin.SkinVersion);
                if (!string.IsNullOrEmpty(skin.Description))
                    writer.WriteString("description", skin.Description);

                writer.WriteString("accent", NormalizeColorForWrite(skin.Accent, OrtsDefaults.Accent));

                WriteKeys(writer, skin.Keys);
                WriteLabels(writer, skin.Labels);
                WriteApproach(writer, skin.Approach);
                WriteHold(writer, skin.Hold);
                WriteJudgments(writer, skin.Judgments);
                WriteAudioGroup(writer, "sounds", skin.Sounds.Entries, skin.Sounds.UnknownFields);
                WriteAudioGroup(writer, "hitsounds", skin.Hitsounds.Entries, skin.Hitsounds.UnknownFields);
                WriteNoteColoring(writer, skin.NoteColoring);
                WriteTyping(writer, skin.Typing);
                WriteKeyboard(writer, skin.Keyboard);
                WriteVisual(writer, skin.Visual);
                if (skin.Vsrg != null)
                    WriteVsrg(writer, skin.Vsrg);

                if (skin.RhythmTyper.Count > 0)
                {
                    writer.WritePropertyName("rhythmTyper");
                    writer.WriteStartObject();
                    foreach (var (k, v) in skin.RhythmTyper)
                    {
                        writer.WritePropertyName(k);
                        v.WriteTo(writer);
                    }
                    writer.WriteEndObject();
                }

                WriteUnknownFields(writer, skin.UnknownFields, RootKnownFields);
                writer.WriteEndObject();
            }

            byte[] result = ms.ToArray();
            if (result.Length > MaxSkinJsonBytes)
                throw new InvalidDataException($"ERR_ORTS_LIMIT_EXCEEDED: encoded {SkinEntryName} ({result.Length} bytes) exceeds {MaxSkinJsonBytes} bytes.");
            return result;
        }

        private static readonly HashSet<string> RootKnownFields = new(StringComparer.Ordinal)
        {
            "version", "name", "author", "skinVersion", "description", "accent",
            "keys", "labels", "approach", "hold", "judgments", "sounds", "hitsounds",
            "noteColoring", "typing", "keyboard", "visual", "vsrg", "rhythmTyper"
        };

        private static void WriteKeys(Utf8JsonWriter writer, OrtsKeys keys)
        {
            writer.WritePropertyName("keys");
            writer.WriteStartObject();
            writer.WriteString("fill", NormalizeColorForWrite(keys.Fill, OrtsDefaults.KeyFill));
            writer.WriteString("pressedFill", NormalizeColorForWrite(keys.PressedFill, OrtsDefaults.KeyPressedFill));
            writer.WriteString("border", NormalizeColorForWrite(keys.Border, OrtsDefaults.KeyBorder));
            writer.WriteNumber("borderWidth", Math.Clamp(keys.BorderWidth, 0.0, 10.0));
            WritePerKeyColorMap(writer, "fills", keys.Fills);
            WritePerKeyColorMap(writer, "pressedFills", keys.PressedFills);
            WritePerKeyColorMap(writer, "borders", keys.Borders);
            WritePerKeyImageMap(writer, "images", keys.Images);
            WritePerKeyImageMap(writer, "pressedImages", keys.PressedImages);
            WriteOptionalImageRef(writer, "image", keys.Image);
            WriteOptionalImageRef(writer, "pressedImage", keys.PressedImage);
            WriteUnknownFields(writer, keys.UnknownFields, KeysKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> KeysKnownFields = new(StringComparer.Ordinal)
        {
            "fill", "pressedFill", "border", "borderWidth", "fills", "pressedFills", "borders", "images",
            "pressedImages", "image", "pressedImage"
        };

        private static bool UsesKeyImageFields(OrtsKeys keys) =>
            !keys.Image.IsMissing || !keys.PressedImage.IsMissing || keys.PressedImages.Values.Any(v => !v.IsMissing);

        private static void WriteOptionalImageRef(Utf8JsonWriter writer, string name, OrtsAssetRef<OrtsImage> assetRef)
        {
            if (assetRef.IsMissing) return;
            writer.WritePropertyName(name);
            WriteImageRef(writer, assetRef);
        }

        private static void WriteLabels(Utf8JsonWriter writer, OrtsLabels labels)
        {
            writer.WritePropertyName("labels");
            writer.WriteStartObject();
            writer.WriteBoolean("shown", labels.Shown);
            writer.WriteNumber("size", Math.Clamp(labels.Size, 0.0, 50.0));
            if (labels.PressedSize is double pressedSize)
                writer.WriteNumber("pressedSize", Math.Clamp(pressedSize, 0.0, 52.0));
            writer.WriteString("color", NormalizeColorForWrite(labels.Color, OrtsDefaults.LabelColor));
            writer.WriteString("pressedColor", NormalizeColorForWrite(labels.PressedColor, OrtsDefaults.LabelPressedColor));
            WritePerKeyColorMap(writer, "colors", labels.Colors);
            WriteUnknownFields(writer, labels.UnknownFields, LabelsKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> LabelsKnownFields = new(StringComparer.Ordinal)
        {
            "shown", "size", "pressedSize", "color", "pressedColor", "colors"
        };

        private static void WriteApproach(Utf8JsonWriter writer, OrtsApproach approach)
        {
            writer.WritePropertyName("approach");
            writer.WriteStartObject();
            writer.WriteString("color", NormalizeColorForWrite(approach.Color, OrtsDefaults.ApproachColor));
            writer.WriteNumber("thickness", Math.Clamp(approach.Thickness, 1.0, 20.0));
            WritePerKeyColorMap(writer, "colors", approach.Colors);
            WriteUnknownFields(writer, approach.UnknownFields, ApproachKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> ApproachKnownFields = new(StringComparer.Ordinal)
        {
            "color", "thickness", "colors"
        };

        private static void WriteHold(Utf8JsonWriter writer, OrtsHold hold)
        {
            writer.WritePropertyName("hold");
            writer.WriteStartObject();
            if (hold.Color != null && TryNormalizeStrictColor(hold.Color, out string holdColor))
                writer.WriteString("color", holdColor);
            if (hold.HeldColor != null && TryNormalizeStrictColor(hold.HeldColor, out string heldColor))
                writer.WriteString("heldColor", heldColor);
            writer.WriteNumber("opacity", Math.Clamp(hold.Opacity, 0.0, 1.0));
            WritePerKeyColorMap(writer, "colors", hold.Colors);
            WritePerKeyColorMap(writer, "heldColors", hold.HeldColors);
            WriteUnknownFields(writer, hold.UnknownFields, HoldKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> HoldKnownFields = new(StringComparer.Ordinal)
        {
            "color", "heldColor", "opacity", "colors", "heldColors"
        };

        private static void WriteJudgments(Utf8JsonWriter writer, OrtsJudgments judgments)
        {
            writer.WritePropertyName("judgments");
            writer.WriteStartObject();

            writer.WritePropertyName("colors");
            writer.WriteStartObject();
            writer.WriteString("marvelous", NormalizeColorForWrite(judgments.Colors.Marvelous, OrtsDefaults.JudgmentMarvelous));
            writer.WriteString("perfect", NormalizeColorForWrite(judgments.Colors.Perfect, OrtsDefaults.JudgmentPerfect));
            writer.WriteString("great", NormalizeColorForWrite(judgments.Colors.Great, OrtsDefaults.JudgmentGreat));
            writer.WriteString("good", NormalizeColorForWrite(judgments.Colors.Good, OrtsDefaults.JudgmentGood));
            writer.WriteString("bad", NormalizeColorForWrite(judgments.Colors.Bad, OrtsDefaults.JudgmentBad));
            writer.WriteString("miss", NormalizeColorForWrite(judgments.Colors.Miss, OrtsDefaults.JudgmentMiss));
            WriteUnknownFields(writer, judgments.Colors.UnknownFields, JudgmentColorsKnownFields);
            writer.WriteEndObject();

            bool hasImages = judgments.Images.Entries.Values.Any(v => !v.IsMissing) || judgments.Images.UnknownFields.Count > 0;
            if (hasImages)
            {
                writer.WritePropertyName("images");
                writer.WriteStartObject();
                foreach (string name in OrtsDefaults.JudgmentImageNames)
                {
                    if (!judgments.Images.Entries.TryGetValue(name, out var assetRef) || assetRef.IsMissing)
                        continue;
                    writer.WritePropertyName(name);
                    WriteImageRef(writer, assetRef);
                }
                WriteUnknownFields(writer, judgments.Images.UnknownFields, OrtsDefaults.JudgmentImageNameSet);
                writer.WriteEndObject();
            }

            WriteUnknownFields(writer, judgments.UnknownFields, JudgmentsKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> JudgmentColorsKnownFields = new(StringComparer.Ordinal)
        {
            "marvelous", "perfect", "great", "good", "bad", "miss"
        };
        private static readonly HashSet<string> JudgmentsKnownFields = new(StringComparer.Ordinal) { "colors", "images" };

        private static void WriteAudioGroup(
            Utf8JsonWriter writer,
            string groupName,
            Dictionary<string, OrtsAssetRef<string>> entries,
            Dictionary<string, JsonElement> unknownFields)
        {
            bool hasAny = entries.Values.Any(v => !v.IsMissing) || unknownFields.Count > 0;
            if (!hasAny) return;

            writer.WritePropertyName(groupName);
            writer.WriteStartObject();
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, assetRef) in entries.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (assetRef.IsMissing) continue;
                written.Add(name);
                if (assetRef.IsNull)
                    writer.WriteNull(name);
                else
                    writer.WriteString(name, assetRef.Value!);
            }
            WriteUnknownFields(writer, unknownFields, written);
            writer.WriteEndObject();
        }

        private static void WriteNoteColoring(Utf8JsonWriter writer, OrtsNoteColoring noteColoring)
        {
            if (noteColoring.Snap == null && noteColoring.Simultaneous == null && noteColoring.UnknownFields.Count == 0)
                return;

            writer.WritePropertyName("noteColoring");
            writer.WriteStartObject();
            if (noteColoring.Snap is { } snap)
                WriteSnapColoring(writer, snap);
            if (noteColoring.Simultaneous is { } sim)
            {
                writer.WritePropertyName("simultaneous");
                writer.WriteStartObject();
                if (sim.Enabled is bool enabled)
                    writer.WriteBoolean("enabled", enabled);
                if (sim.Color != null && TryNormalizeStrictColor(sim.Color, out string simColor))
                    writer.WriteString("color", simColor);
                WriteUnknownFields(writer, sim.UnknownFields, SimultaneousKnownFields);
                writer.WriteEndObject();
            }
            WriteUnknownFields(writer, noteColoring.UnknownFields, NoteColoringKnownFields);
            writer.WriteEndObject();
        }

        private static void WriteSnapColoring(Utf8JsonWriter writer, OrtsSnapColoring snap)
        {
            writer.WritePropertyName("snap");
            writer.WriteStartObject();
            writer.WriteBoolean("enabled", snap.Enabled);
            writer.WriteString("mode", OrtsDefaults.ValidSnapModes.Contains(snap.Mode) ? snap.Mode : OrtsDefaults.SnapMode);
            writer.WriteBoolean("holdRings", snap.HoldRings);
            if (snap.Colors.Count > 0 || snap.UnknownColorFields.Count > 0)
            {
                writer.WritePropertyName("colors");
                writer.WriteStartObject();
                foreach (string div in OrtsDefaults.SnapDivisions)
                {
                    if (snap.Colors.TryGetValue(div, out string? col) && TryNormalizeStrictColor(col, out string norm))
                        writer.WriteString(div, norm);
                }
                WriteUnknownFields(writer, snap.UnknownColorFields, OrtsDefaults.SnapDivisionSet);
                writer.WriteEndObject();
            }
            WriteUnknownFields(writer, snap.UnknownFields, SnapKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> NoteColoringKnownFields = new(StringComparer.Ordinal) { "snap", "simultaneous" };
        private static readonly HashSet<string> SnapKnownFields = new(StringComparer.Ordinal) { "enabled", "mode", "holdRings", "colors" };
        private static readonly HashSet<string> SimultaneousKnownFields = new(StringComparer.Ordinal) { "enabled", "color" };

        private static void WriteTyping(Utf8JsonWriter writer, OrtsTyping typing)
        {
            bool hasAny = typing.TextSize != null || typing.Padding != null || typing.BoxFill != null
                || typing.BoxBorder != null || typing.TypedColor != null || typing.WrongColor != null
                || typing.CurrentColor != null || typing.UntypedColor != null || typing.CurrentGlow != null
                || typing.TimeBarColor != null || typing.TimeBarTrack != null || typing.UnknownFields.Count > 0;
            if (!hasAny) return;

            writer.WritePropertyName("typing");
            writer.WriteStartObject();
            if (typing.TextSize is double textSize) writer.WriteNumber("textSize", Math.Clamp(textSize, 12.0, 120.0));
            if (typing.Padding is double padding) writer.WriteNumber("padding", Math.Clamp(padding, 0.0, 100.0));
            WriteOptionalColor(writer, "boxFill", typing.BoxFill);
            WriteOptionalColor(writer, "boxBorder", typing.BoxBorder);
            WriteOptionalColor(writer, "typedColor", typing.TypedColor);
            WriteOptionalColor(writer, "wrongColor", typing.WrongColor);
            WriteOptionalColor(writer, "currentColor", typing.CurrentColor);
            WriteOptionalColor(writer, "untypedColor", typing.UntypedColor);
            WriteOptionalColor(writer, "currentGlow", typing.CurrentGlow);
            WriteOptionalColor(writer, "timeBarColor", typing.TimeBarColor);
            WriteOptionalColor(writer, "timeBarTrack", typing.TimeBarTrack);
            WriteUnknownFields(writer, typing.UnknownFields, TypingKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> TypingKnownFields = new(StringComparer.Ordinal)
        {
            "textSize", "padding", "boxFill", "boxBorder", "typedColor", "wrongColor",
            "currentColor", "untypedColor", "currentGlow", "timeBarColor", "timeBarTrack"
        };

        private static void WriteKeyboard(Utf8JsonWriter writer, OrtsKeyboard keyboard)
        {
            writer.WritePropertyName("keyboard");
            writer.WriteStartObject();
            writer.WriteNumber("size", Math.Clamp(keyboard.Size, 0.2, 3.0));
            writer.WriteNumber("spacing", Math.Clamp(keyboard.Spacing, 0.2, 3.0));
            writer.WriteNumber("rowSpacing", Math.Clamp(keyboard.RowSpacing, 0.2, 3.0));
            writer.WriteNumber("offsetX", Math.Clamp(keyboard.OffsetX, -500.0, 500.0));
            writer.WriteNumber("offsetY", Math.Clamp(keyboard.OffsetY, -500.0, 500.0));
            writer.WritePropertyName("rowOffsets");
            writer.WriteStartArray();
            for (int i = 0; i < 3; i++)
            {
                double val = keyboard.RowOffsets != null && i < keyboard.RowOffsets.Length && double.IsFinite(keyboard.RowOffsets[i])
                    ? keyboard.RowOffsets[i]
                    : OrtsDefaults.KeyboardRowOffsets[i];
                writer.WriteNumberValue(val);
            }
            writer.WriteEndArray();
            writer.WriteNumber("split", Math.Clamp(keyboard.Split, 0.0, 200.0));
            writer.WriteString("layout", string.IsNullOrEmpty(keyboard.Layout) ? OrtsDefaults.KeyboardLayout : keyboard.Layout);
            writer.WriteNumber("urBarScale", Math.Clamp(keyboard.UrBarScale, 0.0, 2.0));
            WriteUnknownFields(writer, keyboard.UnknownFields, KeyboardKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> KeyboardKnownFields = new(StringComparer.Ordinal)
        {
            "size", "spacing", "rowSpacing", "offsetX", "offsetY", "rowOffsets", "split", "layout", "urBarScale"
        };

        private static void WriteVisual(Utf8JsonWriter writer, OrtsVisual visual)
        {
            writer.WritePropertyName("visual");
            writer.WriteStartObject();
            string shape = OrtsDefaults.ValidShapeTypes.Contains(visual.ShapeType) ? visual.ShapeType : OrtsDefaults.VisualShapeType;
            writer.WriteString("shapeType", shape);
            writer.WriteBoolean("particlesEnabled", visual.ParticlesEnabled);
            writer.WriteBoolean("keyPressAnimation", visual.KeyPressAnimation);
            writer.WriteNumber("keyPressGlowIntensity", Math.Clamp(visual.KeyPressGlowIntensity, 0.0, 100.0));
            writer.WriteNumber("hitGlowIntensity", Math.Clamp(visual.HitGlowIntensity, 0.0, 100.0));
            WriteUnknownFields(writer, visual.UnknownFields, VisualKnownFields);
            writer.WriteEndObject();
        }

        private static readonly HashSet<string> VisualKnownFields = new(StringComparer.Ordinal)
        {
            "shapeType", "particlesEnabled", "keyPressAnimation", "keyPressGlowIntensity", "hitGlowIntensity"
        };

        private static void WriteVsrg(Utf8JsonWriter writer, OrtsVsrgSkin vsrg)
        {
            writer.WritePropertyName("vsrg");
            writer.WriteStartObject();
            string dir = OrtsDefaults.ValidVsrgScrollDirections.Contains(vsrg.ScrollDirection)
                ? vsrg.ScrollDirection
                : OrtsDefaults.VsrgScrollDirection;
            writer.WriteString("scrollDirection", dir);
            writer.WriteNumber("receptorPosition", Math.Clamp(vsrg.ReceptorPosition, 0.0, 1.0));
            if (vsrg.ColumnWidth is double columnWidth)
                writer.WriteNumber("columnWidth", Math.Clamp(columnWidth, 20.0, 300.0));
            else
                writer.WriteBoolean("columnWidthByKeymode", true);
            writer.WriteNumber("columnSpacing", Math.Clamp(vsrg.ColumnSpacing, 0.0, 64.0));
            if (vsrg.NoteHeight is double noteHeight)
                writer.WriteNumber("noteHeight", Math.Clamp(noteHeight, 8.0, 120.0));
            else
                writer.WriteBoolean("noteHeightByKeymode", true);
            string noteShape = OrtsDefaults.ValidVsrgNoteShapes.Contains(vsrg.NoteShape)
                ? vsrg.NoteShape
                : OrtsDefaults.VsrgNoteShape;
            writer.WriteString("noteShape", noteShape);
            writer.WriteString("receptorColor", NormalizeColorForWrite(vsrg.ReceptorColor, OrtsDefaults.VsrgReceptorColor));
            writer.WriteString("receptorPressedColor", NormalizeColorForWrite(vsrg.ReceptorPressedColor, OrtsDefaults.VsrgReceptorPressedColor));
            writer.WriteString("laneBackground", NormalizeColorForWrite(vsrg.LaneBackground, OrtsDefaults.VsrgLaneBackground));
            writer.WriteString("laneDividerColor", NormalizeColorForWrite(vsrg.LaneDividerColor, OrtsDefaults.VsrgLaneDividerColor));
            writer.WriteNumber("laneDividerWidth", Math.Clamp(vsrg.LaneDividerWidth, 0.0, 10.0));
            writer.WriteString("mineColor", NormalizeColorForWrite(vsrg.MineColor, OrtsDefaults.VsrgMineColor));
            writer.WriteString("scratchColor", NormalizeColorForWrite(vsrg.ScratchColor, OrtsDefaults.VsrgScratchColor));
            WriteOptionalColor(writer, "holdBodyColor", vsrg.HoldBodyColor);
            WriteOptionalColor(writer, "holdTailColor", vsrg.HoldTailColor);

            if (vsrg.ColumnColors.Count > 0)
            {
                var validPalettes = new List<(string Label, List<string> Colors)>();
                foreach (var (label, colors) in vsrg.ColumnColors.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (string.IsNullOrEmpty(label) || colors == null || colors.Count == 0) continue;
                    var normalized = new List<string>(colors.Count);
                    bool allValid = true;
                    for (int i = 0; i < colors.Count; i++)
                    {
                        if (TryNormalizeStrictColor(colors[i], out string norm))
                            normalized.Add(norm);
                        else
                        {
                            allValid = false;
                            break;
                        }
                    }
                    if (allValid)
                        validPalettes.Add((label, normalized));
                }

                if (validPalettes.Count > 0)
                {
                    writer.WritePropertyName("columnColors");
                    writer.WriteStartObject();
                    foreach (var (label, colors) in validPalettes)
                    {
                        writer.WritePropertyName(label);
                        writer.WriteStartArray();
                        for (int i = 0; i < colors.Count; i++)
                            writer.WriteStringValue(colors[i]);
                        writer.WriteEndArray();
                    }
                    writer.WriteEndObject();
                }
            }

            WriteOptionalImageField(writer, "noteImage", vsrg.NoteImage);
            WriteOptionalImageField(writer, "holdBodyImage", vsrg.HoldBodyImage);
            WriteOptionalImageField(writer, "holdTailImage", vsrg.HoldTailImage);
            WriteOptionalImageField(writer, "mineImage", vsrg.MineImage);
            WriteOptionalImageField(writer, "receptorImage", vsrg.ReceptorImage);
            WriteOptionalImageField(writer, "receptorPressedImage", vsrg.ReceptorPressedImage);
            WriteUnknownFields(writer, vsrg.UnknownFields, VsrgKnownFields);
            writer.WriteEndObject();
        }

        private static void WriteOptionalImageField(Utf8JsonWriter writer, string name, OrtsAssetRef<OrtsImage> imageRef)
        {
            if (imageRef.IsMissing) return;
            writer.WritePropertyName(name);
            WriteImageRef(writer, imageRef);
        }

        private static readonly HashSet<string> VsrgKnownFields = new(StringComparer.Ordinal)
        {
            "scrollDirection", "receptorPosition", "columnWidth", "columnWidthByKeymode", "columnSpacing",
            "noteHeight", "noteHeightByKeymode", "noteShape",
            "receptorColor", "receptorPressedColor", "laneBackground", "laneDividerColor", "laneDividerWidth",
            "mineColor", "scratchColor", "holdBodyColor", "holdTailColor", "columnColors",
            "noteImage", "holdBodyImage", "holdTailImage", "mineImage", "receptorImage", "receptorPressedImage"
        };

        private static readonly HashSet<string> ImageKnownFields = new(StringComparer.Ordinal) { "file", "scale" };

        private static void WritePerKeyColorMap(Utf8JsonWriter writer, string name, Dictionary<byte, string> map)
        {
            if (map.Count == 0) return;
            writer.WritePropertyName(name);
            writer.WriteStartObject();
            foreach (var (key, color) in map.OrderBy(kv => kv.Key))
            {
                if (!FormatKeys.IsValidKey(key)) continue;
                if (TryNormalizeStrictColor(color, out string norm))
                    writer.WriteString(key.ToString(CultureInfo.InvariantCulture), norm);
            }
            writer.WriteEndObject();
        }

        private static void WritePerKeyImageMap(Utf8JsonWriter writer, string name, Dictionary<byte, OrtsAssetRef<OrtsImage>> map)
        {
            if (!map.Values.Any(v => !v.IsMissing)) return;
            writer.WritePropertyName(name);
            writer.WriteStartObject();
            foreach (var (key, assetRef) in map.OrderBy(kv => kv.Key))
            {
                if (!FormatKeys.IsValidKey(key) || assetRef.IsMissing) continue;
                writer.WritePropertyName(key.ToString(CultureInfo.InvariantCulture));
                WriteImageRef(writer, assetRef);
            }
            writer.WriteEndObject();
        }

        private static void WriteImageRef(Utf8JsonWriter writer, OrtsAssetRef<OrtsImage> assetRef)
        {
            if (assetRef.IsNull)
            {
                writer.WriteNullValue();
                return;
            }
            var img = assetRef.Value!;
            writer.WriteStartObject();
            writer.WriteString("file", img.File);
            double scale = Math.Clamp(img.Scale, 0.1, 3.0);
            if (scale != 1.0)
                writer.WriteNumber("scale", scale);
            WriteUnknownFields(writer, img.UnknownFields, ImageKnownFields);
            writer.WriteEndObject();
        }

        private static void WriteOptionalColor(Utf8JsonWriter writer, string name, string? color)
        {
            if (color != null && TryNormalizeStrictColor(color, out string norm))
                writer.WriteString(name, norm);
        }

        private static void WriteUnknownFields(Utf8JsonWriter writer, Dictionary<string, JsonElement> unknown, IReadOnlySet<string> known)
        {
            foreach (var (k, v) in unknown)
            {
                if (known.Contains(k)) continue;
                writer.WritePropertyName(k);
                v.WriteTo(writer);
            }
        }

        private static string NormalizeColorForWrite(string? color, string fallback) =>
            TryNormalizeStrictColor(color, out string norm) ? norm : fallback;

        /// <summary>
        /// Projects an <see cref="OrtsSkin"/> onto OpenRT's runtime <see cref="SkinData"/> model. When
        /// <paramref name="extractDir"/> is supplied, entries from <see cref="OrtsSkin.ExtraEntries"/> are extracted
        /// safely inside that directory.
        /// </summary>
        public static SkinData ToSkinData(OrtsSkin skin, string? extractDir = null)
        {
            ArgumentNullException.ThrowIfNull(skin);

            bool hasPerKeyOverrides = skin.Keys.Fills.Count > 0
                || skin.Keys.PressedFills.Count > 0
                || skin.Keys.Borders.Count > 0
                || skin.Labels.Colors.Count > 0;

            var colors = new SkinColors
            {
                UsesOrtsKeyLook = true,
                KeyLabelPressedSize = (float?)skin.Labels.PressedSize,
                AccentHex = skin.Accent,
                KeyDefaultHex = skin.Keys.Fill,
                KeyPressedHex = skin.Keys.PressedFill,
                NoteDefaultHex = skin.Approach.Color,
                JudgmentMarvelousHex = skin.Judgments.Colors.Marvelous,
                Judgment300Hex = skin.Judgments.Colors.Perfect,
                Judgment200Hex = skin.Judgments.Colors.Great,
                Judgment100Hex = skin.Judgments.Colors.Good,
                Judgment50Hex = skin.Judgments.Colors.Bad,
                JudgmentMissHex = skin.Judgments.Colors.Miss,
                KeyBorderThickness = (float)skin.Keys.BorderWidth,
                KeyLabelEnabled = skin.Labels.Shown,
                LabelSize = (float)skin.Labels.Size,
                Border = skin.Keys.Border,
                Label = skin.Labels.Color,
                KeyPressedColor = skin.Keys.PressedFill,
                KeyLabelPressedColor = skin.Labels.PressedColor,
                ApproachCircle = skin.Approach.Color,
                ApproachCircleColor = skin.Approach.Color,
                ApproachCircleThickness = (float)skin.Approach.Thickness,
                HoldNote = skin.Hold.Color,
                HoldNoteColor = skin.Hold.Color,
                HoldNoteBorderColor = skin.Hold.Color,
                HoldNoteActive = skin.Hold.HeldColor,
                HoldNoteActiveColor = skin.Hold.HeldColor,
                HoldNoteOpacity = (float)skin.Hold.Opacity,
                TypingTextSize = (float?)skin.Typing.TextSize,
                TypingPadding = (float?)skin.Typing.Padding,
                TypingBackgroundColor = skin.Typing.BoxFill,
                TypingBorderColor = skin.Typing.BoxBorder,
                CorrectCharColor = skin.Typing.TypedColor,
                IncorrectCharColor = skin.Typing.WrongColor,
                TypingCurrentCharColor = skin.Typing.CurrentColor,
                TypingPendingCharColor = skin.Typing.UntypedColor,
                TypingGlowColor = skin.Typing.CurrentGlow,
                TypingTimeBarColor = skin.Typing.TimeBarColor,
                TypingTimeBarTrackColor = skin.Typing.TimeBarTrack
            };
            // Every colour above has a value, the default where the package leaves it out; what the package states is kept too.
            colors.StatesAccent = skin.StatesAccent;
            colors.StatedJudgments = skin.Judgments.Colors.StatedTiers;

            if (hasPerKeyOverrides)
            {
                // LegacyKey reads KeyColors per key and falls back to Rhythm Typer's hardcoded color if absent,
                // so every unoverridden key receives the skin's base fill explicitly.
                for (int k = 0; k < FormatKeys.KeyCount; k++)
                {
                    string rtsKey = FormatKeys.ToRtsKey(k);
                    colors.KeyColors[rtsKey] = skin.Keys.Fills.TryGetValue((byte)k, out string? fill) ? fill : skin.Keys.Fill;
                }
                foreach (var (k, v) in skin.Keys.PressedFills) colors.KeyPressedColors[FormatKeys.ToRtsKey(k)] = v;
                foreach (var (k, v) in skin.Keys.Borders) colors.KeyBorderColors[FormatKeys.ToRtsKey(k)] = v;
                foreach (var (k, v) in skin.Labels.Colors) colors.KeyLabelColors[FormatKeys.ToRtsKey(k)] = v;
            }
            else
            {
                colors.KeyColor = skin.Keys.Fill;
                colors.KeyBorderColor = skin.Keys.Border;
                colors.KeyLabelColor = skin.Labels.Color;
                colors.KeyLabelSize = (float)skin.Labels.Size;
            }

            foreach (var (k, v) in skin.Approach.Colors) colors.KeyApproachCircles[FormatKeys.ToRtsKey(k)] = v;
            foreach (var (k, v) in skin.Hold.Colors) colors.KeyHoldNotes[FormatKeys.ToRtsKey(k)] = v;
            foreach (var (k, v) in skin.Hold.HeldColors) colors.KeyHoldNotesActive[FormatKeys.ToRtsKey(k)] = v;

            if (skin.NoteColoring.Simultaneous is { } sim)
            {
                colors.SimultaneousNotesEnabled = sim.Enabled;
                colors.SimultaneousNoteColor = sim.Color;
            }

            var data = new SkinData
            {
                Name = string.IsNullOrEmpty(skin.Name) ? "Unnamed Skin" : skin.Name,
                Author = skin.Author,
                Version = string.IsNullOrEmpty(skin.SkinVersion) ? "1.0" : skin.SkinVersion,
                Description = skin.Description,
                IsBuiltIn = false,
                Colors = colors,
                Keyboard = new SkinKeyboard
                {
                    Size = (float)skin.Keyboard.Size,
                    Spacing = (float)skin.Keyboard.Spacing,
                    RowSpacing = (float)skin.Keyboard.RowSpacing,
                    OffsetX = (float)skin.Keyboard.OffsetX,
                    OffsetY = (float)skin.Keyboard.OffsetY,
                    RowOffsets = new[]
                    {
                        (float)(skin.Keyboard.RowOffsets is { Length: > 0 } ? skin.Keyboard.RowOffsets[0] : OrtsDefaults.KeyboardRowOffsets[0]),
                        (float)(skin.Keyboard.RowOffsets is { Length: > 1 } ? skin.Keyboard.RowOffsets[1] : OrtsDefaults.KeyboardRowOffsets[1]),
                        (float)(skin.Keyboard.RowOffsets is { Length: > 2 } ? skin.Keyboard.RowOffsets[2] : OrtsDefaults.KeyboardRowOffsets[2])
                    },
                    Split = (float)skin.Keyboard.Split,
                    Layout = skin.Keyboard.Layout,
                    UrBarScale = (float)skin.Keyboard.UrBarScale
                },
                Visual = new SkinVisual
                {
                    ShapeType = skin.Visual.ShapeType,
                    ParticlesEnabled = skin.Visual.ParticlesEnabled,
                    KeyPressAnimation = skin.Visual.KeyPressAnimation,
                    KeyPressGlowIntensity = (float)skin.Visual.KeyPressGlowIntensity,
                    HitGlowIntensity = (float)skin.Visual.HitGlowIntensity
                }
            };

            if (skin.NoteColoring.Snap is { } snap)
            {
                data.SnapColoringEnabled = snap.Enabled;
                var table = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["relativeSnapMode"] = snap.Mode,
                    ["holdNoteSnapColoringEnabled"] = snap.HoldRings
                };
                foreach (string div in OrtsDefaults.SnapDivisions)
                    table[div] = snap.GetColorOrDefault(div);
                data.SnapColors = table;
                data.SnapColorsUnnamed = OrtsDefaults.SnapDivisions.Where(div => !snap.Colors.ContainsKey(div)).ToArray();
            }

            foreach (var (k, assetRef) in skin.Keys.Images)
            {
                if (assetRef.TryGetValue(out var img))
                    data.Keys[RtsKeyImages.NameOf(k, pressed: false)] = img.File;
            }
            foreach (var (k, assetRef) in skin.Keys.PressedImages)
            {
                if (assetRef.TryGetValue(out var img))
                    data.Keys[RtsKeyImages.NameOf(k, pressed: true)] = img.File;
            }
            if (skin.Keys.Image.TryGetValue(out var every))
                data.Keys[RtsKeyImages.All] = every.File;
            if (skin.Keys.PressedImage.TryGetValue(out var everyPressed))
                data.Keys[RtsKeyImages.PressedAll] = everyPressed.File;
            foreach (var (name, assetRef) in skin.Judgments.Images.Entries)
            {
                if (!assetRef.TryGetValue(out var img)) continue;
                data.Judgments[name] = img.Scale == 1.0
                    ? img.File
                    : new JObject { ["image"] = img.File, ["scale"] = img.Scale };
            }
            foreach (var (name, assetRef) in skin.Sounds.Entries)
            {
                if (assetRef.TryGetValue(out string file))
                    data.Sounds[name] = file;
            }
            foreach (var (name, assetRef) in skin.Hitsounds.Entries)
            {
                if (assetRef.TryGetValue(out string file))
                    data.Hitsounds[name] = file;
            }

            if (skin.Vsrg is { } vsrg)
                data.Vsrg = ToVsrgSkinData(vsrg);

            if (!string.IsNullOrEmpty(extractDir))
                ExtractEntriesSafely(skin.ExtraEntries, extractDir);

            return data;
        }

        /// <summary>
        /// Converts a runtime <see cref="SkinData"/> to an <see cref="OrtsSkin"/> package model: emits format version
        /// <c>[1, 0]</c> with no <c>vsrg</c> block when <see cref="SkinData.Vsrg"/> is null, and <c>[1, 1]</c> with a
        /// populated <c>vsrg</c> block when <see cref="SkinData.Vsrg"/> is present. Writing the model raises the minor
        /// version further for a field a later version added.
        /// </summary>
        public static OrtsSkin FromSkinData(SkinData skin)
        {
            ArgumentNullException.ThrowIfNull(skin);
            var orts = SkinFile.ToOrtsSkin(skin);

            foreach (var (keyName, file) in skin.Keys)
            {
                if (!IsValidAssetPath(file)) continue;
                var image = OrtsAssetRef<OrtsImage>.Present(new OrtsImage(file, 1.0));
                if (keyName == RtsKeyImages.All)
                    orts.Keys.Image = image;
                else if (keyName == RtsKeyImages.PressedAll)
                    orts.Keys.PressedImage = image;
                else if (RtsKeyImages.TryParse(keyName, out byte named, out bool pressed))
                    (pressed ? orts.Keys.PressedImages : orts.Keys.Images)[named] = image;
                else if (FormatKeys.TryFromRhythmTyper(keyName, out byte bare) && !skin.Keys.ContainsKey(RtsKeyImages.NameOf(bare, pressed: false)))
                    orts.Keys.Images[bare] = image;
            }
            foreach (var (name, entry) in skin.Judgments)
            {
                if (!OrtsDefaults.JudgmentImageNameSet.Contains(name)) continue;
                string? file = entry is JObject obj ? obj.Value<string>("image") : entry?.ToString();
                double scale = entry is JObject o && o.Value<double?>("scale") is double s ? Math.Clamp(s, 0.1, 3.0) : 1.0;
                if (IsValidAssetPath(file))
                    orts.Judgments.Images.Set(name, OrtsAssetRef<OrtsImage>.Present(new OrtsImage(file!, scale)));
            }
            foreach (var (name, file) in skin.Sounds)
            {
                if (OrtsDefaults.SoundNameSet.Contains(name) && IsValidAssetPath(file))
                    orts.Sounds.Set(name, OrtsAssetRef<string>.Present(file));
            }
            foreach (var (name, file) in skin.Hitsounds)
            {
                if (OrtsDefaults.HitsoundNameSet.Contains(name) && IsValidAssetPath(file))
                    orts.Hitsounds.Set(name, OrtsAssetRef<string>.Present(file));
            }

            orts.FormatMajorVersion = SupportedMajorVersion;
            if (skin.Vsrg is { } vsrg)
            {
                orts.FormatMinorVersion = VsrgMinorVersion;
                orts.Vsrg = FromVsrgSkinData(vsrg);
            }
            else
            {
                orts.FormatMinorVersion = CurrentMinorVersion;
                orts.Vsrg = null;
            }
            return orts;
        }

        private static VsrgSkinData ToVsrgSkinData(OrtsVsrgSkin src)
        {
            var dst = new VsrgSkinData
            {
                ScrollDirection = OrtsDefaults.ValidVsrgScrollDirections.Contains(src.ScrollDirection)
                    ? src.ScrollDirection
                    : OrtsDefaults.VsrgScrollDirection,
                ReceptorPosition = (float)Math.Clamp(src.ReceptorPosition, VsrgSkinData.MinReceptorPosition, VsrgSkinData.MaxReceptorPosition),
                ColumnWidth = src.ColumnWidth is double width ? (float)Math.Clamp(width, VsrgSkinData.MinColumnWidth, VsrgSkinData.MaxColumnWidth) : null,
                ColumnSpacing = (float)Math.Clamp(src.ColumnSpacing, VsrgSkinData.MinColumnSpacing, VsrgSkinData.MaxColumnSpacing),
                NoteHeight = src.NoteHeight is double height ? (float)Math.Clamp(height, VsrgSkinData.MinNoteHeight, VsrgSkinData.MaxNoteHeight) : null,
                NoteShape = OrtsDefaults.ValidVsrgNoteShapes.Contains(src.NoteShape) ? src.NoteShape : OrtsDefaults.VsrgNoteShape,
                ReceptorColor = NormalizeColorForWrite(src.ReceptorColor, OrtsDefaults.VsrgReceptorColor),
                ReceptorPressedColor = NormalizeColorForWrite(src.ReceptorPressedColor, OrtsDefaults.VsrgReceptorPressedColor),
                LaneBackground = NormalizeColorForWrite(src.LaneBackground, OrtsDefaults.VsrgLaneBackground),
                LaneDividerColor = NormalizeColorForWrite(src.LaneDividerColor, OrtsDefaults.VsrgLaneDividerColor),
                LaneDividerWidth = (float)Math.Clamp(src.LaneDividerWidth, VsrgSkinData.MinLaneDividerWidth, VsrgSkinData.MaxLaneDividerWidth),
                MineColor = NormalizeColorForWrite(src.MineColor, OrtsDefaults.VsrgMineColor),
                ScratchColor = NormalizeColorForWrite(src.ScratchColor, OrtsDefaults.VsrgScratchColor),
                HoldBodyColor = src.HoldBodyColor != null && TryNormalizeStrictColor(src.HoldBodyColor, out string hb) ? hb : null,
                HoldTailColor = src.HoldTailColor != null && TryNormalizeStrictColor(src.HoldTailColor, out string ht) ? ht : null,
                NoteImage = ToVsrgSkinImage(src.NoteImage),
                HoldBodyImage = ToVsrgSkinImage(src.HoldBodyImage),
                HoldTailImage = ToVsrgSkinImage(src.HoldTailImage),
                MineImage = ToVsrgSkinImage(src.MineImage),
                ReceptorImage = ToVsrgSkinImage(src.ReceptorImage),
                ReceptorPressedImage = ToVsrgSkinImage(src.ReceptorPressedImage)
            };

            foreach (var (label, colors) in src.ColumnColors)
            {
                if (!string.IsNullOrEmpty(label) && colors is { Count: > 0 })
                    dst.ColumnColors[label] = new List<string>(colors);
            }

            if (src.UnknownFields.TryGetValue("scratchWidthMultiplier", out var swm) && swm.ValueKind == JsonValueKind.Number && swm.TryGetDouble(out double swVal) && double.IsFinite(swVal))
                dst.ScratchWidthMultiplier = (float)Math.Clamp(swVal, VsrgSkinData.MinScratchWidthMultiplier, VsrgSkinData.MaxScratchWidthMultiplier);
            if (src.UnknownFields.TryGetValue("hitLightingEnabled", out var hle) && hle.ValueKind is JsonValueKind.True or JsonValueKind.False)
                dst.HitLightingEnabled = hle.GetBoolean();
            if (src.UnknownFields.TryGetValue("hitLightingIntensity", out var hli) && hli.ValueKind == JsonValueKind.Number && hli.TryGetDouble(out double hlVal) && double.IsFinite(hlVal))
                dst.HitLightingIntensity = (float)Math.Clamp(hlVal, VsrgSkinData.MinHitLightingIntensity, VsrgSkinData.MaxHitLightingIntensity);

            return dst;
        }

        private static OrtsVsrgSkin FromVsrgSkinData(VsrgSkinData src)
        {
            var dst = new OrtsVsrgSkin
            {
                ScrollDirection = src.SafeScrollDirection,
                ReceptorPosition = Math.Round(src.SafeReceptorPosition, 4),
                ColumnWidth = src.SafeColumnWidth is float width ? Math.Round(width, 4) : null,
                ColumnSpacing = Math.Round(src.SafeColumnSpacing, 4),
                NoteHeight = src.SafeNoteHeight is float height ? Math.Round(height, 4) : null,
                NoteShape = src.SafeNoteShape,
                ReceptorColor = NormalizeColorForWrite(src.ReceptorColor, OrtsDefaults.VsrgReceptorColor),
                ReceptorPressedColor = NormalizeColorForWrite(src.ReceptorPressedColor, OrtsDefaults.VsrgReceptorPressedColor),
                LaneBackground = NormalizeColorForWrite(src.LaneBackground, OrtsDefaults.VsrgLaneBackground),
                LaneDividerColor = NormalizeColorForWrite(src.LaneDividerColor, OrtsDefaults.VsrgLaneDividerColor),
                LaneDividerWidth = Math.Round(src.SafeLaneDividerWidth, 4),
                MineColor = NormalizeColorForWrite(src.MineColor, OrtsDefaults.VsrgMineColor),
                ScratchColor = NormalizeColorForWrite(src.ScratchColor, OrtsDefaults.VsrgScratchColor),
                HoldBodyColor = src.HoldBodyColor != null && TryNormalizeStrictColor(src.HoldBodyColor, out string hb) ? hb : null,
                HoldTailColor = src.HoldTailColor != null && TryNormalizeStrictColor(src.HoldTailColor, out string ht) ? ht : null,
                NoteImage = FromVsrgSkinImage(src.NoteImage),
                HoldBodyImage = FromVsrgSkinImage(src.HoldBodyImage),
                HoldTailImage = FromVsrgSkinImage(src.HoldTailImage),
                MineImage = FromVsrgSkinImage(src.MineImage),
                ReceptorImage = FromVsrgSkinImage(src.ReceptorImage),
                ReceptorPressedImage = FromVsrgSkinImage(src.ReceptorPressedImage)
            };

            if (src.ColumnColors != null)
            {
                foreach (var (label, colors) in src.ColumnColors)
                {
                    if (string.IsNullOrEmpty(label) || colors == null || colors.Count == 0) continue;
                    var normalized = new List<string>(colors.Count);
                    bool allValid = true;
                    for (int i = 0; i < colors.Count; i++)
                    {
                        if (TryNormalizeStrictColor(colors[i], out string norm))
                            normalized.Add(norm);
                        else
                        {
                            allValid = false;
                            break;
                        }
                    }
                    if (allValid)
                        dst.ColumnColors[label] = normalized;
                }
            }

            if (Math.Abs(src.SafeScratchWidthMultiplier - VsrgSkinData.DefaultScratchWidthMultiplier) > 0.0005f)
                dst.UnknownFields["scratchWidthMultiplier"] = JsonSerializer.SerializeToElement(Math.Round(src.SafeScratchWidthMultiplier, 4));
            if (!src.HitLightingEnabled)
                dst.UnknownFields["hitLightingEnabled"] = JsonSerializer.SerializeToElement(false);
            if (Math.Abs(src.SafeHitLightingIntensity - VsrgSkinData.DefaultHitLightingIntensity) > 0.0005f)
                dst.UnknownFields["hitLightingIntensity"] = JsonSerializer.SerializeToElement(Math.Round(src.SafeHitLightingIntensity, 4));

            return dst;
        }

        private static VsrgSkinImage? ToVsrgSkinImage(OrtsAssetRef<OrtsImage> imageRef)
        {
            if (imageRef.IsMissing) return null;
            if (imageRef.IsNull) return new VsrgSkinImage { Hidden = true };
            var img = imageRef.Value!;
            return new VsrgSkinImage { File = img.File, Scale = img.Scale, Hidden = false };
        }

        private static OrtsAssetRef<OrtsImage> FromVsrgSkinImage(VsrgSkinImage? image)
        {
            if (image == null) return OrtsAssetRef<OrtsImage>.Missing;
            if (image.Hidden) return OrtsAssetRef<OrtsImage>.Null;
            if (!IsValidAssetPath(image.File)) return OrtsAssetRef<OrtsImage>.Missing;
            double scale = double.IsFinite(image.Scale) ? Math.Clamp(image.Scale, 0.1, 3.0) : 1.0;
            return OrtsAssetRef<OrtsImage>.Present(new OrtsImage(image.File, scale));
        }

        private static void ExtractEntriesSafely(Dictionary<string, byte[]> entries, string extractDir)
        {
            string rootFull = Path.GetFullPath(extractDir);
            Directory.CreateDirectory(rootFull);
            string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;

            foreach (var (entryName, bytes) in entries)
            {
                if (!IsValidAssetPath(entryName))
                    continue;
                string target = Path.GetFullPath(Path.Combine(rootFull, entryName.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(rootPrefix, StringComparison.Ordinal))
                    continue;
                string? dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllBytes(target, bytes);
            }
        }
    }
}
