using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Library.OsuLazer;

namespace OpenRT.Beatmaps
{
    public class BeatmapMeta
    {
        [JsonProperty("mapsetId")]
        public string MapsetId { get; set; } = "";

        [JsonProperty("songName")]
        public string SongName { get; set; } = "Unknown Title";

        [JsonProperty("titleRomanized")]
        public string TitleRomanized { get; set; } = "";

        [JsonProperty("artistName")]
        public string ArtistName { get; set; } = "Unknown Artist";

        [JsonProperty("artistRomanized")]
        public string ArtistRomanized { get; set; } = "";

        [JsonProperty("mapper")]
        public string Mapper { get; set; } = "Unknown Mapper";

        [JsonProperty("source")]
        public string Source { get; set; } = "";

        [JsonProperty("description")]
        public string Description { get; set; } = "";

        [JsonProperty("tags")]
        public string Tags { get; set; } = "";

        [JsonProperty("language")]
        public string Language { get; set; } = "";

        [JsonProperty("explicit")]
        public bool Explicit { get; set; }

        [JsonProperty("bpm")]
        public double Bpm { get; set; } = 120.0;

        /// <summary>Beat-grid anchor, stored in milliseconds; used only when the set has no timing points.</summary>
        [JsonProperty("offset")]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan Offset { get; set; }

        [JsonProperty("audioFile")]
        public string AudioFile { get; set; } = "audio.mp3";

        [JsonProperty("backgroundFiles")]
        public List<string> BackgroundFiles { get; set; } = new();

        [JsonProperty("videoFile")]
        public string? VideoFile { get; set; }

        /// <summary>When the background video starts relative to the song audio, stored in milliseconds.</summary>
        [JsonProperty("videoStartTime")]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? VideoStartTime { get; set; }

        /// <summary>Where the song-select preview starts, stored in milliseconds.</summary>
        [JsonProperty("previewTime")]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan PreviewTime { get; set; }

        [JsonProperty("timingPoints")]
        public List<TimingPoint> TimingPoints { get; set; } = new();

        /// <summary>
        /// Whether the map brings hit sound files. An archive is listed as one that does only when it has at least one the game
        /// takes, by name and size; a map in a folder is taken at its word.
        /// </summary>
        [JsonProperty("hasCustomHitsounds")]
        public bool HasCustomHitsounds { get; set; }

        [JsonProperty("difficulties")]
        public List<BeatmapDiffRef> Difficulties { get; set; } = new();
    }

    public class BeatmapDiffRef
    {
        [JsonProperty("diffId")]
        public string DiffId { get; set; } = "";

        [JsonProperty("name")]
        public string Name { get; set; } = "Normal";

        [JsonProperty("filename")]
        public string? Filename { get; set; }
    }

    public class TimingPoint
    {
        /// <summary>Start of the timing section: <see cref="Offset"/> when the chart gives one, else <see cref="TimeSeconds"/>.</summary>
        [JsonIgnore]
        public TimeSpan Time { get; set; }

        // meta.json stores `time` in seconds and an optional `offset` in milliseconds; when both are
        // present the offset wins, as in the rating calculator.
        [JsonProperty("time")]
        public double? TimeSeconds
        {
            get => timeSeconds;
            // Validated here: Newtonsoft reports a setter's exception as a JsonSerializationException, which the chart
            // readers catch; an exception from the [OnDeserialized] callback escapes them and stops the library loading.
            set
            {
                if (value is double seconds) ChartTime.FromSeconds(seconds);
                timeSeconds = value;
            }
        }

        private double? timeSeconds;

        /// <summary>The section's start when the chart gives it in milliseconds; wins over <see cref="TimeSeconds"/>.</summary>
        [JsonProperty("offset")]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? Offset { get; set; }

        [JsonProperty("bpm")]
        public double Bpm { get; set; } = 120.0;

        [JsonProperty("timeSignature")]
        public int[]? TimeSignature { get; set; } = new[] { 4, 4 };

