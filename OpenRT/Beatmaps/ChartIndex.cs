using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Beatmaps
{
    /// <summary>A difficulty as the index stores it: everything the song list shows, no notes.</summary>
    public class DifficultySummary
    {
        [JsonProperty("entry")] public string EntryName { get; set; } = "";
        [JsonProperty("diffId")] public string DiffId { get; set; } = "";
        [JsonProperty("name")] public string Name { get; set; } = "";
        [JsonProperty("od")] public double OverallDifficulty { get; set; }
        [JsonProperty("stars")] public double StarRating { get; set; }
        [JsonProperty("starsNC")] public double? StarRatingNC { get; set; }
        [JsonProperty("starsHT")] public double? StarRatingHT { get; set; }
        [JsonProperty("bgFile")] public string? BgFile { get; set; }
        [JsonProperty("bgEntry")] public string? BackgroundEntryName { get; set; }
        [JsonProperty("numberRow")] public bool NumberRowEnabled { get; set; }
        [JsonProperty("spacebar")] public bool SpacebarEnabled { get; set; }
        [JsonProperty("customKeys")] public bool CustomKeysEnabled { get; set; }
        [JsonProperty("notes")] public int NoteCount { get; set; }
        [JsonProperty("taps")] public int TapCount { get; set; }
        [JsonProperty("holds")] public int HoldCount { get; set; }
        [JsonProperty("catches")] public int CatchCount { get; set; }
        [JsonProperty("mines")] public int MineCount { get; set; }
        [JsonProperty("typing")] public int TypingSectionCount { get; set; }
        [JsonProperty("mode")] public GameMode Mode { get; set; } = GameMode.Typing;
        [JsonProperty("keyCount")] public int KeyCount { get; set; } = FormatKeys.KeyCount;
        [JsonProperty("scratchMask")] public ulong ScratchMask { get; set; }
        /// <summary>See <see cref="BeatmapDifficulty.TwoHalves"/>.</summary>
        [JsonProperty("twoHalves")] public bool TwoHalves { get; set; }
        /// <summary>Written in .NET's constant time span format, which keeps every tick.</summary>
        [JsonProperty("length")] public TimeSpan Length { get; set; }
        [JsonProperty("chartHash")] public string ChartHash { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.EarlierChartHash"/>; charts of song folders and .osz archives can have one.</summary>
        [JsonIgnore] public string EarlierChartHash { get; set; } = "";
    }

    /// <summary>Whether a song the library remembers can be listed.</summary>
    public enum StoredSongState
    {
        /// <summary>The song was where it is remembered when the library was last read.</summary>
        Here = 0,

        /// <summary>The song was not found. Everything remembered about it stays.</summary>
        Missing = 1,

        /// <summary>The song's files were read and hold no song.</summary>
        Unreadable = 2
    }

    /// <summary>
    /// One song as it is remembered. An archive stays valid while the file keeps its size and write time, a song folder
    /// while it keeps its <see cref="Stamp"/>. For a song folder the audio, background and video names are relative to it.
    /// </summary>
    public class ChartIndexEntry
    {
        [JsonProperty("length")] public long Length { get; set; }
        [JsonProperty("writeTicks")] public long WriteTicks { get; set; }
        [JsonProperty("setKey")] public string SetKey { get; set; } = "";
        [JsonProperty("sourceKind")] public int SourceKind { get; set; }
        [JsonProperty("hasStoryboard")] public bool HasStoryboard { get; set; }
        [JsonProperty("meta")] public BeatmapMeta Meta { get; set; } = new();
        [JsonProperty("audioEntry")] public string? AudioEntryName { get; set; }
        [JsonProperty("bgEntry")] public string? BackgroundEntryName { get; set; }
        [JsonProperty("difficulties")] public List<DifficultySummary> Difficulties { get; set; } = new();

        // The fields below are kept by the database only; the legacy index knows archives and none of them.
        [JsonIgnore] public bool IsFolder { get; set; }
        [JsonIgnore] public StoredSongState State { get; set; }
        [JsonIgnore] public string Stamp { get; set; } = "";
        /// <summary>The build of the game that read the song.</summary>
        [JsonIgnore] public string ReadBy { get; set; } = "";
        [JsonIgnore] public bool AudioIsKeySound { get; set; }
        [JsonIgnore] public string? VideoEntryName { get; set; }

        public static ChartIndexEntry From(BeatmapSet set, FileInfo archive) =>
            From(set, archive.Length, archive.LastWriteTimeUtc.Ticks);

        internal static ChartIndexEntry From(BeatmapSet set, long length, long writeTicks)
        {
            var entry = Summarize(set);
            entry.Length = length;
            entry.WriteTicks = writeTicks;
            return entry;
        }

        /// <summary>The entry of a song folder, whose files are named relative to it.</summary>
        public static ChartIndexEntry FromFolder(BeatmapSet set)
        {
            string? InFolder(string? path) =>
                string.IsNullOrEmpty(path) ? null : Path.GetRelativePath(set.FolderPath, path).Replace(Path.DirectorySeparatorChar, '/');

            var entry = Summarize(set);
            entry.IsFolder = true;
            entry.AudioIsKeySound = set.AudioIsKeySound;
            entry.AudioEntryName = InFolder(set.AudioFilePath);
            entry.BackgroundEntryName = InFolder(set.BackgroundFilePath);
            entry.VideoEntryName = InFolder(set.VideoFilePath);
            for (int i = 0; i < entry.Difficulties.Count; i++)
                entry.Difficulties[i].BackgroundEntryName = InFolder(set.Difficulties[i].BackgroundFilePath);
            return entry;
        }

        private static ChartIndexEntry Summarize(BeatmapSet set) => new()
        {
            SetKey = set.SetKey,
            SourceKind = set.SourceKind,
            HasStoryboard = set.HasStoryboard,
            Meta = set.Meta,
            AudioEntryName = set.AudioEntryName,
            BackgroundEntryName = set.BackgroundEntryName,
            Difficulties = set.Difficulties.Select(d => new DifficultySummary
            {
                EntryName = d.EntryName ?? "",
                DiffId = d.DiffId,
                Name = d.Name,
                ChartHash = d.ChartHash ?? "",
                EarlierChartHash = d.EarlierChartHash,
                OverallDifficulty = d.OverallDifficulty,
                StarRating = d.StarRating,
                StarRatingNC = d.StarRatingNC,
                StarRatingHT = d.StarRatingHT,
                BgFile = d.BgFile,
                BackgroundEntryName = d.BackgroundEntryName,
                NumberRowEnabled = d.NumberRowEnabled,
                SpacebarEnabled = d.SpacebarEnabled,
                CustomKeysEnabled = d.CustomKeysEnabled,
                NoteCount = d.NoteCount,
                TapCount = d.TapCount,
                HoldCount = d.HoldCount,
                CatchCount = d.CatchCount,
                MineCount = d.MineCount,
                TypingSectionCount = d.TypingSectionCount,
                Mode = d.Mode,
                KeyCount = d.KeyCount,
                ScratchMask = d.ScratchMask,
                TwoHalves = d.TwoHalves,
                Length = d.Length
            }).ToList()
        };

        /// <summary>
        /// The set this entry describes, with summaries only (notes load on selection), for the archive or song folder at
        /// <paramref name="path"/>.
        /// </summary>
        public BeatmapSet ToSet(string path)
        {
            string? InFolder(string? name) =>
                IsFolder && !string.IsNullOrEmpty(name) ? Path.Combine(path, name.Replace('/', Path.DirectorySeparatorChar)) : null;

            var set = new BeatmapSet
            {
                ArchivePath = IsFolder ? null : path,
                ListedFile = IsFolder ? null : (Length, WriteTicks),
                FolderPath = IsFolder ? path : Path.GetDirectoryName(path) ?? "",
                SetKey = SetKey,
                SourceKind = SourceKind,
                HasStoryboard = HasStoryboard,
                Meta = Meta,
                AudioIsKeySound = AudioIsKeySound,
                AudioFilePath = InFolder(AudioEntryName),
                BackgroundFilePath = InFolder(BackgroundEntryName),
                VideoFilePath = InFolder(VideoEntryName),
                AudioEntryName = IsFolder ? null : AudioEntryName,
                BackgroundEntryName = IsFolder ? null : BackgroundEntryName,
                TimingPoints = RtmParser.TimingPointsFor(Meta)
            };
            foreach (var s in Difficulties)
            {
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    ParentSet = set,
                    // A difficulty of an extracted folder has no entry name, and its ratings are keyed by its own name.
                    EntryName = string.IsNullOrEmpty(s.EntryName) ? null : s.EntryName,
                    DiffId = s.DiffId,
                    Name = s.Name,
                    ChartHash = s.ChartHash ?? "",
                    EarlierChartHash = s.EarlierChartHash,
                    OverallDifficulty = s.OverallDifficulty,
                    StarRating = s.StarRating,
                    StarRatingNC = s.StarRatingNC,
                    StarRatingHT = s.StarRatingHT,
                    BgFile = s.BgFile,
                    BackgroundEntryName = IsFolder ? null : s.BackgroundEntryName,
                    BackgroundFilePath = InFolder(s.BackgroundEntryName),
                    NumberRowEnabled = s.NumberRowEnabled,
                    SpacebarEnabled = s.SpacebarEnabled,
                    CustomKeysEnabled = s.CustomKeysEnabled,
                    NoteCount = s.NoteCount,
                    TapCount = s.TapCount,
                    HoldCount = s.HoldCount,
                    CatchCount = s.CatchCount,
                    MineCount = s.MineCount,
                    TypingSectionCount = s.TypingSectionCount,
                    Mode = s.Mode,
                    KeyCount = s.Mode == GameMode.Typing && s.KeyCount <= 0 ? FormatKeys.KeyCount : s.KeyCount,
                    ScratchMask = s.ScratchMask,
                    TwoHalves = s.TwoHalves,
                    Length = s.Length,
                    IsLoaded = false
                });
            }
            return set;
        }
    }

    /// <summary>
    /// What the chart archives contain, cached in one file so later launches do not reopen every archive.
    /// An entry is reused while its archive keeps the same size and write time; a version change in this
    /// format discards the whole file.
    /// </summary>
    public sealed class ChartIndex
    {
        public const int CurrentVersion = 4;

        [JsonProperty("version")] public int Version { get; set; } = CurrentVersion;

        /// <summary>Entries by full archive path.</summary>
        [JsonProperty("entries")] public Dictionary<string, ChartIndexEntry> Entries { get; set; } = new(StringComparer.Ordinal);

        [JsonIgnore] public bool Changed { get; private set; }

        public static ChartIndex Load(string path)
        {
            if (!File.Exists(path)) return new ChartIndex();
            try
            {
                var index = JsonConvert.DeserializeObject<ChartIndex>(File.ReadAllText(path));
                if (index != null)
                {
                    if (index.Version == CurrentVersion)
                    {
                        index.Entries ??= new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
                        return index;
                    }
                    if (index.Version == 3)
                    {
                        index.Entries ??= new Dictionary<string, ChartIndexEntry>(StringComparer.Ordinal);
                        foreach (var entry in index.Entries.Values)
                        {
                            if (entry?.Difficulties == null) continue;
                            foreach (var diff in entry.Difficulties)
                            {
                                if (diff == null) continue;
                                if (diff.Mode == GameMode.Typing && diff.KeyCount <= 0)
                                    diff.KeyCount = FormatKeys.KeyCount;
                            }
                        }
                        index.Version = CurrentVersion;
                        index.Changed = true;
                        return index;
                    }
                }
                Console.WriteLine($"[INFO] chart index {path} is from another version; rebuilding");
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_CHART_INDEX_UNREADABLE: {path}: {ex.Message}; rebuilding");
            }
            return new ChartIndex { Changed = true };
        }

        /// <summary>Writes the index (to a temporary file first, so a crash never leaves half a file).</summary>
        public void Save(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, JsonConvert.SerializeObject(this));
                FileReplacement.Move(temporary, path, overwrite: true);
                Changed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[WARN] ERR_CHART_INDEX_UNWRITABLE: {path}: {ex.Message}");
            }
        }

        /// <summary>The set in <paramref name="archivePath"/>: from the index when the file is unchanged, otherwise read again.</summary>
        public BeatmapSet? Get(string archivePath)
        {
            string key = Path.GetFullPath(archivePath);
            var info = ChartLibrary.ResolveArchiveFile(key);
            if (info == null) return null;

            if (Entries.TryGetValue(key, out var entry) && entry.Length == info.Length && entry.WriteTicks == info.LastWriteTimeUtc.Ticks)
                return entry.ToSet(key);

            var set = RtmParser.ReadArchive(key);
            Changed = true;
            if (set == null)
            {
                Entries.Remove(key);
                return null;
            }
            Entries[key] = ChartIndexEntry.From(set, info);
            return set;
        }

        /// <summary>Drops entries for archives that are no longer in any chart folder.</summary>
        public void Prune(ISet<string> present)
        {
            foreach (var key in Entries.Keys.Where(k => !present.Contains(k)).ToList())
            {
                Entries.Remove(key);
                Changed = true;
            }
        }
    }
}
