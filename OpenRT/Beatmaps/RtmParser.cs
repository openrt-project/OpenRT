using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Library;
using OpenRT.Rating;

namespace OpenRT.Beatmaps
{
    public static class RtmParser
    {
        public const string ArchiveExtension = ".rtm";

        /// <summary><see cref="BeatmapSet.SourceKind"/> for mounted read-only external folders.</summary>
        public const int ExternalFolderSourceKind = ExternalFolderChartSource.ExternalSourceKind;

        /// <summary>Whether <paramref name="path"/> ends with the OpenRT map package extension (<c>.ortm</c>).</summary>
        public static bool IsOrtmArchive(string? path) =>
            !string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), OrtmPackage.Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether <paramref name="path"/> ends with the <c>.osz</c> archive extension.</summary>
        public static bool IsOszArchive(string? path) =>
            !string.IsNullOrEmpty(path) && string.Equals(Path.GetExtension(path), Formats.Importers.ManiaChartImporter.ArchiveExtension, StringComparison.OrdinalIgnoreCase);

        /// <summary>Loads one external chart folder read-only (zero media copying) with <c>SourceKind = 3</c>.</summary>
        public static BeatmapSet? LoadFromExternalFolder(string directoryPath, bool loadNotes = false, ChartImporterRegistry? registry = null) =>
            ExternalFolderChartSource.LoadFolder(directoryPath, loadNotes, registry);

        /// <summary>Scans all chart sets provided by <paramref name="source"/>.</summary>
        public static IReadOnlyList<BeatmapSet> LoadFromSource(IChartSource source, IProgress<(int Done, int Total)>? progress = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            return source.ScanSets(progress);
        }

        /// <summary><see cref="BeatmapSet.SourceKind"/> of a set extracted into a folder of its own.</summary>
        private const int ExtractedFolderSourceKind = 2;

        // Written next to a set's unpacked media; holds the archive's size and write time, so the media is
        // unpacked again only after the archive changes (zip entries keep their own timestamps on extraction).
        private const string ExtractionStampFile = ".openrt-extracted";

        // In the order a set folder is searched for a file it names none of.
        private static readonly string[] ImageExtensions = { ".jpg", ".png", ".jpeg", ".webp" };
        private static readonly string[] AudioExtensions = { ".mp3", ".ogg", ".wav" };

        public static BeatmapSet? LoadFromDirectory(string directoryPath)
        {
            if (!Directory.Exists(directoryPath)) return null;

            var set = new BeatmapSet { FolderPath = directoryPath, SourceKind = ExtractedFolderSourceKind };
            using var files = SongFiles.OpenFolder(directoryPath);
            string root = Path.GetFullPath(directoryPath);
            string? OnDisk(SongFile? file) => file == null ? null : Path.Combine(root, file.Name.Replace('/', Path.DirectorySeparatorChar));

            if (files.Find("meta.json") is { } metaFile)
            {
                try
                {
                    set.Meta = Cleaned(Deserialize<BeatmapMeta>(metaFile));
                }
                catch (Exception ex) when (ex is JsonException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_META_INVALID: failed to read {metaFile.Name} in {directoryPath}: {ex.Message}");
                    return null;
                }
            }

            set.AudioFilePath = OnDisk(FirstExistingFile(files, new[] { set.Meta.AudioFile })
                ?? FirstFileMatching(files, AudioExtensions));
            set.BackgroundFilePath = OnDisk(FirstExistingFile(files, set.Meta.BackgroundFiles)
                ?? FirstFileMatching(files, ImageExtensions));
            set.VideoFilePath = OnDisk(FirstExistingFile(files, new[] { set.Meta.VideoFile }));
            set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileName(directoryPath) : set.Meta.MapsetId;
            set.TimingPoints = TimingPointsFor(set.Meta);
            var timingPoints = set.TimingPoints;

            foreach (var diffFile in DifficultyFiles(files, set.Meta))
            {
                BeatmapDifficulty? diff;
                string sourceFileSha256;
                try
                {
                    diff = Cleaned(Deserialize<BeatmapDifficulty>(diffFile, out sourceFileSha256));
                }
                catch (Exception ex) when (ex is JsonException || ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_INVALID: skipped {diffFile.Name} in {directoryPath}: {ex.Message}");
                    continue;
                }
                if (diff == null) continue;

                diff.ParentSet = set;
                diff.SourceFileSha256 = sourceFileSha256;
                diff.ReadingVersion = ChartReading.Version;
                diff.SourceChart = "";
                ApplyOwnSong(set, diff, files, set.AudioFilePath == null ? null : Path.GetRelativePath(root, set.AudioFilePath).Replace(Path.DirectorySeparatorChar, '/'));
                if (diff.Song is { } own)
                    own.AudioPath = Path.Combine(root, own.AudioName!.Replace('/', Path.DirectorySeparatorChar));
                diff.TimingPoints = new List<TimingPoint>(diff.ChartTimingPoints ?? timingPoints);
                diff.BackgroundFilePath = OnDisk(FirstExistingFile(files, new[] { diff.BgFile })) ?? set.BackgroundFilePath;
                // A stable sort: notes at one time keep their file order, which the rating depends on.
                diff.Notes = diff.Notes.OrderBy(n => n.StartTime).ToList();
                diff.Summarize();
                NotesIdentity.Give(diff);
                diff.RatingHash = RatingHash.Of(diff, set.Meta);
                set.Difficulties.Add(diff);
            }

            return set;
        }