        [OnDeserialized]
        internal void OnDeserialized(StreamingContext context)
        {
            Time = Offset ?? ChartTime.FromSeconds(TimeSeconds ?? 0.0);
        }
    }

    public class BeatmapDifficulty
    {
        [JsonProperty("diffId")]
        public string DiffId { get; set; } = "";

        [JsonProperty("name")]
        public string Name { get; set; } = "Normal";

        [JsonProperty("overallDifficulty")]
        public double OverallDifficulty { get; set; } = 5.0;

        [JsonProperty("starRating")]
        public double StarRating { get; set; } = 1.0;

        [JsonProperty("bgFile")]
        public string? BgFile { get; set; }

        [JsonProperty("customKeysEnabled")]
        public bool CustomKeysEnabled { get; set; }

        [JsonProperty("numberRowEnabled")]
        public bool NumberRowEnabled { get; set; }

        [JsonProperty("spacebarEnabled")]
        public bool SpacebarEnabled { get; set; }

        [JsonIgnore]
        public GameMode Mode { get; set; } = GameMode.Typing;

        [JsonIgnore]
        public int KeyCount { get; set; } = FormatKeys.KeyCount;

        [JsonIgnore]
        public ulong ScratchMask { get; set; }

        /// <summary>Whether the chart's file says that its lanes form two halves.</summary>
        [JsonIgnore]
        public bool TwoHalves { get; set; }

        /// <summary>
        /// Whether the chart's package says more about how it is played than this version knows. Its notes are then not
        /// known to be all that is judged.
        /// </summary>
        [JsonIgnore]
        public bool HasUnknownPlayData { get; set; }

        /// <summary>The chart's own layout, the one it was made for.</summary>
        [JsonIgnore]
        public KeymodeKey Keymode => KeymodeKey.Own(Mode, KeyCount, ScratchMask, TwoHalves);

        /// <summary>The normalized RhythmTyper keymode variation (30K, 31K, 40K, or 41K) from the chart's key flags.</summary>
        [JsonIgnore]
        public TypingVariation TypingVariation => TypingVariations.Of(NumberRowEnabled, SpacebarEnabled);

        /// <summary>Per-chart scroll-velocity changes (sorted by time), empty when none.</summary>
        [JsonIgnore]
        public List<ScrollVelocityPoint> ScrollVelocities { get; set; } = new();

        /// <summary>Optional per-chart timing point override; null inherits the set's timing points.</summary>
        [JsonIgnore]
        public List<TimingPoint>? ChartTimingPoints { get; set; }

        /// <summary>The chart's effective timing points (sorted by time): per-chart override when present, else the set's timing points.</summary>
        [JsonIgnore]
        public List<TimingPoint> TimingPoints { get; set; } = new();

        /// <summary>
        /// The beat count of a chart read from a source that has one, sorted by time, else null: each timing point then
        /// starts a new beat (see <c>BeatGrid</c>). A chart package does not store it, so it is no part of the identity.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<BeatAnchor>? BeatAnchors { get; set; }

        [JsonProperty("notes", NullValueHandling = NullValueHandling.Include)]
        public List<HitNote> Notes { get; set; } = new();

        [JsonProperty("typingSections", NullValueHandling = NullValueHandling.Include)]
        public List<TypingSection> TypingSections { get; set; } = new();

        /// <summary>
        /// The single sounds the chart is made of, empty when it has none; each note names its own in
        /// <see cref="HitNote.Sound"/>. The list is never changed in place, so copies of the chart share it.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<ChartSound> Sounds { get; set; } = Array.Empty<ChartSound>();

        /// <summary>
        /// The sounds that play by themselves, sorted by time. The list is never changed in place, so copies of the
        /// chart share it.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<BackgroundSound> BackgroundSounds { get; set; } = Array.Empty<BackgroundSound>();

