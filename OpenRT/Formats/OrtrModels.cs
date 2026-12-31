using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Formats
{
    /// <summary>A non-fatal warning or error diagnostic reported while reading or converting an <c>.ortr</c> replay.</summary>
    public sealed record OrtrDiagnostic(string Code, string Message);

    /// <summary>Origin value stored under <c>replay.cbor</c> key 1 (<c>origin</c>).</summary>
    public enum OrtrOrigin : byte
    {
        OpenRt = 0,
        RhythmTyper = 1
    }

    /// <summary>Ruleset identifier stored under <c>replay.cbor</c> key 9 (<c>ruleset</c>).</summary>
    public enum OrtrRuleset : byte
    {
        OpenRt = 0,
        RhythmTyper = 1,
        VsrgContinuous = 2,
        VsrgTimedOd = 3,
        RhythmJudgeTyping = 4,
        RhythmJudgeLanes = 5
    }

    /// <summary>Event kind stored in <c>events.kinds</c> (key 17.2).</summary>
    public enum OrtrEventKind : byte
    {
        Press = 0,
        Release = 1
    }

    /// <summary>Typing input kind stored in <c>typing.kinds</c> (key 20.1).</summary>
    public enum OrtrTypingKind : byte
    {
        Char = 0,
        Backspace = 1,
        FreeToggle = 2
    }

    /// <summary>One decoded press or release event from <c>replay.cbor</c> key 17 (<c>events</c>).</summary>
    public readonly record struct OrtrEvent(long TimeTicks, byte Key, OrtrEventKind Kind);

    /// <summary>One decoded typing input from <c>replay.cbor</c> key 20 (<c>typing</c>).</summary>
    public readonly record struct OrtrTypingInput(long TimeTicks, OrtrTypingKind Kind, int CharScalar = 0);

    /// <summary>One decoded pause record from <c>replay.cbor</c> key 21 (<c>pauses</c>).</summary>
    public readonly record struct OrtrPause(long TimeTicks, ulong DurationMs, int StartEventIndex, int EndEventIndex);

    /// <summary>One non-chart or free-type input preserved under <c>import.otherInputs</c> (key 19.5).</summary>
    public readonly record struct OrtrOtherInput(int Position, long TimestampMs, string Type, string Key, string? ActualChar);

    /// <summary>Recorder-computed summary stored under <c>replay.cbor</c> key 18 (<c>results</c>).</summary>
    public sealed class OrtrResults
    {
        public ulong[] Counts { get; set; } = new ulong[6];
        public ulong Score { get; set; }
        public ulong Accuracy { get; set; }
        public ulong MaxCombo { get; set; }

        /// <summary>
        /// Mines hit (results key 4), which lane Rhythm Judge alone stores: a grade needs it and no other number holds it. Null
        /// when none were hit, and for every other ruleset.
        /// </summary>
        public ulong? MineHits { get; set; }

        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }

        public ulong Marvelous => Counts is { Length: >= 1 } ? Counts[0] : 0;
        public ulong Perfect => Counts is { Length: >= 2 } ? Counts[1] : 0;
        public ulong Great => Counts is { Length: >= 3 } ? Counts[2] : 0;
        public ulong Good => Counts is { Length: >= 4 } ? Counts[3] : 0;
        public ulong Bad => Counts is { Length: >= 5 } ? Counts[4] : 0;
        public ulong Miss => Counts is { Length: >= 6 } ? Counts[5] : 0;
    }

    /// <summary>Discriminant for arbitrary CBOR/JSON values preserved under <c>import.metadata</c> (key 19.6).</summary>
    public enum OrtrCborValueKind : byte
    {
        Null = 0,
        Boolean = 1,
        Integer = 2,
        UnsignedInteger = 3,
        Float = 4,
        String = 5,
        Bytes = 6,
        Array = 7,
        Map = 8,
        RawCbor = 9
    }

    /// <summary>
    /// Arbitrary CBOR value preserved under <c>import.metadata</c> (key 19.6), allowing text map keys and finite
    /// floating-point numbers as permitted by <c>docs/formats/ortr.md</c>.
    /// </summary>
    public sealed class OrtrCborValue
    {
        public static OrtrCborValue Null { get; } = new(OrtrCborValueKind.Null);

        public OrtrCborValueKind Kind { get; }
        public bool BooleanValue { get; }
        public long IntegerValue { get; }
        public ulong UnsignedIntegerValue { get; }
        public double FloatValue { get; }
        public string? StringValue { get; }
        public byte[]? BytesValue { get; }
        public IReadOnlyList<OrtrCborValue>? ArrayItems { get; }
        public IReadOnlyList<KeyValuePair<string, OrtrCborValue>>? MapEntries { get; }
        internal IReadOnlyList<(OrtrCborValue Key, OrtrCborValue Value)>? RawMapEntries { get; }
        public byte[]? RawCborBytes { get; }

        private OrtrCborValue(
            OrtrCborValueKind kind,
            bool booleanValue = false,
            long integerValue = 0,
            ulong unsignedIntegerValue = 0,
            double floatValue = 0.0,
            string? stringValue = null,
            byte[]? bytesValue = null,
            IReadOnlyList<OrtrCborValue>? arrayItems = null,
            IReadOnlyList<KeyValuePair<string, OrtrCborValue>>? mapEntries = null,
            IReadOnlyList<(OrtrCborValue Key, OrtrCborValue Value)>? rawMapEntries = null,
            byte[]? rawCborBytes = null)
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
            RawCborBytes = rawCborBytes;
        }

        public static OrtrCborValue FromBoolean(bool value) => new(OrtrCborValueKind.Boolean, booleanValue: value);
        public static OrtrCborValue FromInteger(long value) => new(OrtrCborValueKind.Integer, integerValue: value);

        public static OrtrCborValue FromUnsignedInteger(ulong value) =>
            value <= long.MaxValue
                ? new(OrtrCborValueKind.Integer, integerValue: (long)value)
                : new(OrtrCborValueKind.UnsignedInteger, unsignedIntegerValue: value);

        public static OrtrCborValue FromFloat(double value) =>
            new(OrtrCborValueKind.Float, floatValue: DeterministicCbor.NormalizeFloat(value));

        public static OrtrCborValue FromString(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(OrtrCborValueKind.String, stringValue: value);
        }

        public static OrtrCborValue FromBytes(byte[] value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return new(OrtrCborValueKind.Bytes, bytesValue: value.ToArray());
        }

        public static OrtrCborValue FromArray(IReadOnlyList<OrtrCborValue> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            return new(OrtrCborValueKind.Array, arrayItems: items);
        }

        public static OrtrCborValue FromMap(IReadOnlyList<KeyValuePair<string, OrtrCborValue>> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);
            return new(OrtrCborValueKind.Map, mapEntries: entries);
        }

        internal static OrtrCborValue FromRawMap(
            IReadOnlyList<KeyValuePair<string, OrtrCborValue>>? stringEntries,
            IReadOnlyList<(OrtrCborValue Key, OrtrCborValue Value)> rawEntries) =>
            new(OrtrCborValueKind.Map, mapEntries: stringEntries, rawMapEntries: rawEntries);

        internal static OrtrCborValue FromRawCbor(byte[] encoded)
        {
            ArgumentNullException.ThrowIfNull(encoded);
            return new(OrtrCborValueKind.RawCbor, rawCborBytes: encoded.ToArray());
        }

        /// <summary>Looks up a text-keyed property when this value is a map.</summary>
        public bool TryGetProperty(string key, out OrtrCborValue value)
        {
            if (Kind == OrtrCborValueKind.Map && MapEntries != null)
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

        internal static OrtrCborValue ReadCbor(CborReader reader, int currentDepth, int maxDepth, int maxTextBytes)
        {
            try
            {
                return ReadCborCore(reader, currentDepth, maxDepth, maxTextBytes);
            }
            catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_CBOR_", StringComparison.Ordinal))
            {
                throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: {ex.Message}", ex);
            }
        }

        private static OrtrCborValue ReadCborCore(CborReader reader, int currentDepth, int maxDepth, int maxTextBytes)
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
                {
                    ulong neg = reader.ReadCborNegativeIntegerRepresentation();
                    if (neg <= (ulong)long.MaxValue)
                        return FromInteger(-1L - (long)neg);
                    return FromRawCbor(DeterministicCbor.Encode(w => w.WriteCborNegativeIntegerRepresentation(neg)));
                }
                case CborReaderState.HalfPrecisionFloat:
                case CborReaderState.SinglePrecisionFloat:
                case CborReaderState.DoublePrecisionFloat:
                    return FromFloat(DeterministicCbor.ReadFiniteDouble(reader));
                case CborReaderState.TextString:
                    return FromString(DeterministicCbor.ReadDefiniteTextString(reader, maxTextBytes));
                case CborReaderState.ByteString:
                    return FromBytes(DeterministicCbor.ReadDefiniteByteString(reader));
                case CborReaderState.StartArray:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: import.metadata nesting depth exceeds {maxDepth}.");
                    int count = DeterministicCbor.ReadDefiniteArrayLength(reader, maxDepth);
                    var items = new OrtrCborValue[count];
                    for (int i = 0; i < count; i++)
                        items[i] = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                    reader.ReadEndArray();
                    return FromArray(items);
                }
                case CborReaderState.StartMap:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: import.metadata nesting depth exceeds {maxDepth}.");
                    int count = DeterministicCbor.ReadDefiniteMapLength(reader, maxDepth);
                    var raw = new (OrtrCborValue Key, OrtrCborValue Value)[count];
                    var stringEntries = new List<KeyValuePair<string, OrtrCborValue>>(count);
                    bool allStringKeys = true;
                    for (int i = 0; i < count; i++)
                    {
                        var k = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                        var v = ReadCbor(reader, nextDepth, maxDepth, maxTextBytes);
                        raw[i] = (k, v);
                        if (k.Kind == OrtrCborValueKind.String)
                            stringEntries.Add(new KeyValuePair<string, OrtrCborValue>(k.StringValue!, v));
                        else
                            allStringKeys = false;
                    }
                    reader.ReadEndMap();
                    return allStringKeys ? FromMap(stringEntries) : FromRawMap(stringEntries, raw);
                }
                case CborReaderState.Tag:
                case CborReaderState.SimpleValue:
                    return FromRawCbor(DeterministicCbor.ReadRawValue(reader, maxDepth).ToArray());
                default:
                    throw new InvalidDataException($"ERR_ORTR_CBOR_INVALID: unsupported CBOR value {state} in import.metadata.");
            }
        }

        internal void WriteCbor(CborWriter writer, int currentDepth, int maxDepth, int maxTextBytes)
        {
            switch (Kind)
            {
                case OrtrCborValueKind.Null:
                    writer.WriteNull();
                    break;
                case OrtrCborValueKind.Boolean:
                    writer.WriteBoolean(BooleanValue);
                    break;
                case OrtrCborValueKind.Integer:
                    writer.WriteInt64(IntegerValue);
                    break;
                case OrtrCborValueKind.UnsignedInteger:
                    writer.WriteUInt64(UnsignedIntegerValue);
                    break;
                case OrtrCborValueKind.Float:
                    DeterministicCbor.WriteFiniteDouble(writer, FloatValue);
                    break;
                case OrtrCborValueKind.String:
                {
                    string text = StringValue ?? "";
                    if (Encoding.UTF8.GetByteCount(text) > maxTextBytes)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.metadata string exceeds {maxTextBytes} UTF-8 bytes.");
                    writer.WriteTextString(text);
                    break;
                }
                case OrtrCborValueKind.Bytes:
                    writer.WriteByteString(BytesValue ?? Array.Empty<byte>());
                    break;
                case OrtrCborValueKind.RawCbor:
                    writer.WriteEncodedValue(RawCborBytes ?? throw new InvalidDataException("ERR_ORTR_FIELD_INVALID: raw CBOR metadata bytes cannot be null."));
                    break;
                case OrtrCborValueKind.Array:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.metadata nesting depth exceeds {maxDepth}.");
                    var items = ArrayItems ?? Array.Empty<OrtrCborValue>();
                    writer.WriteStartArray(items.Count);
                    for (int i = 0; i < items.Count; i++)
                        (items[i] ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                    writer.WriteEndArray();
                    break;
                }
                case OrtrCborValueKind.Map:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.metadata nesting depth exceeds {maxDepth}.");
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
                        var entries = MapEntries ?? Array.Empty<KeyValuePair<string, OrtrCborValue>>();
                        writer.WriteStartMap(entries.Count);
                        for (int i = 0; i < entries.Count; i++)
                        {
                            if (Encoding.UTF8.GetByteCount(entries[i].Key) > maxTextBytes)
                                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: import.metadata key exceeds {maxTextBytes} UTF-8 bytes.");
                            writer.WriteTextString(entries[i].Key);
                            (entries[i].Value ?? Null).WriteCbor(writer, nextDepth, maxDepth, maxTextBytes);
                        }
                        writer.WriteEndMap();
                    }
                    break;
                }
                default:
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: unknown import.metadata value kind {Kind}.");
            }
        }
    }

    /// <summary>Rhythm Typer data preserved under <c>replay.cbor</c> key 19 (<c>import</c>) when <c>origin == 1</c>.</summary>
    public sealed class OrtrImport
    {
        public ulong[]? Judgments { get; set; }
        public string? Accuracy { get; set; }
        public bool? IsFailed { get; set; }
        public string? ClientVersion { get; set; }
        public ulong AttemptsDropped { get; set; }
        public List<OrtrOtherInput> OtherInputs { get; set; } = new();
        public OrtrCborValue? Metadata { get; set; }
        public Dictionary<ulong, byte[]> UnknownKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEntries { get; set; }
    }

    /// <summary>Decoded contents of an <c>.ortr</c> package's <c>replay.cbor</c>.</summary>
    public sealed class OrtrReplay
    {
        public const byte OriginOpenRt = 0;
        public const byte OriginRhythmTyper = 1;
        public const ulong RulesetOpenRt = 0;
        public const ulong RulesetRhythmTyper = 1;
        public const ulong RulesetVsrgContinuous = 2;
        public const ulong RulesetVsrgTimedOd = 3;
        public const ulong RulesetRhythmJudgeTyping = 4;
        public const ulong RulesetRhythmJudgeLanes = 5;

        public int MajorVersion { get; set; } = OrtrPackage.SupportedMajorVersion;
        public int MinorVersion { get; set; } = OrtrPackage.CurrentMinorVersion;
        public byte Origin { get; set; } = OriginOpenRt;
        public byte[]? ChartHash { get; set; }
        public string? MapId { get; set; }
        public string? ChartId { get; set; }
        public string? ChartName { get; set; }
        public string? Player { get; set; }
        public ulong? PlayedAtUnixSeconds { get; set; }
        public string GameVersion { get; set; } = Formats.GameVersion.Current;
        public ulong Ruleset { get; set; } = RulesetOpenRt;
        public ulong RulesVersion { get; set; } = 1;
        public List<string> Mods { get; set; } = new();
        public ulong RatePermille { get; set; } = 1000;
        public long AudioOffsetMs { get; set; }
        public long VisualOffsetMs { get; set; }
        public long ReleaseOffsetMs { get; set; }
        public long[]? WindowsTicks { get; set; }

        /// <summary>Hold release windows of a Rhythm Judge replay (key 25); null for every other ruleset.</summary>
        public long[]? ReleaseWindowsTicks { get; set; }

        /// <summary>Timing level of a Rhythm Judge replay (key 26); null for every other ruleset.</summary>
        public int? RhythmJudgeLevel { get; set; }

        public List<OrtrEvent> Events { get; set; } = new();
        public OrtrResults? Results { get; set; }
        public OrtrImport? Import { get; set; }
        public List<OrtrTypingInput> Typing { get; set; } = new();
        public List<OrtrPause> Pauses { get; set; } = new();
        public bool? StoryboardVisuals { get; set; }
        public int? KeyCount { get; set; }
        public ulong? ScratchMask { get; set; }

        /// <summary>
        /// 1 or 2 halves of the lanes the play was played in (key 27), stored only where lanes and scratches do not say it
        /// (<see cref="KeymodeKey.StoredHalves"/>), else null.
        /// </summary>
        public int? Halves { get; set; }

        /// <summary>
        /// When the first judged note or typing section of the chart started in the play (key 28,
        /// <see cref="NotesIdentity.FirstTicks"/>), or null in a replay that does not say it. Charts with one identity can lie
        /// at different times in their song, and the times of a replay are those of the chart it was played on.
        /// </summary>
        public long? FirstTicks { get; set; }

        /// <summary>Whether <see cref="Ruleset"/> is one of the VSRG rulesets (2, 3 or 5), which count keys as lanes.</summary>
        public bool IsVsrgRuleset => Ruleset is RulesetVsrgContinuous or RulesetVsrgTimedOd or RulesetRhythmJudgeLanes;

        /// <summary>Whether <see cref="Ruleset"/> is Rhythm Judge (4 for Typing, 5 for lanes).</summary>
        public bool IsRhythmJudgeRuleset => Ruleset is RulesetRhythmJudgeTyping or RulesetRhythmJudgeLanes;

        public Dictionary<ulong, byte[]> UnknownTopKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownTopEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownEventsKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEventsEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownTypingKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownTypingEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownPausesKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownPausesEntries { get; set; }

        /// <summary>64-character lowercase hexadecimal form of <see cref="ChartHash"/>, or null when unset.</summary>
        public string? ChartHashHex
        {
            get => ChartHash is null ? null : Convert.ToHexStringLower(ChartHash);
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    ChartHash = null;
                    return;
                }

                if (value.Length != NotesIdentity.HexLength)
                    throw new ArgumentException($"ERR_ORTR_FIELD_INVALID: chartHash hex must be {NotesIdentity.HexLength} characters.", nameof(value));

                byte[] decoded;
                try
                {
                    decoded = Convert.FromHexString(value);
                }
                catch (FormatException ex)
                {
                    throw new ArgumentException("ERR_ORTR_FIELD_INVALID: chartHash hex contains non-hex characters.", nameof(value), ex);
                }

                if (decoded.Length != NotesIdentity.DigestByteLength)
                    throw new ArgumentException($"ERR_ORTR_FIELD_INVALID: chartHash must decode to {NotesIdentity.DigestByteLength} bytes.", nameof(value));

                ChartHash = decoded;
            }
        }

        /// <summary>
        /// This play on the chart with the identity <paramref name="chartHash"/> whose first note starts at
        /// <paramref name="firstTicks"/>: a copy with every input and pause moved by as much as the notes lie elsewhere, or the
        /// replay itself when nothing moves, because the notes lie where they were played, the replay does not say where that
        /// was, or it is of another chart.
        /// </summary>
        /// <exception cref="System.IO.InvalidDataException">A moved time is beyond what a replay can hold.</exception>
        public OrtrReplay MovedTo(string? chartHash, long firstTicks)
        {
            if (FirstTicks is not long played || played == firstTicks
                || !string.Equals(ChartHashHex, chartHash, StringComparison.OrdinalIgnoreCase))
            {
                return this;
            }

            var moved = (OrtrReplay)MemberwiseClone();
            moved.FirstTicks = firstTicks;
            moved.Events = Events.ConvertAll(e => e with { TimeTicks = Moved(e.TimeTicks) });
            moved.Typing = Typing.ConvertAll(t => t with { TimeTicks = Moved(t.TimeTicks) });
            moved.Pauses = Pauses.ConvertAll(p => p with { TimeTicks = Moved(p.TimeTicks) });
            return moved;

            long Moved(long ticks)
            {
                Int128 there = (Int128)ticks + firstTicks - played;
                return Int128.Abs(there) <= OrtrPackage.MaxTimeMagnitudeTicks
                    ? (long)there
                    : throw new System.IO.InvalidDataException("ERR_ORTR_FIELD_INVALID: an input lies beyond the range of times on this chart.");
            }
        }
    }

    /// <summary>Result of reading and validating an <c>.ortr</c> package.</summary>
    public sealed record OrtrReadResult(
        OrtrReplay Replay,
        string ReplaySha256,
        IReadOnlyList<OrtrDiagnostic> Warnings,
        IReadOnlyDictionary<ulong, byte[]> UnknownKeys);

    /// <summary>Result of re-judging an <c>.ortr</c> replay against a chart and comparing against stored results.</summary>
    public sealed record OrtrRejudgeResult(
        TickJudgeSummary Summary,
        bool MatchesStoredResults,
        string? MismatchDetail);
}
