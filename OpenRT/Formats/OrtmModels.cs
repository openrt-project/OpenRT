using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Text;
using OpenRT.Beatmaps;

namespace OpenRT.Formats
{
    /// <summary>A non-fatal warning or conversion failure reported while reading or converting an <c>.ortm</c> map.</summary>
    public sealed record OrtmDiagnostic(string Code, string Message, string? ChartName = null)
    {
        /// <summary>Set for a failure the screen words itself; <see cref="Message"/> stays the English text of the log.</summary>
        public ImportFault? Fault { get; init; }
    }

    /// <summary>Result of reading and validating an <c>.ortm</c> package.</summary>
    public sealed record OrtmReadResult(
        OrtmMap Map,
        IReadOnlyList<OrtmDiagnostic> Warnings,
        IReadOnlyDictionary<int, byte[]> UnknownMapKeys,
        bool HasStoryboard)
    {
        internal HashSet<string> MissingAssetNames { get; init; } = new(StringComparer.Ordinal);
    }

    /// <summary>Result of converting between Rhythm Typer <c>.rtm</c> and OpenRT <c>.ortm</c> packages.</summary>
    public sealed record OrtmConvertResult(
        OrtmMap? Map,
        IReadOnlyList<OrtmDiagnostic> Warnings,
        IReadOnlyList<OrtmDiagnostic> Errors)
    {
        /// <summary>Whether conversion produced a map with no fatal errors.</summary>
        public bool Succeeded => Map != null && Errors.Count == 0;

        /// <summary>
        /// Whether conversion failed due to a transient I/O or environment fault (such as a locked file, missing
        /// directory, access denial, or full disk) rather than a deterministic chart or archive defect.
        /// </summary>
        public bool IsTransientFailure { get; init; }
    }

    /// <summary>Kind byte stored in the play map's <c>noteKinds</c> column.</summary>
    public enum OrtmNoteKind : byte
    {
        Tap = 0,
        Hold = 1,
        Catch = 2,
        Typing = 3,
        Mine = 4,

        /// <summary>A long note that is kept alive by pressing its key again and again. Mania only.</summary>
        Roll = 5
    }

    public static class OrtmNoteKinds
    {
        /// <summary>Whether notes of this kind have a length, stored in the <c>holdLengths</c> column.</summary>
        public static bool HasLength(this OrtmNoteKind kind) => kind is OrtmNoteKind.Hold or OrtmNoteKind.Roll;
    }

    /// <summary>Bit flags stored in the play map's <c>holdFlags</c> column.</summary>
    [Flags]
    public enum OrtmHoldFlags : byte
    {
        None = 0,
        CatchStart = 1,
        CatchEnd = 2
    }

    /// <summary>
    /// One decoded note from a chart's columnar play data. <paramref name="Sound"/> is what an importer read for
    /// playing; a package does not hold it.
    /// </summary>
    public readonly record struct OrtmNote(
        long StartTicks,
        byte Key,
        OrtmNoteKind Kind = OrtmNoteKind.Tap,
        long HoldLengthTicks = 0,
        OrtmHoldFlags HoldFlags = OrtmHoldFlags.None,
        NoteSound? Sound = null)
    {
        /// <summary>Tick at which the note ends; equals <see cref="StartTicks"/> for a note without a length.</summary>
        public long EndTicks => Kind.HasLength() ? StartTicks + HoldLengthTicks : StartTicks;
    }

    /// <summary>One decoded typing section from a chart's columnar play data.</summary>
    public readonly record struct OrtmTypingSection(long StartTicks, long LengthTicks, string Text)
    {
        /// <summary>Tick at which the typing section ends.</summary>
        public long EndTicks => StartTicks + LengthTicks;
    }

    /// <summary>One scroll-velocity multiplier change stored under play key 12 (<c>scrollVelocities</c>).</summary>
    public readonly record struct OrtmScrollVelocity(long TimeTicks, double Multiplier)
    {
        /// <summary>Timestamp in milliseconds.</summary>
        public double TimeMs => TimeTicks / 10_000.0;
    }