        /// <summary>
        /// The chart is made of its own sounds and has no song file of its own. The set can still name a music file, which
        /// is then another chart's song or one of the sounds and no part of this chart.
        /// </summary>
        [JsonIgnore]
        public bool PlaysNoMusic { get; set; }

        [JsonIgnore]
        public string? BackgroundFilePath { get; set; }

        /// <summary>What the difficulty has of its own song, or null when it is like its set (<see cref="DifficultySong"/>).</summary>
        [JsonIgnore]
        public DifficultySong? Song { get; set; }

        /// <summary>The difficulty's file inside its set's archive (archive sets only).</summary>
        [JsonIgnore]
        public string? EntryName { get; set; }

        /// <summary>The background image inside the set's archive (archive sets only).</summary>
        [JsonIgnore]
        public string? BackgroundEntryName { get; set; }

        /// <summary>
        /// The identity of the chart's notes (<see cref="NotesIdentity.Hash"/>), or empty when it has none. A listed chart has
        /// that of the notes its file held when it was listed, a loaded one that of the notes it holds.
        /// </summary>
        [JsonIgnore]
        public string ChartHash { get; set; } = "";

        /// <summary>
        /// When the first judged note or typing section starts, in chart ticks (<see cref="NotesIdentity.FirstTicks"/>), or 0
        /// for a chart without an identity. Charts with one <see cref="ChartHash"/> are this far apart.
        /// </summary>
        [JsonIgnore]
        public long FirstTicks { get; set; }

        /// <summary>
        /// What a rating reads of the chart and <see cref="ChartHash"/> leaves out (<see cref="OpenRT.Rating.RatingHash"/>), or
        /// empty for a chart without an identity.
        /// </summary>
        [JsonIgnore]
        public string RatingHash { get; set; } = "";

        private volatile object? cachedRatingLookup;

        /// <summary>Fast-path slot cache owned by <see cref="OpenRT.Rating.RatingCache"/> to avoid per-frame key allocations.</summary>
        [JsonIgnore]
        internal object? CachedRatingLookup
        {
            get => cachedRatingLookup;
            set => cachedRatingLookup = value;
        }

        /// <summary>
        /// 64 lowercase hex SHA-256 of the original chart file bytes from which this chart was read, or empty when none was recorded.
        /// </summary>
        [JsonIgnore]
        public string SourceFileSha256 { get; set; } = "";

        /// <summary>
        /// Dated version of the chart reader that turned the source file into notes, or empty when none was recorded.
        /// </summary>
        [JsonIgnore]
        public string ReadingVersion { get; set; } = "";

        /// <summary>
        /// Deterministic selector of which chart inside a multi-chart source file (<c>.sm</c> or <c>.ssc</c>) this chart came from,
        /// or empty for single-chart files.
        /// </summary>
        [JsonIgnore]
        public string SourceChart { get; set; } = "";

        /// <summary>
        /// 32 lowercase hex MD5 of the original BMS/BME/BML/PMS chart file bytes, or empty for other formats.
        /// </summary>
        [JsonIgnore]
        public string BmsMd5 { get; set; } = "";

        /// <summary>
        /// Whether the chart was read and has no identity, because its file says something that no identity can stand for: no
        /// play on it can be saved. Set by <see cref="NotesIdentity.Give(BeatmapDifficulty)"/>.
        /// </summary>
        [JsonIgnore]
        public bool HasNoIdentity { get; set; }

        /// <summary>
        /// Whether <see cref="Notes"/>, <see cref="TypingSections"/>, <see cref="Sounds"/>, <see cref="BackgroundSounds"/>,
        /// <see cref="PlaysNoMusic"/> and <see cref="TimingPoints"/> are filled.
        /// Sets listed from the database start as summaries and load a difficulty when it is selected
        /// (<see cref="RtmParser.LoadDifficulty"/>); the counts below are valid either way.
        /// </summary>
        [JsonIgnore]
        public bool IsLoaded { get; set; } = true;

