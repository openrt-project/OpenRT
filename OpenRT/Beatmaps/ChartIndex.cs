using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Formats;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Beatmaps
{
    /// <summary>A difficulty as the library remembers it: everything the song list shows, no notes.</summary>
    public class DifficultySummary
    {
        public string EntryName { get; set; } = "";
        public string DiffId { get; set; } = "";
        public string Name { get; set; } = "";
        public double OverallDifficulty { get; set; }
        public double StarRating { get; set; }
        public double? StarRatingNC { get; set; }
        public double? StarRatingHT { get; set; }
        public string? BgFile { get; set; }
        public string? BackgroundEntryName { get; set; }
        public bool NumberRowEnabled { get; set; }
        public bool SpacebarEnabled { get; set; }
        public bool CustomKeysEnabled { get; set; }
        public int NoteCount { get; set; }
        public int TapCount { get; set; }
        public int HoldCount { get; set; }
        public int CatchCount { get; set; }
        public int MineCount { get; set; }
        public int RollCount { get; set; }
        public int TypingSectionCount { get; set; }
        public GameMode Mode { get; set; } = GameMode.Typing;
        public int KeyCount { get; set; } = FormatKeys.KeyCount;
        public ulong ScratchMask { get; set; }
        /// <summary>See <see cref="BeatmapDifficulty.TwoHalves"/>.</summary>
        public bool TwoHalves { get; set; }
        public TimeSpan Length { get; set; }
        /// <summary>See <see cref="BeatmapDifficulty.ChartHash"/>.</summary>
        public string ChartHash { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.FirstTicks"/>.</summary>
        public long FirstTicks { get; set; }
        /// <summary>See <see cref="BeatmapDifficulty.RatingHash"/>.</summary>
        public string RatingHash { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.SourceFileSha256"/>.</summary>
        public string SourceFileSha256 { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.ReadingVersion"/>.</summary>
        public string ReadingVersion { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.SourceChart"/>.</summary>
        public string SourceChart { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.BmsMd5"/>.</summary>
        public string BmsMd5 { get; set; } = "";
        /// <summary>See <see cref="BeatmapDifficulty.Song"/>; a song folder's files are named relative to it.</summary>
        public DifficultySong? Song { get; set; }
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
    /// while it keeps its <see cref="Stamp"/>, and so does a song of <see cref="StoredFiles"/>. For both, the audio, background
    /// and video names are those inside the song.
    /// </summary>
    public class ChartIndexEntry
    {
        public long Length { get; set; }
        public long WriteTicks { get; set; }
        public string SetKey { get; set; } = "";
        public int SourceKind { get; set; }
        public bool HasStoryboard { get; set; }
        public BeatmapMeta Meta { get; set; } = new();
        public string? AudioEntryName { get; set; }
        public string? BackgroundEntryName { get; set; }
        public List<DifficultySummary> Difficulties { get; set; } = new();

        /// <summary>Whether the song is not one archive file: a folder, or a song of <see cref="StoredFiles"/>.</summary>
        public bool IsFolder { get; set; }

        /// <summary>The files of a song of an osu!lazer library; null for every other song.</summary>
        public LazerSongFiles? StoredFiles { get; set; }

        public StoredSongState State { get; set; }
        /// <summary>Deterministic 64-bit fingerprint of a song folder's entries, or 0 for an archive.</summary>
        public long Stamp { get; set; }
        /// <summary>Primary key of the <c>chart_readers</c> row that read this song, or null when unset.</summary>
        public long? ReaderKey { get; set; }
        /// <summary>Reader descriptor resolved into <see cref="ReaderKey"/> when this entry is written to SQLite.</summary>
        internal ChartReaderSpec? ReaderSpec { get; set; }
        public bool AudioIsKeySound { get; set; }
        public string? VideoEntryName { get; set; }

        public static ChartIndexEntry From(BeatmapSet set, FileInfo archive) =>
            From(set, archive.Length, archive.LastWriteTimeUtc.Ticks);

        internal static ChartIndexEntry From(BeatmapSet set, long length, long writeTicks)
        {
            var entry = Summarize(set);
            entry.Length = length;
            entry.WriteTicks = writeTicks;
            return entry;
        }

        /// <summary>The entry of a song folder or of a song of <see cref="BeatmapSet.StoredFiles"/>, with the names inside the song.</summary>
        public static ChartIndexEntry FromFolder(BeatmapSet set)
        {
            string? InFolder(string? path) =>
                string.IsNullOrEmpty(path) ? null
                : set.StoredFiles is { } stored ? stored.NameOf(path)
                : Path.GetRelativePath(set.FolderPath, path).Replace(Path.DirectorySeparatorChar, '/');

            var entry = Summarize(set);
            entry.IsFolder = true;
            entry.StoredFiles = set.StoredFiles;
            entry.AudioIsKeySound = set.AudioIsKeySound;
            entry.AudioEntryName = InFolder(set.AudioFilePath);
            entry.BackgroundEntryName = InFolder(set.BackgroundFilePath);
            entry.VideoEntryName = InFolder(set.VideoFilePath);
            for (int i = 0; i < entry.Difficulties.Count; i++)
            {
                entry.Difficulties[i].BackgroundEntryName = InFolder(set.Difficulties[i].BackgroundFilePath);
                if (set.Difficulties[i].Song is { AudioName.Length: > 0, AudioPath: null } song && !song.AudioMissing)
                {
                    var copy = song.Copy();
                    copy.AudioMissing = true;
                    entry.Difficulties[i].Song = copy;
                }
            }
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
                FirstTicks = d.FirstTicks,
                RatingHash = d.RatingHash ?? "",
                SourceFileSha256 = d.SourceFileSha256 ?? "",
                ReadingVersion = d.ReadingVersion ?? "",
                SourceChart = d.SourceChart ?? "",
                BmsMd5 = d.BmsMd5 ?? "",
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
                RollCount = d.RollCount,
                TypingSectionCount = d.TypingSectionCount,
                Mode = d.Mode,
                KeyCount = d.KeyCount,
                ScratchMask = d.ScratchMask,
                TwoHalves = d.TwoHalves,
                Length = d.Length,
                Song = d.Song
            }).ToList()
        };

        /// <summary>
        /// The set this entry describes, with summaries only (notes load on selection), for the archive or song folder at
        /// <paramref name="path"/>, or the song of <see cref="StoredFiles"/>.
        /// </summary>
        public BeatmapSet ToSet(string path)
        {
            string? InFolder(string? name) =>
                !IsFolder || string.IsNullOrEmpty(name) ? null
                : StoredFiles != null ? StoredFiles.PathOf(name)
                : Path.Combine(path, name.Replace('/', Path.DirectorySeparatorChar));

            var set = new BeatmapSet
            {
                ArchivePath = IsFolder ? null : path,
                ListedFile = IsFolder ? null : (Length, WriteTicks),
                FolderPath = StoredFiles != null ? "" : IsFolder ? path : Path.GetDirectoryName(path) ?? "",
                StoredFiles = StoredFiles,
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
                    FirstTicks = s.FirstTicks,
                    RatingHash = s.RatingHash ?? "",
                    SourceFileSha256 = s.SourceFileSha256 ?? "",
                    ReadingVersion = s.ReadingVersion ?? "",
                    SourceChart = s.SourceChart ?? "",
                    BmsMd5 = s.BmsMd5 ?? "",
                    HasNoIdentity = string.IsNullOrEmpty(s.ChartHash),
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
                    RollCount = s.RollCount,
                    TypingSectionCount = s.TypingSectionCount,
                    Mode = s.Mode,
                    KeyCount = s.Mode == GameMode.Typing && s.KeyCount <= 0 ? FormatKeys.KeyCount : s.KeyCount,
                    ScratchMask = s.ScratchMask,
                    TwoHalves = s.TwoHalves,
                    Length = s.Length,
                    Song = SongAt(s.Song, InFolder),
                    IsLoaded = false
                });
            }
            return set;
        }

        // A copy, since the paths belong to the set and not to what is remembered of it.
        private static DifficultySong? SongAt(DifficultySong? stored, Func<string?, string?> inFolder)
        {
            if (stored == null) return null;
            var song = stored.Copy();
            song.AudioPath = song.AudioMissing ? null : inFolder(song.AudioName);
            song.ClipPath = inFolder(song.ClipName);
            return song;
        }
    }
}