    /// <summary>A tempo section stored under <c>map[17]</c> (<c>timingPoints</c>).</summary>
    public sealed class OrtmTimingPoint
    {
        public long TimeTicks { get; set; }
        public double Bpm { get; set; } = 120.0;
        public int MeterNumerator { get; set; } = 4;
        public int MeterDenominator { get; set; } = 4;
        public double? ExactSeconds { get; set; }
        public bool SecondsOnly { get; set; }
        public Dictionary<int, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        /// <summary>Start of this timing section in seconds for star-rating snap evaluation.</summary>
        public double RatingStartSeconds =>
            SecondsOnly && ExactSeconds.HasValue
                ? ExactSeconds.Value
                : TimeTicks / (double)TimeSpan.TicksPerSecond;
    }

    /// <summary>Discriminant for values preserved in a chart's <c>hitsounds</c> column.</summary>
    public enum OrtmHitsoundValueKind : byte
    {
        Null = 0,
        Boolean = 1,
        Integer = 2,
        UnsignedInteger = 3,
        Float = 4,
        String = 5,
        Bytes = 6,
        Array = 7,
        Map = 8
    }

    /// <summary>
    /// Arbitrary CBOR/JSON value preserved per note under chart key 5 (<c>hitsounds</c>), maintaining exact
    /// distinction between integers and floating-point numbers within the format's nesting depth limit.
    /// </summary>
    public sealed class OrtmHitsoundEntry
    {
        public static OrtmHitsoundEntry Null { get; } = new(OrtmHitsoundValueKind.Null);

        public OrtmHitsoundValueKind Kind { get; }
        public bool BooleanValue { get; }
        public long IntegerValue { get; }
        public ulong UnsignedIntegerValue { get; }
        public double FloatValue { get; }
        public string? StringValue { get; }
        public byte[]? BytesValue { get; }
        public IReadOnlyList<OrtmHitsoundEntry>? ArrayItems { get; }
        public IReadOnlyList<KeyValuePair<string, OrtmHitsoundEntry>>? MapEntries { get; }
        internal IReadOnlyList<(OrtmHitsoundEntry Key, OrtmHitsoundEntry Value)>? RawMapEntries { get; }

        private OrtmHitsoundEntry(
            OrtmHitsoundValueKind kind,
            bool booleanValue = false,
            long integerValue = 0,
            ulong unsignedIntegerValue = 0,
            double floatValue = 0.0,
            string? stringValue = null,
            byte[]? bytesValue = null,
            IReadOnlyList<OrtmHitsoundEntry>? arrayItems = null,
            IReadOnlyList<KeyValuePair<string, OrtmHitsoundEntry>>? mapEntries = null,
            IReadOnlyList<(OrtmHitsoundEntry Key, OrtmHitsoundEntry Value)>? rawMapEntries = null)
        {
            Kind = kind;
            BooleanValue = booleanValue;
            IntegerValue = integerValue;
            UnsignedIntegerValue = unsignedIntegerValue;
            FloatValue = floatValue;
            StringValue = stringValue;
            BytesValue = bytesValue;
            ArrayItems = arrayItems;
            MapEntries = mapEntries;
            RawMapEntries = rawMapEntries;
        }

        public static OrtmHitsoundEntry FromBoolean(bool value) =>
            new(OrtmHitsoundValueKind.Boolean, booleanValue: value);

        public static OrtmHitsoundEntry FromInteger(long value) =>
            new(OrtmHitsoundValueKind.Integer, integerValue: value);

        public static OrtmHitsoundEntry FromUnsignedInteger(ulong value) =>
            value <= long.MaxValue
                ? new(OrtmHitsoundValueKind.Integer, integerValue: (long)value)
                : new(OrtmHitsoundValueKind.UnsignedInteger, unsignedIntegerValue: value);

        public static OrtmHitsoundEntry FromFloat(double value) =>
            new(OrtmHitsoundValueKind.Float, floatValue: DeterministicCbor.NormalizeFloat(value));