        [JsonIgnore] public int NoteCount { get; set; }
        [JsonIgnore] public int TapCount { get; set; }
        [JsonIgnore] public int HoldCount { get; set; }
        [JsonIgnore] public int CatchCount { get; set; }
        [JsonIgnore] public int MineCount { get; set; }
        [JsonIgnore] public int RollCount { get; set; }
        [JsonIgnore] public int TypingSectionCount { get; set; }

        /// <summary>Time from the start of the audio to the end of the last note.</summary>
        [JsonIgnore] public TimeSpan Length { get; set; }

        /// <summary>Recomputes the counts and length from the loaded notes and typing sections.</summary>
        public void Summarize()
        {
            int taps = 0, holds = 0, catches = 0, mines = 0, rolls = 0;
            var end = TimeSpan.Zero;
            foreach (var note in Notes)
            {
                switch (note.Type)
                {
                    case NoteType.Hold: holds++; break;
                    case NoteType.Catch: catches++; break;
                    case NoteType.Mine: mines++; break;
                    case NoteType.Roll: rolls++; break;
                    default: taps++; break;
                }
                if (note.EffectiveEndTime > end) end = note.EffectiveEndTime;
            }
            foreach (var section in TypingSections)
            {
                if (section.EndTime > end) end = section.EndTime;
            }

            NoteCount = Notes.Count;
            TapCount = taps;
            HoldCount = holds;
            CatchCount = catches;
            MineCount = mines;
            RollCount = rolls;
            TypingSectionCount = TypingSections.Count;
            Length = end;
        }

        public BeatmapSet? ParentSet { get; set; }

        // What a Rhythm Typer difficulty file says of a song of its own, until RtmParser has read it. The values are taken
        // as written, so that one of an unexpected form never costs a chart that names no song of its own.
        internal RtmSongKeys? RtmSong { get; set; }

        private RtmSongKeys Rtm => RtmSong ??= new RtmSongKeys();

        [JsonProperty("audioFile")] private JToken? RtmAudioFile { set => Rtm.AudioFile = value; }
        [JsonProperty("previewTime")] private JToken? RtmPreviewTime { set => Rtm.PreviewTime = value; }
        [JsonProperty("timingPoints")] private JToken? RtmTimingPoints { set => Rtm.TimingPoints = value; }
        [JsonProperty("bpm")] private JToken? RtmBpm { set => Rtm.Bpm = value; }
        [JsonProperty("offset")] private JToken? RtmOffset { set => Rtm.Offset = value; }
        [JsonProperty("videoFile")] private JToken? RtmVideoFile { set => Rtm.VideoFile = value; }
        [JsonProperty("videoStartTime")] private JToken? RtmVideoStartTime { set => Rtm.VideoStartTime = value; }
    }

    internal sealed class RtmSongKeys
    {
        public JToken? AudioFile, PreviewTime, TimingPoints, Bpm, Offset, VideoFile, VideoStartTime;
    }

    public enum NoteType
    {
        Tap = 0,
        Hold = 1,
        Catch = 2,
        Typing = 3,
        Mine = 4,

        /// <summary>A long note that is kept alive by pressing its key again and again. Mania only.</summary>
        Roll = 5
    }

    public static class NoteTypes
    {
        /// <summary>Whether notes of this type have a length: they start at one time and end at a later one.</summary>
        public static bool HasLength(this NoteType type) => type is NoteType.Hold or NoteType.Roll;
    }

    public class HitNote
    {
        [JsonProperty("key", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmTextConverter))]
        public string Key { get; set; } = "";

        /// <summary>Zero-based lane index for VSRG charts (<c>0..KeyCount-1</c>), or positional key index when populated.</summary>
        [JsonIgnore]
        public byte Column { get; set; }

        /// <summary>
        /// The place of the note in the order the chart is judged in (<see cref="Gameplay.Scoring.JudgingOrder"/>), which mods that move notes
        /// to other lanes keep; 0 on every note of a chart that lists them in that order.
        /// </summary>
        [JsonIgnore]
        public int JudgingRank { get; set; }