        // Reads what a difficulty file says of a song of its own, as Rhythm Typer does: its music file where that is not
        // the set's, with its own timing points (or one made of its offset and bpm), preview point and video. A difficulty
        // whose own song file is not there has none: it is played to the set's song and timing.
        private static void ApplyOwnSong(BeatmapSet set, BeatmapDifficulty difficulty, ISongFiles files, string? setAudio)
        {
            var keys = difficulty.RtmSong;
            difficulty.RtmSong = null;
            if (keys == null || Text(keys.AudioFile) is not { } audio || audio == set.Meta.AudioFile) return;
            if (FindEntry(files, audio)?.Name is not { } found || found == setAudio) return;

            var song = new DifficultySong { AudioName = found };
            if (Milliseconds(keys.PreviewTime) is { } preview && preview > TimeSpan.Zero) song.PreviewTime = preview;
            string? video = Text(keys.VideoFile);
            if (video != null && video != set.Meta.VideoFile && FindEntry(files, video) is { } videoEntry)
            {
                song.VideoName = videoEntry.Name;
                song.VideoStartTime = Milliseconds(keys.VideoStartTime);
            }

            double bpm = Number(keys.Bpm) is { } named && named > 0 ? named : 0;
            var points = Points(keys.TimingPoints);
            if (points.Count == 0)
            {
                var offset = Milliseconds(keys.Offset) ?? TimeSpan.Zero;
                points.Add(new TimingPoint { Time = offset, Offset = offset, Bpm = bpm > 0 ? bpm : 120.0 });
            }
            if (bpm <= 0) bpm = points[0].Bpm;
            if (bpm != set.Meta.Bpm) song.Bpm = bpm;
            difficulty.Song = song;
            difficulty.ChartTimingPoints = points;

            static string? Text(JToken? value) => value?.Type == JTokenType.String && value.Value<string>() is { Length: > 0 } text ? text : null;

            static double? Number(JToken? value) =>
                value is { Type: JTokenType.Integer or JTokenType.Float } && value.Value<double>() is var number && double.IsFinite(number)
                    ? number
                    : null;

            static TimeSpan? Milliseconds(JToken? value)
            {
                try
                {
                    return Number(value) is { } ms ? ChartTime.FromMilliseconds(ms) : null;
                }
                catch (OverflowException)
                {
                    return null;
                }
            }

            static List<TimingPoint> Points(JToken? value)
            {
                try
                {
                    if (value is not JArray list) return new List<TimingPoint>();
                    using var reader = new StringReader(list.ToString(Formatting.None));
                    var read = RtmJson.Read<List<TimingPoint?>>(reader);
                    return read?.OfType<TimingPoint>().OrderBy(p => p.Time).ToList() ?? new List<TimingPoint>();
                }
                catch (Exception ex) when (ex is JsonException || ex is OverflowException)
                {
                    Console.WriteLine($"[WARN] ERR_RTM_DIFFICULTY_TIMING_INVALID: {ex.Message}");
                    return new List<TimingPoint>();
                }
            }
        }

        /// <summary>The set's timing points sorted by time, or one point from meta.bpm and meta.offset when it has none.</summary>
        public static List<TimingPoint> TimingPointsFor(BeatmapMeta meta)
        {
            var points = meta.TimingPoints.OrderBy(p => p.Time).ToList();
            if (points.Count == 0)
            {
                points.Add(new TimingPoint
                {
                    Time = meta.Offset,
                    Bpm = meta.Bpm > 0 ? meta.Bpm : 120.0,
                    TimeSignature = new[] { 4, 4 }
                });
            }
            return points;
        }

