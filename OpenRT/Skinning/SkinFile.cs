using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Storage;

namespace OpenRT.Skinning
{
    /// <summary>The outcome of writing a skin archive: the file written, or what went wrong.</summary>
    public sealed record SkinExportResult(string? Path, string? Error);

    /// <summary>
    /// A skin's <c>skin.json</c> as the skin editor writes it, and the .rts / .orts archives made from a skin. The editor
    /// patches the fields it owns into the document read from disk, so fields this build does not know (a skin made by
    /// Rhythm Typer carries many) are kept as they were.
    /// </summary>
    public static class SkinFile
    {
        public const string FileName = "skin.json";
        public const string ArchiveExtension = ".rts";
        public const string OrtsExtension = ".orts";

        private static readonly UTF8Encoding Utf8 = new(false);

        /// <summary>Reads <paramref name="folder"/>'s skin.json. Throws <see cref="IOException"/> or <see cref="JsonException"/> when it cannot be read.</summary>
        public static JObject ReadDocument(string folder) => JObject.Parse(File.ReadAllText(Path.Combine(folder, FileName), Utf8));

        /// <summary>Writes <paramref name="document"/> as <paramref name="folder"/>'s skin.json (see <see cref="WriteText"/>).</summary>
        public static void WriteDocument(string folder, JObject document) => WriteText(folder, document.ToString(Formatting.Indented));