        /// <summary>A tap or catch note's time.</summary>
        [JsonProperty("time", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? Time { get; set; }

        [JsonProperty("startTime", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? RawStartTime { get; set; }

        /// <summary>When the note starts: its start time, else its time, else 0.</summary>
        [JsonIgnore]
        public TimeSpan StartTime
        {
            get => RawStartTime ?? Time ?? TimeSpan.Zero;
            set => RawStartTime = value;
        }

        [JsonProperty("endTime", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? EndTime { get; set; }

        /// <summary>Length of a hold, used when the chart gives no end time.</summary>
        [JsonProperty("duration", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(ChartMillisecondsConverter))]
        public TimeSpan? Duration { get; set; }

        [JsonProperty("type", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmTextConverter))]
        public string? TypeString { get; set; } = "tap";

        public NoteType Type => (TypeString ?? "tap").ToLowerInvariant() switch
        {
            "hold" => NoteType.Hold,
            "catch" => NoteType.Catch,
            "typing" => NoteType.Typing,
            "mine" => NoteType.Mine,
            "roll" => NoteType.Roll,
            _ => NoteType.Tap
        };

        /// <summary>A hold whose head only needs the key to be down, not a fresh press.</summary>
        [JsonProperty("catchStart", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmSwitchConverter))]
        public bool CatchStart { get; set; }

        /// <summary>A hold whose tail only needs the key to be down at the end, not a timed release.</summary>
        [JsonProperty("catchEnd", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmSwitchConverter))]
        public bool CatchEnd { get; set; }

        [JsonProperty("hitsound")]
        public NoteHitsound? Hitsound { get; set; }

        [JsonProperty("layer")]
        public string? Layer { get; set; }

        /// <summary>The chart's own sound of this note, or null when it has none.</summary>
        [JsonIgnore]
        public NoteSound? Sound { get; set; }

        /// <summary>When the note ends; a tap ends where it starts.</summary>
        public TimeSpan EffectiveEndTime => EndTime ?? (StartTime + (Duration ?? TimeSpan.Zero));

        public bool Hit { get; set; }
        public bool Missed { get; set; }
        public bool Holding { get; set; }

        /// <summary>Chart milliseconds of the press that hit the note (null until hit); its approach indicator fades from there.</summary>
        [JsonIgnore] public double? HitTimeMs { get; set; }

        /// <summary>Chart milliseconds at which a hit hold was let go (null while held or never hit).</summary>
        [JsonIgnore] public double? ReleaseTimeMs { get; set; }

        /// <summary>The hold was let go too early, which judged it a miss.</summary>
        [JsonIgnore] public bool ReleasedWithMiss { get; set; }

        /// <summary>Clears the judgement state for a new play.</summary>
        public void ResetPlayState()
        {
            Hit = false;
            Missed = false;
            Holding = false;
            HitTimeMs = null;
            ReleaseTimeMs = null;
            ReleasedWithMiss = false;
        }
    }

    /// <summary>
    /// A note's hitsound. Taps and catch notes use <see cref="Volume"/> and <see cref="Sounds"/>;
    /// holds use <see cref="Start"/>, <see cref="Hold"/> and <see cref="End"/>.
    /// </summary>
    public class NoteHitsound
    {
        [JsonProperty("sampleSet")]
        public string? SampleSet { get; set; }

        [JsonProperty("volume")]
        public double? Volume { get; set; }

        [JsonProperty("sounds")]
        public HitsoundSounds? Sounds { get; set; }

        [JsonProperty("start")]
        public HitsoundSample? Start { get; set; }

        [JsonProperty("hold")]
        public HoldLoopSound? Hold { get; set; }

        [JsonProperty("end")]
        public HitsoundSample? End { get; set; }

        /// <summary>
        /// The number of the map's own sound variant, as the chart writes it: anything but a positive whole number stands for
        /// none. A hold's start and end may name another one.
        /// </summary>
        [JsonProperty("index")]
        public object? Index { get; set; }
    }

    public class HitsoundSample
    {
        [JsonProperty("volume")]
        public double? Volume { get; set; }

        [JsonProperty("sounds")]
        public HitsoundSounds? Sounds { get; set; }

        /// <summary>The variant of this part, as <see cref="NoteHitsound.Index"/>; null takes the note's.</summary>
        [JsonProperty("index")]
        public object? Index { get; set; }
    }

    public class HitsoundSounds
    {
        [JsonProperty("hitnormal")]
        public bool HitNormal { get; set; }

        [JsonProperty("hitclap")]
        public bool HitClap { get; set; }

        [JsonProperty("hitwhistle")]
        public bool HitWhistle { get; set; }

        [JsonProperty("hitfinish")]
        public bool HitFinish { get; set; }
    }

    public class HoldLoopSound
    {
        [JsonProperty("volume")]
        public double? Volume { get; set; }

        /// <summary>Sample set of the looping sound played while the hold is down.</summary>
        [JsonProperty("loop")]
        public string? Loop { get; set; }
    }

    public class TypingSection
    {
        [JsonProperty("text", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmTextConverter))]
        public string Text { get; set; } = "";

        [JsonProperty("startTime", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmSectionTimeConverter))]
        public TimeSpan StartTime { get; set; }

        [JsonProperty("endTime", NullValueHandling = NullValueHandling.Include)]
        [JsonConverter(typeof(RtmSectionTimeConverter))]
        public TimeSpan EndTime { get; set; }
    }

