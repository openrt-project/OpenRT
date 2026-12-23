using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Timing;
using OpenRT.UI.Preview;

namespace OpenRT.Storage
{
    /// <summary>Full evaluation outcome for a replay, including hit timing errors and stored-result comparison.</summary>
    public sealed record PlayEvaluation(
        PlayRecord Record,
        IReadOnlyList<double> HitErrorsMs,
        bool Rejudged,
        bool MatchesStoredResults,
        string? MismatchDetail);

    /// <summary>
    /// Evaluates an <see cref="OrtrReplay"/> into a <see cref="PlayRecord"/> using <see cref="TickJudge"/> so live
    /// saves and <see cref="ReplayRepairScanner"/> database rebuilds produce bit-identical results.
    /// </summary>
    public static class PlayEvaluator
    {
        private const double SpeedMatchTolerance = 0.001;
        private const double AccuracyE5Divisor = 100_000.0;

        /// <summary>
        /// Computes floored 100 ns tick windows for <paramref name="judgeLevel"/> scaled by
        /// <paramref name="ratePermille"/>, matching <see cref="ScoreProcessor.TickWindows"/>.
        /// </summary>
        public static TickJudgeWindows JudgeLevelWindowsTicks(int judgeLevel, int ratePermille)
        {
            if (ratePermille <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ratePermille),
                    ratePermille,
                    "ERR_PLAY_EVAL_INVALID_RATE: ratePermille must be greater than 0.");
            }

            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            var w = JudgeLevels.WindowsOf(judgeLevel);
            return TickJudgeWindows.FromMilliseconds(
                w.Marvelous * rate,
                w.Perfect * rate,
                w.Great * rate,
                w.Good * rate,
                w.Bad * rate,
                w.Bad * rate);
        }

        /// <summary>
        /// Returns the Rhythm Rating judge level (<c>4..9</c>) whose scaled tick windows match
        /// <paramref name="windowsTicks"/> exactly, or null when the play used OD or custom windows.
        /// </summary>
        public static int? RecoverJudgeLevel(long[]? windowsTicks, ulong ratePermille)
        {
            if (windowsTicks is not { Length: 6 } || ratePermille == 0 || ratePermille > int.MaxValue)
                return null;

            int permille = (int)ratePermille;
            for (int level = JudgeLevels.Min; level <= JudgeLevels.Max; level++)
            {
                var expected = JudgeLevelWindowsTicks(level, permille);
                if (windowsTicks[0] == expected.Marvelous
                    && windowsTicks[1] == expected.Perfect
                    && windowsTicks[2] == expected.Great
                    && windowsTicks[3] == expected.Good
                    && windowsTicks[4] == expected.Bad
                    && windowsTicks[5] == expected.Miss)
                {
                    return level;
                }
            }
            return null;
        }

        /// <summary>Parses an <c>od-override=&lt;val&gt;</c> entry from <paramref name="mods"/> when present and valid.</summary>
        public static double? ParseOdOverride(IReadOnlyList<string>? mods)
        {
            if (mods == null) return null;
            const string prefix = OdOverrideMod.Id + "=";
            for (int i = 0; i < mods.Count; i++)
            {
                string? entry = mods[i];
                if (entry == null || !entry.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string raw = entry[prefix.Length..].Trim();
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                    && double.IsFinite(parsed)
                    && parsed >= OdOverrideMod.Min
                    && parsed <= OdOverrideMod.Max)
                {
                    return OdOverrideMod.Normalize(parsed);
                }
            }
            return null;
        }

        /// <summary>Serializes a replay's mod list into the <c>plays.mods</c> column format.</summary>
        public static string FormatMods(IReadOnlyList<string>? mods) =>
            mods is { Count: > 0 } ? string.Join(",", mods) : "";

        /// <summary>Formats a replay's start timestamp as fixed-width ISO-8601 UTC (<c>yyyy-MM-ddTHH:mm:ssZ</c>).</summary>
        public static string FormatPlayedAtUtc(ulong? playedAtUnixSeconds, DateTimeOffset? fallbackUtc = null) =>
            ReplayPath.ResolveTimestampUtc(playedAtUnixSeconds, fallbackUtc)
                .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        /// <summary>
        /// Evaluates <paramref name="replay"/> into a complete <see cref="PlayRecord"/>. When <paramref name="difficulty"/>
        /// is loaded, a replay of a ruleset this build judges is judged again from the chart: ruleset 0 with both its played
        /// and its J4 windows, the lane rulesets by their own, and Pulse by its level. Otherwise it falls back cleanly to
        /// <see cref="OrtrReplay.Results"/> without throwing.
        /// </summary>
        public static PlayRecord Evaluate(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            BeatmapSet? set = null,
            BeatmapDifficulty? difficulty = null,
            double? odOverride = null,
            DateTimeOffset? fallbackPlayedAtUtc = null,
            RatingResult? precomputedRhythmRating = null) =>
            EvaluateDetailed(
                replay,
                replayRelativePath,
                replaySha256,
                fileLength,
                writeTicks,
                set,
                difficulty,
                odOverride,
                fallbackPlayedAtUtc,
                precomputedRhythmRating).Record;

        /// <summary>Evaluates <paramref name="replay"/> and returns the record, hit errors, and stored-result diff.</summary>
        public static PlayEvaluation EvaluateDetailed(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            BeatmapSet? set = null,
            BeatmapDifficulty? difficulty = null,
            double? odOverride = null,
            DateTimeOffset? fallbackPlayedAtUtc = null,
            RatingResult? precomputedRhythmRating = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentException.ThrowIfNullOrWhiteSpace(replayRelativePath);

            string normalizedPath = replayRelativePath.Replace('\\', '/');
            string sha256 = string.IsNullOrEmpty(replaySha256)
                ? OrtrPackage.ComputeReplaySha256(OrtrPackage.EncodeReplayCbor(replay))
                : replaySha256.ToLowerInvariant();

            int ratePermille = replay.RatePermille > 0 && replay.RatePermille <= int.MaxValue
                ? (int)replay.RatePermille
                : InputTiming.RatePermilleScale;
            double playbackRate = ratePermille / (double)InputTiming.RatePermilleScale;
            int? judgeLevel = replay.Ruleset == OrtrReplay.RulesetVsrgTimedOd || replay.IsPulseRuleset
                ? null
                : RecoverJudgeLevel(replay.WindowsTicks, replay.RatePermille);
            double? effectiveOdOverride = judgeLevel is null && !replay.IsPulseRuleset
                ? (odOverride is double explicitOd && double.IsFinite(explicitOd)
                    ? OdOverrideMod.Normalize(explicitOd)
                    : ParseOdOverride(replay.Mods))
                : null;

            BeatmapSet? resolvedSet = set ?? difficulty?.ParentSet;
            double chartOd = difficulty?.OverallDifficulty ?? effectiveOdOverride ?? OdOverrideMod.DefaultValue;
            string chartHash = replay.ChartHashHex ?? difficulty?.ChartHash ?? "";
            DateTimeOffset? fallbackTime = fallbackPlayedAtUtc
                ?? (writeTicks > 0 ? new DateTimeOffset(writeTicks, TimeSpan.Zero) : null);
            string playedAtUtc = FormatPlayedAtUtc(replay.PlayedAtUnixSeconds, fallbackTime);
            string modsText = FormatMods(replay.Mods);

            bool canRejudgePulseTyping = difficulty != null
                && difficulty.IsLoaded
                && replay.Ruleset == OrtrReplay.RulesetPulseTyping
                && replay.RulesVersion == OrtrPackage.PulseRulesVersion
                && replay.PulseLevel is int storedLevel && PulseRules.IsValidLevel(storedLevel)
                && replay.WindowsTicks is { Length: 6 }
                && replay.ReleaseWindowsTicks is { Length: 6 }
                && replay.RatePermille > 0
                && replay.RatePermille <= int.MaxValue
                && replay.AudioOffsetMs is >= int.MinValue and <= int.MaxValue
                && replay.ReleaseOffsetMs is >= int.MinValue and <= int.MaxValue;

            if (canRejudgePulseTyping)
            {
                return EvaluateRejudgedPulseTyping(
                    replay,
                    normalizedPath,
                    sha256,
                    fileLength,
                    writeTicks,
                    chartHash,
                    playedAtUtc,
                    modsText,
                    ratePermille,
                    playbackRate,
                    chartOd,
                    difficulty!);
            }

            bool canRejudgeTyping = difficulty != null
                && difficulty.IsLoaded
                && replay.Ruleset == OrtrReplay.RulesetOpenRt
                && replay.RulesVersion == OrtrPackage.SupportedOpenRtRulesVersion
                && replay.WindowsTicks is { Length: 6 }
                && replay.RatePermille > 0
                && replay.RatePermille <= int.MaxValue
                && replay.AudioOffsetMs is >= int.MinValue and <= int.MaxValue
                && replay.ReleaseOffsetMs is >= int.MinValue and <= int.MaxValue;

            if (canRejudgeTyping)
            {
                return EvaluateRejudged(
                    replay,
                    normalizedPath,
                    sha256,
                    fileLength,
                    writeTicks,
                    chartHash,
                    playedAtUtc,
                    modsText,
                    ratePermille,
                    playbackRate,
                    judgeLevel,
                    chartOd,
                    effectiveOdOverride,
                    resolvedSet,
                    difficulty!,
                    precomputedRhythmRating);
            }

            bool canRejudgeVsrg = difficulty != null
                && difficulty.IsLoaded
                && replay.IsVsrgRuleset
                && VsrgRulesetRegistry.TryGet(replay.Ruleset, out var vsrgRuleset)
                && replay.RulesVersion == vsrgRuleset.RulesVersion
                && replay.KeyCount is int rk && FormatKeys.IsValidVsrgKeyCount(rk)
                && replay.RatePermille > 0
                && replay.RatePermille <= int.MaxValue
                && replay.AudioOffsetMs is >= int.MinValue and <= int.MaxValue
                && replay.ReleaseOffsetMs is >= int.MinValue and <= int.MaxValue;

            if (canRejudgeVsrg)
            {
                return EvaluateRejudgedVsrg(
                    replay,
                    normalizedPath,
                    sha256,
                    fileLength,
                    writeTicks,
                    chartHash,
                    playedAtUtc,
                    modsText,
                    ratePermille,
                    playbackRate,
                    judgeLevel,
                    chartOd,
                    effectiveOdOverride,
                    difficulty!);
            }

            return EvaluateFromStoredResults(
                replay,
                normalizedPath,
                sha256,
                fileLength,
                writeTicks,
                chartHash,
                playedAtUtc,
                modsText,
                ratePermille,
                playbackRate,
                judgeLevel,
                chartOd,
                effectiveOdOverride);
        }

        private static PlayEvaluation EvaluateRejudged(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            string chartHash,
            string playedAtUtc,
            string modsText,
            int ratePermille,
            double playbackRate,
            int? judgeLevel,
            double chartOd,
            double? odOverride,
            BeatmapSet? set,
            BeatmapDifficulty difficulty,
            RatingResult? precomputedRhythmRating)
        {
            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            var w = replay.WindowsTicks!;
            var playedWindows = new TickJudgeWindows(w[0], w[1], w[2], w[3], w[4], w[5]);
            playedWindows.Validate();
            var j4Windows = JudgeLevelWindowsTicks(JudgeLevels.Standard, ratePermille);

            var notes = ConvertNotes(difficulty);
            var typingSections = ConvertTypingSections(difficulty);
            var hitErrorsMs = new List<double>();
            TickJudgeSummary playedSummary;
            TickJudgeSummary j4Summary;
            try
            {
                long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
                long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks((int)replay.AudioOffsetMs, (int)replay.ReleaseOffsetMs, ratePermille);
                var keyEvents = BuildKeyEvents(replay, pressOffset);
                var typingEvents = BuildTypingEvents(replay);

                playedSummary = DriveTickJudge(
                    notes,
                    typingSections,
                    playedWindows,
                    ratePermille,
                    pressOffset,
                    releaseOffsetTotal,
                    keyEvents,
                    typingEvents,
                    judgment =>
                    {
                        if (judgment.Kind == TickJudgeJudgmentKind.NoteHit
                            && judgment.Result != HitResult.Miss
                            && judgment.Result != HitResult.None)
                        {
                            hitErrorsMs.Add(InputTiming.TicksToMilliseconds(judgment.ErrorTicks) / playbackRate);
                        }
                    });

                j4Summary = playedWindows == j4Windows
                    ? playedSummary
                    : DriveTickJudge(
                        notes,
                        typingSections,
                        j4Windows,
                        ratePermille,
                        pressOffset,
                        releaseOffsetTotal,
                        keyEvents,
                        typingEvents,
                        onJudgment: null);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: judged tick overflow during play evaluation: {ex.Message}", ex);
            }

            int marvelous = ClampLongToInt(playedSummary.Marvelous);
            int perfect = ClampLongToInt(playedSummary.Perfect);
            int great = ClampLongToInt(playedSummary.Great);
            int good = ClampLongToInt(playedSummary.Good);
            int bad = ClampLongToInt(playedSummary.Bad);
            int miss = ClampLongToInt(playedSummary.Miss);
            double accuracy = playedSummary.AccuracyE5 / AccuracyE5Divisor;
            string grade = PlayResult.GradeOf(accuracy, miss);

            int j4Marvelous = ClampLongToInt(j4Summary.Marvelous);
            int j4Perfect = ClampLongToInt(j4Summary.Perfect);
            int j4Great = ClampLongToInt(j4Summary.Great);
            int j4Good = ClampLongToInt(j4Summary.Good);
            int j4Bad = ClampLongToInt(j4Summary.Bad);
            int j4Miss = ClampLongToInt(j4Summary.Miss);
            double j4Accuracy = j4Summary.AccuracyE5 / AccuracyE5Divisor;
            string j4Grade = PlayResult.GradeOf(j4Accuracy, j4Miss);

            var (meanErrorMs, unstableRate) = ComputeTimingStats(hitErrorsMs);
            double? rhythmScore = ComputeRhythmScore(set, difficulty, playbackRate, j4Accuracy, precomputedRhythmRating);
            double? pp = ComputeOfficialPp(
                difficulty,
                accuracy,
                new JudgmentCounts(marvelous, perfect, great, good, bad, miss),
                OfficialModResolver.FromNames(replay.Mods),
                playbackRate,
                odOverride);

            var record = BuildRecord(
                replay,
                replayRelativePath,
                replaySha256,
                fileLength,
                writeTicks,
                chartHash,
                playedAtUtc,
                modsText,
                ratePermille,
                playbackRate,
                judgeLevel,
                chartOd,
                odOverride,
                playedSummary.Score,
                accuracy,
                playedSummary.AccuracyE5,
                ClampLongToInt(playedSummary.MaxCombo),
                grade,
                marvelous,
                perfect,
                great,
                good,
                bad,
                miss,
                rhythmScore,
                pp,
                meanErrorMs,
                unstableRate,
                j4Summary.Score,
                j4Accuracy,
                j4Summary.AccuracyE5,
                j4Grade,
                j4Marvelous,
                j4Perfect,
                j4Great,
                j4Good,
                j4Bad,
                j4Miss);

            var (matches, detail) = CompareWithStoredResults(playedSummary, replay.Results);
            return new PlayEvaluation(record, hitErrorsMs, Rejudged: true, matches, detail);
        }

        // A Pulse typing play judged again from its chart. It has no rating, no pp and no J4 figures here: its windows are
        // not those any of them is worked out from.
        private static PlayEvaluation EvaluateRejudgedPulseTyping(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            string chartHash,
            string playedAtUtc,
            string modsText,
            int ratePermille,
            double playbackRate,
            double chartOd,
            BeatmapDifficulty difficulty)
        {
            ValidateOffsetProducts(replay.RatePermille, replay.AudioOffsetMs, replay.VisualOffsetMs, replay.ReleaseOffsetMs);

            var w = replay.WindowsTicks!;
            var windows = new TickJudgeWindows(w[0], w[1], w[2], w[3], w[4], w[5]);
            windows.Validate();
            var r = replay.ReleaseWindowsTicks!;
            var pulse = new TickJudgePulse(replay.PulseLevel!.Value, new TickJudgeWindows(r[0], r[1], r[2], r[3], r[4], r[5]));

            var hitErrorsMs = new List<double>();
            TickJudgeSummary summary;
            try
            {
                long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
                long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks((int)replay.AudioOffsetMs, (int)replay.ReleaseOffsetMs, ratePermille);

                summary = DriveTickJudge(
                    ConvertNotes(difficulty),
                    ConvertTypingSections(difficulty),
                    windows,
                    ratePermille,
                    pressOffset,
                    releaseOffsetTotal,
                    BuildKeyEvents(replay, pressOffset),
                    BuildTypingEvents(replay),
                    judgment =>
                    {
                        // Presses only: releases have wider windows and stay out of the timing figures.
                        if (judgment.Kind == TickJudgeJudgmentKind.NoteHit
                            && judgment.Result != HitResult.Miss
                            && judgment.Result != HitResult.None)
                        {
                            hitErrorsMs.Add(InputTiming.TicksToMilliseconds(judgment.ErrorTicks) / playbackRate);
                        }
                    },
                    pulse);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: judged tick overflow during play evaluation: {ex.Message}", ex);
            }

            double accuracy = summary.AccuracyE5 / AccuracyE5Divisor;
            var (meanErrorMs, unstableRate) = ComputeTimingStats(hitErrorsMs);

            var record = BuildRecord(
                replay,
                replayRelativePath,
                replaySha256,
                fileLength,
                writeTicks,
                chartHash,
                playedAtUtc,
                modsText,
                ratePermille,
                playbackRate,
                judgeLevel: null,
                chartOd,
                odOverride: null,
                summary.Score,
                accuracy,
                summary.AccuracyE5,
                ClampLongToInt(summary.MaxCombo),
                PulseRules.GradeOf(accuracy, summary.Great + summary.Good + summary.Bad + summary.Miss),
                ClampLongToInt(summary.Marvelous),
                ClampLongToInt(summary.Perfect),
                ClampLongToInt(summary.Great),
                ClampLongToInt(summary.Good),
                ClampLongToInt(summary.Bad),
                ClampLongToInt(summary.Miss),
                rhythmScore: null,
                pp: null,
                meanErrorMs,
                unstableRate,
                j4Score: 0,
                j4Accuracy: 0.0,
                j4AccuracyE5: 0,
                j4Grade: "",
                j4Marvelous: 0,
                j4Perfect: 0,
                j4Great: 0,
                j4Good: 0,
                j4Bad: 0,
                j4Miss: 0);

            var (matches, detail) = CompareWithStoredResults(summary, replay.Results);
            return new PlayEvaluation(record, hitErrorsMs, Rejudged: true, matches, detail);
        }

        private static PlayEvaluation EvaluateRejudgedVsrg(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            string chartHash,
            string playedAtUtc,
            string modsText,
            int ratePermille,
            double playbackRate,
            int? judgeLevel,
            double chartOd,
            double? odOverride,
            BeatmapDifficulty difficulty)
        {
            var (summary, rejudge) = OrtrPackage.RejudgeVsrg(replay, difficulty, odOverride);

            var hitErrorsMs = new List<double>();
            for (int i = 0; i < summary.Events.Count; i++)
            {
                var ev = summary.Events[i];
                if (!ev.IsMineHit && ev.Judgement != HitResult.Miss && ev.Judgement != HitResult.None
                    && !(ev.IsRelease && replay.IsPulseRuleset))
                    hitErrorsMs.Add(InputTiming.TicksToMilliseconds(ev.ErrorTicks) / playbackRate);
            }

            double accuracy = summary.AccuracyE5 / AccuracyE5Divisor;
            string grade = replay.IsPulseRuleset
                ? PulseRules.GradeOf(accuracy, (long)summary.Great + summary.Good + summary.Bad + summary.Miss + summary.MineHits)
                : PlayResult.GradeOf(accuracy, summary.Miss);
            var (meanErrorMs, unstableRate) = ComputeTimingStats(hitErrorsMs);

            long j4Score = 0;
            double j4Accuracy = 0.0;
            long j4AccuracyE5 = 0;
            string j4Grade = "";
            int j4Marvelous = 0, j4Perfect = 0, j4Great = 0, j4Good = 0, j4Bad = 0, j4Miss = 0;
            int? recordJudgeLevel = replay.Ruleset == OrtrReplay.RulesetVsrgContinuous
                ? (judgeLevel ?? JudgeLevels.Standard)
                : null;

            if (replay.Ruleset == OrtrReplay.RulesetVsrgContinuous)
            {
                VsrgJudgeSummary j4Summary;
                if (recordJudgeLevel == JudgeLevels.Standard && (replay.WindowsTicks is null || judgeLevel == JudgeLevels.Standard))
                {
                    j4Summary = summary;
                }
                else
                {
                    var vsrgNotes = new VsrgNoteEntry[difficulty.Notes.Count];
                    for (int i = 0; i < difficulty.Notes.Count; i++)
                    {
                        var n = difficulty.Notes[i];
                        vsrgNotes[i] = new VsrgNoteEntry(i, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks);
                    }
                    j4Summary = OrtrPackage.RejudgeVsrgCore(
                        replay, vsrgNotes, difficulty.OverallDifficulty, odOverride, judgeLevelOverride: JudgeLevels.Standard).Summary;
                }

                j4Score = j4Summary.Score;
                j4AccuracyE5 = j4Summary.AccuracyE5;
                j4Accuracy = j4Summary.AccuracyE5 / AccuracyE5Divisor;
                j4Grade = PlayResult.GradeOf(j4Accuracy, j4Summary.Miss);
                j4Marvelous = j4Summary.Marvelous;
                j4Perfect = j4Summary.Perfect;
                j4Great = j4Summary.Great;
                j4Good = j4Summary.Good;
                j4Bad = j4Summary.Bad;
                j4Miss = j4Summary.Miss;
            }

            double? rhythmScore = ComputeVsrgRhythmScore(difficulty, playbackRate, accuracy);

            var record = BuildRecord(
                replay,
                replayRelativePath,
                replaySha256,
                fileLength,
                writeTicks,
                chartHash,
                playedAtUtc,
                modsText,
                ratePermille,
                playbackRate,
                recordJudgeLevel,
                chartOd,
                odOverride,
                summary.Score,
                accuracy,
                summary.AccuracyE5,
                summary.MaxCombo,
                grade,
                summary.Marvelous,
                summary.Perfect,
                summary.Great,
                summary.Good,
                summary.Bad,
                summary.Miss,
                rhythmScore,
                pp: null,
                meanErrorMs,
                unstableRate,
                j4Score,
                j4Accuracy,
                j4AccuracyE5,
                j4Grade,
                j4Marvelous,
                j4Perfect,
                j4Great,
                j4Good,
                j4Bad,
                j4Miss);

            return new PlayEvaluation(record, hitErrorsMs, Rejudged: true, rejudge.MatchesStoredResults, rejudge.MismatchDetail);
        }

        private static PlayEvaluation EvaluateFromStoredResults(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            string chartHash,
            string playedAtUtc,
            string modsText,
            int ratePermille,
            double playbackRate,
            int? judgeLevel,
            double chartOd,
            double? odOverride)
        {
            long score = 0;
            long accuracyE5 = 0;
            double accuracy = 0.0;
            int maxCombo = 0;
            string grade = "";
            int marvelous = 0, perfect = 0, great = 0, good = 0, bad = 0, miss = 0;

            long j4Score = 0;
            double j4Accuracy = 0.0;
            long j4AccuracyE5 = 0;
            string j4Grade = "";
            int j4Marvelous = 0, j4Perfect = 0, j4Great = 0, j4Good = 0, j4Bad = 0, j4Miss = 0;

            if (replay.Results is { } stored)
            {
                score = ClampUlongToLong(stored.Score);
                accuracyE5 = ClampUlongToLong(stored.Accuracy);
                maxCombo = ClampUlongToInt(stored.MaxCombo);
                marvelous = ClampUlongToInt(stored.Marvelous);
                perfect = ClampUlongToInt(stored.Perfect);
                great = ClampUlongToInt(stored.Great);
                good = ClampUlongToInt(stored.Good);
                bad = ClampUlongToInt(stored.Bad);
                miss = ClampUlongToInt(stored.Miss);

                long total = (long)marvelous + perfect + great + good + bad + miss;
                if (replay.Ruleset == OrtrReplay.RulesetOpenRt || replay.IsVsrgRuleset || replay.IsPulseRuleset)
                {
                    accuracy = (accuracyE5 > 0 || total > 0)
                        ? Math.Clamp(accuracyE5 / AccuracyE5Divisor, 0.0, 100.0)
                        : 100.0;
                }
                else if (accuracyE5 == 0 && total > 0)
                {
                    accuracy = ScoreProcessor.EstimateTierAccuracy(marvelous, perfect, great, good, bad, miss);
                }
                else
                {
                    accuracy = accuracyE5 > 0
                        ? Math.Clamp(accuracyE5 / AccuracyE5Divisor, 0.0, 100.0)
                        : 100.0;
                }
                if (accuracyE5 == 0 && accuracy > 0.0)
                    accuracyE5 = Math.Clamp((long)Math.Floor(accuracy * AccuracyE5Divisor + 0.5), 0L, TimingAccuracy.MaxAccuracyE5);
                else
                    accuracyE5 = Math.Clamp(accuracyE5, 0L, TimingAccuracy.MaxAccuracyE5);
                grade = replay.IsPulseRuleset
                    ? PulseRules.GradeOf(accuracy, (long)great + good + bad + miss + (stored.MineHits > 0 ? 1 : 0))
                    : PlayResult.GradeOf(accuracy, miss);

                if (judgeLevel == JudgeLevels.Standard)
                {
                    j4Score = score;
                    j4Accuracy = accuracy;
                    j4AccuracyE5 = accuracyE5;
                    j4Grade = grade;
                    j4Marvelous = marvelous;
                    j4Perfect = perfect;
                    j4Great = great;
                    j4Good = good;
                    j4Bad = bad;
                    j4Miss = miss;
                }
            }

            var record = BuildRecord(
                replay,
                replayRelativePath,
                replaySha256,
                fileLength,
                writeTicks,
                chartHash,
                playedAtUtc,
                modsText,
                ratePermille,
                playbackRate,
                judgeLevel,
                chartOd,
                odOverride,
                score,
                accuracy,
                accuracyE5,
                maxCombo,
                grade,
                marvelous,
                perfect,
                great,
                good,
                bad,
                miss,
                rhythmScore: null,
                pp: null,
                meanErrorMs: null,
                unstableRate: null,
                j4Score,
                j4Accuracy,
                j4AccuracyE5,
                j4Grade,
                j4Marvelous,
                j4Perfect,
                j4Great,
                j4Good,
                j4Bad,
                j4Miss);

            return new PlayEvaluation(record, Array.Empty<double>(), Rejudged: false, MatchesStoredResults: true, MismatchDetail: null);
        }

        private static PlayRecord BuildRecord(
            OrtrReplay replay,
            string replayRelativePath,
            string replaySha256,
            long fileLength,
            long writeTicks,
            string chartHash,
            string playedAtUtc,
            string modsText,
            int ratePermille,
            double playbackRate,
            int? judgeLevel,
            double chartOd,
            double? odOverride,
            long score,
            double accuracy,
            long accuracyE5,
            int maxCombo,
            string grade,
            int marvelous,
            int perfect,
            int great,
            int good,
            int bad,
            int miss,
            double? rhythmScore,
            double? pp,
            double? meanErrorMs,
            double? unstableRate,
            long j4Score,
            double j4Accuracy,
            long j4AccuracyE5,
            string j4Grade,
            int j4Marvelous,
            int j4Perfect,
            int j4Great,
            int j4Good,
            int j4Bad,
            int j4Miss) => new()
            {
                ReplayPath = replayRelativePath,
                ReplaySha256 = replaySha256,
                FileLength = fileLength,
                WriteTicks = writeTicks,
                ChartHash = chartHash,
                Mode = replay.IsVsrgRuleset ? GameMode.Vsrg : GameMode.Typing,
                KeyCount = replay.IsVsrgRuleset && replay.KeyCount is int kc ? kc : FormatKeys.KeyCount,
                ScratchMask = replay.IsVsrgRuleset && replay.ScratchMask is ulong sm ? sm : 0UL,
                OnlineMapId = string.IsNullOrEmpty(replay.MapId) ? null : replay.MapId,
                OnlineChartId = string.IsNullOrEmpty(replay.ChartId) ? null : replay.ChartId,
                ChartName = string.IsNullOrEmpty(replay.ChartName) ? null : replay.ChartName,
                Player = string.IsNullOrEmpty(replay.Player) ? null : replay.Player,
                PlayedAtUtc = playedAtUtc,
                GameVersion = replay.GameVersion ?? "",
                Origin = replay.Origin,
                Ruleset = ClampUlongToInt(replay.Ruleset),
                RulesVersion = ClampUlongToInt(replay.RulesVersion),
                Score = score,
                Accuracy = accuracy,
                AccuracyE5 = accuracyE5,
                MaxCombo = maxCombo,
                Grade = grade,
                Marvelous = marvelous,
                Perfect = perfect,
                Great = great,
                Good = good,
                Bad = bad,
                Miss = miss,
                JudgeLevel = judgeLevel,
                OverallDifficulty = chartOd,
                OdOverride = odOverride,
                PlaybackRate = playbackRate,
                RatePermille = ratePermille,
                Mods = modsText,
                AudioOffsetMs = replay.AudioOffsetMs,
                VisualOffsetMs = replay.VisualOffsetMs,
                ReleaseOffsetMs = replay.ReleaseOffsetMs,
                StoryboardVisuals = replay.StoryboardVisuals,
                RhythmScore = rhythmScore,
                Pp = pp,
                MeanErrorMs = meanErrorMs,
                UnstableRate = unstableRate,
                J4Score = j4Score,
                J4Accuracy = j4Accuracy,
                J4AccuracyE5 = j4AccuracyE5,
                J4Grade = j4Grade,
                J4Marvelous = j4Marvelous,
                J4Perfect = j4Perfect,
                J4Great = j4Great,
                J4Good = j4Good,
                J4Bad = j4Bad,
                J4Miss = j4Miss
            };

        private static TickJudgeSummary DriveTickJudge(
            TickJudgeNote[] notes,
            TickJudgeTypingSection[] typingSections,
            TickJudgeWindows windows,
            int ratePermille,
            long pressOffset,
            long releaseOffsetTotal,
            TickJudgeKeyEvent[] keyEvents,
            TickJudgeTypingEvent[]? typingEvents,
            Action<TickJudgeJudgment>? onJudgment,
            TickJudgePulse? pulse = null)
        {
            var judge = new TickJudge(notes, typingSections, windows, ratePermille, onJudgment: onJudgment)
            {
                Pulse = pulse,
                ReleaseOffsetTicks = checked(releaseOffsetTotal - pressOffset)
            };

            int ti = 0;
            int ki = 0;
            int tCount = typingEvents?.Length ?? 0;
            int kCount = keyEvents.Length;

            while (ti < tCount || ki < kCount)
            {
                bool takeTyping = ti < tCount && (ki >= kCount || typingEvents![ti].RawTicks <= keyEvents[ki].RawTicks);
                if (takeTyping)
                {
                    var te = typingEvents![ti++];
                    long s = InputTiming.JudgedPressTicks(te.RawTicks, pressOffset);
                    switch (te.Kind)
                    {
                        case TickJudge.TypingKindChar:
                            judge.ProcessTypingChar(s, te.Codepoint);
                            break;
                        case TickJudge.TypingKindBackspace:
                            judge.ProcessTypingBackspace(s);
                            break;
                        case TickJudge.TypingKindFreeToggle:
                            judge.ProcessFreeTypingToggle(s);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(
                                nameof(typingEvents),
                                te.Kind,
                                $"ERR_TICK_JUDGE_INVALID_TYPING_KIND: unknown typing event kind {te.Kind}.");
                    }
                }
                else
                {
                    var ke = keyEvents[ki++];
                    long s = InputTiming.JudgedPressTicks(ke.RawTicks, pressOffset);
                    if (ke.IsRelease)
                    {
                        long releaseJudged = InputTiming.JudgedReleaseTicks(ke.RawTicks, releaseOffsetTotal);
                        judge.ProcessRelease(s, releaseJudged, ke.Key, ke.IsPaused, ke.PausedAtJudgedTicks);
                    }
                    else
                    {
                        judge.ProcessPress(s, ke.Key);
                    }
                }
            }

            judge.DrainRemaining();
            return judge.GetSummary();
        }

        private static TickJudgeNote[] ConvertNotes(BeatmapDifficulty difficulty)
        {
            var notes = new TickJudgeNote[difficulty.Notes.Count];
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var n = difficulty.Notes[i];
                if (!FormatKeys.TryFromPlayfield(n.Key, out byte key))
                    throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: chart note {i} key '{n.Key}' is outside the 41 positional keys.");
                notes[i] = new TickJudgeNote(n.StartTime.Ticks, n.EffectiveEndTime.Ticks, key, n.Type == NoteType.Hold);
            }
            return notes;
        }

        private static TickJudgeTypingSection[] ConvertTypingSections(BeatmapDifficulty difficulty)
        {
            var sections = new TickJudgeTypingSection[difficulty.TypingSections.Count];
            for (int i = 0; i < difficulty.TypingSections.Count; i++)
            {
                var s = difficulty.TypingSections[i];
                sections[i] = new TickJudgeTypingSection(s.StartTime.Ticks, s.EndTime.Ticks, s.Text);
            }
            return sections;
        }

        private static TickJudgeKeyEvent[] BuildKeyEvents(OrtrReplay replay, long pressOffset)
        {
            var events = replay.Events ?? new List<OrtrEvent>();
            var pauses = replay.Pauses ?? new List<OrtrPause>();

            int prevEnd = 0;
            for (int p = 0; p < pauses.Count; p++)
            {
                var pause = pauses[p];
                if (pause.StartEventIndex < 0 || pause.EndEventIndex < pause.StartEventIndex || pause.EndEventIndex > events.Count)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] event slice [{pause.StartEventIndex}, {pause.EndEventIndex}) is outside [0, {events.Count}].");
                if (p > 0 && pause.StartEventIndex < prevEnd)
                    throw new InvalidDataException($"ERR_ORTR_PAUSES_INVALID: pauses[{p}] overlaps previous pause.");
                prevEnd = pause.EndEventIndex;
            }

            var keyEvents = new TickJudgeKeyEvent[events.Count];
            int pauseIndex = 0;
            for (int i = 0; i < events.Count; i++)
            {
                while (pauseIndex < pauses.Count && i >= pauses[pauseIndex].EndEventIndex)
                    pauseIndex++;

                bool isPaused = pauseIndex < pauses.Count
                    && i >= pauses[pauseIndex].StartEventIndex
                    && i < pauses[pauseIndex].EndEventIndex;
                long pausedAtJudged = isPaused
                    ? InputTiming.JudgedPressTicks(pauses[pauseIndex].TimeTicks, pressOffset)
                    : 0L;

                var ev = events[i];
                if (!FormatKeys.IsValidKey(ev.Key))
                    throw new InvalidDataException($"ERR_ORTR_EVENTS_INVALID: events[{i}].key {ev.Key} must be 0..40.");
                keyEvents[i] = new TickJudgeKeyEvent(
                    ev.TimeTicks,
                    ev.Key,
                    ev.Kind == OrtrEventKind.Release,
                    isPaused,
                    pausedAtJudged);
            }

            return keyEvents;
        }

        private static TickJudgeTypingEvent[]? BuildTypingEvents(OrtrReplay replay)
        {
            if (replay.Typing is not { Count: > 0 } typing)
                return null;

            var result = new TickJudgeTypingEvent[typing.Count];
            for (int i = 0; i < typing.Count; i++)
            {
                var t = typing[i];
                result[i] = new TickJudgeTypingEvent(t.TimeTicks, (byte)t.Kind, t.CharScalar);
            }
            return result;
        }

        private static void ValidateOffsetProducts(ulong ratePermille, long audioOffset, long visualOffset, long releaseOffset)
        {
            Int128 r10 = (Int128)ratePermille * 10;
            CheckSigned64Product((Int128)500 * r10, "500 * ratePermille * 10");
            CheckSigned64Product((Int128)audioOffset * r10, "audioOffset * ratePermille * 10");
            CheckSigned64Product((Int128)visualOffset * r10, "visualOffset * ratePermille * 10");
            CheckSigned64Product((Int128)releaseOffset * r10, "releaseOffset * ratePermille * 10");
            CheckSigned64Product(((Int128)audioOffset + releaseOffset) * r10, "(audioOffset + releaseOffset) * ratePermille * 10");
        }

        private static void CheckSigned64Product(Int128 value, string expression)
        {
            if (value < long.MinValue || value > long.MaxValue)
                throw new InvalidDataException($"ERR_ORTR_FIELD_INVALID: {expression} overflows signed 64-bit integer.");
        }

        private static (double? MeanErrorMs, double? UnstableRate) ComputeTimingStats(List<double> hitErrorsMs)
        {
            if (hitErrorsMs.Count == 0)
                return (null, null);

            double sum = 0.0;
            for (int i = 0; i < hitErrorsMs.Count; i++)
                sum += hitErrorsMs[i];
            double mean = sum / hitErrorsMs.Count;

            double varianceSum = 0.0;
            for (int i = 0; i < hitErrorsMs.Count; i++)
            {
                double delta = hitErrorsMs[i] - mean;
                varianceSum += delta * delta;
            }
            double unstableRate = Math.Sqrt(varianceSum / hitErrorsMs.Count) * 10.0;
            return (mean, unstableRate);
        }

        private static double? ComputeRhythmScore(
            BeatmapSet? set,
            BeatmapDifficulty difficulty,
            double playbackRate,
            double j4Accuracy,
            RatingResult? precomputed)
        {
            RatingResult? rating = precomputed ?? (set != null ? RhythmRating.Rate(set, difficulty, playbackRate) : null);
            if (rating?.Rr is not double rr || !double.IsFinite(rr))
                return null;
            double value = RhythmScore.Calculate(rr, j4Accuracy);
            return double.IsFinite(value) ? value : null;
        }

        private static double? ComputeVsrgRhythmScore(
            BeatmapDifficulty difficulty,
            double playbackRate,
            double accuracyPercent)
        {
            if (!double.IsFinite(playbackRate) || playbackRate <= 0.0 || !double.IsFinite(accuracyPercent))
                return null;

            try
            {
                var breakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(difficulty, playbackRate);
                if (!double.IsFinite(breakdown.Overall) || breakdown.Overall <= 0.0)
                    return null;
                var perf = VsrgPerformanceCalculator.Calculate(breakdown, accuracyPercent);
                return double.IsFinite(perf.Overall) ? perf.Overall : null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_PERFORMANCE_FAILED: {difficulty.Name}: {ex.Message}");
                return null;
            }
        }

        private static double? ComputeOfficialPp(
            BeatmapDifficulty difficulty,
            double accuracy,
            JudgmentCounts counts,
            OfficialMods officialMods,
            double playbackRate,
            double? odOverride)
        {
            try
            {
                var officialJudgments = PlayRating.ToOfficial(counts);
                double modSpeed = OfficialModTransforms.SpeedMultiplier(officialMods);
                double value;
                if (Math.Abs(playbackRate - modSpeed) <= SpeedMatchTolerance)
                {
                    value = odOverride is double od
                        ? OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, officialMods, od)
                        : OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, officialMods);
                }
                else if (odOverride is double customOd)
                {
                    var baseInput = OfficialFormulaInput.FromDifficulty(difficulty, playbackRate);
                    var customInput = new OfficialFormulaInput(
                        baseInput.Notes,
                        baseInput.TypingSections,
                        OfficialModTransforms.TransformOverallDifficultyAtRate(customOd, playbackRate));
                    value = OfficialPerformance.Calculate(customInput, accuracy, officialJudgments);
                }
                else
                {
                    value = OfficialPerformance.Calculate(difficulty, accuracy, officialJudgments, playbackRate);
                }

                return double.IsFinite(value) ? value : null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
            {
                Console.WriteLine($"[WARN] ERR_RATING_PERFORMANCE_FAILED: {difficulty.Name}: {ex.Message}");
                return null;
            }
        }

        private static (bool Matches, string? Detail) CompareWithStoredResults(TickJudgeSummary summary, OrtrResults? stored)
        {
            if (stored is null)
                return (true, null);

            var diffs = new List<string>(4);
            if (stored.Counts is not { Length: 6 }
                || stored.Marvelous != (ulong)summary.Marvelous
                || stored.Perfect != (ulong)summary.Perfect
                || stored.Great != (ulong)summary.Great
                || stored.Good != (ulong)summary.Good
                || stored.Bad != (ulong)summary.Bad
                || stored.Miss != (ulong)summary.Miss)
            {
                diffs.Add(
                    $"counts rejudged=[{summary.Marvelous},{summary.Perfect},{summary.Great},{summary.Good},{summary.Bad},{summary.Miss}] " +
                    $"stored=[{stored.Marvelous},{stored.Perfect},{stored.Great},{stored.Good},{stored.Bad},{stored.Miss}]");
            }
            if (stored.Score != (ulong)summary.Score)
                diffs.Add($"score rejudged={summary.Score} stored={stored.Score}");
            if (stored.Accuracy != (ulong)summary.AccuracyE5)
                diffs.Add($"accuracy rejudged={summary.AccuracyE5} stored={stored.Accuracy}");
            if (stored.MaxCombo != (ulong)summary.MaxCombo)
                diffs.Add($"maxCombo rejudged={summary.MaxCombo} stored={stored.MaxCombo}");

            return diffs.Count == 0 ? (true, null) : (false, string.Join("; ", diffs));
        }

        private static int ClampLongToInt(long value) =>
            value >= int.MaxValue ? int.MaxValue : value <= int.MinValue ? int.MinValue : (int)value;

        private static int ClampUlongToInt(ulong value) =>
            value >= int.MaxValue ? int.MaxValue : (int)value;

        private static long ClampUlongToLong(ulong value) =>
            value >= long.MaxValue ? long.MaxValue : (long)value;
    }
}