        public static OrtmHitsoundEntry FromString(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(OrtmHitsoundValueKind.String, stringValue: value);
        }

        public static OrtmHitsoundEntry FromBytes(byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(OrtmHitsoundValueKind.Bytes, bytesValue: value.ToArray());
        }

        public static OrtmHitsoundEntry FromArray(IReadOnlyList<OrtmHitsoundEntry> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            return new(OrtmHitsoundValueKind.Array, arrayItems: items);
        }

        public static OrtmHitsoundEntry FromMap(IReadOnlyList<KeyValuePair<string, OrtmHitsoundEntry>> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);
            return new(OrtmHitsoundValueKind.Map, mapEntries: entries);
        }

        internal static OrtmHitsoundEntry FromRawMap(
            IReadOnlyList<KeyValuePair<string, OrtmHitsoundEntry>>? stringEntries,
            IReadOnlyList<(OrtmHitsoundEntry Key, OrtmHitsoundEntry Value)> rawEntries) =>
            new(OrtmHitsoundValueKind.Map, mapEntries: stringEntries, rawMapEntries: rawEntries);

        /// <summary>Looks up a text-keyed property when this entry is a map.</summary>
        public bool TryGetProperty(string key, out OrtmHitsoundEntry value)
        {
            if (Kind == OrtmHitsoundValueKind.Map && MapEntries != null)
            {
                for (int i = 0; i < MapEntries.Count; i++)
                {
                    if (string.Equals(MapEntries[i].Key, key, StringComparison.Ordinal))
                    {
                        value = MapEntries[i].Value;
                        return true;
                    }
                }
            }

            value = Null;
            return false;
        }