    public class BeatmapSet
    {
        /// <summary>The song's folder, or the folder of its archive; empty for a song of <see cref="StoredFiles"/>.</summary>
        public string FolderPath { get; set; } = "";
        public BeatmapMeta Meta { get; set; } = new();
        public List<BeatmapDifficulty> Difficulties { get; set; } = new();
        public string? AudioFilePath { get; set; }
        public string? BackgroundFilePath { get; set; }
        public string? VideoFilePath { get; set; }

        /// <summary>
        /// Whether the audio file is only one of the sounds a key-sounded chart is assembled from, not a recording of the song.
        /// Gameplay plays it all the same; a music player has nothing to play.
        /// </summary>
        public bool AudioIsKeySound { get; set; }

        /// <summary>
        /// How the set's music is to be decoded; null until <see cref="AudioReaders.Of"/> has worked it out. It is boxed
        /// because loads on several threads ask for it, and a reference is never seen half written.
        /// </summary>
        [JsonIgnore] public StrongBox<AudioReader>? AudioReader { get; set; }

        /// <summary>
        /// The archive (.rtm or .ortm) the set is read from in place, or null for an extracted folder. Media paths
        /// stay null until <see cref="RtmParser.ExtractMedia"/> unpacks them.
        /// </summary>
        public string? ArchivePath { get; set; }

        /// <summary>
        /// The size and write time the archive had when the set's summaries were read from it; null for a folder.
        /// </summary>
        [JsonIgnore] public (long Length, long WriteTicks)? ListedFile { get; set; }

        /// <summary>
        /// The files of a song of an osu!lazer library, which has neither a folder nor an archive of its own; else null. They
        /// belong to osu! and are only ever read.
        /// </summary>
        [JsonIgnore] public LazerSongFiles? StoredFiles { get; set; }

        /// <summary>
        /// What tells the set from every other: the path of its archive or folder, or <see cref="LazerSongFiles.Place"/>, where
        /// nothing lies. Empty for a set that is not on the disk.
        /// </summary>
        [JsonIgnore] public string Place =>
            !string.IsNullOrEmpty(ArchivePath) ? ArchivePath : StoredFiles?.Place ?? FolderPath ?? "";

        /// <summary>
        /// Origin of the set: 0 for .rtm archive, 1 for .ortm archive, 2 for extracted folder, 3 for a folder the player added,
        /// 4 for an osu!lazer library.
        /// </summary>
        public int SourceKind { get; set; }

