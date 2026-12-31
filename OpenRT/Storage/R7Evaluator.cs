using System;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;

namespace OpenRT.Storage
{
    /// <summary>What a play earns when its inputs are judged by Rhythm Judge R7.</summary>
    public sealed record R7Result(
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
    /// for what it holds; <paramref name="Result"/> is null then, and for a play that <see cref="R7Evaluator.CanJudge"/>
    /// rules out.
    /// </summary>
    public sealed record R7Judgement(R7Result? Result, bool Failed);

    /// <summary>
    /// Judges any play again at Rhythm Judge R7, the level ratings and standardized scores use, whatever rules it was made with.
    /// The result follows from the chart, the presses and releases, the typing inputs, the pauses, the chart mods, the
    /// speed and the offsets alone.
    /// </summary>
    public static class R7Evaluator
    {
        /// <summary>
        /// The dated version of R7 evaluation (<c>docs/versions/r7-evaluation.md</c>), or <c>draft</c> while it can still
        /// change. Stored beside an R7 score and the rating it gives so plays evaluated by an earlier version are judged and
        /// rated again.
        /// </summary>
        public const string Version = "2026-12-31";

        /// <summary>Prefix written to <c>plays.r7_version</c> once this version has failed to judge an old play.</summary>
        public const string FailedVersionPrefix = "failed:";

        /// <summary>Marker written to <c>plays.r7_version</c> when judging fails under <see cref="Version"/>.</summary>
        public static string FailedVersion => FailedVersionPrefix + Version;

        /// <summary>Whether <paramref name="version"/> equals the current <see cref="Version"/>.</summary>
        public static bool IsCurrentVersion(string? version) =>
            string.Equals(version, Version, StringComparison.Ordinal);

        /// <summary>Whether <paramref name="version"/> marks a failed evaluation attempt.</summary>
        public static bool IsFailedVersion(string? version) =>
            !string.IsNullOrEmpty(version) && version.StartsWith(FailedVersionPrefix, StringComparison.Ordinal);

        /// <summary>The level every play is judged at.</summary>
        public const int Level = RhythmJudgeRules.DefaultLevel;

        /// <summary>
        /// Whether this build knows the judging rule and origin of <paramref name="replay"/> well enough to judge or live-rescore it.
        /// </summary>
        public static bool CanJudgeRules(OrtrReplay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);
            return replay.Origin == OrtrReplay.OriginOpenRt
                && OrtrPackage.IsSupportedRulesVersion(replay.Ruleset, replay.RulesVersion);
        }

        /// <summary>
        /// Whether the inputs of <paramref name="replay"/> can be judged against <paramref name="difficulty"/> at all.
        /// </summary>
        public static bool CanJudge(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(difficulty);
            return CanJudgeRules(replay);
        }

        /// <summary>
        /// Judges <paramref name="replay"/> against the loaded chart <paramref name="difficulty"/>, or returns null when
        /// <see cref="CanJudge"/> says no.
        /// </summary>
        /// <exception cref="System.IO.InvalidDataException">The replay or the chart holds values that cannot be judged.</exception>
        public static R7Result? Judge(OrtrReplay replay, BeatmapDifficulty difficulty)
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
            replay = replay.MovedTo(difficulty.ChartHash, difficulty.FirstTicks);

            return replay.IsVsrgRuleset ? JudgeLanes(replay, difficulty) : JudgeTyping(replay, difficulty);
        }

        /// <summary>
        /// <see cref="Judge"/>, with a replay or chart that cannot be judged logged under <paramref name="name"/> instead of
        /// thrown.
        /// </summary>
        public static R7Judgement TryJudge(OrtrReplay replay, BeatmapDifficulty difficulty, string name)
        {
            try
            {
                return new R7Judgement(Judge(replay, difficulty), Failed: false);
            }
            catch (Exception ex) when (ex is System.IO.InvalidDataException or OverflowException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[WARN] ERR_PLAY_EVAL_R7_FAILED: {name}: {ex.Message}");
                return new R7Judgement(null, Failed: true);
            }
        }

