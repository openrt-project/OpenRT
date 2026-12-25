using System;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Storage
{
    /// <summary>What a play earns when its inputs are judged by Pulse R7.</summary>
    public sealed record P7Result(
        long Score,
        long AccuracyE5,
        string Grade,
        int Marvelous,
        int Perfect,
        int Great,
        int Good,
        int Bad,
        int Miss);

    /// <summary>
    /// A judging at R7 that has been done. <paramref name="Failed"/> says that the replay or the chart could not be judged
    /// for what it holds; <paramref name="Result"/> is null then, and for a play that <see cref="P7Evaluator.CanJudge"/>
    /// rules out.
    /// </summary>
    public sealed record P7Judgement(P7Result? Result, bool Failed);

    /// <summary>
    /// Judges any play again at Pulse R7, the level ratings and standardized scores use, whatever rules it was made with.
    /// The result follows from the chart, the presses and releases, the typing inputs, the pauses, the chart mods, the
    /// speed and the offsets alone.
    /// </summary>
    public static class P7Evaluator
    {
        /// <summary>
        /// Stored beside an R7 score. A change that could alter an R7 score raises it, and every play below it is judged
        /// again.
        /// </summary>
        public const int Version = 3;

        /// <summary>The level every play is judged at.</summary>
        public const int Level = PulseRules.DefaultLevel;

        /// <summary>
        /// Whether the inputs of <paramref name="replay"/> can be judged against <paramref name="difficulty"/> at all. A
        /// converted Rhythm Typer replay holds no typing inputs, so a chart with typing sections cannot be judged from it.
        /// </summary>
        public static bool CanJudge(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(difficulty);
            if (replay.Ruleset > OrtrReplay.RulesetPulseLanes)
                return false;
            return replay.IsVsrgRuleset
                || replay.Origin != OrtrReplay.OriginRhythmTyper
                || difficulty.TypingSections.Count == 0;
        }

        /// <summary>
        /// Judges <paramref name="replay"/> against the loaded chart <paramref name="difficulty"/>, or returns null when
        /// <see cref="CanJudge"/> says no.
        /// </summary>
        /// <exception cref="System.IO.InvalidDataException">The replay or the chart holds values that cannot be judged.</exception>
        public static P7Result? Judge(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            if (!CanJudge(replay, difficulty))
                return null;

            if (replay.RatePermille == 0 || replay.RatePermille > int.MaxValue
                || replay.AudioOffsetMs is < int.MinValue or > int.MaxValue
                || replay.ReleaseOffsetMs is < int.MinValue or > int.MaxValue)
            {
                throw new System.IO.InvalidDataException("ERR_ORTR_FIELD_INVALID: the rate or an offset is out of range.");
            }
            PlayEvaluator.ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            return replay.IsVsrgRuleset ? JudgeLanes(replay, difficulty) : JudgeTyping(replay, difficulty);
        }

        /// <summary>
        /// <see cref="Judge"/>, with a replay or chart that cannot be judged logged under <paramref name="name"/> instead of
        /// thrown.
        /// </summary>
        public static P7Judgement TryJudge(OrtrReplay replay, BeatmapDifficulty difficulty, string name)
        {
            try
            {
                return new P7Judgement(Judge(replay, difficulty), Failed: false);
            }
            catch (Exception ex) when (ex is System.IO.InvalidDataException or OverflowException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_PLAY_EVAL_P7_FAILED: {name}: {ex.Message}");
                return new P7Judgement(null, Failed: true);
            }
        }

        private static P7Result JudgeTyping(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            int ratePermille = (int)replay.RatePermille;
            long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
            TickJudgeSummary summary = TickJudge.Rejudge(
                PlayEvaluator.ConvertNotes(difficulty),
                PlayEvaluator.ConvertTypingSections(difficulty),
                PulseRules.PressWindows(Level, ratePermille),
                ratePermille,
                (int)replay.AudioOffsetMs,
                (int)replay.ReleaseOffsetMs,
                PlayEvaluator.BuildKeyEvents(replay, pressOffset),
                PlayEvaluator.BuildTypingEvents(replay),
                new TickJudgePulse(Level, PulseRules.ReleaseWindows(Level, ratePermille)));

            double accuracy = summary.AccuracyE5 / 100_000.0;
            return new P7Result(
                summary.Score,
                summary.AccuracyE5,
                PulseRules.GradeOf(accuracy, summary.Great + summary.Good + summary.Bad + summary.Miss),
                Count(summary.Marvelous),
                Count(summary.Perfect),
                Count(summary.Great),
                Count(summary.Good),
                Count(summary.Bad),
                Count(summary.Miss));
        }

        /// <summary>
        /// The inputs of <paramref name="replay"/> as a Pulse replay of its mode at <paramref name="level"/>, so that the
        /// Pulse judges can judge it at that level. It holds no results.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen, or the speed is not positive.</exception>
        public static OrtrReplay AsPulse(OrtrReplay replay, int level)
        {
            ArgumentNullException.ThrowIfNull(replay);
            int ratePermille = (int)replay.RatePermille;
            return new OrtrReplay
            {
                MinorVersion = OrtrPackage.PulseMinorVersion,
                Origin = replay.Origin,
                ChartHash = replay.ChartHash,
                Player = replay.Player,
                PlayedAtUnixSeconds = replay.PlayedAtUnixSeconds,
                GameVersion = replay.GameVersion,
                Ruleset = replay.IsVsrgRuleset ? OrtrReplay.RulesetPulseLanes : OrtrReplay.RulesetPulseTyping,
                RulesVersion = OrtrPackage.PulseRulesVersion,
                KeyCount = replay.KeyCount,
                ScratchMask = replay.ScratchMask,
                RatePermille = replay.RatePermille,
                AudioOffsetMs = replay.AudioOffsetMs,
                VisualOffsetMs = replay.VisualOffsetMs,
                ReleaseOffsetMs = replay.ReleaseOffsetMs,
                Mods = replay.Mods,
                Events = replay.Events,
                Typing = replay.Typing,
                Pauses = replay.Pauses,
                PulseLevel = level,
                WindowsTicks = Ticks(PulseRules.PressWindows(level, ratePermille)),
                ReleaseWindowsTicks = Ticks(PulseRules.ReleaseWindows(level, ratePermille))
            };
        }

        // The lane judge already re-judges a Pulse lane replay, chart mods and pauses included, so the play is handed to it
        // as one of level R7.
        private static P7Result JudgeLanes(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            var (summary, _) = OrtrPackage.RejudgeVsrg(AsPulse(replay, Level), difficulty);

            double accuracy = summary.AccuracyE5 / 100_000.0;
            return new P7Result(
                summary.Score,
                summary.AccuracyE5,
                PulseRules.GradeOf(accuracy, (long)summary.Great + summary.Good + summary.Bad + summary.Miss + summary.MineHits),
                summary.Marvelous,
                summary.Perfect,
                summary.Great,
                summary.Good,
                summary.Bad,
                summary.Miss);
        }

        private static long[] Ticks(TickJudgeWindows w) => new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss };

        private static int Count(long value) => (int)Math.Clamp(value, 0L, int.MaxValue);
    }
}