        /// <summary>Whether the package contains a storyboard (<c>storyboard/storyboard.cbor</c>).</summary>
        public bool HasStoryboard { get; set; }

        /// <summary>
        /// Held while the set's media is unpacked: the selected chart and the song list's thumbnails may unpack the same
        /// set from two threads, and two writers of one file corrupt it.
        /// </summary>
        [JsonIgnore] public object MediaLock { get; } = new();

        /// <summary>
        /// Identifies the set across folders: the online mapset id, or without one the file or folder name, or osu!lazer's own ID.
        /// </summary>
        public string SetKey { get; set; } = "";

        public string? AudioEntryName { get; set; }
        public string? BackgroundEntryName { get; set; }

        /// <summary>The set's timing points, sorted, shared by every difficulty without its own.</summary>
        public List<TimingPoint> TimingPoints { get; set; } = new();

        // Just past the start, since a preview time of 0 stands for no place named.
        private const double FromTheStartMs = 0.001;

        /// <summary>
        /// The music file <paramref name="difficulty"/> plays, on disk, or null when there is none. A difficulty that names a
        /// song of its own never falls back to the set's.
        /// </summary>
        public string? AudioFileOf(BeatmapDifficulty difficulty) =>
            difficulty.Song is { AudioName.Length: > 0 } own ? own.AudioPath : AudioFilePath;

        /// <summary>The sound file song select plays for the difficulty in place of its song, or null.</summary>
        public static string? ClipOf(BeatmapDifficulty difficulty) => difficulty.Song?.ClipPath;

        /// <summary>Where song select starts what it plays for the difficulty, in milliseconds; 0 when no place is named.</summary>
        public double PreviewMsOf(BeatmapDifficulty? difficulty)
        {
            var song = difficulty?.Song;
            if (song?.ClipPath != null) return FromTheStartMs;
            return (song is { Id.Length: > 0 } ? song.PreviewTime : Meta.PreviewTime).TotalMilliseconds;
        }

        public string TitleOf(BeatmapDifficulty? difficulty) => difficulty?.Song?.Title ?? Meta.SongName;

        public string ArtistOf(BeatmapDifficulty? difficulty) => difficulty?.Song?.Artist ?? Meta.ArtistName;

        public double BpmOf(BeatmapDifficulty? difficulty) => difficulty?.Song?.Bpm ?? Meta.Bpm;

        /// <summary>
        /// Names the song of <paramref name="difficulty"/> in likes, listens and the music queue: the set key for the set's
        /// own song, which is what sets of one song have always been named by.
        /// </summary>
        public string SongKeyOf(BeatmapDifficulty? difficulty) => SongKey(SetKey, SongIdOf(difficulty));

        /// <summary>The key of the song <paramref name="songId"/> names (<see cref="DifficultySong.Id"/>).</summary>
        public static string SongKey(string setKey, string songId) =>
            songId.Length == 0 ? setKey : $"{setKey}\u001f{songId}";

        /// <summary>The <see cref="DifficultySong.Id"/> of the song of <paramref name="difficulty"/>.</summary>
        public static string SongIdOf(BeatmapDifficulty? difficulty) => difficulty?.Song?.Id ?? "";

        /// <summary>Whether two difficulties of this set are played to one song.</summary>
        public static bool SameSong(BeatmapDifficulty? one, BeatmapDifficulty? other) =>
            string.Equals(SongIdOf(one), SongIdOf(other), StringComparison.Ordinal);

        /// <summary>
        /// Whether song select plays the same for two difficulties of this set, so that moving between them leaves it playing.
        /// </summary>
        public static bool SamePreview(BeatmapDifficulty? one, BeatmapDifficulty? other) =>
            SameSong(one, other) && string.Equals(one?.Song?.ClipPath, other?.Song?.ClipPath, StringComparison.Ordinal);
    }
}