        private static R7Result JudgeTyping(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            int ratePermille = (int)replay.RatePermille;
            long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
            TickJudgeSummary summary = TickJudge.Rejudge(
                PlayEvaluator.ConvertNotes(difficulty),
                PlayEvaluator.ConvertTypingSections(difficulty),
                RhythmJudgeRules.PressWindows(Level, ratePermille),
                ratePermille,
                (int)replay.AudioOffsetMs,
                (int)replay.ReleaseOffsetMs,
                PlayEvaluator.BuildKeyEvents(replay, pressOffset),
                PlayEvaluator.BuildTypingEvents(replay),
                new RhythmJudgeTickRules(Level, RhythmJudgeRules.ReleaseWindows(Level, ratePermille)));

            double accuracy = summary.AccuracyE5 / 100_000.0;
            return new R7Result(
                summary.Score,
                summary.AccuracyE5,
                RhythmJudgeRules.GradeOf(accuracy, summary.Great + summary.Good + summary.Bad + summary.Miss),
                Count(summary.Marvelous),
                Count(summary.Perfect),
                Count(summary.Great),
                Count(summary.Good),
                Count(summary.Bad),
                Count(summary.Miss));
        }

        /// <summary>
        /// The inputs of <paramref name="replay"/> as a Rhythm Judge replay of its mode at <paramref name="level"/>, so that the
        /// judges of Rhythm Judge can judge it at that level. It holds no results.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The level is not one of the thirteen, or the speed is not positive.</exception>
        public static OrtrReplay AsRhythmJudge(OrtrReplay replay, int level)
        {
            ArgumentNullException.ThrowIfNull(replay);
            int ratePermille = (int)replay.RatePermille;
            return new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = replay.Origin,
                ChartHash = replay.ChartHash,
                FirstTicks = replay.FirstTicks,
                SourceFileSha256 = replay.SourceFileSha256,
                ReadingVersion = replay.ReadingVersion,
                SourceChart = replay.SourceChart,
                BmsMd5 = replay.BmsMd5,
                ProfileId = replay.ProfileId,
                PlayedAtUnixSeconds = replay.PlayedAtUnixSeconds,
                GameVersion = replay.GameVersion,
                Ruleset = replay.IsVsrgRuleset ? OrtrReplay.RulesetRhythmJudgeLanes : OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = replay.IsVsrgRuleset ? VsrgRhythmJudgeRuleset.Version : RhythmJudgeRules.RhythmTyperVersion,
                KeyCount = replay.KeyCount,
                ScratchMask = replay.ScratchMask,
                Halves = replay.Halves,
                MapLayout = replay.MapLayout,
                RatePermille = replay.RatePermille,
                AudioOffsetMs = replay.AudioOffsetMs,
                VisualOffsetMs = replay.VisualOffsetMs,
                ReleaseOffsetMs = replay.ReleaseOffsetMs,
                Mods = replay.Mods,
                Events = replay.Events,
                Typing = replay.Typing,
                Pauses = replay.Pauses,
                RhythmJudgeLevel = level,
                WindowsTicks = Ticks(RhythmJudgeRules.PressWindows(level, ratePermille)),
                ReleaseWindowsTicks = Ticks(RhythmJudgeRules.ReleaseWindows(level, ratePermille))
            };
        }

        // The lane judge already re-judges a Rhythm Judge lane replay, chart mods and pauses included, so the play is handed to it
        // as one of level R7.
        private static R7Result JudgeLanes(OrtrReplay replay, BeatmapDifficulty difficulty)
        {
            var (summary, _) = OrtrPackage.RejudgeVsrg(AsRhythmJudge(replay, Level), difficulty);

            double accuracy = summary.AccuracyE5 / 100_000.0;
            return new R7Result(
                summary.Score,
                summary.AccuracyE5,
                RhythmJudgeRules.GradeOf(accuracy, (long)summary.Great + summary.Good + summary.Bad + summary.Miss + summary.MineHits),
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