        /// <summary>
        /// Writes <paramref name="text"/> as <paramref name="folder"/>'s skin.json. The text goes to a temporary file that is
        /// flushed to disk and then moved over skin.json, so a crash or a failed write leaves the old file whole. The
        /// temporary file is removed when the write fails.
        /// </summary>
        public static void WriteText(string folder, string text)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FileName);
            string temporary = path + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var bytes = Utf8.GetBytes(text);
                    stream.Write(bytes, 0, bytes.Length);
                    // The move below is only atomic for content that is already on disk.
                    stream.Flush(flushToDisk: true);
                }
                FileReplacement.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_SKIN_SAVE_CLEANUP_FAILED: {temporary}: {cleanup.Message}");
                }
                throw;
            }
        }

        /// <summary>
        /// Writes every field the skin editor owns from <paramref name="skin"/> into <paramref name="document"/>: a field the
        /// skin does not set is removed from the document, so it takes the game's default again. With
        /// <paramref name="minimal"/>, a field that holds its default value is written only when the document already has it,
        /// so a skin file keeps the fields it was made with and gains only the ones the player changed.
        /// </summary>
        public static void Patch(JObject document, SkinData skin, bool minimal = false)
        {
            if (document["name"] == null) document["name"] = skin.Name;
            bool addedColors = document["colors"] is not JObject;
            if (document["colors"] is not JObject colors)
            {
                colors = new JObject();
                document["colors"] = colors;
            }

            var c = skin.Colors;
            var defaults = new SkinColors();
            Put(colors, "keyColor", Token(c.KeyColor));
            Put(colors, "keyBorderColor", Token(c.KeyBorderColor));
            Put(colors, "keyPressedColor", Token(c.KeyPressedColor));
            Put(colors, "keyLabelColor", Token(c.KeyLabelColor));
            Put(colors, "keyLabelPressedColor", Token(c.KeyLabelPressedColor));
            Put(colors, "approachCircleColor", Token(c.ApproachCircleColor));
            Put(colors, "holdNoteColor", Token(c.HoldNoteColor));
            Put(colors, "holdNoteBorderColor", Token(c.HoldNoteBorderColor));
            Put(colors, "holdNoteActiveColor", Token(c.HoldNoteActiveColor));
            Put(colors, "simultaneousNoteColor", Token(c.SimultaneousNoteColor));
            Put(colors, "simultaneousNoteGlowColor", Token(c.SimultaneousNoteGlowColor));

            // The legacy forms are written only while the skin sets them; the editor clears them when it sets their replacement.
            Put(colors, "approachCircle", Token(c.ApproachCircle));
            Put(colors, "holdNote", Token(c.HoldNote));
            Put(colors, "holdNoteActive", Token(c.HoldNoteActive));

            // The skin-wide colours and label size of a skin that colours keys one by one.
            Put(colors, "border", Token(c.Border));
            Put(colors, "label", Token(c.Label));
            PutDefaulted(colors, "labelSize", Number(c.LabelSize), c.LabelSize == defaults.LabelSize, minimal);

            PutDefaulted(colors, "keyBorderThickness", Number(c.KeyBorderThickness), c.KeyBorderThickness == defaults.KeyBorderThickness, minimal);
            PutDefaulted(colors, "keyLabelEnabled", new JValue(c.KeyLabelEnabled), c.KeyLabelEnabled == defaults.KeyLabelEnabled, minimal);
            Put(colors, "keyLabelSize", c.KeyLabelSize is float labelSize ? Number(labelSize) : null);
            PutDefaulted(colors, "approachCircleThickness", Number(c.ApproachCircleThickness), c.ApproachCircleThickness == defaults.ApproachCircleThickness, minimal);
            Put(colors, "holdNoteThickness", c.HoldNoteThickness is float holdThickness ? Number(holdThickness) : null);
            PutDefaulted(colors, "holdNoteOpacity", Number(c.HoldNoteOpacity), c.HoldNoteOpacity == defaults.HoldNoteOpacity, minimal);
            Put(colors, "simultaneousNotesEnabled", c.SimultaneousNotesEnabled is bool simultaneous ? new JValue(simultaneous) : null);
            Put(colors, "ignoreSimultaneousForHoldNotes", c.IgnoreSimultaneousForHoldNotes is bool ignore ? new JValue(ignore) : null);

            // The typing box's look: a key the skin does not set is left out, so the box follows the UI theme.
            Put(colors, TypingSkinKeys.TextSize, c.TypingTextSize is float typingSize ? Number(typingSize) : null);
            Put(colors, TypingSkinKeys.Padding, c.TypingPadding is float typingPadding ? Number(typingPadding) : null);
            Put(colors, TypingSkinKeys.BackgroundColor, Token(c.TypingBackgroundColor));
            Put(colors, TypingSkinKeys.BorderColor, Token(c.TypingBorderColor));
            Put(colors, TypingSkinKeys.CorrectCharColor, Token(c.CorrectCharColor));
            Put(colors, TypingSkinKeys.IncorrectCharColor, Token(c.IncorrectCharColor));
            Put(colors, TypingSkinKeys.CurrentCharColor, Token(c.TypingCurrentCharColor));
            Put(colors, TypingSkinKeys.PendingCharColor, Token(c.TypingPendingCharColor));
            Put(colors, TypingSkinKeys.GlowColor, Token(c.TypingGlowColor));
            Put(colors, TypingSkinKeys.TimeBarColor, Token(c.TypingTimeBarColor));
            Put(colors, TypingSkinKeys.TimeBarTrackColor, Token(c.TypingTimeBarTrackColor));

            PutMap(colors, "keyColors", c.KeyColors);
            PutMap(colors, "keyPressedColors", c.KeyPressedColors);
            PutMap(colors, "keyBorderColors", c.KeyBorderColors);
            PutMap(colors, "keyLabelColors", c.KeyLabelColors);
            PutMap(colors, "keyApproachCircles", c.KeyApproachCircles);
            PutMap(colors, "keyHoldNotes", c.KeyHoldNotes);
            PutMap(colors, "keyHoldNotesActive", c.KeyHoldNotesActive);

            PutMap(document, "judgments", skin.Judgments);
            PutMap(document, "sounds", skin.Sounds.ToDictionary(e => e.Key, e => (object)e.Value));
            PutMap(document, "hitsounds", skin.Hitsounds.ToDictionary(e => e.Key, e => (object)e.Value));
            Put(document, "snapColoringEnabled", skin.SnapColoringEnabled is bool snap ? new JValue(snap) : null);
            Put(document, "snapColors", skin.SnapColors is { } table ? MapToken(table) : null);

            // A colours object this call created and left empty would only add a field the file never had.
            if (minimal && addedColors && colors.Count == 0) document.Remove("colors");
        }

        /// <summary>
        /// The document an exported archive carries. Rhythm Typer merges its legacy colours under a skin file's own before it
        /// picks a key look, so the legacy keys (border, label, labelSize, approachCircle, holdNote, holdNoteActive) are
        /// written from the same values as the custom-skin keys, and each key's fill is written to its own entry in
        /// keyColors because the legacy look has no base fill. <paramref name="document"/> is the skin as
        /// <see cref="Patch"/> left it.
        /// </summary>
        public static JObject ExportDocument(JObject document, SkinData skin, IEnumerable<string> keys)
        {
            var export = (JObject)document.DeepClone();
            // Before the custom colours are filled in, so that a table's "space" entry counts as the space bar's.
            WriteColorsForTheGame(export);
            var colors = (JObject)export["colors"]!;
            var c = skin.Colors;

            // Rhythm Typer has no upside-down triangle and would draw its default shape for the name, so the archive names
            // the triangle it comes closest to.
            if (export["visual"] is JObject visual && string.Equals(visual.Value<string>("shapeType"), "triangle_flipped", StringComparison.OrdinalIgnoreCase))
                visual["shapeType"] = "triangle";

            // The game finds a key picture only under its "key-" names, and names a skin's maker "creator".
            if (export["keys"] is JObject pictures) PrefixKeyPictures(pictures);
            if (export["author"] is { } author && export["creator"] == null) export["creator"] = author.DeepClone();

            if (c.UsesCustomColours)
            {
                var border = Resolve(c.KeyBorderColor, CustomSkinDefaults.Border);
                var label = Resolve(c.KeyLabelColor, CustomSkinDefaults.Label);
                float labelSize = c.KeyLabelSize ?? CustomSkinDefaults.LabelSize;
                colors["keyBorderColor"] = border;
                colors["keyLabelColor"] = label;
                colors["keyPressedColor"] = Resolve(c.KeyPressedColor, CustomSkinDefaults.Pressed);
                colors["keyLabelPressedColor"] = Resolve(c.KeyLabelPressedColor, CustomSkinDefaults.LabelPressed);
                colors["keyLabelSize"] = Number(labelSize);
                colors["approachCircleColor"] = Resolve(c.ApproachCircleColor, CustomSkinDefaults.Approach);
                colors["holdNoteColor"] = Resolve(c.HoldNoteColor, CustomSkinDefaults.HoldFill);
                colors["holdNoteActiveColor"] = Resolve(c.HoldNoteActiveColor, CustomSkinDefaults.HoldActive);

                colors["border"] = border.DeepClone();
                colors["label"] = label.DeepClone();
                colors["labelSize"] = Number(labelSize);

                var fills = colors["keyColors"] as JObject ?? new JObject();
                var fill = Resolve(c.KeyColor, CustomSkinDefaults.Key);
                foreach (string key in keys)
                {
                    if (!fills.ContainsKey(key)) fills[key] = fill.DeepClone();
                }
                colors["keyColors"] = fills;
            }

            // The game has the typing keys of TypingSkinKeys.GameKeys and nothing else of the box's look, so OpenRT's own keys stay
            // out of the archive, and the colors the game has are written the way it writes them.
            foreach (string key in TypingSkinKeys.OpenRtKeys) colors.Remove(key);
            PutResolved(colors, TypingSkinKeys.BackgroundColor, c.TypingBackgroundColor);
            PutResolved(colors, TypingSkinKeys.BorderColor, c.TypingBorderColor);
            PutResolved(colors, TypingSkinKeys.CorrectCharColor, c.CorrectCharColor);
            PutResolved(colors, TypingSkinKeys.IncorrectCharColor, c.IncorrectCharColor);
            PutResolved(colors, TypingSkinKeys.CurrentCharColor, c.TypingCurrentCharColor);
            PutResolved(colors, TypingSkinKeys.PendingCharColor, c.TypingPendingCharColor);
            PutResolved(colors, TypingSkinKeys.TimeBarColor, c.TypingTimeBarColor);
            PutResolved(colors, TypingSkinKeys.TimeBarTrackColor, c.TypingTimeBarTrackColor);

            // The game picks a note's ring and fill from the legacy key first, so it must carry the colour the skin draws with.
            if ((c.ApproachCircle ?? c.ApproachCircleColor) is { } approach) colors["approachCircle"] = Resolve(approach, CustomSkinDefaults.Approach);
            if ((c.HoldNote ?? c.HoldNoteColor ?? c.HoldNoteBorderColor) is { } hold) colors["holdNote"] = Resolve(hold, CustomSkinDefaults.HoldFill);
            if ((c.HoldNoteActive ?? c.HoldNoteActiveColor) is { } held) colors["holdNoteActive"] = Resolve(held, CustomSkinDefaults.HoldActive);
            WriteColorsForTheGame(export);
            return export;
        }

        // The game hands some colours to its canvas as they are, which takes text only, and looks a key's entry up under one
        // name (see RtsColorText).
        private static void WriteColorsForTheGame(JObject export)
        {
            if (export["snapColors"] is JObject snap)
            {
                foreach (string division in OrtsDefaults.SnapDivisions) WriteColorAsText(snap, division);
            }
            if (export["colors"] is not JObject colors) return;
            foreach (string name in RtsColorText.Names) WriteColorAsText(colors, name);
            foreach (string table in RtsColorText.KeyTables)
            {
                if (colors[table] is not JObject entries) continue;
                foreach (var entry in entries.Properties().ToList())
                {
                    if (RtsColorText.LookedUpName(entry.Name) is not { } lookedUp) continue;
                    string written = entry.Name;
                    if (written != lookedUp && !entries.ContainsKey(lookedUp))
                    {
                        entries[lookedUp] = entry.Value.DeepClone();
                        entry.Remove();
                        written = lookedUp;
                    }
                    WriteColorAsText(entries, written);
                }
            }
        }

        private static void WriteColorAsText(JObject target, string name)
        {
            if (target[name] is not JObject color) return;
            if (Channel(color["r"]) is not { } r || Channel(color["g"]) is not { } g || Channel(color["b"]) is not { } b) return;
            if ((color["a"] == null ? 1.0 : Channel(color["a"])) is not { } a) return;
            target[name] = RtsColorText.Of(r, g, b, a);
        }

        private static double? Channel(JToken? token) =>
            token is { Type: JTokenType.Integer or JTokenType.Float } ? (double)token : null;

        // A bare key name ("a") beside its "key-a" stays as it is: the game reads the prefixed one.
        private static void PrefixKeyPictures(JObject keys)
        {
            foreach (var entry in keys.Properties().ToList())
            {
                if (!FormatKeys.TryFromRhythmTyper(entry.Name, out byte key)) continue;
                string name = RtsKeyImages.NameOf(key, pressed: false);
                if (keys.ContainsKey(name)) continue;
                keys[name] = entry.Value.DeepClone();
                entry.Remove();
            }
        }

        /// <summary>The files <paramref name="skin"/> refers to (key images, judgement images, sounds and hitsounds), as paths relative to the skin's folder, each once.</summary>
        public static IReadOnlyList<string> ReferencedFiles(SkinData skin)
        {
            var files = new List<string>();
            files.AddRange(skin.Keys.Values);
            foreach (var entry in skin.Judgments.Values)
            {
                string? image = entry switch
                {
                    string path => path,
                    JObject obj => obj.Value<string>("image"),
                    _ => null
                };
                if (!string.IsNullOrEmpty(image)) files.Add(image);
            }
            files.AddRange(skin.Sounds.Values);
            files.AddRange(skin.Hitsounds.Values);
            return files.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Writes <paramref name="export"/> as skin.json at the root of an archive in <paramref name="exportsDirectory"/> (created),
        /// named after the skin, with every file the skin refers to from <paramref name="folder"/>. An existing archive of the
        /// same name is replaced. Never throws: a failure is logged with <c>ERR_SKIN_EXPORT_FAILED</c> and returned.
        /// </summary>
        public static SkinExportResult WriteArchive(string folder, SkinData skin, JObject export, string exportsDirectory)
        {
            string path = Path.Combine(exportsDirectory, ArchiveName(skin.Name));
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(exportsDirectory);
                string root = Path.GetFullPath(folder);
                using (var stream = File.Create(temporary))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    var entry = zip.CreateEntry(FileName, CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(entry.Open(), Utf8)) writer.Write(export.ToString(Formatting.Indented));

                    foreach (string relative in ReferencedFiles(skin))
                    {
                        // No file of a skin has a rooted name or one with a NUL character.
                        string? full = SkinArchive.IsRooted(relative) || relative.Contains('\0') ? null : Path.GetFullPath(Path.Combine(root, relative));
                        // A referenced path that leaves the skin's folder would copy an unrelated file into a shared archive.
                        if (full == null || !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        {
                            Console.WriteLine($"[WARN] ERR_SKIN_EXPORT_FILE_OUTSIDE: {relative} is not inside the skin folder and is left out of the archive");
                            continue;
                        }
                        if (!File.Exists(full))
                        {
                            Console.WriteLine($"[WARN] ERR_SKIN_EXPORT_FILE_MISSING: {relative} is not in {folder} and is left out of the archive");
                            continue;
                        }
                        string name = Path.GetRelativePath(root, full).Replace('\\', '/');
                        if (string.Equals(name, FileName, StringComparison.OrdinalIgnoreCase)) continue;
                        zip.CreateEntryFromFile(full, name, CompressionLevel.Optimal);
                    }
                }
                FileReplacement.Move(temporary, path, overwrite: true);
                return new SkinExportResult(path, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.WriteLine($"[ERROR] ERR_SKIN_EXPORT_FAILED: {path}: {ex.Message}");
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_SKIN_EXPORT_CLEANUP_FAILED: {temporary}: {cleanup.Message}");
                }
                return new SkinExportResult(null, ex.Message);
            }
        }

        /// <summary>The archive file name for a skin: its name with the characters file systems reject replaced, and the .rts extension.</summary>
        public static string ArchiveName(string skinName) => SanitizeArchiveStem(skinName) + ArchiveExtension;

        /// <summary>The OpenRT package file name for a skin: its name with invalid filename characters replaced, and the .orts extension.</summary>
        public static string OrtsArchiveName(string skinName) => SanitizeArchiveStem(skinName) + OrtsExtension;

        private static string SanitizeArchiveStem(string skinName)
        {
            var invalid = Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|', '\\', '/' }).ToHashSet();
            string name = new string(skinName.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
            return name.Length == 0 ? "skin" : name;
        }

        /// <summary>
        /// Writes an <c>.orts</c> package in <paramref name="exportsDirectory"/> (created), converting <paramref name="folder"/>
        /// when it contains a <c>skin.json</c> (preserving assets and Rhythm Typer fields) or projecting <paramref name="skin"/>
        /// directly otherwise. Never throws: failures are logged with <c>ERR_SKIN_EXPORT_FAILED</c> and returned.
        /// </summary>
        public static SkinExportResult ExportOrts(string? folder, SkinData skin, string exportsDirectory)
        {
            if (skin == null) return new SkinExportResult(null, "skin is null");
            if (!string.IsNullOrWhiteSpace(folder) && File.Exists(Path.Combine(folder, FileName)))
            {
                string path = Path.Combine(exportsDirectory, OrtsArchiveName(skin.Name));
                try
                {
                    Directory.CreateDirectory(exportsDirectory);
                    var converted = OrtsConverter.ConvertRtsToOrts(folder, path);
                    if (converted.Succeeded) return new SkinExportResult(path, null);
                    string error = converted.Errors.Count > 0
                        ? string.Join("; ", converted.Errors.Select(e => e.Message))
                        : "failed to convert skin folder to .orts";
                    Console.WriteLine($"[ERROR] ERR_SKIN_EXPORT_FAILED: {path}: {error}");
                    return new SkinExportResult(null, error);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Console.WriteLine($"[ERROR] ERR_SKIN_EXPORT_FAILED: {path}: {ex.Message}");
                    return new SkinExportResult(null, ex.Message);
                }
            }
            return ExportOrts(skin, exportsDirectory);
        }

        /// <summary>
        /// Writes <paramref name="skin"/> as an <c>.orts</c> package in <paramref name="exportsDirectory"/> (created).
        /// Never throws: failures are logged with <c>ERR_SKIN_EXPORT_FAILED</c> and returned.
        /// </summary>
        public static SkinExportResult ExportOrts(SkinData skin, string exportsDirectory)
        {
            if (skin == null) return new SkinExportResult(null, "skin is null");
            string path = Path.Combine(exportsDirectory, OrtsArchiveName(skin.Name));
            try
            {
                Directory.CreateDirectory(exportsDirectory);
                OrtsPackage.Write(ToOrtsSkin(skin), path);
                return new SkinExportResult(path, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.WriteLine($"[ERROR] ERR_SKIN_EXPORT_FAILED: {path}: {ex.Message}");
                return new SkinExportResult(null, ex.Message);
            }
        }

        /// <summary>Builds an <see cref="OrtsSkin"/> model from an in-memory <see cref="SkinData"/>.</summary>
        public static OrtsSkin ToOrtsSkin(SkinData skin)
        {
            ArgumentNullException.ThrowIfNull(skin);
            var c = skin.Colors;
            var orts = new OrtsSkin
            {
                Name = skin.Name ?? "",
                Author = skin.Author ?? "",
                SkinVersion = skin.Version ?? "",
                Description = skin.Description ?? "",
                Accent = FormatOrtsColor(c.AccentHex, OrtsDefaults.Accent)
            };

            if (c.UsesOrtsKeyLook)
            {
                orts.Keys.Fill = FormatOrtsColor(c.KeyColor ?? c.KeyDefaultHex, OrtsDefaults.KeyFill);
                orts.Keys.PressedFill = FormatOrtsColor(c.KeyPressedColor ?? c.KeyPressedHex, OrtsDefaults.KeyPressedFill);
                orts.Keys.Border = FormatOrtsColor(c.Border ?? c.KeyBorderColor, OrtsDefaults.KeyBorder);
                orts.Labels.Color = FormatOrtsColor(c.Label ?? c.KeyLabelColor, OrtsDefaults.LabelColor);
                orts.Labels.PressedColor = FormatOrtsColor(c.KeyLabelPressedColor ?? c.Label ?? c.KeyLabelColor, OrtsDefaults.LabelPressedColor);
                orts.Labels.Size = Math.Clamp(c.LabelSize, 0.0, 50.0);
                orts.Labels.PressedSize = c.KeyLabelPressedSize is float ps ? Math.Clamp(ps, 0.0, 52.0) : null;
                CopyPerKeyColors(c.KeyColors, orts.Keys.Fills);
                CopyPerKeyColors(c.KeyPressedColors, orts.Keys.PressedFills);
                CopyPerKeyColors(c.KeyBorderColors, orts.Keys.Borders);
                CopyPerKeyColors(c.KeyLabelColors, orts.Labels.Colors);
            }
            else if (skin.IsBuiltIn)
            {
                orts.Keys.Fill = FormatOrtsColor(c.KeyDefaultHex, OrtsDefaults.KeyFill);
                orts.Keys.PressedFill = FormatOrtsColor(c.KeyPressedHex, OrtsDefaults.KeyPressedFill);
                orts.Keys.Border = FormatOrtsColor(c.Border, OrtsDefaults.KeyBorder);
                orts.Labels.Color = FormatOrtsColor(c.Label, OrtsDefaults.LabelColor);
                orts.Labels.PressedColor = FormatOrtsColor(c.KeyLabelPressedColor ?? c.Label, OrtsDefaults.LabelPressedColor);
                orts.Labels.Size = Math.Clamp(NoteColours.LabelSizeOf(skin), 0.0, 50.0);
            }
            else if (c.UsesCustomColours)
            {
                orts.Keys.Fill = FormatOrtsColor(c.KeyColor, "#1F1F33");
                orts.Keys.PressedFill = FormatOrtsColor(c.KeyPressedColor, "#3B82F6");
                orts.Keys.Border = FormatOrtsColor(c.KeyBorderColor, "#47475B");
                orts.Labels.Color = FormatOrtsColor(c.KeyLabelColor, "#E2E8F0");
                orts.Labels.PressedColor = FormatOrtsColor(c.KeyLabelPressedColor, "#FFFFFF");
                orts.Labels.Size = Math.Clamp(c.KeyLabelSize ?? CustomSkinDefaults.LabelSize, 0.0, 50.0);
            }
            else
            {
                orts.Keys.Fill = "#2A2A3E";
                orts.Keys.PressedFill = FormatOrtsColor(c.KeyPressedColor, "#6366F1");
                orts.Keys.Border = FormatOrtsColor(c.Border, "#444444");
                orts.Labels.Color = FormatOrtsColor(c.Label, "#FFFFFF");
                orts.Labels.PressedColor = orts.Labels.Color;
                orts.Labels.Size = Math.Clamp(c.LabelSize > 0f ? c.LabelSize : NoteColours.LegacyLabelSize, 0.0, 50.0);
                orts.Labels.PressedSize = orts.Labels.Size;
                CopyPerKeyColors(c.KeyColors, orts.Keys.Fills);
                CopyPerKeyColors(c.KeyPressedColors, orts.Keys.PressedFills);
                CopyPerKeyColors(c.KeyBorderColors, orts.Keys.Borders);
                CopyPerKeyColors(c.KeyLabelColors, orts.Labels.Colors);
            }

            PopulateOrtsSharedFields(skin, orts);
            return orts;
        }

        private static void PopulateOrtsSharedFields(SkinData skin, OrtsSkin orts)
        {
            var c = skin.Colors;
            orts.Keys.BorderWidth = Math.Clamp(c.KeyBorderThickness, 0.0, 10.0);
            orts.Labels.Shown = c.KeyLabelEnabled;

            orts.Approach.Color = FormatOrtsColor(c.ApproachCircle ?? c.ApproachCircleColor ?? c.NoteDefaultHex, OrtsDefaults.ApproachColor);
            orts.Approach.Thickness = Math.Clamp(c.ApproachCircleThickness, 1.0, 20.0);
            CopyPerKeyColors(c.KeyApproachCircles, orts.Approach.Colors);

            orts.Hold.Color = FormatOptionalOrtsColor(c.HoldNote ?? c.HoldNoteColor ?? c.HoldNoteBorderColor);
            orts.Hold.HeldColor = FormatOptionalOrtsColor(c.HoldNoteActive ?? c.HoldNoteActiveColor);
            orts.Hold.Opacity = Math.Clamp(c.HoldNoteOpacity, 0.0, 1.0);
            CopyPerKeyColors(c.KeyHoldNotes, orts.Hold.Colors);
            CopyPerKeyColors(c.KeyHoldNotesActive, orts.Hold.HeldColors);

            orts.Judgments.Colors.Marvelous = FormatOrtsColor(c.JudgmentMarvelousHex, OrtsDefaults.JudgmentMarvelous);
            orts.Judgments.Colors.Perfect = FormatOrtsColor(c.Judgment300Hex, OrtsDefaults.JudgmentPerfect);
            orts.Judgments.Colors.Great = FormatOrtsColor(c.Judgment200Hex, OrtsDefaults.JudgmentGreat);
            orts.Judgments.Colors.Good = FormatOrtsColor(c.Judgment100Hex, OrtsDefaults.JudgmentGood);
            orts.Judgments.Colors.Bad = FormatOrtsColor(c.Judgment50Hex, OrtsDefaults.JudgmentBad);
            orts.Judgments.Colors.Miss = FormatOrtsColor(c.JudgmentMissHex, OrtsDefaults.JudgmentMiss);

            if (skin.SnapColoringEnabled is bool snapEnabled)
            {
                object? mode = null;
                skin.SnapColors?.TryGetValue("relativeSnapMode", out mode);
                var snap = new OrtsSnapColoring { Enabled = snapEnabled, Mode = RelativeSnapModes.Format(RelativeSnapModes.Parse(mode?.ToString())) };
                if (skin.SnapColors is { } snapMap)
                {
                    if (snapMap.TryGetValue("holdNoteSnapColoringEnabled", out var hrObj) && TryReadBool(hrObj, out bool holdRings))
                        snap.HoldRings = holdRings;
                    foreach (string div in OrtsDefaults.SnapDivisions)
                    {
                        // A color the reader filled in stays out of the file, which leaves each mode its own default.
                        if (skin.SnapColorsUnnamed.Contains(div)) continue;
                        if (snapMap.TryGetValue(div, out var colObj) && FormatOptionalOrtsColor(colObj) is string hex)
                            snap.Colors[div] = hex;
                    }
                }
                orts.NoteColoring.Snap = snap;
            }

            if (c.SimultaneousNotesEnabled != null || c.SimultaneousNoteColor != null)
            {
                orts.NoteColoring.Simultaneous = new OrtsSimultaneousColoring
                {
                    Enabled = c.SimultaneousNotesEnabled,
                    Color = FormatOptionalOrtsColor(c.SimultaneousNoteColor)
                };
            }

            PopulateOrtsTypingAndLayout(skin, orts);
        }

        private static void PopulateOrtsTypingAndLayout(SkinData skin, OrtsSkin orts)
        {
            var c = skin.Colors;
            orts.Typing.TextSize = c.TypingTextSize;
            orts.Typing.Padding = c.TypingPadding;
            orts.Typing.BoxFill = FormatOptionalOrtsColor(c.TypingBackgroundColor);
            orts.Typing.BoxBorder = FormatOptionalOrtsColor(c.TypingBorderColor);
            orts.Typing.TypedColor = FormatOptionalOrtsColor(c.CorrectCharColor);
            orts.Typing.WrongColor = FormatOptionalOrtsColor(c.IncorrectCharColor);
            orts.Typing.CurrentColor = FormatOptionalOrtsColor(c.TypingCurrentCharColor);
            orts.Typing.UntypedColor = FormatOptionalOrtsColor(c.TypingPendingCharColor);
            orts.Typing.CurrentGlow = FormatOptionalOrtsColor(c.TypingGlowColor);
            orts.Typing.TimeBarColor = FormatOptionalOrtsColor(c.TypingTimeBarColor);
            orts.Typing.TimeBarTrack = FormatOptionalOrtsColor(c.TypingTimeBarTrackColor);

            orts.Keyboard.Size = skin.Keyboard.Size;
            orts.Keyboard.Spacing = skin.Keyboard.Spacing;
            orts.Keyboard.RowSpacing = skin.Keyboard.RowSpacing;
            orts.Keyboard.OffsetX = skin.Keyboard.OffsetX;
            orts.Keyboard.OffsetY = skin.Keyboard.OffsetY;
            orts.Keyboard.RowOffsets = new[]
            {
                skin.Keyboard.RowOffsets is { Length: > 0 } ? skin.Keyboard.RowOffsets[0] : OrtsDefaults.KeyboardRowOffsets[0],
                skin.Keyboard.RowOffsets is { Length: > 1 } ? skin.Keyboard.RowOffsets[1] : OrtsDefaults.KeyboardRowOffsets[1],
                skin.Keyboard.RowOffsets is { Length: > 2 } ? skin.Keyboard.RowOffsets[2] : OrtsDefaults.KeyboardRowOffsets[2]
            };
            orts.Keyboard.Split = skin.Keyboard.Split;
            orts.Keyboard.Layout = string.IsNullOrEmpty(skin.Keyboard.Layout) ? OrtsDefaults.KeyboardLayout : skin.Keyboard.Layout;
            orts.Keyboard.UrBarScale = skin.Keyboard.UrBarScale;

            string rawShape = (skin.Visual.ShapeType ?? "").ToLowerInvariant() switch
            {
                "rectangle" => "square",
                "rounded_rect" => "rounded_square",
                var s => s
            };
            orts.Visual.ShapeType = OrtsDefaults.ValidShapeTypes.Contains(rawShape) ? rawShape : OrtsDefaults.VisualShapeType;
            orts.Visual.ParticlesEnabled = skin.Visual.ParticlesEnabled;
            orts.Visual.KeyPressAnimation = skin.Visual.KeyPressAnimation;
            orts.Visual.KeyPressGlowIntensity = skin.Visual.KeyPressGlowIntensity;
            orts.Visual.HitGlowIntensity = skin.Visual.HitGlowIntensity;
        }

        private static void CopyPerKeyColors(IReadOnlyDictionary<string, object> source, Dictionary<byte, string> target)
        {
            // The space bar's " " entry is read last, so it wins over one named "space".
            foreach (var (key, value) in source.OrderBy(entry => entry.Key == " "))
            {
                if (!FormatKeys.TryFromRhythmTyper(key, out byte keyNum)) continue;
                if (FormatOptionalOrtsColor(value) is string hex) target[keyNum] = hex;
            }
        }

        private static string FormatOrtsColor(object? value, string fallback)
        {
            if (value is string s && OrtsPackage.TryNormalizeStrictColor(s, out string strict)) return strict;
            if (value == null) return fallback;
            return FormatColour4(Colour4.FromObject(value, Colour4.FromHex(fallback)));
        }

        private static string? FormatOptionalOrtsColor(object? value)
        {
            if (value == null) return null;
            if (value is string s && OrtsPackage.TryNormalizeStrictColor(s, out string strict)) return strict;
            if (value is not (string or JObject)) return null;
            return FormatColour4(Colour4.FromObject(value, Colour4.White));
        }

        private static string FormatColour4(Colour4 col)
        {
            byte r = (byte)Math.Clamp((int)Math.Round(col.R * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte g = (byte)Math.Clamp((int)Math.Round(col.G * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte b = (byte)Math.Clamp((int)Math.Round(col.B * 255f, MidpointRounding.AwayFromZero), 0, 255);
            byte a = (byte)Math.Clamp((int)Math.Round(col.A * 255f, MidpointRounding.AwayFromZero), 0, 255);
            return a == 255 ? $"#{r:X2}{g:X2}{b:X2}" : $"#{r:X2}{g:X2}{b:X2}{a:X2}";
        }

        private static bool TryReadBool(object? value, out bool result)
        {
            if (value is bool b) { result = b; return true; }
            if (value is JValue jv && jv.Type == JTokenType.Boolean) { result = jv.Value<bool>(); return true; }
            result = false;
            return false;
        }

        private static JObject Resolve(object? value, Colour4 fallback) => CustomSkinDefaults.Rgba(Colour4.FromObject(value, fallback));

        // A color the skin sets, as the object the game stores; an unset value, or one that is not a color (the box then follows the
        // theme), is not written.
        private static void PutResolved(JObject colors, string key, object? value)
        {
            if (value is string or JObject) colors[key] = Resolve(value, Colour4.White);
            else colors.Remove(key);
        }

        private static JToken Number(float value)
        {
            double rounded = Math.Round((double)value, 4);
            return rounded == Math.Floor(rounded) ? new JValue((long)rounded) : new JValue(rounded);
        }

        private static JToken? Token(object? value) => value switch
        {
            null => null,
            JToken token => token.DeepClone(),
            string text => new JValue(text),
            bool flag => new JValue(flag),
            float number => Number(number),
            _ => JToken.FromObject(value)
        };

        private static void Put(JObject target, string key, JToken? value)
        {
            if (value == null) target.Remove(key);
            else target[key] = value;
        }

        // A value that is the game's default is left out of a file that does not have it yet, as the game reads both the same.
        private static void PutDefaulted(JObject target, string key, JToken value, bool isDefault, bool minimal)
        {
            if (minimal && isDefault && !target.ContainsKey(key)) return;
            target[key] = value;
        }

        private static void PutMap(JObject target, string key, IReadOnlyDictionary<string, object> map) =>
            Put(target, key, map.Count == 0 ? null : MapToken(map));

        private static JObject MapToken(IReadOnlyDictionary<string, object> map)
        {
            var result = new JObject();
            foreach (var (name, value) in map)
            {
                if (Token(value) is { } token) result[name] = token;
            }
            return result;
        }
    }
}
