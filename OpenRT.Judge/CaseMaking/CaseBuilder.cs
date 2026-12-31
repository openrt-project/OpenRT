using System.Security.Cryptography;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Judge.CaseMaking
{
    /// <summary>One made-up chart and play, packed.</summary>
    internal sealed record CaseFiles(string Id, string Group, string Purpose, byte[] Chart, byte[] Replay);

    /// <summary>
    /// Puts a made-up chart and play together. Equal starts keep the order the notes and sections are given in. Inputs are given
    /// in the order a recorder would store them, at their raw ticks, which never go back. A column is an index into the keys
    /// of the builder: a lane of a Mania chart, or one of the chosen keys of a RhythmTyper chart.
    /// </summary>
    internal sealed class CaseBuilder
    {
        private readonly byte[] keys;
        private readonly ulong scratchMask;
        private readonly List<OrtmNote> notes = new();
        private readonly List<OrtmTypingSection> sections = new();
        private readonly List<OrtrEvent> events = new();
        private readonly List<OrtrTypingInput> typing = new();
        private readonly List<OrtrPause> pauses = new();

        private CaseBuilder(bool lanes, byte[] keys, ulong scratchMask)
        {
            Lanes = lanes;
            this.keys = keys;
            this.scratchMask = scratchMask;
        }

        /// <summary>A Mania chart of <paramref name="count"/> lanes.</summary>
        public static CaseBuilder Mania(int count, ulong scratchMask = 0)
        {
            var lanes = new byte[count];
            for (int i = 0; i < count; i++) lanes[i] = (byte)i;
            return new CaseBuilder(lanes: true, lanes, scratchMask);
        }

        /// <summary>A RhythmTyper chart whose columns are <paramref name="keys"/>, numbered 0 to 40.</summary>
        public static CaseBuilder RhythmTyper(params byte[] keys) => new(lanes: false, keys, 0);

        public bool Lanes { get; }
        public int Columns => keys.Length;
        public ulong ScratchMask => scratchMask;
        public int Level { get; set; } = RhythmJudgeRules.DefaultLevel;
        public int RatePermille { get; set; } = 1000;
        public int AudioOffsetMs { get; set; }
        public int ReleaseOffsetMs { get; set; }
        public List<string> Mods { get; } = new();

        /// <summary>The lanes the replay states, where they differ from the chart's.</summary>
        public int? ReplayKeyCount { get; set; }

        public void Note(int column, long start, OrtmNoteKind kind = OrtmNoteKind.Tap) =>
            notes.Add(new OrtmNote(start, keys[column], kind));

        public void Tap(int column, long start) => Note(column, start);

        public void Mine(int column, long start) => Note(column, start, OrtmNoteKind.Mine);

        public void Hold(int column, long start, long end) =>
            notes.Add(new OrtmNote(start, keys[column], OrtmNoteKind.Hold, end - start));

        public void Roll(int column, long start, long end) =>
            notes.Add(new OrtmNote(start, keys[column], OrtmNoteKind.Roll, end - start));

        public void Section(long start, long end, string text) =>
            sections.Add(new OrtmTypingSection(start, end - start, text));

        public void Press(int column, long raw) => events.Add(new OrtrEvent(raw, keys[column], OrtrEventKind.Press));

        public void Release(int column, long raw) => events.Add(new OrtrEvent(raw, keys[column], OrtrEventKind.Release));

        public void Char(long raw, char typed) => typing.Add(new OrtrTypingInput(raw, OrtrTypingKind.Char, typed));

        public void Backspace(long raw) => typing.Add(new OrtrTypingInput(raw, OrtrTypingKind.Backspace));

        public void Toggle(long raw) => typing.Add(new OrtrTypingInput(raw, OrtrTypingKind.FreeToggle));

        /// <summary>A pause at raw tick <paramref name="at"/>; the events <paramref name="during"/> adds happen in it.</summary>
        public void Pause(long at, Action? during = null)
        {
            int start = events.Count;
            during?.Invoke();
            pauses.Add(new OrtrPause(at, 1000, start, events.Count));
        }

        public CaseFiles Build(string id, string group, string purpose)
        {
            var chart = new OrtmChart
            {
                Name = "case",
                Play = new OrtmPlay
                {
                    OverallDifficulty = 8,
                    // A chart lists its notes and sections by start; equal starts keep the order they were given in.
                    Notes = notes.OrderBy(note => note.StartTicks).ToList(),
                    TypingSections = sections.OrderBy(section => section.StartTicks).ToList(),
                    Mode = Lanes ? GameMode.Vsrg : GameMode.Typing,
                    KeyCount = Lanes ? keys.Length : FormatKeys.KeyCount,
                    ScratchMask = scratchMask
                }
            };
            var map = new OrtmMap
            {
                Title = "Case",
                Artist = "Case",
                Mapper = "Case",
                Audio = "audio.ogg",
                TimingPoints = { new OrtmTimingPoint { TimeTicks = 0, Bpm = 120 } },
                Charts = { chart }
            };
            byte[] mapBytes = OrtmPackage.EncodeMapCbor(map);

            int rate = RatePermille;
            int replayKeyCount = ReplayKeyCount ?? keys.Length;
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                ChartHash = Convert.FromHexString(chart.ChartHash!),
                FirstTicks = chart.FirstTicks,
                // A fixed text, not the game's version: the same seed gives the same bytes under every version of the game.
                GameVersion = "cases",
                Ruleset = Lanes ? OrtrReplay.RulesetRhythmJudgeLanes : OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = Lanes ? VsrgRhythmJudgeRuleset.Version : RhythmJudgeRules.RhythmTyperVersion,
                Mods = Mods.ToList(),
                RatePermille = (ulong)rate,
                AudioOffsetMs = AudioOffsetMs,
                ReleaseOffsetMs = ReleaseOffsetMs,
                WindowsTicks = Array(RhythmJudgeRules.PressWindows(Level, rate)),
                ReleaseWindowsTicks = Array(RhythmJudgeRules.ReleaseWindows(Level, rate)),
                RhythmJudgeLevel = Level,
                Events = events.ToList(),
                Typing = typing.ToList(),
                Pauses = pauses.ToList(),
                KeyCount = Lanes ? replayKeyCount : null,
                ScratchMask = Lanes && scratchMask != 0 ? scratchMask : null,
                Halves = Lanes && KeymodeKey.OfPlay(GameMode.Vsrg, replayKeyCount, scratchMask, 0).IsDouble ? 2 : null,
                MapLayout = Lanes ? new OrtrLaneLayout(keys.Length, scratchMask, false) : null
            };
            byte[] replayBytes = OrtrPackage.EncodeReplayCbor(replay);

            return new CaseFiles(
                id,
                group,
                purpose,
                StoredZip.Pack((OrtmPackage.MapEntryName, mapBytes), (map.Audio, System.Array.Empty<byte>())),
                StoredZip.Pack(
                    (OrtrPackage.ReplayEntryName, replayBytes),
                    (OrtrPackage.HashEntryName,
                        System.Text.Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(replayBytes))))));
        }

        private static long[] Array(TickJudgeWindows w) => new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss };
    }
}
