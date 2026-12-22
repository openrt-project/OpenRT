using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenRT.Beatmaps;
using OpenRT.Storage;

namespace OpenRT.Formats
{
    /// <summary>
    /// Bidirectional converter between Rhythm Typer <c>.rtr</c> JSON replays and OpenRT <c>.ortr</c> replay models,
    /// implementing the rules in <c>docs/formats/ortr.md</c>.
    /// </summary>
    public static class OrtrConverter
    {
        private const long AttemptResetThresholdMs = 200;

        private static readonly UTF8Encoding StrictUtf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private static readonly JsonDocumentOptions JsonOptions = new()
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        };

        private static readonly Dictionary<string, string> ModIdToShortName = new(StringComparer.Ordinal)
        {
            ["double-time"] = "DT",
            ["nightcore"] = "NC",
            ["half-time"] = "HT",
            ["daycore"] = "DC",
            ["no-fail"] = "NF",
            ["sudden-death"] = "SD",
            ["perfect"] = "PF",
            ["autoplay"] = "AT"
        };

        private static readonly Dictionary<string, string> ShortNameToModId = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DT"] = "double-time",
            ["NC"] = "nightcore",
            ["HT"] = "half-time",
            ["DC"] = "daycore",
            ["NF"] = "no-fail",
            ["SD"] = "sudden-death",
            ["PF"] = "perfect",
            ["AT"] = "autoplay"
        };

        private readonly record struct RawRtrInput(long TimestampMs, string Type, string Key, string? ActualChar);
        private readonly record struct ExportedRtrInput(long TimestampMs, int OriginalIndex, string Type, string Key, string? ActualChar);

        /// <summary>Maps an OpenRT mod id to its Rhythm Typer short name, if one exists.</summary>
        public static bool TryMapModToRhythmTyper(string? modId, out string shortName)
        {
            if (string.IsNullOrEmpty(modId))
            {
                shortName = "";
                return false;
            }
            return ModIdToShortName.TryGetValue(modId, out shortName!);
        }

        /// <summary>Maps a Rhythm Typer mod short name to its OpenRT mod id, if known.</summary>
        public static bool TryMapModFromRhythmTyper(string? shortName, out string modId)
        {
            if (string.IsNullOrEmpty(shortName))
            {
                modId = "";
                return false;
            }
            return ShortNameToModId.TryGetValue(shortName, out modId!);
        }

        /// <summary>Reads and converts a Rhythm Typer <c>.rtr</c> JSON file into an <see cref="OrtrReplay"/>.</summary>
        public static OrtrReplay ImportRtrFile(string rtrPath, byte[]? chartHash = null, string? gameVersion = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rtrPath);
            string json = File.ReadAllText(rtrPath, StrictUtf8NoBom);
            return ImportRtr(json, chartHash, gameVersion);
        }

        /// <summary>
        /// Converts a Rhythm Typer <c>.rtr</c> JSON string (raw object or wrapped inside <c>replay</c> /
        /// <c>replayData</c>) into an <see cref="OrtrReplay"/> with <c>origin = 1</c> and <c>ruleset = 1</c>.
        /// </summary>
        public static OrtrReplay ImportRtr(string json, byte[]? chartHash = null, string? gameVersion = null)
        {
            ArgumentNullException.ThrowIfNull(json);
            if (chartHash != null && chartHash.Length != ChartIdentity.DigestByteLength)
                throw new ArgumentException($"ERR_ORTR_FIELD_INVALID: chartHash must be {ChartIdentity.DigestByteLength} bytes.", nameof(chartHash));

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json, JsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: malformed .rtr JSON: {ex.Message}", ex);
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("ERR_ORTR_IMPORT_INVALID: .rtr root must be a JSON object.");

                JsonElement root = UnwrapRtrObject(doc.RootElement);
                var mods = ParseImportMods(root);
                ulong ratePermille = DeriveRatePermille(mods);
                var (events, otherInputs, attemptsDropped) = ParseImportInputs(root);

                var importData = new OrtrImport
                {
                    Judgments = ParseImportJudgments(root),
                    Accuracy = ParseImportAccuracy(root),
                    IsFailed = ParseOptionalBool(root, "isFailed"),
                    ClientVersion = ParseOptionalString(root, "clientVersion"),
                    AttemptsDropped = attemptsDropped,
                    OtherInputs = otherInputs,
                    Metadata = ParseImportMetadata(root)
                };

                return new OrtrReplay
                {
                    MajorVersion = OrtrPackage.SupportedMajorVersion,
                    MinorVersion = OrtrPackage.CurrentMinorVersion,
                    Origin = OrtrReplay.OriginRhythmTyper,
                    ChartHash = chartHash?.ToArray(),
                    MapId = NullIfEmpty(ParseOptionalString(root, "mapsetId")),
                    ChartId = NullIfEmpty(ParseOptionalString(root, "difficultyId")),
                    ChartName = NullIfEmpty(ParseOptionalString(root, "difficultyName")),
                    GameVersion = string.IsNullOrWhiteSpace(gameVersion) ? GameVersion.Current : gameVersion,
                    Ruleset = OrtrReplay.RulesetRhythmTyper,
                    RulesVersion = 1,
                    Mods = mods,
                    RatePermille = ratePermille,
                    AudioOffsetMs = 0,
                    VisualOffsetMs = 0,
                    ReleaseOffsetMs = 0,
                    WindowsTicks = null,
                    Events = events,
                    Results = null,
                    Import = importData,
                    StoryboardVisuals = null
                };
            }
        }

        private static JsonElement UnwrapRtrObject(JsonElement root)
        {
            if (root.TryGetProperty("replay", out var replayEl) && replayEl.ValueKind == JsonValueKind.Object)
                return replayEl;
            if (root.TryGetProperty("replayData", out var replayDataEl) && replayDataEl.ValueKind == JsonValueKind.Object)
                return replayDataEl;
            return root;
        }

        private static List<string> ParseImportMods(JsonElement root)
        {
            var mods = new List<string>();
            if (!root.TryGetProperty("mods", out var modsEl) || modsEl.ValueKind == JsonValueKind.Null)
                return mods;
            if (modsEl.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("ERR_ORTR_IMPORT_INVALID: .rtr mods must be a JSON array.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in modsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    continue;
                string? raw = item.GetString();
                if (TryMapModFromRhythmTyper(raw, out string modId) && seen.Add(modId))
                    mods.Add(modId);
            }
            return mods;
        }

        private static ulong DeriveRatePermille(List<string> mods)
        {
            for (int i = 0; i < mods.Count; i++)
            {
                if (mods[i] is "double-time" or "nightcore")
                    return 1500;
            }
            for (int i = 0; i < mods.Count; i++)
            {
                if (mods[i] is "half-time" or "daycore")
                    return 750;
            }
            return 1000;
        }

        private static (List<OrtrEvent> Events, List<OrtrOtherInput> OtherInputs, ulong AttemptsDropped) ParseImportInputs(JsonElement root)
        {
            var events = new List<OrtrEvent>();
            var otherInputs = new List<OrtrOtherInput>();
            if (!root.TryGetProperty("inputs", out var inputsEl) || inputsEl.ValueKind == JsonValueKind.Null)
                return (events, otherInputs, 0);
            if (inputsEl.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("ERR_ORTR_IMPORT_INVALID: .rtr inputs must be a JSON array.");

            var rawInputs = new List<RawRtrInput>(inputsEl.GetArrayLength());
            ulong attemptsDropped = 0;
            int attemptStart = 0;
            long prevTimestamp = 0;

            int index = 0;
            foreach (var inputEl in inputsEl.EnumerateArray())
            {
                if (inputEl.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{index}] must be a JSON object.");

                long ts = ReadRequiredTimestampMs(inputEl, index);
                string type = ParseOptionalString(inputEl, "type") ?? "";
                string key = ParseOptionalString(inputEl, "key") ?? "";
                string? actualChar = ParseOptionalString(inputEl, "actualChar");

                if (index > 0 && (Int128)prevTimestamp - ts > AttemptResetThresholdMs)
                {
                    attemptsDropped++;
                    attemptStart = index;
                }

                prevTimestamp = ts;
                rawInputs.Add(new RawRtrInput(ts, type, key, actualChar));
                index++;
            }

            for (int i = attemptStart; i < rawInputs.Count; i++)
            {
                var raw = rawInputs[i];
                int position = i - attemptStart;
                bool isPress = string.Equals(raw.Type, "keydown", StringComparison.Ordinal);
                bool isRelease = !isPress && string.Equals(raw.Type, "keyup", StringComparison.Ordinal);

                if ((isPress || isRelease) && FormatKeys.TryFromRhythmTyper(raw.Key, out byte keyNumber))
                {
                    Int128 rawTicks = (Int128)raw.TimestampMs * TimeSpan.TicksPerMillisecond;
                    if (rawTicks < -ChartTime.MaxMagnitudeTicks || rawTicks > ChartTime.MaxMagnitudeTicks)
                        throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{i}] timestamp exceeds allowed tick range.");

                    long ticks = (long)rawTicks;
                    if (events.Count > 0 && ticks < events[^1].TimeTicks)
                        ticks = events[^1].TimeTicks;

                    events.Add(new OrtrEvent(ticks, keyNumber, isPress ? OrtrEventKind.Press : OrtrEventKind.Release));
                }
                else
                {
                    otherInputs.Add(new OrtrOtherInput(position, raw.TimestampMs, raw.Type, raw.Key, raw.ActualChar));
                }
            }

            return (events, otherInputs, attemptsDropped);
        }

        private static long ReadRequiredTimestampMs(JsonElement inputEl, int index)
        {
            if (!inputEl.TryGetProperty("timestamp", out var tsEl) || tsEl.ValueKind != JsonValueKind.Number)
                throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{index}].timestamp must be a number.");

            if (tsEl.TryGetInt64(out long whole))
                return whole;

            if (tsEl.TryGetDecimal(out decimal exact))
            {
                decimal rounded = Math.Round(exact, 0, MidpointRounding.AwayFromZero);
                if (rounded < long.MinValue || rounded > long.MaxValue)
                    throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{index}].timestamp exceeds 64-bit integer range.");
                return (long)rounded;
            }

            if (tsEl.TryGetDouble(out double d) && double.IsFinite(d))
                throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{index}].timestamp exceeds 64-bit integer range.");

            throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: inputs[{index}].timestamp is not a finite number.");
        }

        private static ulong[]? ParseImportJudgments(JsonElement root)
        {
            if (!root.TryGetProperty("judgments", out var jEl) || jEl.ValueKind == JsonValueKind.Null)
                return null;

            if (jEl.ValueKind == JsonValueKind.Array)
            {
                if (jEl.GetArrayLength() != 6)
                    throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: judgments array must have 6 entries, found {jEl.GetArrayLength()}.");
                var counts = new ulong[6];
                int idx = 0;
                foreach (var item in jEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Number || !item.TryGetUInt64(out ulong val))
                        throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: judgments[{idx}] must be a non-negative integer.");
                    counts[idx++] = val;
                }
                return counts;
            }

            if (jEl.ValueKind == JsonValueKind.Object)
            {
                return new[]
                {
                    ReadJudgmentCount(jEl, "perfect"),
                    ReadJudgmentCount(jEl, "good"),
                    ReadJudgmentCount(jEl, "ok"),
                    ReadJudgmentCount(jEl, "miss"),
                    ReadJudgmentCount(jEl, "caught"),
                    jEl.TryGetProperty("catchMiss", out _) ? ReadJudgmentCount(jEl, "catchMiss") : ReadJudgmentCount(jEl, "catch_miss")
                };
            }

            throw new InvalidDataException("ERR_ORTR_IMPORT_INVALID: judgments must be a JSON object or 6-element array.");
        }

        private static ulong ReadJudgmentCount(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
                return 0;
            if (el.ValueKind != JsonValueKind.Number || !el.TryGetUInt64(out ulong val))
                throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: judgments.{name} must be a non-negative integer.");
            return val;
        }

        private static string? ParseImportAccuracy(JsonElement root)
        {
            if (!root.TryGetProperty("accuracy", out var accEl) || accEl.ValueKind == JsonValueKind.Null)
                return null;
            if (accEl.ValueKind == JsonValueKind.String)
                return accEl.GetString();
            if (accEl.ValueKind == JsonValueKind.Number)
                return accEl.GetRawText();
            throw new InvalidDataException("ERR_ORTR_IMPORT_INVALID: accuracy must be a number or text.");
        }

        private static bool? ParseOptionalBool(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
                return null;
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: {name} must be a boolean.");
        }

        private static string? ParseOptionalString(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
                return null;
            if (el.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: {name} must be a text string.");
            return el.GetString();
        }

        private static OrtrCborValue? ParseImportMetadata(JsonElement root)
        {
            if (!root.TryGetProperty("metadata", out var metaEl) || metaEl.ValueKind == JsonValueKind.Null)
                return null;
            return ParseJsonToCborValue(metaEl, currentDepth: 2);
        }

        private static OrtrCborValue ParseJsonToCborValue(JsonElement element, int currentDepth)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return OrtrCborValue.Null;
                case JsonValueKind.True:
                    return OrtrCborValue.FromBoolean(true);
                case JsonValueKind.False:
                    return OrtrCborValue.FromBoolean(false);
                case JsonValueKind.Number:
                {
                    string raw = element.GetRawText();
                    bool hasFractionOrExp = raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
                    if (!hasFractionOrExp)
                    {
                        if (element.TryGetInt64(out long i64))
                            return OrtrCborValue.FromInteger(i64);
                        if (element.TryGetUInt64(out ulong u64))
                            return OrtrCborValue.FromUnsignedInteger(u64);
                    }
                    if (element.TryGetDouble(out double d) && double.IsFinite(d))
                        return OrtrCborValue.FromFloat(d);
                    throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: non-finite number '{raw}' in metadata.");
                }
                case JsonValueKind.String:
                {
                    string text = element.GetString() ?? "";
                    if (Encoding.UTF8.GetByteCount(text) > OrtrPackage.MaxTextBytes)
                        throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: metadata string exceeds {OrtrPackage.MaxTextBytes} UTF-8 bytes.");
                    return OrtrCborValue.FromString(text);
                }
                case JsonValueKind.Array:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > OrtrPackage.MaxCborDepth)
                        throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: metadata nesting depth exceeds {OrtrPackage.MaxCborDepth}.");
                    var items = new List<OrtrCborValue>(element.GetArrayLength());
                    foreach (var child in element.EnumerateArray())
                        items.Add(ParseJsonToCborValue(child, nextDepth));
                    return OrtrCborValue.FromArray(items);
                }
                case JsonValueKind.Object:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > OrtrPackage.MaxCborDepth)
                        throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: metadata nesting depth exceeds {OrtrPackage.MaxCborDepth}.");
                    var unique = new Dictionary<string, OrtrCborValue>(StringComparer.Ordinal);
                    var keyOrder = new List<string>();
                    foreach (var prop in element.EnumerateObject())
                    {
                        if (Encoding.UTF8.GetByteCount(prop.Name) > OrtrPackage.MaxTextBytes)
                            throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: metadata key exceeds {OrtrPackage.MaxTextBytes} UTF-8 bytes.");
                        var child = ParseJsonToCborValue(prop.Value, nextDepth);
                        if (!unique.ContainsKey(prop.Name))
                            keyOrder.Add(prop.Name);
                        unique[prop.Name] = child;
                    }
                    var pairs = new List<KeyValuePair<string, OrtrCborValue>>(keyOrder.Count);
                    for (int i = 0; i < keyOrder.Count; i++)
                        pairs.Add(new KeyValuePair<string, OrtrCborValue>(keyOrder[i], unique[keyOrder[i]]));
                    return OrtrCborValue.FromMap(pairs);
                }
                default:
                    throw new InvalidDataException($"ERR_ORTR_IMPORT_INVALID: unsupported JSON value kind {element.ValueKind} in metadata.");
            }
        }

        private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

        /// <summary>
        /// Exports <paramref name="replay"/> to a Rhythm Typer <c>.rtr</c> JSON string. Refuses any replay containing
        /// mods with no Rhythm Typer equivalent (<c>ERR_ORTR_EXPORT_UNMAPPABLE_MODS</c>).
        /// </summary>
        public static string ExportRtr(OrtrReplay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);

            var shortMods = MapModsForExport(replay.Mods);
            if (replay.RatePermille == 0)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: ratePermille must be greater than 0.");

            Int128 rateTen = (Int128)replay.RatePermille * 10;
            Int128 pressOffset = (Int128)replay.AudioOffsetMs * rateTen;
            Int128 releaseOffsetTotal = ((Int128)replay.AudioOffsetMs + replay.ReleaseOffsetMs) * rateTen;
            if (pressOffset < long.MinValue || pressOffset > long.MaxValue ||
                releaseOffsetTotal < long.MinValue || releaseOffsetTotal > long.MaxValue)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: replay offset product overflows signed 64-bit integer.");

            var events = replay.Events ?? new List<OrtrEvent>();
            var exportedEvents = new List<ExportedRtrInput>(events.Count);
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (!FormatKeys.IsValidKey(ev.Key))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {ev.Key} is outside 0..40.");
                if (ev.Kind is not (OrtrEventKind.Press or OrtrEventKind.Release))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].kind {(byte)ev.Kind} must be 0 or 1.");

                Int128 shifted = (Int128)ev.TimeTicks - (ev.Kind == OrtrEventKind.Press ? pressOffset : releaseOffsetTotal);
                long timestampMs = RoundTicksToMsAwayFromZero(shifted);
                string keyStr = FormatKeys.ToRtrKey(ev.Key);
                string typeStr = ev.Kind == OrtrEventKind.Press ? "keydown" : "keyup";
                exportedEvents.Add(new ExportedRtrInput(timestampMs, i, typeStr, keyStr, keyStr));
            }

            exportedEvents.Sort((a, b) =>
            {
                int cmp = a.TimestampMs.CompareTo(b.TimestampMs);
                return cmp != 0 ? cmp : a.OriginalIndex.CompareTo(b.OriginalIndex);
            });

            var finalInputs = BuildExportedInputList(replay, exportedEvents);
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
            {
                WriteExportJson(writer, replay, shortMods, finalInputs);
            }

            return StrictUtf8NoBom.GetString(buffer.ToArray());
        }

        /// <summary>Exports <paramref name="replay"/> atomically to a Rhythm Typer <c>.rtr</c> JSON file.</summary>
        public static void ExportRtrFile(OrtrReplay replay, string outputPath)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

            string json = ExportRtr(replay);
            byte[] utf8 = StrictUtf8NoBom.GetBytes(json);

            string fullPath = Path.GetFullPath(outputPath);
            string? directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temporary = fullPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            try
            {
                using (var fs = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(utf8, 0, utf8.Length);
                    fs.Flush(flushToDisk: true);
                }
                FileReplacement.Move(temporary, fullPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_ORTR_EXPORT_CLEANUP_FAILED: {temporary}: {cleanup.Message}");
                }
                throw;
            }
        }

        private static List<string> MapModsForExport(List<string>? mods)
        {
            var shortMods = new List<string>();
            if (mods is null || mods.Count == 0)
                return shortMods;

            List<string>? unmappable = null;
            for (int i = 0; i < mods.Count; i++)
            {
                string mod = mods[i] ?? "";
                if (TryMapModToRhythmTyper(mod, out string shortName))
                    shortMods.Add(shortName);
                else
                    (unmappable ??= new List<string>()).Add(mod);
            }

            if (unmappable != null)
                throw new InvalidDataException($"ERR_ORTR_EXPORT_UNMAPPABLE_MODS: mods have no Rhythm Typer equivalent: {string.Join(", ", unmappable)}.");

            return shortMods;
        }

        internal static long RoundTicksToMsAwayFromZero(Int128 ticks)
        {
            if (ticks == 0)
                return 0;

            bool negative = ticks < 0;
            Int128 abs = negative ? -ticks : ticks;
            Int128 rounded = (abs + 5_000) / 10_000;
            Int128 signed = negative ? -rounded : rounded;
            if (signed < long.MinValue || signed > long.MaxValue)
                throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: exported timestamp overflows 64-bit integer milliseconds.");
            return (long)signed;
        }

        private static List<ExportedRtrInput> BuildExportedInputList(OrtrReplay replay, List<ExportedRtrInput> exportedEvents)
        {
            if (replay.Origin != OrtrReplay.OriginRhythmTyper || replay.Import?.OtherInputs is not { Count: > 0 } others)
                return exportedEvents;

            var sortedOthers = others.OrderBy(o => o.Position).ToList();
            var merged = new List<ExportedRtrInput>(exportedEvents.Count + sortedOthers.Count);
            int eventIndex = 0;
            int otherIndex = 0;

            while (eventIndex < exportedEvents.Count || otherIndex < sortedOthers.Count)
            {
                if (otherIndex < sortedOthers.Count &&
                    (sortedOthers[otherIndex].Position <= merged.Count || eventIndex >= exportedEvents.Count))
                {
                    var o = sortedOthers[otherIndex++];
                    merged.Add(new ExportedRtrInput(o.TimestampMs, -1, o.Type, o.Key, o.ActualChar));
                }
                else
                {
                    merged.Add(exportedEvents[eventIndex++]);
                }
            }

            return merged;
        }

        private static void WriteExportJson(
            Utf8JsonWriter w,
            OrtrReplay replay,
            List<string> shortMods,
            List<ExportedRtrInput> inputs)
        {
            w.WriteStartObject();
            if (!string.IsNullOrEmpty(replay.MapId))
                w.WriteString("mapsetId", replay.MapId);
            if (!string.IsNullOrEmpty(replay.ChartId))
                w.WriteString("difficultyId", replay.ChartId);
            if (!string.IsNullOrEmpty(replay.ChartName))
                w.WriteString("difficultyName", replay.ChartName);

            w.WriteStartArray("mods");
            for (int i = 0; i < shortMods.Count; i++)
                w.WriteStringValue(shortMods[i]);
            w.WriteEndArray();

            w.WriteStartArray("inputs");
            for (int i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                w.WriteStartObject();
                w.WriteNumber("timestamp", input.TimestampMs);
                w.WriteString("type", input.Type);
                w.WriteString("key", input.Key);
                if (input.ActualChar != null)
                    w.WriteString("actualChar", input.ActualChar);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            if (replay.Origin == OrtrReplay.OriginRhythmTyper && replay.Import != null)
            {
                var imp = replay.Import;
                if (imp.Judgments is { Length: 6 } j)
                {
                    w.WriteStartObject("judgments");
                    w.WriteNumber("perfect", j[0]);
                    w.WriteNumber("good", j[1]);
                    w.WriteNumber("ok", j[2]);
                    w.WriteNumber("miss", j[3]);
                    w.WriteNumber("caught", j[4]);
                    w.WriteNumber("catchMiss", j[5]);
                    w.WriteEndObject();
                }

                if (imp.Accuracy != null)
                {
                    if (IsValidJsonNumber(imp.Accuracy))
                    {
                        w.WritePropertyName("accuracy");
                        w.WriteRawValue(imp.Accuracy, skipInputValidation: false);
                    }
                    else
                    {
                        w.WriteString("accuracy", imp.Accuracy);
                    }
                }

                if (imp.IsFailed.HasValue)
                    w.WriteBoolean("isFailed", imp.IsFailed.Value);
                if (imp.ClientVersion != null)
                    w.WriteString("clientVersion", imp.ClientVersion);
                if (imp.Metadata != null)
                {
                    w.WritePropertyName("metadata");
                    WriteCborValueJson(w, imp.Metadata);
                }
            }

            w.WriteEndObject();
        }

        private static void WriteCborValueJson(Utf8JsonWriter w, OrtrCborValue value)
        {
            switch (value.Kind)
            {
                case OrtrCborValueKind.Null: w.WriteNullValue(); break;
                case OrtrCborValueKind.Boolean: w.WriteBooleanValue(value.BooleanValue); break;
                case OrtrCborValueKind.Integer: w.WriteNumberValue(value.IntegerValue); break;
                case OrtrCborValueKind.UnsignedInteger: w.WriteNumberValue(value.UnsignedIntegerValue); break;
                case OrtrCborValueKind.Float: w.WriteNumberValue(value.FloatValue); break;
                case OrtrCborValueKind.String: w.WriteStringValue(value.StringValue ?? ""); break;
                case OrtrCborValueKind.Bytes: w.WriteBase64StringValue(value.BytesValue ?? Array.Empty<byte>()); break;
                case OrtrCborValueKind.RawCbor: w.WriteBase64StringValue(value.RawCborBytes ?? Array.Empty<byte>()); break;
                case OrtrCborValueKind.Array:
                    w.WriteStartArray();
                    if (value.ArrayItems != null)
                        for (int i = 0; i < value.ArrayItems.Count; i++) WriteCborValueJson(w, value.ArrayItems[i]);
                    w.WriteEndArray();
                    break;
                case OrtrCborValueKind.Map:
                    w.WriteStartObject();
                    if (value.MapEntries != null)
                    {
                        for (int i = 0; i < value.MapEntries.Count; i++)
                        {
                            w.WritePropertyName(value.MapEntries[i].Key);
                            WriteCborValueJson(w, value.MapEntries[i].Value);
                        }
                    }
                    w.WriteEndObject();
                    break;
            }
        }

        private static bool IsValidJsonNumber(string text)
        {
            if (string.IsNullOrEmpty(text) || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
                return false;
            try
            {
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.ValueKind == JsonValueKind.Number;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
