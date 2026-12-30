using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Formats
{
    /// <summary>A non-fatal warning or error diagnostic reported while reading an <c>.ortr</c> replay.</summary>
    public sealed record OrtrDiagnostic(string Code, string Message);

    /// <summary>Origin value stored under <c>replay.cbor</c> key 1 (<c>origin</c>).</summary>
    public enum OrtrOrigin : byte
    {
        OpenRt = 0
    }

    /// <summary>Ruleset identifier stored under <c>replay.cbor</c> key 9 (<c>ruleset</c>).</summary>
    public enum OrtrRuleset : byte
    {
        OpenRt = 0,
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

    /// <summary>
    /// Lane layout as explicitly specified by a chart file (lane count, scratch lane bitmask, and whether the chart file
    /// explicitly marks two halves). Never carries an assumed split that the chart file did not specify.
    /// </summary>
    public readonly record struct OrtrLaneLayout(int KeyCount, ulong ScratchMask, bool TwoHalves);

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

    /// <summary>Decoded contents of an <c>.ortr</c> package's <c>replay.cbor</c>.</summary>
    public sealed class OrtrReplay
    {
        public const byte OriginOpenRt = 0;
        public const ulong RulesetOpenRt = 0;
        public const ulong RulesetVsrgContinuous = 2;
        public const ulong RulesetVsrgTimedOd = 3;
        public const ulong RulesetRhythmJudgeTyping = 4;
        public const ulong RulesetRhythmJudgeLanes = 5;

        /// <summary>Dated format version string stored under key 0 (see <c>docs/versions/replay.md</c>).</summary>
        public string Version { get; set; } = OrtrPackage.Version;

        public byte Origin { get; set; } = OriginOpenRt;
        public byte[]? ChartHash { get; set; }
        public string? MapId { get; set; }
        public string? ChartId { get; set; }
        public string? ChartName { get; set; }
        public ulong? PlayedAtUnixSeconds { get; set; }
        public string GameVersion { get; set; } = Formats.GameVersion.Current;
        public ulong Ruleset { get; set; } = RulesetOpenRt;
        /// <summary>Dated version of the judging rule for <see cref="Ruleset"/> (key 10).</summary>
        public string RulesVersion { get; set; } = TickJudge.OpenRtRulesVersion;
        public List<string> Mods { get; set; } = new();
        public ulong RatePermille { get; set; } = 1000;
        public long AudioOffsetMs { get; set; }
        public long VisualOffsetMs { get; set; }
        public long ReleaseOffsetMs { get; set; }

        /// <summary>Press hit windows in ticks (key 16), Marvelous through Miss, non-decreasing. Required for every ruleset.</summary>
        public long[]? WindowsTicks { get; set; }

        /// <summary>Hold release windows in ticks (key 25), Marvelous through Miss, non-decreasing. Required for every ruleset.</summary>
        public long[]? ReleaseWindowsTicks { get; set; }

        /// <summary>Timing level of a Rhythm Judge replay (key 26); null for every other ruleset.</summary>
        public int? RhythmJudgeLevel { get; set; }

        public List<OrtrEvent> Events { get; set; } = new();
        public OrtrResults? Results { get; set; }
        public List<OrtrTypingInput> Typing { get; set; } = new();
        public List<OrtrPause> Pauses { get; set; } = new();
        public bool? StoryboardVisuals { get; set; }

        /// <summary>Number of played Mania lanes (key 23, 1..18); null for RhythmTyper replays.</summary>
        public int? KeyCount { get; set; }

        /// <summary>Bitmask of played scratch lanes (key 24); null or 0 when none or for RhythmTyper replays.</summary>
        public ulong? ScratchMask { get; set; }

        /// <summary>
        /// 1 or 2 halves of the lanes the play was played in (key 27); 2 when played as two halves, 1 or null for one block.
        /// </summary>
        public int? Halves { get; set; }

        /// <summary>
        /// When the first judged note or typing section of the chart started in the play (key 28,
        /// <see cref="NotesIdentity.FirstTicks"/>), or null when omitted.
        /// </summary>
        public long? FirstTicks { get; set; }

        /// <summary>64 lowercase hex SHA-256 of the original chart file bytes (key 29), or null when unknown.</summary>
        public string? SourceFileSha256 { get; set; }

        /// <summary>Dated chart-reading version that produced the chart (key 30), or null when unknown.</summary>
        public string? ReadingVersion { get; set; }

        /// <summary>Multi-chart selector inside a multi-chart source file (key 31), or null/empty for single-chart files.</summary>
        public string? SourceChart { get; set; }

        /// <summary>32 lowercase hex MD5 of a BMS/BME/BML/PMS chart file (key 32), or null for other formats.</summary>
        public string? BmsMd5 { get; set; }

        /// <summary>Random 128-bit lowercase hex local profile id (key 33), or null when none was recorded.</summary>
        public string? ProfileId { get; set; }

        /// <summary>
        /// Whole lane layout as specified by the chart file (key 34), or null when the chart file did not specify one
        /// or for RhythmTyper replays. Never fabricated from an assumed layout.
        /// </summary>
        public OrtrLaneLayout? MapLayout { get; set; }

        /// <summary>Whether <see cref="Ruleset"/> is one of the VSRG rulesets (2, 3 or 5), which count keys as lanes.</summary>
        public bool IsVsrgRuleset => Ruleset is RulesetVsrgContinuous or RulesetVsrgTimedOd or RulesetRhythmJudgeLanes;

        /// <summary>Whether <see cref="Ruleset"/> is Rhythm Judge (4 for Typing, 5 for lanes).</summary>
        public bool IsRhythmJudgeRuleset => Ruleset is RulesetRhythmJudgeTyping or RulesetRhythmJudgeLanes;

        /// <summary>Whether the played lane layout has two halves.</summary>
        public bool PlayedTwoHalves =>
            IsVsrgRuleset
            && (Halves == 2
                || (KeyCount is int kc && KeymodeKey.OfPlay(GameMode.Vsrg, kc, ScratchMask ?? 0UL, Halves ?? 0).IsDouble));

        public Dictionary<ulong, byte[]> UnknownTopKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownTopEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownEventsKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownEventsEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownTypingKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownTypingEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownPausesKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownPausesEntries { get; set; }
        public Dictionary<ulong, byte[]> UnknownMapLayoutKeys { get; set; } = new();
        internal List<CborRawEntry>? ExtraUnknownMapLayoutEntries { get; set; }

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
