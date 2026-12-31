using System;
using System.Collections.Generic;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>Visual lifecycle state of a VSRG hold note for playfield rendering and note sounds.</summary>
    public enum VsrgHoldVisualState : byte
    {
        Pending = 0,
        Active = 1,
        Completed = 2,
        Dropped = 3,
        DroppedRelit = 4
    }

    /// <summary>Configuration parameters for creating a VSRG judging session.</summary>
    public sealed record VsrgJudgeConfig
    {
        public const double MinWindowScale = 0.05;
        public const double MaxWindowScale = 100.0;
        public const double MinOverallDifficulty = 0.0;
        public const double MaxOverallDifficulty = 10.0;

        public int KeyCount { get; init; } = 4;
        public ulong ScratchMask { get; init; }
        public int RatePermille { get; init; } = 1000;
        public double OverallDifficulty { get; init; } = 5.0;
        public int JudgeLevel { get; init; } = JudgeLevels.Standard;
        public double WindowScale { get; init; } = 1.0;
        public long PressOffsetTicks { get; init; }
        public long ReleaseOffsetTicks { get; init; }

        /// <summary>The Rhythm Judge level; only the Rhythm Judge ruleset reads it.</summary>
        public int RhythmJudgeLevel { get; init; } = RhythmJudgeRules.DefaultLevel;

        public VsrgJudgeConfig() { }

        public VsrgJudgeConfig(
            int keyCount,
            ulong scratchMask = 0UL,
            int ratePermille = 1000,
            double overallDifficulty = 5.0,
            int judgeLevel = JudgeLevels.Standard,
            double windowScale = 1.0,
            long pressOffsetTicks = 0L,
            long releaseOffsetTicks = 0L)
        {
            KeyCount = keyCount;
            ScratchMask = scratchMask;
            RatePermille = ratePermille;
            OverallDifficulty = overallDifficulty;
            JudgeLevel = judgeLevel;
            WindowScale = windowScale;
            PressOffsetTicks = pressOffsetTicks;
            ReleaseOffsetTicks = releaseOffsetTicks;
        }

        /// <summary>Window scale clamped to a finite positive range <c>[0.05, 100.0]</c>.</summary>
        public double EffectiveWindowScale =>
            double.IsFinite(WindowScale) && WindowScale > 0.0
                ? Math.Clamp(WindowScale, MinWindowScale, MaxWindowScale)
                : WindowScale <= 0.0 && double.IsFinite(WindowScale)
                    ? MinWindowScale
                    : 1.0;

        /// <summary>Judge level clamped to <see cref="JudgeLevels.Min"/>..<see cref="JudgeLevels.Max"/>.</summary>
        public int EffectiveJudgeLevel => JudgeLevels.Clamp(JudgeLevel);

        /// <summary>Overall difficulty clamped to <c>[0.0, 10.0]</c>, defaulting to <c>5.0</c> if non-finite.</summary>
        public double EffectiveOverallDifficulty =>
            double.IsFinite(OverallDifficulty)
                ? Math.Clamp(OverallDifficulty, MinOverallDifficulty, MaxOverallDifficulty)
                : 5.0;

        /// <summary>Validates key count, scratch mask bounds, and playback rate permille.</summary>
        public void Validate()
        {
            if (!FormatKeys.IsValidVsrgKeyCount(KeyCount))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(KeyCount),
                    KeyCount,
                    $"ERR_VSRG_JUDGE_INVALID_KEYCOUNT: KeyCount must be {KeymodeKey.MinVsrgKeyCount}..{KeymodeKey.MaxVsrgKeyCount}, got {KeyCount}.");
            }

            ulong validMask = (1UL << KeyCount) - 1UL;
            if ((ScratchMask & ~validMask) != 0UL)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ScratchMask),
                    ScratchMask,
                    $"ERR_VSRG_JUDGE_INVALID_SCRATCH_MASK: ScratchMask 0x{ScratchMask:X} has bits outside 0..{KeyCount - 1}.");
            }

            if (RatePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(RatePermille),
                    RatePermille,
                    $"ERR_VSRG_JUDGE_INVALID_RATE: RatePermille must be greater than 0, got {RatePermille}.");
            }
        }
    }

    /// <summary>One chart note in exact 100 ns ticks for a VSRG judging session.</summary>
    /// <param name="Rank">Which of two notes comes first where their times do not say it (<see cref="JudgingOrder"/>).</param>
    public readonly record struct VsrgNoteEntry(
        int NoteIndex,
        byte Column,
        NoteType Type,
        long StartTicks,
        long EndTicks,
        int Rank = 0);

    /// <summary>One chronological judgment or mine-hit event emitted by a VSRG judging session.</summary>
    public readonly record struct VsrgJudgeEvent(
        int NoteIndex,
        byte Column,
        HitResult Judgement,
        long ErrorTicks,
        bool IsRelease,
        bool IsMineHit,
        long ChartTicks,
        // The result of a roll's end, which no press or release timed: it enters no mean error or unstable rate.
        bool IsRollEnd = false);

    /// <summary>
    /// Snapshot of score (<c>0..1_000_000</c>), accuracy in hundred-thousandths of a percent
    /// (<c>0..10_000_000</c>), judgment counts, timing dispersion, and chronological events.
    /// </summary>
    public sealed record VsrgJudgeSummary(
        int Score,
        long AccuracyE5,
        double AccuracyPercent,
        int Combo,
        int MaxCombo,
        int Marvelous,
        int Perfect,
        int Great,
        int Good,
        int Bad,
        int Miss,
        int MineHits,
        int HoldDrops,
        int TotalJudged,
        double MeanErrorMs,
        double UnstableRate,
        IReadOnlyList<VsrgJudgeEvent> Events)
    {
        /// <summary>Projects this summary into a <see cref="TickJudgeSummary"/> for replay verification.</summary>
        public TickJudgeSummary ToTickJudgeSummary() =>
            new(Marvelous, Perfect, Great, Good, Bad, Miss, Score, AccuracyE5, MaxCombo);
    }

    /// <summary>What a press did in a judging session.</summary>
    public enum VsrgPressKind : byte
    {
        /// <summary>No note, mine or hold answered it: an empty press, whether or not the ruleset counts it.</summary>
        Nothing = 0,

        /// <summary>It judged a note, whatever the judgment.</summary>
        Note = 1,

        /// <summary>
        /// It did something else, or the session takes no presses: a mine, a hold taken up again, a roll kept alive, a pause.
        /// </summary>
        Other = 2
    }

    /// <summary>The outcome of <see cref="IVsrgJudgeSession.Press"/>.</summary>
    /// <param name="NoteIndex">The <see cref="VsrgNoteEntry.NoteIndex"/> judged; it means nothing for another kind.</param>
    public readonly record struct VsrgPress(VsrgPressKind Kind, int NoteIndex)
    {
        public static VsrgPress Nothing => new(VsrgPressKind.Nothing, -1);
        public static VsrgPress Other => new(VsrgPressKind.Other, -1);
        public static VsrgPress Note(int noteIndex) => new(VsrgPressKind.Note, noteIndex);
    }

    /// <summary>
    /// Stateful 100 ns tick judging session shared identically between live VSRG gameplay and replay re-judging.
    /// Callers pass raw chart-clock ticks; the session applies configured press and release offsets internally.
    /// </summary>
    public interface IVsrgJudgeSession
    {
        VsrgPress Press(byte column, long chartTicks);
        void Release(byte column, long chartTicks);
        void AdvanceTo(long chartTicks);
        void Pause(long chartTicks);
        void Resume(long chartTicks);
        VsrgJudgeSummary Finish();
        VsrgJudgeSummary GetCurrentSummary();
        VsrgHoldVisualState GetHoldState(int noteIndex);
        bool IsNoteJudged(int noteIndex);

        /// <summary>
        /// Whether no press, release or pause at <paramref name="chartTicks"/> or later can change the result any more, so that
        /// <see cref="Finish"/> gives the same whatever the player still does. Ask it after <see cref="AdvanceTo"/> the same
        /// time.
        /// </summary>
        bool EverythingJudged(long chartTicks);

        /// <summary>
        /// Whether the hold is still held at its end by <paramref name="chartTicks"/>, under rules that complete it there
        /// without a release, although the session may not have judged that far yet.
        /// </summary>
        bool IsHeldToEnd(int noteIndex, long chartTicks) => false;

        /// <summary>
        /// The share of its life a live roll has left at <paramref name="chartTicks"/>, from 1 just after a press to 0 where
        /// it is dropped. It may be asked from the thread that draws.
        /// </summary>
        double RollLifeLeft(int noteIndex, long chartTicks) => 1.0;

        /// <summary>
        /// Updates the press timing offset in 100 ns ticks during an active session (for example when adjusting local
        /// beatmap audio offset before the first note or from the pause menu).
        /// </summary>
        void SetPressOffsetTicks(long pressOffsetTicks) { }
    }

    /// <summary>A session that can tell each result and mine hit as it makes it.</summary>
    internal interface IVsrgResultSource
    {
        /// <summary>
        /// Null, as in play, unless a caller listens. The number is what the result or mine hit adds to the sum the accuracy
        /// comes from; a mine hit takes away, so its number is negative or zero.
        /// </summary>
        Action<VsrgJudgeEvent, long>? OnResult { set; }
    }

    /// <summary>Factory contract for a deterministic VSRG judging ruleset.</summary>
    public interface IVsrgRuleset
    {
        ulong RulesetId { get; }
        string RulesVersion { get; }
        string Name { get; }

        /// <summary>The press windows this ruleset judges with under <paramref name="config"/>.</summary>
        TickJudgeWindows WindowsFor(VsrgJudgeConfig config);

        /// <summary>The hold release windows this ruleset judges with under <paramref name="config"/>.</summary>
        TickJudgeWindows ReleaseWindowsFor(VsrgJudgeConfig config);

        /// <summary>A session that judges with the windows the ruleset derives from <paramref name="config"/>.</summary>
        IVsrgJudgeSession CreateSession(IReadOnlyList<VsrgNoteEntry> notes, VsrgJudgeConfig config);

        /// <summary>
        /// A session that judges presses with <paramref name="windows"/>, such as the ones a replay stores. Whatever else
        /// the ruleset needs comes from <paramref name="config"/>.
        /// </summary>
        IVsrgJudgeSession CreateSession(IReadOnlyList<VsrgNoteEntry> notes, VsrgJudgeConfig config, TickJudgeWindows windows);

        /// <summary>
        /// A session that judges presses with <paramref name="windows"/> and hold releases with
        /// <paramref name="releaseWindows"/>, such as the ones a replay stores.
        /// </summary>
        IVsrgJudgeSession CreateSession(
            IReadOnlyList<VsrgNoteEntry> notes,
            VsrgJudgeConfig config,
            TickJudgeWindows windows,
            TickJudgeWindows releaseWindows);
    }

    /// <summary>Built-in registry mapping VSRG <c>.ortr</c> ruleset identifiers to deterministic rulesets.</summary>
    public static class VsrgRulesetRegistry
    {
        private static readonly IVsrgRuleset Continuous = new VsrgContinuousRuleset();
        private static readonly IVsrgRuleset TimedOd = new VsrgTimedOdRuleset();
        private static readonly IVsrgRuleset RhythmJudge = new VsrgRhythmJudgeRuleset();

        public static bool TryGet(ulong rulesetId, out IVsrgRuleset ruleset)
        {
            switch (rulesetId)
            {
                case OrtrReplay.RulesetVsrgContinuous:
                    ruleset = Continuous;
                    return true;
                case OrtrReplay.RulesetVsrgTimedOd:
                    ruleset = TimedOd;
                    return true;
                case OrtrReplay.RulesetRhythmJudgeLanes:
                    ruleset = RhythmJudge;
                    return true;
                default:
                    ruleset = null!;
                    return false;
            }
        }

        internal static long MineWindowTicks(int ratePermille) =>
            checked(90L * ratePermille * 10L);

        internal static long ClampInt128ToLong(Int128 value)
        {
            if (value > long.MaxValue) return long.MaxValue;
            if (value < long.MinValue) return long.MinValue;
            return (long)value;
        }

        internal static (double MeanErrorMs, double UnstableRate) ComputeTimingStats(
            ReadOnlySpan<VsrgJudgeEvent> events,
            int ratePermille,
            bool includeReleases = true)
        {
            double divisor = 10.0 * ratePermille;
            int count = 0;
            double sum = 0.0;
            for (int i = 0; i < events.Length; i++)
            {
                var ev = events[i];
                if (ev.IsMineHit || ev.IsRollEnd || ev.Judgement == HitResult.Miss || ev.Judgement == HitResult.None
                    || (ev.IsRelease && !includeReleases))
                    continue;
                double errMs = ev.ErrorTicks / divisor;
                sum += errMs;
                count++;
            }

            if (count == 0)
                return (0.0, 0.0);

            double mean = sum / count;
            double varianceSum = 0.0;
            for (int i = 0; i < events.Length; i++)
            {
                var ev = events[i];
                if (ev.IsMineHit || ev.IsRollEnd || ev.Judgement == HitResult.Miss || ev.Judgement == HitResult.None
                    || (ev.IsRelease && !includeReleases))
                    continue;
                double delta = (ev.ErrorTicks / divisor) - mean;
                varianceSum += delta * delta;
            }

            double ur = Math.Sqrt(varianceSum / count) * 10.0;
            return (mean, ur);
        }
    }
}
