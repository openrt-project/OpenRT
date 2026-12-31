using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using OpenRT.Library;
using OpenRT.Beatmaps;
using OpenRT.Rating.Official;
using OpenRT.Storage;

namespace OpenRT.Formats
{
    /// <summary>
    /// Bidirectional converter between Rhythm Typer <c>.rtm</c> zip archives and OpenRT <c>.ortm</c> packages.
    /// Reads <c>.rtm</c> JSON via raw <see cref="JsonDocument"/> so every field defined in <c>docs/formats/ortm.md</c>
    /// (including <c>videoStartTime</c>, raw hitsound trees, chord order, and exact timing-point seconds) is preserved.
    /// </summary>
    public static class OrtmConverter
    {
        private static readonly string[] AudioExtensions = { ".mp3", ".ogg", ".wav" };
        private static readonly string[] ImageExtensions = { ".jpg", ".png", ".jpeg", ".webp" };
        private static readonly JsonDocumentOptions JsonOptions = new()
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        };

        /// <summary>Converts a Rhythm Typer <c>.rtm</c> archive into an OpenRT <c>.ortm</c> package at <paramref name="outputOrtmPath"/>.</summary>
        public static OrtmConvertResult ConvertRtmToOrtm(string rtmArchivePath, string outputOrtmPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rtmArchivePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputOrtmPath);

            var warnings = new List<OrtmDiagnostic>();
            var errors = new List<OrtmDiagnostic>();
            bool transient = false;