        /// <summary>
        /// Reads a set from its .rtm or .ortm archive without extracting anything: metadata, timing points and a
        /// summary of each difficulty (counts, length, stars). Notes are not kept; <see cref="LoadDifficulty"/>
        /// reads them when the difficulty is selected. Null when the archive or its metadata is unreadable.
        /// </summary>
        public static BeatmapSet? ReadArchive(string rtmFilePath)
        {
            // Taken before the read, so that a file replaced meanwhile is not taken for the one that was read.
            (long, long)? stamp = ChartLibrary.ResolveArchiveFile(rtmFilePath) is { } file
                ? (file.Length, file.LastWriteTimeUtc.Ticks)
                : null;
            var set = ReadArchiveSummaries(rtmFilePath);
            if (set != null) set.ListedFile = stamp;
            return set;
        }

        private static BeatmapSet? ReadArchiveSummaries(string rtmFilePath)
        {
            if (IsOrtmArchive(rtmFilePath))
                return ReadOrtmArchive(rtmFilePath);
            if (IsOszArchive(rtmFilePath))
                return ReadOszArchive(rtmFilePath);

            try
            {
                using var files = SongFiles.OpenArchive(rtmFilePath);
                var set = new BeatmapSet
                {
                    ArchivePath = Path.GetFullPath(rtmFilePath),
                    FolderPath = Path.GetDirectoryName(Path.GetFullPath(rtmFilePath)) ?? "",
                    SourceKind = 0
                };

                if (FindEntry(files, "meta.json") is { } metaEntry)
                    set.Meta = Cleaned(Deserialize<BeatmapMeta>(metaEntry));
                // A map can say that it brings hit sounds and have none. Its package and its export bring none then, and all of
                // them have to sound alike.
                if (set.Meta.HasCustomHitsounds) set.Meta.HasCustomHitsounds = HitSoundFiles.FindInMap(files, out _).Count > 0;

                set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileNameWithoutExtension(rtmFilePath) : set.Meta.MapsetId;
                set.TimingPoints = TimingPointsFor(set.Meta);
                set.AudioEntryName = FindEntry(files, set.Meta.AudioFile)?.Name
                    ?? files.Names.FirstOrDefault(n => HasExtension(n, AudioExtensions));
                set.BackgroundEntryName = set.Meta.BackgroundFiles.Select(f => FindEntry(files, f)).FirstOrDefault(e => e != null)?.Name
                    ?? files.Names.FirstOrDefault(n => HasExtension(n, ImageExtensions));

                var listed = set.Meta.Difficulties.Select(d => FindEntry(files, d.Filename)?.Name).OfType<string>().Distinct().ToList();
                var difficultyNames = listed.Count > 0
                    ? listed
                    : files.Names.Where(n => n.EndsWith(".rtm.json", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.Ordinal).ToList();

                foreach (string name in difficultyNames)
                {
                    BeatmapDifficulty? diff;
                    string sourceFileSha256;
                    try
                    {
                        diff = Cleaned(Deserialize<BeatmapDifficulty>(files.Find(name)!, out sourceFileSha256));
                    }
                    catch (JsonException ex)
                    {
                        Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_INVALID: skipped {name} in {rtmFilePath}: {ex.Message}");
                        continue;
                    }
                    if (diff == null) continue;

                    diff.ParentSet = set;
                    diff.EntryName = name;
                    diff.SourceFileSha256 = sourceFileSha256;
                    diff.ReadingVersion = ChartReading.Version;
                    diff.SourceChart = "";
                    diff.BackgroundEntryName = FindEntry(files, diff.BgFile)?.Name ?? set.BackgroundEntryName;
                    ApplyOwnSong(set, diff, files, set.AudioEntryName);
                    diff.Summarize();
                    NotesIdentity.Give(diff);
                    diff.RatingHash = RatingHash.Of(diff, set.Meta);
                    // New lists, since a cleared one keeps room for every note.
                    diff.Notes = new List<HitNote>();
                    diff.TypingSections = new List<TypingSection>();
                    diff.ChartTimingPoints = null;
                    diff.TimingPoints.Clear();
                    diff.IsLoaded = false;
                    set.Difficulties.Add(diff);
                }
                return set;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_ARCHIVE_UNREADABLE: failed to read {rtmFilePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapSet? ReadOrtmArchive(string ortmFilePath)
        {
            try
            {
                string fullPath = Path.GetFullPath(ortmFilePath);
                using var files = SongFiles.OpenPackage(fullPath);
                var result = OrtmPackage.Read(files);
                var set = OrtmPackage.ToBeatmapSet(result, fullPath, loadNotes: false);
                set.ArchivePath = fullPath;
                if (string.IsNullOrEmpty(set.FolderPath))
                    set.FolderPath = Path.GetDirectoryName(fullPath) ?? "";
                set.SourceKind = 1;
                set.HasStoryboard = result.HasStoryboard;
                // The package keeps the files themselves and no flag for them.
                set.Meta.HasCustomHitsounds = HitSoundFiles.FindInPackage(files, out _).Count > 0;
                set.Meta.TitleRomanized = result.Map.TitleRomanized ?? "";
                set.Meta.ArtistRomanized = result.Map.ArtistRomanized ?? "";
                set.Meta.Source = result.Map.Source ?? "";
                set.Meta.VideoStartTime = result.Map.VideoStartTicks is long videoTicks ? TimeSpan.FromTicks(videoTicks) : null;
                if (string.IsNullOrEmpty(set.SetKey))
                    set.SetKey = string.IsNullOrEmpty(set.Meta.MapsetId) ? Path.GetFileNameWithoutExtension(fullPath) : set.Meta.MapsetId;
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    var diff = set.Difficulties[i];
                    diff.ParentSet = set;
                    if (string.IsNullOrEmpty(diff.EntryName))
                        diff.EntryName = $"chart:{i}";
                }
                return set;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is CborContentException || ex is FormatException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_ARCHIVE_UNREADABLE: failed to read {ortmFilePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapSet? ReadOszArchive(string oszFilePath)
        {
            var imported = ChartImporterRegistry.Default.ImportFile(oszFilePath);
            if (!imported.Succeeded || imported.Map == null)
            {
                string err = imported.Errors.Count > 0 ? $"{imported.Errors[0].Code}: {imported.Errors[0].Message}" : "no supported charts";
                Console.WriteLine($"[ERROR] ERR_OSZ_ARCHIVE_UNREADABLE: failed to read {oszFilePath}: {err}");
                return null;
            }
            return ExternalFolderChartSource.BuildArchiveBeatmapSet(imported, oszFilePath, loadNotes: false);
        }

        /// <summary>
        /// Reads the notes, typing sections, sounds and timing points of a difficulty from its set's archive or folder.
        /// Returns whether the difficulty is loaded.
        /// </summary>
        public static bool LoadDifficulty(BeatmapDifficulty difficulty)
        {
            if (difficulty.IsLoaded) return true;
            var full = ReadDetached(difficulty);
            if (full == null) return false;

            // The file can hold another chart than when it was listed, so everything that a play is judged and saved by comes
            // from what was read now, the identity too.
            difficulty.ChartHash = full.ChartHash;
            difficulty.FirstTicks = full.FirstTicks;
            difficulty.RatingHash = full.RatingHash;
            difficulty.SourceFileSha256 = full.SourceFileSha256;
            difficulty.ReadingVersion = full.ReadingVersion;
            difficulty.SourceChart = full.SourceChart;
            difficulty.BmsMd5 = full.BmsMd5;
            difficulty.HasNoIdentity = full.HasNoIdentity;
            difficulty.HasUnknownPlayData = full.HasUnknownPlayData;
            difficulty.OverallDifficulty = full.OverallDifficulty;
            difficulty.Mode = full.Mode;
            difficulty.KeyCount = full.KeyCount;
            difficulty.ScratchMask = full.ScratchMask;
            difficulty.TwoHalves = full.TwoHalves;
            difficulty.CustomKeysEnabled = full.CustomKeysEnabled;
            difficulty.NumberRowEnabled = full.NumberRowEnabled;
            difficulty.SpacebarEnabled = full.SpacebarEnabled;
            difficulty.Notes = full.Notes;
            difficulty.TypingSections = full.TypingSections;
            difficulty.TimingPoints = full.TimingPoints;
            difficulty.ScrollVelocities = full.ScrollVelocities;
            difficulty.BeatAnchors = full.BeatAnchors;
            difficulty.ChartTimingPoints = full.ChartTimingPoints;
            difficulty.Sounds = full.Sounds;
            difficulty.BackgroundSounds = full.BackgroundSounds;
            difficulty.PlaysNoMusic = full.PlaysNoMusic;
            difficulty.Summarize();
            difficulty.IsLoaded = true;
            return true;
        }

        /// <summary>
        /// The difficulty with its notes, typing sections and timing points read into a new object, leaving the
        /// library's summary untouched (background rating reads every chart once and must not keep their notes).
        /// A difficulty that is already loaded is returned itself; null when it cannot be read.
        /// </summary>
        public static BeatmapDifficulty? ReadDetached(BeatmapDifficulty difficulty)
        {
            if (difficulty.IsLoaded) return difficulty;
            var set = difficulty.ParentSet;
            if (set == null) return null;
            if (set.StoredFiles != null)
                return ExternalFolderChartSource.LoadDifficultyFromStored(set, difficulty);
            if (set.SourceKind == ExternalFolderSourceKind && !string.IsNullOrEmpty(set.FolderPath))
                return ExternalFolderChartSource.LoadDifficultyFromFolder(set, difficulty);
            if (set.ArchivePath == null)
                return set.SourceKind == ExtractedFolderSourceKind ? ReadDetachedFolder(set, difficulty) : null;
            if (IsOrtmArchive(set.ArchivePath))
                return ReadDetachedOrtm(set, difficulty);
            if (IsOszArchive(set.ArchivePath))
                return ReadDetachedOsz(set, difficulty);
            if (difficulty.EntryName == null) return null;

            try
            {
                using var files = SongFiles.OpenArchive(set.ArchivePath);
                var entry = files.Find(difficulty.EntryName);
                string sourceFileSha256 = "";
                var full = entry == null ? null : Cleaned(Deserialize<BeatmapDifficulty>(entry, out sourceFileSha256));
                if (full == null)
                {
                    Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_MISSING: {difficulty.EntryName} is no longer in {set.ArchivePath}");
                    return null;
                }

                // A stable sort: notes at one time keep their file order, which the rating depends on.
                full.Notes = full.Notes.OrderBy(n => n.StartTime).ToList();
                full.ParentSet = set;
                full.EntryName = difficulty.EntryName;
                full.SourceFileSha256 = sourceFileSha256;
                full.ReadingVersion = ChartReading.Version;
                full.SourceChart = "";
                ApplyOwnSong(set, full, files, set.AudioEntryName);
                full.TimingPoints = new List<TimingPoint>(full.ChartTimingPoints ?? set.TimingPoints);
                full.Summarize();
                NotesIdentity.Give(full);
                full.RatingHash = RatingHash.Of(full, set.Meta);
                full.IsLoaded = true;
                return full;
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_ARCHIVE_UNREADABLE: failed to read {difficulty.EntryName} from {set.ArchivePath}: {ex.Message}");
                return null;
            }
        }

        // Difficulties of one folder can share a name, so the place in the set comes first.
        private static BeatmapDifficulty? ReadDetachedFolder(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            var read = LoadFromDirectory(set.FolderPath);
            if (read == null) return null;

            int index = set.Difficulties.IndexOf(difficulty);
            var full = index >= 0 && index < read.Difficulties.Count && read.Difficulties[index].Name == difficulty.Name
                ? read.Difficulties[index]
                : read.Difficulties.FirstOrDefault(d => d.Name == difficulty.Name);
            if (full == null)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_DIFFICULTY_MISSING: {difficulty.Name} is no longer in {set.FolderPath}");
                return null;
            }
            full.ParentSet = set;
            // The rating takes the timing from the set the difficulty was listed in.
            full.RatingHash = RatingHash.Of(full, set.Meta);
            return full;
        }

        private static BeatmapDifficulty? ReadDetachedOrtm(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int chartIndex = ResolveOrtmChartIndex(set, difficulty);
            if (chartIndex < 0)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_DIFFICULTY_MISSING: could not resolve chart index for {difficulty.Name} in {set.ArchivePath}");
                return null;
            }

            try
            {
                var full = OrtmPackage.LoadDifficulty(set.ArchivePath!, chartIndex, set);
                if (full == null)
                {
                    Console.WriteLine($"[ERROR] ERR_ORTM_DIFFICULTY_MISSING: chart {chartIndex} is no longer in {set.ArchivePath}");
                    return null;
                }

                full.ParentSet = set;
                if (string.IsNullOrEmpty(full.EntryName))
                    full.EntryName = difficulty.EntryName ?? $"chart:{chartIndex}";
                if (full.TimingPoints.Count == 0 && set.TimingPoints.Count > 0)
                    full.TimingPoints = new List<TimingPoint>(set.TimingPoints);
                full.Summarize();
                full.IsLoaded = true;
                return full;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or CborContentException or FormatException)
            {
                Console.WriteLine($"[ERROR] ERR_ORTM_ARCHIVE_UNREADABLE: failed to read chart {chartIndex} from {set.ArchivePath}: {ex.Message}");
                return null;
            }
        }

        private static BeatmapDifficulty? ReadDetachedOsz(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int chartIndex = ResolveOrtmChartIndex(set, difficulty);
            if (chartIndex < 0)
            {
                Console.WriteLine($"[ERROR] ERR_OSZ_DIFFICULTY_MISSING: could not resolve chart index for {difficulty.Name} in {set.ArchivePath}");
                return null;
            }

            var imported = ChartImporterRegistry.Default.ImportFile(set.ArchivePath!);
            if (!imported.Succeeded || imported.Map == null || chartIndex >= imported.Map.Charts.Count)
                return null;

            var loadedSet = ExternalFolderChartSource.BuildArchiveBeatmapSet(imported, set.ArchivePath!, loadNotes: true);
            if (chartIndex >= loadedSet.Difficulties.Count)
                return null;

            var full = loadedSet.Difficulties[chartIndex];
            full.ParentSet = set;
            full.EntryName = difficulty.EntryName ?? $"chart:{chartIndex}";
            full.IsLoaded = true;
            return full;
        }

        private static int ResolveOrtmChartIndex(BeatmapSet set, BeatmapDifficulty difficulty)
        {
            int index = set.Difficulties.IndexOf(difficulty);
            if (index >= 0) return index;

            if (!string.IsNullOrEmpty(difficulty.EntryName))
            {
                for (int i = 0; i < set.Difficulties.Count; i++)
                {
                    if (string.Equals(set.Difficulties[i].EntryName, difficulty.EntryName, StringComparison.Ordinal))
                        return i;
                }

                int sep = difficulty.EntryName.LastIndexOfAny(new[] { ':', '#' });
                string suffix = sep >= 0 ? difficulty.EntryName[(sep + 1)..] : difficulty.EntryName;
                if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                    return parsed;
            }

            return -1;
        }

        /// <summary>
        /// Unpacks an archive set's audio and background images into <c>&lt;mediaRoot&gt;/&lt;set key&gt;/</c> (again
        /// only after the archive changes) and points the set's media paths at them. Folder sets are left as they are.
        /// </summary>
        public static void ExtractMedia(BeatmapSet set, string mediaRoot)
        {
            if (set.SourceKind == ExternalFolderSourceKind || set.ArchivePath == null) return;
            lock (set.MediaLock) ExtractMediaLocked(set, set.ArchivePath, mediaRoot);
        }

        /// <summary>
        /// Unpacks the song of a difficulty that has its own (<see cref="DifficultySong"/>) and points the difficulty at it.
        /// Only the song asked for is unpacked, since a set can hold dozens. A file that is missing or damaged leaves this
        /// difficulty alone without music.
        /// </summary>
        public static void ExtractSong(BeatmapSet set, BeatmapDifficulty? difficulty, string mediaRoot)
        {
            if (difficulty?.Song is not { AudioName: { Length: > 0 } name, AudioMissing: false } song
                || set?.ArchivePath is not { } archivePath
                || set.SourceKind == ExternalFolderSourceKind)
                return;

            lock (set.MediaLock)
            {
                // As with the set's song, one whose archive has gone keeps what was unpacked.
                if (ChartLibrary.ResolveArchiveFile(archivePath) is not { } archive) return;

                // The name on disk holds the archive's size and write time, so a replaced archive never writes over a file a
                // track has open, and two entries of one file name stay two files.
                byte[] identity = SHA256.HashData(Encoding.UTF8.GetBytes($"{name}|{archive.Length}|{archive.LastWriteTimeUtc.Ticks}"));
                string folder = Path.Combine(mediaRoot, SafeFolderName(set.SetKey));
                string rawExt = name.IndexOf('\0') < 0 ? Path.GetExtension(name) : "";
                string ext = rawExt.Length is > 1 and <= 16
                    && rawExt.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-')
                    ? rawExt
                    : "";
                string target = Path.Combine(folder, $"song-{Convert.ToHexStringLower(identity, 0, 6)}{ext}");
                try
                {
                    if (!File.Exists(target))
                    {
                        Directory.CreateDirectory(folder);
                        using var files = SongFiles.OpenArchive(archivePath);
                        if (IsOrtmArchive(archivePath))
                            OrtmPackage.TryExtractAsset(files, name, target);
                        else if (FindEntry(files, name) is { } entry)
                            SongFiles.Extract(entry, target, PackageArchive.MaxUnpackedBytes);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    Console.WriteLine($"[WARN] ERR_RTM_SONG_UNREADABLE: failed to unpack {name} of {archivePath}: {ex.Message}");
                }
                song.AudioPath = File.Exists(target) ? target : null;
            }
        }

        /// <summary>
        /// Unpacks only a set's background images (no audio, a few hundred kilobytes rather than megabytes), for the song
        /// list's thumbnails, and points the set's background paths at them. Files already on disk are kept. Safe to call
        /// from a worker thread while the same set is being selected.
        /// </summary>
        public static void ExtractBackgrounds(BeatmapSet set, string mediaRoot)
        {
            if (set.SourceKind == ExternalFolderSourceKind || set.ArchivePath == null) return;
            lock (set.MediaLock)
            {
                string folder = Path.Combine(mediaRoot, SafeFolderName(set.SetKey));
                string? OnDisk(string? entryName) => string.IsNullOrEmpty(entryName) ? null : Path.Combine(folder, Path.GetFileName(entryName));
                var wanted = new[] { set.BackgroundEntryName }.Concat(set.Difficulties.Select(d => d.BackgroundEntryName))
                    .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
                try
                {
                    var missing = wanted.Where(n => !File.Exists(OnDisk(n))).ToList();
                    if (missing.Count > 0)
                    {
                        Directory.CreateDirectory(folder);
                        using var files = SongFiles.OpenArchive(set.ArchivePath);
                        foreach (var name in missing)
                        {
                            // A package's entry that cannot be read leaves the others to be unpacked.
                            if (IsOrtmArchive(set.ArchivePath))
                                OrtmPackage.TryExtractAsset(files, name!, OnDisk(name)!);
                            else if (files.Find(name) is { } entry)
                                SongFiles.Extract(entry, OnDisk(name)!, PackageArchive.MaxUnpackedBytes);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_RTM_BACKGROUND_UNREADABLE: failed to unpack the art of {set.ArchivePath}: {ex.Message}");
                    return;
                }

                set.BackgroundFilePath = OnDisk(set.BackgroundEntryName) is { } background && File.Exists(background) ? background : null;
                foreach (var diff in set.Difficulties)
                    diff.BackgroundFilePath = OnDisk(diff.BackgroundEntryName) is { } path && File.Exists(path) ? path : set.BackgroundFilePath;
            }
        }

        private static void ExtractMediaLocked(BeatmapSet set, string archivePath, string mediaRoot)
        {
            string folder = Path.Combine(mediaRoot, SafeFolderName(set.SetKey));
            string stampPath = Path.Combine(folder, ExtractionStampFile);
            var archive = ChartLibrary.ResolveArchiveFile(archivePath);
            // A set whose archive was deleted, or whose drive was unplugged while the game runs, keeps the media it has.
            if (archive == null)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_MEDIA_UNREADABLE: {archivePath} no longer exists");
                return;
            }

            string stamp = $"{archive.Length}:{archive.LastWriteTimeUtc.Ticks}";
            var wanted = new[] { set.AudioEntryName, set.BackgroundEntryName }
                .Concat(set.Difficulties.Select(d => d.BackgroundEntryName))
                .Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();

            // Only the entry's file name is used on disk, so an entry name cannot leave the folder.
            string? OnDisk(string? entryName) => string.IsNullOrEmpty(entryName) ? null : Path.Combine(folder, Path.GetFileName(entryName));

            try
            {
                bool fresh = File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp && wanted.All(n => File.Exists(OnDisk(n)));
                if (!fresh)
                {
                    Directory.CreateDirectory(folder);
                    DeleteUnfinished(folder);
                    bool stale = File.Exists(stampPath) && File.ReadAllText(stampPath) != stamp;
                    using var files = SongFiles.OpenArchive(archivePath);
                    foreach (var name in wanted)
                    {
                        string target = OnDisk(name)!;
                        // Thumbnails may have unpacked this art without a stamp, and the draw thread may be decoding it:
                        // rewriting an open file fails on Windows and hands a reader a truncated image elsewhere.
                        if (IsOrtmArchive(archivePath))
                        {
                            if (!stale && File.Exists(target) && new FileInfo(target).Length > 0) continue;
                            OrtmPackage.TryExtractAsset(files, name!, target);
                        }
                        else
                        {
                            var entry = files.Find(name);
                            if (entry == null || (!stale && File.Exists(target) && new FileInfo(target).Length == entry.Length)) continue;
                            SongFiles.Extract(entry, target, PackageArchive.MaxUnpackedBytes);
                        }
                    }
                    File.WriteAllText(stampPath, stamp);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ERROR] ERR_RTM_MEDIA_UNREADABLE: failed to unpack media of {set.ArchivePath}: {ex.Message}");
                return;
            }

            set.AudioFilePath = OnDisk(set.AudioEntryName) is { } audio && File.Exists(audio) ? audio : null;
            set.BackgroundFilePath = OnDisk(set.BackgroundEntryName) is { } background && File.Exists(background) ? background : null;
            foreach (var diff in set.Difficulties)
            {
                diff.BackgroundFilePath = OnDisk(diff.BackgroundEntryName) is { } path && File.Exists(path) ? path : set.BackgroundFilePath;
            }
        }

        // A game that is killed while it unpacks leaves its half written copy behind. One that cannot be deleted, such as one
        // another program holds, stays and keeps nothing from being unpacked.
        private static void DeleteUnfinished(string folder)
        {
            foreach (string left in Directory.GetFiles(folder, "*.tmp"))
            {
                try
                {
                    File.Delete(left);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Console.WriteLine($"[WARN] ERR_SONG_FILE_CLEANUP_FAILED: {left}: {ex.Message}");
                }
            }
        }

        /// <summary>An entry named by a chart: by its name, or by file name when the chart drops a folder prefix.</summary>
        private static SongFile? FindEntry(ISongFiles files, string? name) => files.Find(name) ?? files.FindByFileName(name);

        private static bool HasExtension(string name, string[] extensions) =>
            extensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase));

        private static T? Deserialize<T>(SongFile entry)
        {
            using var reader = new StreamReader(entry.OpenRead(ChartImportUtilities.MaxRhythmTyperFileBytes));
            return RtmJson.Read<T>(reader);
        }

        private static T? Deserialize<T>(SongFile entry, out string sourceFileSha256)
        {
            byte[] rawBytes = entry.ReadAll(ChartImportUtilities.MaxRhythmTyperFileBytes);
            sourceFileSha256 = ChartReading.Sha256Of(rawBytes);
            using var reader = new StreamReader(new MemoryStream(rawBytes, writable: false));
            return RtmJson.Read<T>(reader);
        }

        // A list can hold a null where an entry should be, which nothing that walks the list expects.
        private static BeatmapMeta Cleaned(BeatmapMeta? meta)
        {
            meta ??= new BeatmapMeta();
            meta.TimingPoints.RemoveAll(point => point == null);
            meta.Difficulties.RemoveAll(difficulty => difficulty == null);
            meta.BackgroundFiles.RemoveAll(file => file == null);
            return meta;
        }

        private static BeatmapDifficulty? Cleaned(BeatmapDifficulty? difficulty)
        {
            if (difficulty == null) return null;
            difficulty.Notes ??= new List<HitNote>();
            difficulty.Notes.RemoveAll(note => note == null);
            difficulty.TypingSections ??= new List<TypingSection>();
            difficulty.TypingSections.RemoveAll(section => section == null);
            // The value of a file that states none: with NaN or infinity no list and no play could be saved.
            if (!double.IsFinite(difficulty.OverallDifficulty)) difficulty.OverallDifficulty = 5.0;
            // In .rtm files, customKeysEnabled gates stale numberRowEnabled/spacebarEnabled flags, while notes that
            // actually use number-row or spacebar keys keep those variations enabled even when customKeysEnabled is false.
            if (!difficulty.CustomKeysEnabled)
            {
                difficulty.NumberRowEnabled = false;
                difficulty.SpacebarEnabled = false;
            }
            // TODO(#24): the converter does not know mines and takes one for a tap. As long as it does, so does this, or
            // a map would play one way before it is converted and another way after. The keyboard has no rolls at all.
            foreach (HitNote note in difficulty.Notes)
            {
                if (note.Type is NoteType.Mine or NoteType.Roll) note.TypeString = "tap";
                if (FormatKeys.TryFromRhythmTyper(note.Key, out byte keyNum))
                {
                    if (keyNum >= 30 && keyNum <= 39) difficulty.NumberRowEnabled = true;
                    else if (keyNum == FormatKeys.SpaceKey) difficulty.SpacebarEnabled = true;
                }
            }
            return difficulty;
        }

        private static string SafeFolderName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim('.', ' ');
            return safe.Length == 0 ? "set" : safe;
        }

        /// <summary>
        /// Difficulty files in the order meta.json lists them; every *.rtm.json (by name) when it lists
        /// none that exist.
        /// </summary>
        private static IEnumerable<SongFile> DifficultyFiles(ISongFiles files, BeatmapMeta meta)
        {
            var listed = meta.Difficulties
                .Select(d => files.Find(d.Filename))
                .OfType<SongFile>()
                .DistinctBy(file => file.Name)
                .ToList();

            if (listed.Count > 0) return listed;
            return files.Names
                .Where(name => name.EndsWith(".rtm.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => files.Find(name)!);
        }

        // The names come from a public catalogue; one that would leave the set's folder finds nothing.
        private static SongFile? FirstExistingFile(ISongFiles files, IEnumerable<string?> fileNames) =>
            fileNames.Select(files.Find).FirstOrDefault(file => file != null);

        private static SongFile? FirstFileMatching(ISongFiles files, string[] extensions)
        {
            foreach (string extension in extensions)
            {
                string? found = files.Names
                    .Where(name => name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (found != null) return files.Find(found);
            }
            return null;
        }
    }
}