        internal static OrtmHitsoundEntry ReadCbor(CborReader reader, int currentDepth, int maxDepth, int maxTextBytes)
        {
            var state = reader.PeekState();
            switch (state)
            {
                case CborReaderState.Null:
                    reader.ReadNull();
                    return Null;
                case CborReaderState.Boolean:
                    return FromBoolean(reader.ReadBoolean());
                case CborReaderState.UnsignedInteger:
                    return FromUnsignedInteger(reader.ReadUInt64());
                case CborReaderState.NegativeInteger:
                    return FromInteger(reader.ReadInt64());
                case CborReaderState.HalfPrecisionFloat:
                case CborReaderState.SinglePrecisionFloat:
                case CborReaderState.DoublePrecisionFloat:
                    return FromFloat(DeterministicCbor.ReadFiniteDouble(reader));
                case CborReaderState.TextString:
                {
                    string text = DeterministicCbor.ReadDefiniteTextString(reader, maxTextBytes);
                    return FromString(text);
                }
                case CborReaderState.ByteString:
                    return FromBytes(DeterministicCbor.ReadDefiniteByteString(reader));
                case CborReaderState.StartArray:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound nesting depth exceeds {maxDepth}.");
                    int count = DeterministicCbor.ReadDefiniteArrayLength(reader, maxDepth);
                    var items = new OrtmHitsoundEntry[count];
                    for (int i = 0; i < count; i++)
                        items[i] = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                    reader.ReadEndArray();
                    return FromArray(items);
                }
                case CborReaderState.StartMap:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound nesting depth exceeds {maxDepth}.");
                    int count = DeterministicCbor.ReadDefiniteMapLength(reader, maxDepth);
                    var raw = new (OrtmHitsoundEntry Key, OrtmHitsoundEntry Value)[count];
                    var stringEntries = new List<KeyValuePair<string, OrtmHitsoundEntry>>(count);
                    bool allStringKeys = true;
                    for (int i = 0; i < count; i++)
                    {
                        var k = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                        var v = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                        raw[i] = (k, v);
                        if (k.Kind == OrtmHitsoundValueKind.String)
                            stringEntries.Add(new KeyValuePair<string, OrtmHitsoundEntry>(k.StringValue!, v));
                        else
                            allStringKeys = false;
                    }
                    reader.ReadEndMap();
                    return allStringKeys ? FromMap(stringEntries) : FromRawMap(stringEntries, raw);
                }
                default:
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: unsupported CBOR value {state} in hitsounds.");
            }
        }

        internal void WriteCbor(CborWriter writer, int currentDepth, int maxDepth, int maxTextBytes)
        {
            switch (Kind)
            {
                case OrtmHitsoundValueKind.Null:
                    writer.WriteNull();
                    break;
                case OrtmHitsoundValueKind.Boolean:
                    writer.WriteBoolean(BooleanValue);
                    break;
                case OrtmHitsoundValueKind.Integer:
                    writer.WriteInt64(IntegerValue);
                    break;
                case OrtmHitsoundValueKind.UnsignedInteger:
                    writer.WriteUInt64(UnsignedIntegerValue);
                    break;
                case OrtmHitsoundValueKind.Float:
                    DeterministicCbor.WriteFiniteDouble(writer, FloatValue);
                    break;
                case OrtmHitsoundValueKind.String:
                {
                    string text = StringValue ?? "";
                    if (Encoding.UTF8.GetByteCount(text) > maxTextBytes)
                        throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound string exceeds {maxTextBytes} UTF-8 bytes.");
                    writer.WriteTextString(text);
                    break;
                }
                case OrtmHitsoundValueKind.Bytes:
                    writer.WriteByteString(BytesValue ?? Array.Empty<byte>());
                    break;
                case OrtmHitsoundValueKind.Array:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound nesting depth exceeds {maxDepth}.");
                    var items = ArrayItems ?? Array.Empty<OrtmHitsoundEntry>();
                    writer.WriteStartArray(items.Count);
                    for (int i = 0; i < items.Count; i++)
                        (items[i] ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                    writer.WriteEndArray();
                    break;
                }
                case OrtmHitsoundValueKind.Map:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound nesting depth exceeds {maxDepth}.");
                    if (RawMapEntries != null)
                    {
                        writer.WriteStartMap(RawMapEntries.Count);
                        for (int i = 0; i < RawMapEntries.Count; i++)
                        {
                            (RawMapEntries[i].Key ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                            (RawMapEntries[i].Value ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                        }
                        writer.WriteEndMap();
                    }
                    else
                    {
                        var entries = MapEntries ?? Array.Empty<KeyValuePair<string, OrtmHitsoundEntry>>();
                        writer.WriteStartMap(entries.Count);
                        for (int i = 0; i < entries.Count; i++)
                        {
                            if (Encoding.UTF8.GetByteCount(entries[i].Key) > maxTextBytes)
                                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: hitsound key exceeds {maxTextBytes} UTF-8 bytes.");
                            writer.WriteTextString(entries[i].Key);
                            (entries[i].Value ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                        }
                        writer.WriteEndMap();
                    }
                    break;
                }
                default:
                    throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: unknown hitsound value kind {Kind}.");
            }
        }
    }

    /// <summary>Play data stored under chart key 4 (<c>play</c>). <see cref="NotesIdentity"/> is made from what is judged of it.</summary>
    public sealed class OrtmPlay
    {
        public double OverallDifficulty { get; set; } = 5.0;
        public List<OrtmNote> Notes { get; set; } = new();
        public List<OrtmTypingSection> TypingSections { get; set; } = new();
        public GameMode Mode { get; set; } = GameMode.Typing;
        public int KeyCount { get; set; } = FormatKeys.KeyCount;
        public ulong ScratchMask { get; set; }
        public List<OrtmScrollVelocity> ScrollVelocities { get; set; } = new();

        /// <summary>Optional per-chart timing point override (play key 13); null inherits <c>map[17]</c>.</summary>
        public List<OrtmTimingPoint>? TimingPoints { get; set; }

        public KeymodeKey Keymode => new(Mode, KeyCount, ScratchMask);

        public Dictionary<int, byte[]> UnknownPlayKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownPlayEntries { get; set; }

        /// <summary>
        /// Whether the play map has a key this version does not know. A later version may judge the chart by it, so nothing
        /// may be taken for the whole of what is judged.
        /// </summary>
        public bool HasUnknownKeys => UnknownPlayKeys.Count > 0 || ExtraUnknownPlayEntries is { Count: > 0 };
    }

    /// <summary>One difficulty chart stored in <c>map[18]</c> (<c>charts</c>).</summary>
    public sealed class OrtmChart
    {
        private OrtmPlay play = new();

        public string Name { get; set; } = "Normal";
        public string? OnlineId { get; set; }
        public string? Background { get; set; }

        /// <summary>
        /// The beat count an importer read from a source that counts beats through stops and tempo changes, sorted by
        /// time, else null. It stays in memory: no package stores it.
        /// </summary>
        public IReadOnlyList<BeatAnchor>? BeatAnchors { get; set; }

        /// <summary>The chart's play map (<c>chart[4]</c>).</summary>
        public OrtmPlay Play
        {
            get => play;
            set => play = value ?? throw new ArgumentNullException(nameof(value));
        }

        public double OverallDifficulty
        {
            get => play.OverallDifficulty;
            set => play.OverallDifficulty = value;
        }

        public List<OrtmNote> Notes
        {
            get => play.Notes;
            set => play.Notes = value;
        }

        public List<OrtmTypingSection> TypingSections
        {
            get => play.TypingSections;
            set => play.TypingSections = value;
        }

        public GameMode Mode
        {
            get => play.Mode;
            set => play.Mode = value;
        }

        public int KeyCount
        {
            get => play.KeyCount;
            set => play.KeyCount = value;
        }

        public ulong ScratchMask
        {
            get => play.ScratchMask;
            set => play.ScratchMask = value;
        }

        public List<OrtmScrollVelocity> ScrollVelocities
        {
            get => play.ScrollVelocities;
            set => play.ScrollVelocities = value;
        }

        public List<OrtmTimingPoint>? TimingPoints
        {
            get => play.TimingPoints;
            set => play.TimingPoints = value;
        }

        /// <summary>
        /// Whether the chart's file says that its lanes form two halves, kept beside the play map (<c>chart[6]</c>), so it is
        /// no part of the identity.
        /// </summary>
        public bool TwoHalves { get; set; }

        /// <summary>
        /// The lanes that are scratches in the layout the chart was made for where the play map names none, as bits,
        /// else 0. Kept beside the play map (<c>chart[7]</c>), so it is no part of the identity.
        /// </summary>
        public ulong LayoutScratchMask { get; set; }

        /// <summary>The chart's own layout, the one it was made for.</summary>
        public KeymodeKey Keymode => KeymodeKey.Own(Mode, KeyCount, ScratchMask | LayoutScratchMask, TwoHalves);

        public List<OrtmHitsoundEntry>? Hitsounds { get; set; }

        /// <summary>
        /// The single sounds an importer found in the chart, and those of them that play by themselves. They are kept
        /// beside the play map, so they are no part of the identity, and a package does not hold them.
        /// </summary>
        public IReadOnlyList<ChartSound> Sounds { get; set; } = Array.Empty<ChartSound>();

        /// <summary>Sorted by time.</summary>
        public IReadOnlyList<BackgroundSound> BackgroundSounds { get; set; } = Array.Empty<BackgroundSound>();

        /// <summary>
        /// The chart is made of its own sounds and has no song file, so the set's music file, where it names one, is no
        /// part of it. A package does not hold this.
        /// </summary>
        public bool PlaysNoMusic { get; set; }

        /// <summary>The <see cref="NotesIdentity.Hash"/> of the chart, or empty when it has no identity. No package stores it.</summary>
        public string ChartHash { get; set; } = "";

        /// <summary>The <see cref="NotesIdentity.FirstTicks"/> of the chart, or 0 when it has no identity.</summary>
        public long FirstTicks { get; set; }

        /// <summary>
        /// 64 lowercase hex SHA-256 of the original chart file bytes from which this chart was read (<c>chart[8]</c>), or empty
        /// when none was recorded. Kept beside the play map, so it is no part of the identity.
        /// </summary>
        public string SourceFileSha256 { get; set; } = "";

        /// <summary>
        /// Dated version of the chart reader that turned the source file into notes (<c>chart[9]</c>), or empty when none was
        /// recorded. Kept beside the play map, so it is no part of the identity.
        /// </summary>
        public string ReadingVersion { get; set; } = "";

        /// <summary>
        /// Deterministic selector of which chart inside a multi-chart source file (such as <c>.sm</c> or <c>.ssc</c>) this
        /// chart came from (<c>chart[10]</c>), or empty for single-chart files. Kept beside the play map.
        /// </summary>
        public string SourceChart { get; set; } = "";

        /// <summary>
        /// 32 lowercase hex MD5 of the original BMS/BME/BML/PMS chart file bytes (<c>chart[11]</c>), or empty for other
        /// formats. Kept beside the play map, so it is no part of the identity.
        /// </summary>
        public string BmsMd5 { get; set; } = "";

        /// <summary>
        /// What the chart has of its own song (<c>chart[12]</c>), or null when it is played to the map's. It is kept beside the
        /// play map, so it is no part of the identity. A package stores neither <see cref="DifficultySong.SoundGroup"/>
        /// nor <see cref="DifficultySong.ClipName"/>, which tell apart charts made of sounds, and it holds no sounds.
        /// </summary>
        public DifficultySong? Song { get; set; }

        /// <summary>Keys of the song map (<c>chart[12]</c>) this version does not know, kept as they are.</summary>
        public Dictionary<int, byte[]> UnknownSongKeys { get; set; } = new();

        public Dictionary<int, byte[]> UnknownChartKeys { get; set; } = new();

        public Dictionary<int, byte[]> UnknownPlayKeys
        {
            get => play.UnknownPlayKeys;
            set => play.UnknownPlayKeys = value;
        }

        internal List<CborRawEntry>? ExtraUnknownChartEntries { get; set; }

        internal List<CborRawEntry>? ExtraUnknownPlayEntries
        {
            get => play.ExtraUnknownPlayEntries;
            set => play.ExtraUnknownPlayEntries = value;
        }
    }

    /// <summary>Whose way of decoding the audio a map's chart times fit (<c>map.cbor</c> key 19).</summary>
    public enum AudioReader : ulong
    {
        /// <summary>The audio as the game decodes it.</summary>
        Default = 0,

        /// <summary>StepMania's and Etterna's, which keeps an MP3's encoder delay and plays some header frames.</summary>
        StepMania = 1
    }

    /// <summary>Decoded contents of an <c>.ortm</c> package's <c>map.cbor</c>.</summary>
    public sealed class OrtmMap
    {
        public int FormatMajorVersion { get; set; } = OrtmPackage.SupportedMajorVersion;
        public int FormatMinorVersion { get; set; } = OrtmPackage.CurrentMinorVersion;
        public string Title { get; set; } = "";
        public string? TitleRomanized { get; set; }
        public string Artist { get; set; } = "";
        public string? ArtistRomanized { get; set; }
        public string Mapper { get; set; } = "";
        public string? Source { get; set; }
        public string? Description { get; set; }
        public List<string> Tags { get; set; } = new();
        public string? Language { get; set; }
        public bool Explicit { get; set; }
        public string? OnlineId { get; set; }
        public string Audio { get; set; } = "";
        public List<string> Backgrounds { get; set; } = new();
        public string? Video { get; set; }
        public long? VideoStartTicks { get; set; }
        public long? PreviewTimeTicks { get; set; }
        public AudioReader AudioReader { get; set; }
        public List<OrtmTimingPoint> TimingPoints { get; set; } = new();
        public List<OrtmChart> Charts { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownMapEntries { get; set; }
    }
}