            return WithOpenedRtm(rtmArchivePath, long.MaxValue, errors, ref transient, (metaRoot, files) =>
                    ParseOpenedRtm(metaRoot, files, warnings, errors) is { } parsed
                        ? WriteConvertedOrtm(outputOrtmPath, parsed, warnings, errors)
                        : null)
                ?? new OrtmConvertResult(null, warnings, errors) { IsTransientFailure = transient };
        }

        /// <summary>
        /// The identity each chart of a Rhythm Typer <c>.rtm</c> archive gets when it is converted, without writing a package
        /// or reading the song and its pictures, so a damaged one of those is not noticed here. A map that cannot be converted
        /// has no charts and its reasons are in <see cref="RtmIdentities.Errors"/>; a chart that cannot be is in
        /// <see cref="RtmIdentities.Refused"/>.
        /// </summary>
        /// <param name="rtmArchivePath">The <c>.rtm</c> archive.</param>
        /// <param name="maxJsonBytes">
        /// The most bytes the archive may state for what a reader of the map takes as JSON; a map that states more is refused
        /// before its charts are read.
        /// </param>
        internal static RtmIdentities ReadRtmIdentities(string rtmArchivePath, long maxJsonBytes)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rtmArchivePath);

            var errors = new List<OrtmDiagnostic>();
            var none = Array.Empty<(string, string)>();
            var noneRefused = Array.Empty<(string, OrtmDiagnostic)>();
            bool transient = false;

            return WithOpenedRtm(rtmArchivePath, maxJsonBytes, errors, ref transient, (metaRoot, files) =>
                {
                    if (StatedJsonBytes(metaRoot, files) is var stated && stated > maxJsonBytes)
                    {
                        errors.Add(TooMuchJson(stated, maxJsonBytes));
                        return null;
                    }
                    if (ParseOpenedRtm(metaRoot, files, new List<OrtmDiagnostic>(), errors) is not { } parsed) return null;
                    try
                    {
                        // Encoding the map sets each chart's identity and refuses what writing the package would refuse.
                        OrtmPackage.EncodeMapCbor(parsed.Map);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
                    {
                        errors.Add(new OrtmDiagnostic(ExtractOrtmCode(ex.Message, "ERR_ORTM_PACKAGE_INVALID"), ex.Message));
                        return null;
                    }
                    var charts = parsed.Map.Charts.Select((chart, i) => (parsed.ChartEntries[i], chart.ChartHash!)).ToList();
                    return new RtmIdentities(charts, parsed.Refused, errors);
                })
                ?? new RtmIdentities(none, noneRefused, errors);
        }

        /// <summary>Charts by the archive entry they were read from, in the order the package would list them.</summary>
        internal sealed record RtmIdentities(
            IReadOnlyList<(string Entry, string ChartHash)> Charts,
            IReadOnlyList<(string Entry, OrtmDiagnostic Reason)> Refused,
            IReadOnlyList<OrtmDiagnostic> Errors);

        /// <summary>
        /// A read <c>.rtm</c> archive; <see cref="Assets"/> can be read only while the archive is open.
        /// <see cref="HitSounds"/> names those of them that are hit sounds.
        /// </summary>
        private sealed record ParsedRtm(
            OrtmMap Map,
            Dictionary<string, SongFile> Assets,
            HashSet<string> HitSounds,
            List<string> ChartEntries,
            List<(string Entry, OrtmDiagnostic Reason)> Refused);

        private static OrtmDiagnostic TooMuchJson(long stated, long limit) =>
            new("ERR_ORTM_LIMIT_EXCEEDED", $"The map's JSON files are {stated} bytes, over the limit of {limit}.");

        // The stated size of every entry a reader of the archive can take as JSON: the *.json entries and whatever meta.json
        // lists as a difficulty. Every value of a name that stands twice is counted, which can only state too much.
        private static long StatedJsonBytes(JsonElement? metaRoot, ISongFiles files)
        {
            var names = files.Names.Where(n => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.Ordinal);
            var listed = MembersNamed(metaRoot, "difficulties")
                .Where(list => list.ValueKind == JsonValueKind.Array)
                .SelectMany(list => list.EnumerateArray())
                .SelectMany(item => MembersNamed(item, "filename"));
            foreach (var name in listed)
            {
                if (FindEntry(files, name.ToString()) is { } entry) names.Add(entry.Name);
            }
            return names.Sum(n => files.Find(n)!.Length);
        }

        private static IEnumerable<JsonElement> MembersNamed(JsonElement? parent, string name) =>
            parent is { ValueKind: JsonValueKind.Object } obj
                ? obj.EnumerateObject().Where(p => p.NameEquals(name)).Select(p => p.Value)
                : Enumerable.Empty<JsonElement>();

        // Opens the archive and its meta.json, and hands both to read while they are open. Null when the archive or its
        // metadata cannot be read or meta.json states more than maxJsonBytes (errors says why), or when read gives nothing.
        private static T? WithOpenedRtm<T>(
            string rtmArchivePath,
            long maxJsonBytes,
            List<OrtmDiagnostic> errors,
            ref bool isTransient,
            Func<JsonElement?, ISongFiles, T?> read)
            where T : class
        {
            ISongFiles files;
            try
            {
                files = SongFiles.OpenArchive(rtmArchivePath);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
            {
                errors.Add(new OrtmDiagnostic("ERR_ORTM_PACKAGE_INVALID", $"Failed to open .rtm archive: {ex.Message}"));
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                isTransient = true;
                errors.Add(new OrtmDiagnostic("ERR_ORTM_IO_FAILED", $"Failed to open .rtm archive: {ex.Message}"));
                return null;
            }

            try
            {
                using (files)
                {
                    JsonDocument? metaDoc = null;
                    if (FindEntry(files, "meta.json") is { } metaEntry)
                    {
                        if (metaEntry.Length > maxJsonBytes)
                        {
                            errors.Add(TooMuchJson(metaEntry.Length, maxJsonBytes));
                            return null;
                        }
                        if (!TryParseZipJson(metaEntry, out metaDoc, out string? parseError) || metaDoc == null)
                        {
                            errors.Add(new OrtmDiagnostic("ERR_ORTM_FIELD_INVALID", $"Failed to parse meta.json: {parseError}"));
                            return null;
                        }
                        if (metaDoc.RootElement.ValueKind != JsonValueKind.Object)
                        {
                            metaDoc.Dispose();
                            errors.Add(new OrtmDiagnostic("ERR_ORTM_FIELD_INVALID", "meta.json root must be a JSON object."));
                            return null;
                        }
                    }

                    using (metaDoc)
                    {
                        return read(metaDoc?.RootElement, files);
                    }
                }
            }
            catch (Exception ex) when ((ex is IOException && ex is not EndOfStreamException) || ex is UnauthorizedAccessException)
            {
                isTransient = true;
                errors.Add(new OrtmDiagnostic("ERR_ORTM_IO_FAILED", $"Failed to read .rtm archive: {ex.Message}"));
                return null;
            }
        }

        private static ParsedRtm? ParseOpenedRtm(
            JsonElement? metaRoot,
            ISongFiles files,
            List<OrtmDiagnostic> warnings,
            List<OrtmDiagnostic> errors)
        {
            string title = NonEmptyOrDefault(GetString(metaRoot, "songName"), "Unknown Title");
            string artist = NonEmptyOrDefault(GetString(metaRoot, "artistName"), "Unknown Artist");
            string mapper = NonEmptyOrDefault(GetString(metaRoot, "mapper"), "Unknown Mapper");

            string requestedAudio = NonEmptyOrDefault(GetString(metaRoot, "audioFile"), "audio.mp3");
            var audioEntry = FindEntry(files, requestedAudio)
                ?? FirstEntry(files, AudioExtensions);
            if (audioEntry == null)
            {
                errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_AUDIO_MISSING", "No audio entry found in .rtm archive."));
                return null;
            }

            var assetsToCopy = new Dictionary<string, SongFile>(StringComparer.Ordinal);
            string audioName = RegisterAsset(assetsToCopy, audioEntry);

            var backgrounds = ResolveBackgrounds(metaRoot, files, assetsToCopy);
            string? videoName = ResolveVideo(metaRoot, files, assetsToCopy, warnings);

            long? videoStartTicks = null;
            if (!string.IsNullOrEmpty(videoName) && TryGetProperty(metaRoot, "videoStartTime", out var videoStartEl) && videoStartEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadMsTicks(videoStartEl, out long vsTicks))
                {
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", "meta.json videoStartTime is not a finite number."));
                    return null;
                }
                videoStartTicks = vsTicks;
            }

            long? previewTimeTicks = null;
            if (TryGetProperty(metaRoot, "previewTime", out var previewEl) && previewEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadMsTicks(previewEl, out long ptTicks))
                {
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", "meta.json previewTime is not a finite number."));
                    return null;
                }
                if (ptTicks > 0) previewTimeTicks = ptTicks;
            }

            var timingPoints = ParseMetaTimingPoints(metaRoot, warnings, errors);
            if (errors.Count > 0)
                return null;

            var map = new OrtmMap
            {
                Title = title,
                Artist = artist,
                Mapper = mapper,
                Description = NullIfEmpty(GetString(metaRoot, "description")),
                Tags = ParseTags(metaRoot),
                Language = NullIfEmpty(GetString(metaRoot, "language")),
                Explicit = GetBool(metaRoot, "explicit"),
                OnlineId = NullIfEmpty(GetString(metaRoot, "mapsetId")),
                Audio = audioName,
                Backgrounds = backgrounds,
                Video = videoName,
                VideoStartTicks = videoStartTicks,
                PreviewTimeTicks = previewTimeTicks,
                TimingPoints = timingPoints
            };

            var diffEntries = ResolveDifficultyEntries(metaRoot, files);
            var chartFailures = new List<OrtmDiagnostic>();
            var chartEntries = new List<string>();
            var refused = new List<(string Entry, OrtmDiagnostic Reason)>();
            foreach (var diffEntry in diffEntries)
            {
                if (map.Charts.Count >= OrtmPackage.MaxCharts)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Chart limit {OrtmPackage.MaxCharts} exceeded.", diffEntry.Name));
                    // One reason stands for this chart and all after it.
                    refused.Add((diffEntry.Name, chartFailures[^1]));
                    break;
                }
                if (TryImportDifficulty(diffEntry, files, assetsToCopy, warnings, chartFailures, out var chart)
                    && TryImportOwnSong(diffEntry, files, assetsToCopy, metaRoot, map, audioEntry, warnings, chartFailures, chart!))
                {
                    map.Charts.Add(chart!);
                    chartEntries.Add(diffEntry.Name);
                }
                else
                {
                    refused.Add((diffEntry.Name, chartFailures[^1]));
                }
            }

            if (map.Charts.Count == 0)
            {
                if (chartFailures.Count == 0)
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", "No difficulty files found in .rtm archive."));
                else
                    errors.AddRange(chartFailures);
                return null;
            }
            warnings.AddRange(chartFailures);

            // As in Rhythm Typer, a map's hit sound files count only when its meta.json says it brings them. They come after the
            // song, the pictures and the video, which keep their names: a file that is both is read as one of those.
            var hitSounds = GetBool(metaRoot, "hasCustomHitsounds")
                ? AddHitSounds(files, assetsToCopy, warnings)
                : new HashSet<string>();
            return new ParsedRtm(map, assetsToCopy, hitSounds, chartEntries, refused);
        }

        // The files go in under their plain names in one folder, whatever folders the .rtm keeps them in. Gives the names of
        // those added: the song, a video or a picture can be kept in that folder too, and is no hit sound.
        private static HashSet<string> AddHitSounds(ISongFiles files, Dictionary<string, SongFile> assetsToCopy, List<OrtmDiagnostic> warnings)
        {
            var sounds = HitSoundFiles.FindInMap(files, out int leftOut);
            var added = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sound in sounds)
            {
                string name = HitSoundFiles.Folder + sound.Name + sound.Extension;
                if (assetsToCopy.TryAdd(name, sound.File)) added.Add(name);
            }
            if (leftOut > 0)
            {
                warnings.Add(new OrtmDiagnostic(
                    "ERR_ORTM_IMPORT_HITSOUNDS_LEFT_OUT", $"{leftOut} hit sound files are too large or too many and are left out."));
            }
            return added;
        }

        // A map converts, and exports, without a hit sound that cannot be read: the game plays without that one too.
        private static byte[]? ReadHitSound(string entryName, SongFile file, List<OrtmDiagnostic> warnings)
        {
            try
            {
                return file.ReadAll(HitSoundFiles.MaxFileBytes);
            }
            catch (InvalidDataException) when (file.Length < HitSoundFiles.SilentBelowBytes)
            {
                // Still silence without its content. Left out, its notes would play the game's own sound.
                return Array.Empty<byte>();
            }
            catch (InvalidDataException ex)
            {
                warnings.Add(new OrtmDiagnostic("ERR_ORTM_HITSOUND_DAMAGED", $"{entryName} is damaged and left out: {ex.Message}"));
                return null;
            }
        }

        private static OrtmConvertResult WriteConvertedOrtm(
            string outputOrtmPath,
            ParsedRtm parsed,
            List<OrtmDiagnostic> warnings,
            List<OrtmDiagnostic> errors)
        {
            try
            {
                using var package = PackageArchive.Create();
                foreach (var (entryName, zipEntry) in parsed.Assets)
                {
                    if (parsed.HitSounds.Contains(entryName))
                    {
                        // Hit sounds are short and mostly uncompressed WAV files, which deflate well.
                        if (ReadHitSound(entryName, zipEntry, warnings) is { } sound) package.SetEntry(entryName, sound);
                        continue;
                    }
                    using var stream = zipEntry.OpenRead(PackageArchive.MaxUnpackedBytes);
                    // Compressed audio/image formats gain little from re-deflating; keep Store for media or Optimal otherwise.
                    var level = HasAnyExtension(entryName, AudioExtensions) || HasAnyExtension(entryName, ImageExtensions)
                        ? CompressionLevel.NoCompression
                        : CompressionLevel.Optimal;
                    package.SetEntry(entryName, stream, level);
                }
                OrtmPackage.Write(outputOrtmPath, parsed.Map, package);
                return new OrtmConvertResult(parsed.Map, warnings, errors);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or ArgumentException)
            {
                errors.Add(new OrtmDiagnostic(ExtractOrtmCode(ex.Message, "ERR_ORTM_PACKAGE_INVALID"), ex.Message));
                return new OrtmConvertResult(null, warnings, errors);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(new OrtmDiagnostic("ERR_ORTM_IO_FAILED", ex.Message));
                return new OrtmConvertResult(null, warnings, errors) { IsTransientFailure = true };
            }
        }

        private static List<string> ResolveBackgrounds(
            JsonElement? metaRoot,
            ISongFiles files,
            Dictionary<string, SongFile> assetsToCopy)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (TryGetProperty(metaRoot, "backgroundFiles", out var bgEl) && bgEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in bgEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var entry = FindEntry(files, item.GetString());
                    if (entry != null)
                    {
                        string name = RegisterAsset(assetsToCopy, entry);
                        if (seen.Add(name)) result.Add(name);
                    }
                }
            }
            if (result.Count == 0)
            {
                var fallback = FirstEntry(files, ImageExtensions);
                if (fallback != null)
                    result.Add(RegisterAsset(assetsToCopy, fallback));
            }
            return result;
        }

        private static string? ResolveVideo(
            JsonElement? metaRoot,
            ISongFiles files,
            Dictionary<string, SongFile> assetsToCopy,
            List<OrtmDiagnostic> warnings)
        {
            string? rawVideo = NullIfEmpty(GetString(metaRoot, "videoFile"));
            if (rawVideo == null) return null;
            var entry = FindEntry(files, rawVideo);
            if (entry != null)
                return RegisterAsset(assetsToCopy, entry);

            string safe = NormalizeEntryName(rawVideo);
            warnings.Add(new OrtmDiagnostic("ERR_ORTM_ASSET_MISSING", $"Video file '{rawVideo}' named in meta.json was not found in .rtm archive."));
            return safe.Length > 0 ? safe : null;
        }

        private static List<SongFile> ResolveDifficultyEntries(
            JsonElement? metaRoot,
            ISongFiles files)
        {
            var listed = new List<SongFile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (TryGetProperty(metaRoot, "difficulties", out var diffsEl) && diffsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in diffsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    string? filename = GetString(item, "filename");
                    var entry = FindEntry(files, filename);
                    if (entry != null && seen.Add(entry.Name))
                        listed.Add(entry);
                }
            }
            if (listed.Count > 0) return listed;

            return files.Names
                .Where(n => n.EndsWith(".rtm.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => files.Find(n)!)
                .ToList();
        }

        private static List<OrtmTimingPoint> ParseMetaTimingPoints(
            JsonElement? metaRoot,
            List<OrtmDiagnostic> warnings,
            List<OrtmDiagnostic> errors)
        {
            if (TryGetProperty(metaRoot, "timingPoints", out var tpArray) && tpArray.ValueKind == JsonValueKind.Array && tpArray.GetArrayLength() > 0)
            {
                int count = tpArray.GetArrayLength();
                if (count > OrtmPackage.MaxTimingPoints)
                {
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Timing point count {count} exceeds limit {OrtmPackage.MaxTimingPoints}."));
                    return new List<OrtmTimingPoint>();
                }

                var points = new List<OrtmTimingPoint>(count);
                int idx = 0;
                foreach (var el in tpArray.EnumerateArray())
                {
                    if (el.ValueKind != JsonValueKind.Object)
                    {
                        errors.Add(new OrtmDiagnostic("ERR_ORTM_FIELD_INVALID", $"meta.json timingPoints[{idx}] must be a JSON object."));
                        return new List<OrtmTimingPoint>();
                    }

                    double bpm = 120.0;
                    if (TryGetProperty(el, "bpm", out var bpmEl) && bpmEl.ValueKind != JsonValueKind.Null)
                    {
                        if (!TryReadFiniteDouble(bpmEl, out bpm))
                        {
                            errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"meta.json timingPoints[{idx}].bpm is not a finite number."));
                            return new List<OrtmTimingPoint>();
                        }
                        if (bpm < 0.0)
                        {
                            errors.Add(new OrtmDiagnostic("ERR_ORTM_FIELD_INVALID", $"meta.json timingPoints[{idx}].bpm must be 0 or more."));
                            return new List<OrtmTimingPoint>();
                        }
                    }

                    bool hasOffset = TryGetProperty(el, "offset", out var offsetEl) && offsetEl.ValueKind != JsonValueKind.Null;
                    long offsetTicks = 0;
                    if (hasOffset && !TryReadMsTicks(offsetEl, out offsetTicks))
                    {
                        errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"meta.json timingPoints[{idx}].offset is not a finite number."));
                        return new List<OrtmTimingPoint>();
                    }

                    bool hasTime = TryGetProperty(el, "time", out var timeEl) && timeEl.ValueKind != JsonValueKind.Null;
                    double timeSeconds = 0.0;
                    if (hasTime && !TryReadFiniteDouble(timeEl, out timeSeconds))
                    {
                        errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"meta.json timingPoints[{idx}].time is not a finite number."));
                        return new List<OrtmTimingPoint>();
                    }

                    var (num, den) = ParseTimeSignature(el, idx, warnings);
                    points.Add(new OrtmTimingPoint
                    {
                        TimeTicks = hasOffset ? offsetTicks : (hasTime ? SecondsToTicks(timeSeconds) : 0L),
                        Bpm = bpm,
                        MeterNumerator = num,
                        MeterDenominator = den,
                        ExactSeconds = hasTime ? timeSeconds : null,
                        SecondsOnly = !hasOffset
                    });
                    idx++;
                }

                // Stable sort preserves meta.json order for points sharing a start tick.
                return points.OrderBy(p => p.TimeTicks).ToList();
            }

            long fallbackOffset = 0;
            if (TryGetProperty(metaRoot, "offset", out var metaOffsetEl) && metaOffsetEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadMsTicks(metaOffsetEl, out fallbackOffset))
                {
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", "meta.json offset is not a finite number."));
                    return new List<OrtmTimingPoint>();
                }
            }
            double fallbackBpm = 120.0;
            if (TryGetProperty(metaRoot, "bpm", out var metaBpmEl) && metaBpmEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadFiniteDouble(metaBpmEl, out double parsedBpm))
                {
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", "meta.json bpm is not a finite number."));
                    return new List<OrtmTimingPoint>();
                }
                fallbackBpm = parsedBpm > 0.0 ? parsedBpm : 120.0;
            }
            return new List<OrtmTimingPoint>
            {
                new() { TimeTicks = fallbackOffset, Bpm = fallbackBpm, MeterNumerator = 4, MeterDenominator = 4 }
            };
        }

        private static (int Num, int Den) ParseTimeSignature(JsonElement tpEl, int index, List<OrtmDiagnostic> warnings)
        {
            if (TryGetProperty(tpEl, "timeSignature", out var tsEl) &&
                tsEl.ValueKind == JsonValueKind.Array &&
                tsEl.GetArrayLength() == 2)
            {
                if (TryReadPositiveWholeInt(tsEl[0], out int num) && TryReadPositiveWholeInt(tsEl[1], out int den))
                    return (num, den);
            }

            warnings.Add(new OrtmDiagnostic(
                "ERR_ORTM_IMPORT_TIME_SIGNATURE_INVALID",
                $"meta.json timingPoints[{index}] has missing or invalid timeSignature; defaulted to [4, 4]."));
            return (4, 4);
        }

        // A difficulty that names another music file than the map's has its own song, with that song's timing points,
        // preview point and video. A named file that is not in the archive leaves the difficulty with the map's song and
        // timing, matching RtmParser.
        private static bool TryImportOwnSong(
            SongFile diffEntry,
            ISongFiles files,
            Dictionary<string, SongFile> assetsToCopy,
            JsonElement? metaRoot,
            OrtmMap map,
            SongFile mapAudio,
            List<OrtmDiagnostic> warnings,
            List<OrtmDiagnostic> chartFailures,
            OrtmChart chart)
        {
            // The entry has been parsed once already, so it parses.
            if (!TryParseZipJson(diffEntry, out JsonDocument? doc, out _) || doc == null) return true;
            using (doc)
            {
                var root = doc.RootElement;
                string? raw = NullIfEmpty(GetString(root, "audioFile"));
                if (raw == null || raw == GetString(metaRoot, "audioFile")) return true;
                var entry = FindEntry(files, raw);
                if (entry == null || entry.Name == mapAudio.Name) return true;

                var errors = new List<OrtmDiagnostic>();
                var timing = ParseMetaTimingPoints(root, warnings, errors);
                if (errors.Count > 0)
                {
                    chartFailures.Add(errors[0] with { ChartName = chart.Name });
                    return false;
                }

                var song = new DifficultySong { AudioName = RegisterAsset(assetsToCopy, entry) };
                if (TryGetProperty(root, "previewTime", out var previewEl) && TryReadMsTicks(previewEl, out long previewTicks) && previewTicks > 0)
                    song.PreviewTime = TimeSpan.FromTicks(previewTicks);
                // A video of its own only: the map's is timed to the map's song.
                string? video = NullIfEmpty(GetString(root, "videoFile"));
                if (video != null && video != GetString(metaRoot, "videoFile") && FindEntry(files, video) is { } videoEntry)
                {
                    song.VideoName = RegisterAsset(assetsToCopy, videoEntry);
                    if (TryGetProperty(root, "videoStartTime", out var startEl) && TryReadMsTicks(startEl, out long startTicks))
                        song.VideoStartTime = TimeSpan.FromTicks(startTicks);
                }
                chart.Song = song;
                if (!ChartImportUtilities.TimingPointsEqual(map.TimingPoints, timing))
                    chart.TimingPoints = timing;
                return true;
            }
        }

        private static bool TryImportDifficulty(
            SongFile diffEntry,
            ISongFiles files,
            Dictionary<string, SongFile> assetsToCopy,
            List<OrtmDiagnostic> warnings,
            List<OrtmDiagnostic> chartFailures,
            out OrtmChart? chart)
        {
            chart = null;
            if (!TryParseZipJson(diffEntry, out JsonDocument? doc, out string sourceFileSha256, out string? parseError) || doc == null)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", $"Failed to parse difficulty JSON: {parseError}", diffEntry.Name));
                return false;
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", "Difficulty JSON root must be an object.", diffEntry.Name));
                    return false;
                }

                string name = NonEmptyOrDefault(GetString(root, "name"), "Normal");
                if (Encoding.UTF8.GetByteCount(name) > OrtmPackage.MaxTextBytes)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Chart name exceeds {OrtmPackage.MaxTextBytes} UTF-8 bytes.", diffEntry.Name));
                    return false;
                }

                double od = 5.0;
                if (TryGetProperty(root, "overallDifficulty", out var odEl) && odEl.ValueKind != JsonValueKind.Null)
                {
                    if (!TryReadFiniteDouble(odEl, out od))
                    {
                        chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", "overallDifficulty is not a finite number.", name));
                        return false;
                    }
                }

                string? onlineId = NullIfEmpty(GetString(root, "diffId"));
                if (onlineId != null && Encoding.UTF8.GetByteCount(onlineId) > OrtmPackage.MaxTextBytes)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Chart diffId exceeds {OrtmPackage.MaxTextBytes} UTF-8 bytes.", name));
                    return false;
                }

                var chartWarnings = new List<OrtmDiagnostic>();
                if (!TryImportNotes(root, name, chartWarnings, chartFailures, out var notes, out var hitsounds))
                    return false;
                if (!TryImportTypingSections(root, name, chartFailures, out var typingSections))
                    return false;

                // Only now, so the picture of a chart that is left out is left out too.
                string? chartBg = null;
                string? rawBg = NullIfEmpty(GetString(root, "bgFile"));
                if (rawBg != null && FindEntry(files, rawBg) is { } bgEntry)
                    chartBg = RegisterAsset(assetsToCopy, bgEntry);

                warnings.AddRange(chartWarnings);
                chart = new OrtmChart
                {
                    Name = name,
                    OnlineId = onlineId,
                    Background = chartBg,
                    OverallDifficulty = od,
                    Notes = notes,
                    TypingSections = typingSections,
                    Hitsounds = hitsounds,
                    SourceFileSha256 = sourceFileSha256,
                    ReadingVersion = ChartReading.Version,
                    SourceChart = ""
                };
                return true;
            }
        }

        private static bool TryImportNotes(
            JsonElement root,
            string chartName,
            List<OrtmDiagnostic> chartWarnings,
            List<OrtmDiagnostic> chartFailures,
            out List<OrtmNote> notes,
            out List<OrtmHitsoundEntry>? hitsounds)
        {
            notes = new List<OrtmNote>();
            hitsounds = null;

            if (!TryGetProperty(root, "notes", out var notesEl) || notesEl.ValueKind == JsonValueKind.Null)
                return true;
            if (notesEl.ValueKind != JsonValueKind.Array)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", "notes must be a JSON array.", chartName));
                return false;
            }
            int count = notesEl.GetArrayLength();
            if (count > OrtmPackage.MaxNotesPerChart)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Chart note count {count} exceeds limit {OrtmPackage.MaxNotesPerChart}.", chartName));
                return false;
            }

            var items = new List<(OrtmNote Note, OrtmHitsoundEntry Hitsound, int FileIndex)>(count);
            var badKeys = new List<string>();
            var emptyHolds = new List<string>();
            bool anyHitsound = false;
            int fileIndex = 0;

            foreach (var noteEl in notesEl.EnumerateArray())
            {
                if (noteEl.ValueKind != JsonValueKind.Object)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", $"notes[{fileIndex}] must be a JSON object.", chartName));
                    return false;
                }

                long startTicks = 0;
                if (TryGetProperty(noteEl, "startTime", out var stEl) && stEl.ValueKind != JsonValueKind.Null)
                {
                    if (!TryReadMsTicks(stEl, out startTicks))
                    {
                        chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}].startTime is not a finite number.", chartName));
                        return false;
                    }
                }
                else if (TryGetProperty(noteEl, "time", out var tEl) && tEl.ValueKind != JsonValueKind.Null)
                {
                    if (!TryReadMsTicks(tEl, out startTicks))
                    {
                        chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}].time is not a finite number.", chartName));
                        return false;
                    }
                }

                string rawKey = GetString(noteEl, "key") ?? "";
                bool keyValid = FormatKeys.TryFromRhythmTyper(rawKey, out byte keyNum);
                if (!keyValid)
                    badKeys.Add($"#{fileIndex} key='{rawKey}' time={ChartTime.FormatMilliseconds(TimeSpan.FromTicks(startTicks))}ms");

                var kind = ParseNoteKind(GetString(noteEl, "type"), fileIndex, chartName, chartWarnings);
                long holdLengthTicks = 0;
                var holdFlags = OrtmHoldFlags.None;

                if (kind == OrtmNoteKind.Hold)
                {
                    if (!TryComputeHoldLength(noteEl, startTicks, fileIndex, chartName, chartFailures, out holdLengthTicks))
                        return false;
                    if (holdLengthTicks <= 0)
                        emptyHolds.Add($"#{fileIndex} key='{rawKey}' start={ChartTime.FormatMilliseconds(TimeSpan.FromTicks(startTicks))}ms length={holdLengthTicks}");
                    if (IsSet(noteEl, "catchStart")) holdFlags |= OrtmHoldFlags.CatchStart;
                    if (IsSet(noteEl, "catchEnd")) holdFlags |= OrtmHoldFlags.CatchEnd;
                }

                OrtmHitsoundEntry hsEntry = OrtmHitsoundEntry.Null;
                if (TryGetProperty(noteEl, "hitsound", out var hsEl) && hsEl.ValueKind != JsonValueKind.Null)
                {
                    if (!TryParseHitsoundJson(hsEl, currentDepth: 4, out hsEntry, out string? hsErrCode, out string? hsErrMsg))
                    {
                        chartFailures.Add(new OrtmDiagnostic(hsErrCode!, $"notes[{fileIndex}].hitsound: {hsErrMsg}", chartName));
                        return false;
                    }
                    anyHitsound = true;
                }

                items.Add((new OrtmNote(startTicks, keyNum, kind, holdLengthTicks, holdFlags), hsEntry, fileIndex));
                fileIndex++;
            }

            if (badKeys.Count > 0)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_KEY_OUTSIDE_LAYOUT", $"Notes outside 41-key layout: {string.Join(", ", badKeys)}", chartName));
                return false;
            }
            if (emptyHolds.Count > 0)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_HOLD_EMPTY", $"Hold notes with non-positive length: {string.Join(", ", emptyHolds)}", chartName));
                return false;
            }

            // Stable sort preserves .rtm file order for notes sharing a start tick.
            var sorted = items.OrderBy(x => x.Note.StartTicks).ToList();
            notes = new List<OrtmNote>(sorted.Count);
            if (anyHitsound) hitsounds = new List<OrtmHitsoundEntry>(sorted.Count);
            foreach (var item in sorted)
            {
                notes.Add(item.Note);
                hitsounds?.Add(item.Hitsound);
            }
            return true;
        }

        private static OrtmNoteKind ParseNoteKind(string? rawType, int fileIndex, string chartName, List<OrtmDiagnostic> chartWarnings)
        {
            if (string.IsNullOrEmpty(rawType) || string.Equals(rawType, "tap", StringComparison.OrdinalIgnoreCase))
                return OrtmNoteKind.Tap;
            if (string.Equals(rawType, "hold", StringComparison.OrdinalIgnoreCase))
                return OrtmNoteKind.Hold;
            if (string.Equals(rawType, "catch", StringComparison.OrdinalIgnoreCase))
                return OrtmNoteKind.Catch;
            if (string.Equals(rawType, "typing", StringComparison.OrdinalIgnoreCase))
                return OrtmNoteKind.Typing;

            chartWarnings.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_NOTE_TYPE_UNKNOWN", $"notes[{fileIndex}] has unknown type '{rawType}'; imported as tap.", chartName));
            return OrtmNoteKind.Tap;
        }

        private static bool TryComputeHoldLength(
            JsonElement noteEl,
            long startTicks,
            int fileIndex,
            string chartName,
            List<OrtmDiagnostic> chartFailures,
            out long holdLengthTicks)
        {
            holdLengthTicks = 0;
            if (TryGetProperty(noteEl, "endTime", out var endEl) && endEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadMsTicks(endEl, out long endTicks))
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}].endTime is not a finite number.", chartName));
                    return false;
                }
                Int128 diff = (Int128)endTicks - startTicks;
                if (diff > OrtmPackage.MaxTimeMagnitudeTicks)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}] hold length exceeds maximum tick magnitude.", chartName));
                    return false;
                }
                holdLengthTicks = diff <= 0 ? 0 : (long)diff;
                return true;
            }

            if (TryGetProperty(noteEl, "duration", out var durEl) && durEl.ValueKind != JsonValueKind.Null)
            {
                if (!TryReadMsTicks(durEl, out long durTicks))
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}].duration is not a finite number.", chartName));
                    return false;
                }
                if (durTicks <= 0)
                {
                    holdLengthTicks = 0;
                    return true;
                }
                Int128 end = (Int128)startTicks + durTicks;
                if (end > OrtmPackage.MaxTimeMagnitudeTicks) end = OrtmPackage.MaxTimeMagnitudeTicks;
                if (end < -OrtmPackage.MaxTimeMagnitudeTicks) end = -OrtmPackage.MaxTimeMagnitudeTicks;
                Int128 diff = end - startTicks;
                if (diff > OrtmPackage.MaxTimeMagnitudeTicks)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"notes[{fileIndex}] hold length exceeds maximum tick magnitude.", chartName));
                    return false;
                }
                holdLengthTicks = diff <= 0 ? 0 : (long)diff;
                return true;
            }

            return true;
        }

        private static bool TryImportTypingSections(
            JsonElement root,
            string chartName,
            List<OrtmDiagnostic> chartFailures,
            out List<OrtmTypingSection> sections)
        {
            sections = new List<OrtmTypingSection>();
            if (!TryGetProperty(root, "typingSections", out var tsEl) || tsEl.ValueKind == JsonValueKind.Null)
                return true;
            if (tsEl.ValueKind != JsonValueKind.Array)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", "typingSections must be a JSON array.", chartName));
                return false;
            }
            int count = tsEl.GetArrayLength();
            if (count > OrtmPackage.MaxTypingSectionsPerChart)
            {
                chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"Typing section count {count} exceeds limit {OrtmPackage.MaxTypingSectionsPerChart}.", chartName));
                return false;
            }

            var list = new List<OrtmTypingSection>(count);
            int idx = 0;
            foreach (var secEl in tsEl.EnumerateArray())
            {
                if (secEl.ValueKind != JsonValueKind.Object)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_CHART_INVALID", $"typingSections[{idx}] must be a JSON object.", chartName));
                    return false;
                }
                if (!TryGetProperty(secEl, "startTime", out var stEl) || !TryReadMsTicks(stEl, out long startTicks))
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"typingSections[{idx}].startTime is missing or not finite.", chartName));
                    return false;
                }
                if (!TryGetProperty(secEl, "endTime", out var etEl) || !TryReadMsTicks(etEl, out long endTicks))
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"typingSections[{idx}].endTime is missing or not finite.", chartName));
                    return false;
                }
                Int128 len = (Int128)endTicks - startTicks;
                if (len < 0 || len > OrtmPackage.MaxTimeMagnitudeTicks)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_IMPORT_TIME_INVALID", $"typingSections[{idx}] ends before it starts or exceeds tick range.", chartName));
                    return false;
                }
                string text = GetString(secEl, "text") ?? "";
                if (Encoding.UTF8.GetByteCount(text) > OrtmPackage.MaxTextBytes)
                {
                    chartFailures.Add(new OrtmDiagnostic("ERR_ORTM_LIMIT_EXCEEDED", $"typingSections[{idx}].text exceeds {OrtmPackage.MaxTextBytes} UTF-8 bytes.", chartName));
                    return false;
                }
                list.Add(new OrtmTypingSection(startTicks, (long)len, text));
                idx++;
            }

            sections = list.OrderBy(s => s.StartTicks).ToList();
            return true;
        }

        private static bool TryParseHitsoundJson(
            JsonElement element,
            int currentDepth,
            out OrtmHitsoundEntry entry,
            out string? errorCode,
            out string? errorMessage)
        {
            entry = OrtmHitsoundEntry.Null;
            errorCode = null;
            errorMessage = null;

            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    entry = OrtmHitsoundEntry.Null;
                    return true;
                case JsonValueKind.True:
                    entry = OrtmHitsoundEntry.FromBoolean(true);
                    return true;
                case JsonValueKind.False:
                    entry = OrtmHitsoundEntry.FromBoolean(false);
                    return true;
                case JsonValueKind.Number:
                {
                    string raw = element.GetRawText();
                    bool hasFractionOrExp = raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
                    if (!hasFractionOrExp)
                    {
                        if (element.TryGetInt64(out long i64))
                        {
                            entry = OrtmHitsoundEntry.FromInteger(i64);
                            return true;
                        }
                        if (element.TryGetUInt64(out ulong u64))
                        {
                            entry = OrtmHitsoundEntry.FromUnsignedInteger(u64);
                            return true;
                        }
                    }
                    if (element.TryGetDouble(out double d) && double.IsFinite(d))
                    {
                        entry = OrtmHitsoundEntry.FromFloat(d);
                        return true;
                    }
                    errorCode = "ERR_ORTM_IMPORT_TIME_INVALID";
                    errorMessage = $"non-finite number '{raw}'.";
                    return false;
                }
                case JsonValueKind.String:
                {
                    string s = element.GetString() ?? "";
                    if (Encoding.UTF8.GetByteCount(s) > OrtmPackage.MaxTextBytes)
                    {
                        errorCode = "ERR_ORTM_LIMIT_EXCEEDED";
                        errorMessage = $"string exceeds {OrtmPackage.MaxTextBytes} UTF-8 bytes.";
                        return false;
                    }
                    entry = OrtmHitsoundEntry.FromString(s);
                    return true;
                }
                case JsonValueKind.Array:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > OrtmPackage.MaxCborDepth)
                    {
                        errorCode = "ERR_ORTM_LIMIT_EXCEEDED";
                        errorMessage = $"nesting depth exceeds limit {OrtmPackage.MaxCborDepth}.";
                        return false;
                    }
                    var list = new List<OrtmHitsoundEntry>(element.GetArrayLength());
                    foreach (var item in element.EnumerateArray())
                    {
                        if (!TryParseHitsoundJson(item, nextDepth, out var child, out errorCode, out errorMessage))
                            return false;
                        list.Add(child);
                    }
                    entry = OrtmHitsoundEntry.FromArray(list);
                    return true;
                }
                case JsonValueKind.Object:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > OrtmPackage.MaxCborDepth)
                    {
                        errorCode = "ERR_ORTM_LIMIT_EXCEEDED";
                        errorMessage = $"nesting depth exceeds limit {OrtmPackage.MaxCborDepth}.";
                        return false;
                    }
                    var unique = new Dictionary<string, OrtmHitsoundEntry>(StringComparer.Ordinal);
                    var keyOrder = new List<string>();
                    foreach (var prop in element.EnumerateObject())
                    {
                        if (Encoding.UTF8.GetByteCount(prop.Name) > OrtmPackage.MaxTextBytes)
                        {
                            errorCode = "ERR_ORTM_LIMIT_EXCEEDED";
                            errorMessage = $"object key exceeds {OrtmPackage.MaxTextBytes} UTF-8 bytes.";
                            return false;
                        }
                        if (!TryParseHitsoundJson(prop.Value, nextDepth, out var child, out errorCode, out errorMessage))
                            return false;
                        if (!unique.ContainsKey(prop.Name))
                            keyOrder.Add(prop.Name);
                        unique[prop.Name] = child;
                    }
                    var pairs = new List<KeyValuePair<string, OrtmHitsoundEntry>>(keyOrder.Count);
                    for (int i = 0; i < keyOrder.Count; i++)
                        pairs.Add(new KeyValuePair<string, OrtmHitsoundEntry>(keyOrder[i], unique[keyOrder[i]]));
                    entry = OrtmHitsoundEntry.FromMap(pairs);
                    return true;
                }
                default:
                    errorCode = "ERR_ORTM_CHART_INVALID";
                    errorMessage = $"unsupported JSON value kind {element.ValueKind}.";
                    return false;
            }
        }

        /// <summary>
        /// Exports an OpenRT <c>.ortm</c> package to a Rhythm Typer <c>.rtm</c> zip archive containing <c>meta.json</c>,
        /// one <c>*.rtm.json</c> file per chart with computed official star ratings, and all referenced media assets
        /// (excluding storyboards).
        /// </summary>
        public static OrtmConvertResult ExportOrtmToRtm(string ortmArchivePath, string outputRtmPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(ortmArchivePath);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputRtmPath);

            var warnings = new List<OrtmDiagnostic>();
            var errors = new List<OrtmDiagnostic>();

            // Each entry is unpacked only when it is copied, so a damaged hit sound can be left out.
            ISongFiles package;
            try
            {
                package = SongFiles.OpenPackage(ortmArchivePath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                errors.Add(new OrtmDiagnostic(ExtractOrtmCode(ex.Message, "ERR_ORTM_PACKAGE_INVALID"), ex.Message));
                return new OrtmConvertResult(null, warnings, errors);
            }

            using (package)
            {
                OrtmReadResult readResult;
                try
                {
                    readResult = OrtmPackage.Read(package);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    errors.Add(new OrtmDiagnostic(ExtractOrtmCode(ex.Message, "ERR_ORTM_PACKAGE_INVALID"), ex.Message));
                    return new OrtmConvertResult(null, warnings, errors);
                }

                warnings.AddRange(readResult.Warnings);
                var map = readResult.Map;
                var beatmapSet = OrtmPackage.ToBeatmapSet(readResult, ortmArchivePath, loadNotes: true);
                var hitSounds = HitSoundFiles.FindInPackage(package, out int leftOut);
                if (leftOut > 0)
                {
                    warnings.Add(new OrtmDiagnostic(
                        "ERR_ORTM_EXPORT_HITSOUNDS_LEFT_OUT", $"{leftOut} hit sound files are too large or too many and are left out."));
                }

                foreach (var chart in map.Charts)
                {
                    int rolls = chart.Notes.Count(note => note.Kind == OrtmNoteKind.Roll);
                    if (rolls > 0)
                    {
                        warnings.Add(new OrtmDiagnostic("ERR_ORTM_EXPORT_ROLL_AS_HOLD",
                            $"{rolls} rolls are written as holds: .rtm has no rolls.", chart.Name));
                    }
                }

                var diffFileNames = BuildExportDifficultyFilenames(map);
                var starRatings = new double[map.Charts.Count];
                var starRatingsNc = new double[map.Charts.Count];
                var starRatingsHt = new double[map.Charts.Count];
                for (int i = 0; i < map.Charts.Count; i++)
                {
                    var diff = beatmapSet.Difficulties[i];
                    starRatings[i] = OfficialStarRating.Calculate(diff, OfficialMods.None);
                    starRatingsNc[i] = OfficialStarRating.Calculate(diff, OfficialMods.DoubleTime);
                    starRatingsHt[i] = OfficialStarRating.Calculate(diff, OfficialMods.HalfTime);
                }

                string fullOut = Path.GetFullPath(outputRtmPath);
                string? outDir = Path.GetDirectoryName(fullOut);
                if (!string.IsNullOrEmpty(outDir))
                    Directory.CreateDirectory(outDir);

                string tempPath = fullOut + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
                try
                {
                    using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
                        {
                            for (int i = 0; i < map.Charts.Count; i++)
                            {
                                int idx = i;
                                WriteJsonEntry(zip, diffFileNames[idx], w =>
                                    WriteDifficultyJson(w, map, map.Charts[idx], starRatings[idx], starRatingsNc[idx], starRatingsHt[idx]));
                            }
                            // Before the map's other files, because one that cannot be read is not written and takes no name.
                            var written = new HashSet<string>(StringComparer.Ordinal);
                            string[] media = MediaNames(map);
                            foreach (var sound in hitSounds)
                            {
                                string name = HitSoundFiles.Folder + sound.Name + sound.Extension;
                                if (ReadHitSound(name, sound.File, warnings) is not { } bytes) continue;
                                // An empty stand-in for a damaged file is right for a hit sound, not for a song or a picture.
                                if (bytes.Length < sound.File.Length && media.Contains(name)) continue;
                                using var target = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                                target.Write(bytes);
                                written.Add(name);
                            }
                            CopyExportAssets(package, zip, media, diffFileNames.Append("meta.json"), written, warnings);
                            WriteJsonEntry(zip, "meta.json", w => WriteMetaJson(w, map, diffFileNames, starRatings, hasHitSounds: written.Count > 0));
                        }
                        fs.Flush(flushToDisk: true);
                    }
                    FileReplacement.Move(tempPath, fullOut, overwrite: true);
                    return new OrtmConvertResult(map, warnings, errors);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                    catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                    errors.Add(new OrtmDiagnostic("ERR_ORTM_PACKAGE_INVALID", $"Failed to write .rtm archive: {ex.Message}"));
                    return new OrtmConvertResult(null, warnings, errors);
                }
            }
        }

        private static void WriteMetaJson(Utf8JsonWriter w, OrtmMap map, string[] diffFileNames, double[] starRatings, bool hasHitSounds)
        {
            var firstTp = map.TimingPoints[0];
            w.WriteStartObject();
            w.WriteString("mapsetId", map.OnlineId ?? "");
            w.WriteString("songName", map.Title);
            w.WriteString("artistName", map.Artist);
            w.WriteString("mapper", map.Mapper);
            w.WriteString("description", map.Description ?? "");
            w.WriteString("tags", map.Tags.Count > 0 ? string.Join(" ", map.Tags) : "");
            w.WriteString("language", map.Language ?? "");
            w.WriteBoolean("explicit", map.Explicit);
            w.WriteNumber("bpm", firstTp.Bpm);
            WriteRawMillisecondsProperty(w, "offset", firstTp.TimeTicks);
            w.WriteString("audioFile", map.Audio);

            w.WriteStartArray("backgroundFiles");
            foreach (string bg in map.Backgrounds) w.WriteStringValue(bg);
            w.WriteEndArray();

            if (!string.IsNullOrEmpty(map.Video))
            {
                w.WriteString("videoFile", map.Video);
                if (map.VideoStartTicks is long vsTicks)
                    WriteRawMillisecondsProperty(w, "videoStartTime", vsTicks);
            }
            else
            {
                w.WriteNull("videoFile");
            }

            if (map.PreviewTimeTicks is long pt && pt > 0)
                WriteRawMillisecondsProperty(w, "previewTime", pt);
            else
                w.WriteNumber("previewTime", -1);

            w.WriteBoolean("hasCustomHitsounds", hasHitSounds);

            WriteTimingPoints(w, map.TimingPoints);

            w.WriteStartArray("difficulties");
            for (int i = 0; i < map.Charts.Count; i++)
            {
                w.WriteStartObject();
                w.WriteString("diffId", map.Charts[i].OnlineId ?? "");
                w.WriteString("name", map.Charts[i].Name);
                w.WriteString("filename", diffFileNames[i]);
                w.WriteNumber("starRating", starRatings[i]);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        private static void WriteTimingPoints(Utf8JsonWriter w, IReadOnlyList<OrtmTimingPoint> points)
        {
            w.WriteStartArray("timingPoints");
            for (int i = 0; i < points.Count; i++)
            {
                var tp = points[i];
                w.WriteStartObject();
                w.WriteNumber("id", i + 1);
                w.WriteNumber("time", tp.ExactSeconds ?? (tp.TimeTicks / (double)TimeSpan.TicksPerSecond));
                if (!tp.SecondsOnly)
                    WriteRawMillisecondsProperty(w, "offset", tp.TimeTicks);
                w.WriteNumber("bpm", tp.Bpm);
                w.WriteStartArray("timeSignature");
                w.WriteNumberValue(tp.MeterNumerator);
                w.WriteNumberValue(tp.MeterDenominator);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        // Rhythm Typer keeps a difficulty's own song, with its timing and preview point, in the difficulty's file.
        private static void WriteOwnSong(Utf8JsonWriter w, OrtmMap map, OrtmChart chart)
        {
            if (chart.Song is not { AudioName: { } audio } song) return;
            var timing = chart.TimingPoints ?? map.TimingPoints;
            w.WriteString("audioFile", audio);
            w.WriteNumber("bpm", timing[0].Bpm);
            WriteRawMillisecondsProperty(w, "offset", timing[0].TimeTicks);
            if (song.PreviewTime > TimeSpan.Zero)
                WriteRawMillisecondsProperty(w, "previewTime", song.PreviewTime.Ticks);
            else
                w.WriteNumber("previewTime", -1);
            WriteTimingPoints(w, timing);
            if (song.VideoName != null)
            {
                w.WriteString("videoFile", song.VideoName);
                WriteRawMillisecondsProperty(w, "videoStartTime", song.VideoStartTime?.Ticks ?? 0L);
            }
        }

        private static void WriteDifficultyJson(
            Utf8JsonWriter w,
            OrtmMap map,
            OrtmChart chart,
            double starRating,
            double starRatingNc,
            double starRatingHt)
        {
            bool numberRow = chart.Notes.Any(n => n.Key >= 30 && n.Key <= 39);
            bool spacebar = chart.Notes.Any(n => n.Key == FormatKeys.SpaceKey);

            w.WriteStartObject();
            w.WriteString("mapsetId", map.OnlineId ?? "");
            w.WriteString("diffId", chart.OnlineId ?? "");
            w.WriteString("name", chart.Name);
            w.WriteNumber("overallDifficulty", chart.OverallDifficulty);
            w.WriteNumber("starRating", starRating);
            w.WriteNumber("starRatingNC", starRatingNc);
            w.WriteNumber("starRatingHT", starRatingHt);
            if (!string.IsNullOrEmpty(chart.Background)) w.WriteString("bgFile", chart.Background);
            else w.WriteNull("bgFile");
            w.WriteBoolean("customKeysEnabled", false);
            w.WriteBoolean("numberRowEnabled", numberRow);
            w.WriteBoolean("spacebarEnabled", spacebar);
            WriteOwnSong(w, map, chart);
            w.WriteBoolean("layersEnabled", false);
            w.WriteStartArray("layers"); w.WriteEndArray();
            w.WriteStartArray("bookmarks"); w.WriteEndArray();

            w.WriteStartArray("notes");
            for (int i = 0; i < chart.Notes.Count; i++)
            {
                var n = chart.Notes[i];
                w.WriteStartObject();
                w.WriteString("key", FormatKeys.ToRtmKey(n.Key));
                w.WriteString("type", OrtmPackage.NoteKindToRtmType(n.Kind == OrtmNoteKind.Roll ? OrtmNoteKind.Hold : n.Kind));
                if (n.Kind.HasLength())
                {
                    WriteRawMillisecondsProperty(w, "startTime", n.StartTicks);
                    WriteRawMillisecondsProperty(w, "endTime", n.EndTicks);
                    if ((n.HoldFlags & OrtmHoldFlags.CatchStart) != 0) w.WriteBoolean("catchStart", true);
                    if ((n.HoldFlags & OrtmHoldFlags.CatchEnd) != 0) w.WriteBoolean("catchEnd", true);
                }
                else
                {
                    WriteRawMillisecondsProperty(w, "time", n.StartTicks);
                }

                w.WritePropertyName("hitsound");
                // A note without a hit sound plays the game's own, never the map's file for the plain one.
                if (chart.Hitsounds != null && i < chart.Hitsounds.Count)
                    WriteHitsoundJson(w, chart.Hitsounds[i]);
                else
                    w.WriteNullValue();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("typingSections");
            for (int i = 0; i < chart.TypingSections.Count; i++)
            {
                var s = chart.TypingSections[i];
                w.WriteStartObject();
                w.WriteString("text", s.Text);
                WriteRawMillisecondsProperty(w, "startTime", s.StartTicks);
                WriteRawMillisecondsProperty(w, "endTime", s.EndTicks);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        private static void WriteHitsoundJson(Utf8JsonWriter w, OrtmHitsoundEntry entry)
        {
            switch (entry.Kind)
            {
                case OrtmHitsoundValueKind.Null: w.WriteNullValue(); break;
                case OrtmHitsoundValueKind.Boolean: w.WriteBooleanValue(entry.BooleanValue); break;
                case OrtmHitsoundValueKind.Integer: w.WriteNumberValue(entry.IntegerValue); break;
                case OrtmHitsoundValueKind.UnsignedInteger: w.WriteNumberValue(entry.UnsignedIntegerValue); break;
                case OrtmHitsoundValueKind.Float: w.WriteNumberValue(entry.FloatValue); break;
                case OrtmHitsoundValueKind.String: w.WriteStringValue(entry.StringValue ?? ""); break;
                case OrtmHitsoundValueKind.Bytes: w.WriteBase64StringValue(entry.BytesValue ?? Array.Empty<byte>()); break;
                case OrtmHitsoundValueKind.Array:
                    w.WriteStartArray();
                    if (entry.ArrayItems != null)
                        for (int i = 0; i < entry.ArrayItems.Count; i++) WriteHitsoundJson(w, entry.ArrayItems[i]);
                    w.WriteEndArray();
                    break;
                case OrtmHitsoundValueKind.Map:
                    w.WriteStartObject();
                    if (entry.MapEntries != null)
                    {
                        for (int i = 0; i < entry.MapEntries.Count; i++)
                        {
                            w.WritePropertyName(entry.MapEntries[i].Key);
                            WriteHitsoundJson(w, entry.MapEntries[i].Value);
                        }
                    }
                    w.WriteEndObject();
                    break;
            }
        }

        private static string[] MediaNames(OrtmMap map) =>
            map.Backgrounds.Append(map.Audio).Append(map.Video)
                .Concat(map.Charts.SelectMany(chart => new[] { chart.Background, chart.Song?.AudioName, chart.Song?.VideoName }))
                .OfType<string>().Where(name => name.Length > 0).Distinct(StringComparer.Ordinal).ToArray();

        // Copies the song, the pictures and the video. One that cannot be unpacked beside the files the export writes itself is
        // left out. The hit sounds are those in the archive already, and a song can be one of them.
        private static void CopyExportAssets(
            ISongFiles package, ZipArchive targetZip, string[] media, IEnumerable<string> own, HashSet<string> hitSounds, List<OrtmDiagnostic> warnings)
        {
            string[] taken = own.Concat(hitSounds).Select(PlaceOf).ToArray();
            foreach (string name in media)
            {
                // A map names its entries exactly, so a name that differs in case is not the entry.
                if (hitSounds.Contains(name) || package.Find(name) is not { } file || file.Name != name)
                    continue;
                // Two files of one name take each other's place, and a file cannot lie where a folder of its name is. Names that
                // differ only in case are one on Windows.
                string place = PlaceOf(name);
                if (taken.Any(other => other.StartsWith(place, StringComparison.OrdinalIgnoreCase) || place.StartsWith(other, StringComparison.OrdinalIgnoreCase)))
                {
                    warnings.Add(new OrtmDiagnostic("ERR_ORTM_EXPORT_NAME_TAKEN", $"{name} has a name the export needs for itself and is left out."));
                    continue;
                }
                var entry = targetZip.CreateEntry(name, CompressionLevel.NoCompression);
                using var src = file.OpenRead(PackageArchive.MaxUnpackedBytes);
                using var dst = entry.Open();
                src.CopyTo(dst);
            }
        }

        // The folders and the file of a name, each with a '/' behind it. A "." is the folder it stands in, so it is left out.
        private static string PlaceOf(string name) => string.Concat(name.Split('/').Where(part => part != ".").Select(part => part + "/"));

        private static string[] BuildExportDifficultyFilenames(OrtmMap map)
        {
            var result = new string[map.Charts.Count];
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string titlePart = SanitizeFileNamePart(map.Title, "Map");
            for (int i = 0; i < map.Charts.Count; i++)
            {
                string diffPart = SanitizeFileNamePart(map.Charts[i].Name, $"Chart{i + 1}");
                string baseName = $"{titlePart}-{diffPart}";
                string candidate = $"{baseName}.rtm.json";
                int suffix = 2;
                while (!used.Add(candidate))
                    candidate = $"{baseName}-{suffix++}.rtm.json";
                result[i] = candidate;
            }
            return result;
        }

        private static void WriteJsonEntry(ZipArchive zip, string entryName, Action<Utf8JsonWriter> write)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
            write(writer);
            writer.Flush();
        }

        private static void WriteRawMillisecondsProperty(Utf8JsonWriter w, string propertyName, long ticks)
        {
            w.WritePropertyName(propertyName);
            w.WriteRawValue(ChartTime.FormatMilliseconds(TimeSpan.FromTicks(ticks)));
        }

        private static bool TryParseZipJson(SongFile entry, out JsonDocument? document, out string? error) =>
            TryParseZipJson(entry, out document, out _, out error);

        private static bool TryParseZipJson(SongFile entry, out JsonDocument? document, out string sourceFileSha256, out string? error)
        {
            document = null;
            sourceFileSha256 = "";
            error = null;
            string text;
            try
            {
                byte[] rawBytes = entry.ReadAll(ChartImportUtilities.MaxRhythmTyperFileBytes);
                sourceFileSha256 = ChartReading.Sha256Of(rawBytes);
                using var reader = new StreamReader(new MemoryStream(rawBytes, writable: false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                text = WithWholeCharacters(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
            {
                error = ex.Message;
                return false;
            }

            try
            {
                document = JsonDocument.Parse(text, JsonOptions);
                return true;
            }
            catch (JsonException ex)
            {
                // Some .rtm tools write bare NaN/Infinity. "true" stands in for it: it is no time, so the field is refused
                // with ERR_ORTM_IMPORT_TIME_INVALID, and no text, as for a map read in place.
                if (TryReplaceNonFiniteLiterals(text, out string sanitized))
                {
                    try
                    {
                        document = JsonDocument.Parse(sanitized, JsonOptions);
                        return true;
                    }
                    catch (JsonException) { }
                }
                error = ex.Message;
                return false;
            }
        }

        // JSON can escape one half of a character that takes two, such as an emoji that a text field cut in half. No text of a
        // package can hold that, and reading it from the document throws. U+FFFD stands in for it, as for broken bytes; like
        // the half, it is not typed.
        private static string WithWholeCharacters(string json)
        {
            StringBuilder? result = null;
            int copied = 0;
            for (int i = json.IndexOf('\\'); i >= 0 && i + 1 < json.Length; i = json.IndexOf('\\', i))
            {
                if (!TryReadEscapedUnit(json, i, out char unit))
                {
                    // One escaped character, which can be a backslash itself.
                    i += 2;
                    continue;
                }
                if (char.IsHighSurrogate(unit) && TryReadEscapedUnit(json, i + EscapedUnitLength, out char next) && char.IsLowSurrogate(next))
                {
                    i += 2 * EscapedUnitLength;
                    continue;
                }
                if (char.IsSurrogate(unit))
                {
                    result ??= new StringBuilder(json.Length);
                    result.Append(json, copied, i - copied).Append("\\uFFFD");
                    copied = i + EscapedUnitLength;
                }
                i += EscapedUnitLength;
            }
            return result == null ? json : result.Append(json, copied, json.Length - copied).ToString();
        }

        // A backslash, a u and four hexadecimal digits.
        private const int EscapedUnitLength = 6;

        private static bool TryReadEscapedUnit(string json, int index, out char unit)
        {
            unit = '\0';
            if (index + EscapedUnitLength > json.Length || json[index] != '\\' || json[index + 1] != 'u') return false;
            if (!ushort.TryParse(json.AsSpan(index + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort value)) return false;
            unit = (char)value;
            return true;
        }

        private static bool TryReplaceNonFiniteLiterals(string json, out string result)
        {
            var sb = new StringBuilder(json.Length + 16);
            bool inString = false;
            bool escaped = false;
            bool changed = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    sb.Append(c);
                    continue;
                }
                if (CommentLength(json, i) is > 0 and int comment)
                {
                    // Neither a quote nor a word in it means anything.
                    sb.Append(json, i, comment);
                    i += comment - 1;
                    continue;
                }
                if (TryMatchBareToken(json, i, "NaN", out int len) ||
                    TryMatchBareToken(json, i, "Infinity", out len) ||
                    TryMatchBareToken(json, i, "-Infinity", out len) ||
                    TryMatchBareToken(json, i, "+Infinity", out len))
                {
                    sb.Append("true");
                    i += len - 1;
                    changed = true;
                    continue;
                }
                sb.Append(c);
            }

            result = changed ? sb.ToString() : json;
            return changed;
        }

        // The length of the comment that starts at index, up to the end of its line or its closing mark; 0 where none starts.
        private static int CommentLength(string json, int index)
        {
            ReadOnlySpan<char> rest = json.AsSpan(index);
            if (rest.StartsWith("//"))
            {
                int end = rest.IndexOfAny('\r', '\n');
                return end < 0 ? rest.Length : end;
            }
            if (rest.StartsWith("/*"))
            {
                int end = rest[2..].IndexOf("*/");
                return end < 0 ? rest.Length : end + 4;
            }
            return 0;
        }

        private static bool TryMatchBareToken(string s, int index, string token, out int length)
        {
            length = token.Length;
            if (index + length > s.Length) return false;
            if (string.CompareOrdinal(s, index, token, 0, length) != 0) return false;
            if (index > 0 && IsTokenChar(s[index - 1])) return false;
            if (index + length < s.Length && IsTokenChar(s[index + length])) return false;
            return true;
        }

        private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.';

        private static bool TryReadMsTicks(JsonElement el, out long ticks)
        {
            ticks = 0;
            if (el.ValueKind == JsonValueKind.Number)
            {
                if (el.TryGetInt64(out long whole))
                {
                    ticks = ChartTime.FromMilliseconds(whole).Ticks;
                    return true;
                }
                string raw = el.GetRawText();
                if (raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 &&
                    BigInteger.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var big))
                {
                    ticks = ChartTime.FromMilliseconds(big).Ticks;
                    return true;
                }
                if (el.TryGetDouble(out double d) && double.IsFinite(d))
                {
                    ticks = ChartTime.FromMilliseconds(d).Ticks;
                    return true;
                }
                return false;
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                string? text = el.GetString();
                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
                {
                    ticks = ChartTime.FromMilliseconds(d).Ticks;
                    return true;
                }
                return false;
            }
            return false;
        }

        private static bool TryReadFiniteDouble(JsonElement el, out double value)
        {
            value = 0.0;
            if (el.ValueKind == JsonValueKind.Number)
            {
                if (el.TryGetDouble(out double d) && double.IsFinite(d))
                {
                    value = d;
                    return true;
                }
                return false;
            }
            if (el.ValueKind == JsonValueKind.String)
            {
                if (double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d))
                {
                    value = d;
                    return true;
                }
                return false;
            }
            return false;
        }

        private static bool TryReadPositiveWholeInt(JsonElement el, out int value)
        {
            value = 0;
            if (el.ValueKind != JsonValueKind.Number) return false;
            string raw = el.GetRawText();
            if (raw.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0) return false;
            if (!el.TryGetInt32(out int parsed) || parsed < 1) return false;
            value = parsed;
            return true;
        }

        private static long SecondsToTicks(double seconds) => ChartTime.FromSeconds(seconds).Ticks;

        private static List<string> ParseTags(JsonElement? metaRoot)
        {
            var tags = new List<string>();
            if (!TryGetProperty(metaRoot, "tags", out var tagsEl)) return tags;
            if (tagsEl.ValueKind == JsonValueKind.String)
            {
                string? raw = tagsEl.GetString();
                if (!string.IsNullOrWhiteSpace(raw))
                    tags.AddRange(raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
            else if (tagsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tagsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    string? raw = item.GetString();
                    if (!string.IsNullOrWhiteSpace(raw))
                        tags.AddRange(raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                }
            }
            return tags;
        }

        /// <summary>An entry named by a chart: by its name, or by file name when the chart drops a folder prefix.</summary>
        private static SongFile? FindEntry(ISongFiles files, string? requestedName) =>
            files.Find(requestedName) ?? files.FindByFileName(requestedName);

        private static SongFile? FirstEntry(ISongFiles files, string[] extensions) =>
            files.Find(files.Names.FirstOrDefault(name => HasAnyExtension(name, extensions)));

        private static string RegisterAsset(Dictionary<string, SongFile> assetsToCopy, SongFile entry)
        {
            string normalized = NormalizeEntryName(entry.Name);
            if (string.IsNullOrEmpty(normalized))
                normalized = NormalizeEntryName(Path.GetFileName(entry.Name));
            assetsToCopy.TryAdd(normalized, entry);
            return normalized;
        }

        private static string NormalizeEntryName(string rawName)
        {
            string s = rawName.Replace('\\', '/').TrimStart('/');
            while (s.StartsWith("./", StringComparison.Ordinal))
                s = s[2..];
            var segments = s.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var safe = new List<string>(segments.Length);
            foreach (string seg in segments)
            {
                if (seg == "." || seg == "..") continue;
                safe.Add(seg.Replace('\0', '_'));
            }
            string joined = string.Join("/", safe);
            if (Encoding.UTF8.GetByteCount(joined) > OrtmPackage.MaxEntryNameBytes)
                joined = Path.GetFileName(joined);
            return joined;
        }

        private static string SanitizeFileNamePart(string? text, string fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' or '\0' || invalid.Contains(c))
                    sb.Append('_');
                else
                    sb.Append(c);
            }
            string cleaned = sb.ToString().Trim(' ', '.');
            return cleaned.Length == 0 ? fallback : cleaned;
        }

        private static bool HasAnyExtension(string fileName, string[] extensions) =>
            extensions.Any(ext => fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        private static bool TryGetProperty(JsonElement? parent, string propertyName, out JsonElement value)
        {
            if (parent is { ValueKind: JsonValueKind.Object } obj && obj.TryGetProperty(propertyName, out value))
                return true;
            value = default;
            return false;
        }

        private static string? GetString(JsonElement? parent, string propertyName) =>
            TryGetProperty(parent, propertyName, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

        private static bool GetBool(JsonElement? parent, string propertyName) =>
            TryGetProperty(parent, propertyName, out var el) && el.ValueKind == JsonValueKind.True;

        // The rules of RtmSwitchConverter, which reads the same switches of a map that is not converted.
        private static bool IsSet(JsonElement parent, string propertyName) =>
            TryGetProperty(parent, propertyName, out var el) && el.ValueKind switch
            {
                JsonValueKind.True or JsonValueKind.Object or JsonValueKind.Array => true,
                JsonValueKind.Number => !el.TryGetDouble(out double number) || number != 0.0,
                JsonValueKind.String => el.GetString() is { Length: > 0 },
                _ => false
            };

        private static string NonEmptyOrDefault(string? value, string fallback) =>
            string.IsNullOrEmpty(value) ? fallback : value;

        private static string? NullIfEmpty(string? value) =>
            string.IsNullOrEmpty(value) ? null : value;

        private static string ExtractOrtmCode(string message, string fallback)
        {
            if (string.IsNullOrEmpty(message)) return fallback;
            int colon = message.IndexOf(':');
            if (colon > 0)
            {
                string prefix = message[..colon].Trim();
                if (prefix.StartsWith("ERR_ORTM_", StringComparison.Ordinal))
                    return prefix;
                if (prefix is "ERR_PACKAGE_SIZE_EXCEEDED" or "ERR_PACKAGE_ENTRY_NAME_TOO_LONG")
                    return "ERR_ORTM_LIMIT_EXCEEDED";
            }
            return fallback;
        }
    }
}
