using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Localization;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.UI.Preview
{
    /// <summary>One installed custom ruleset item offered in the Results ruleset picker popover.</summary>
    public sealed record ResultsCustomRulesetItem(string Id, string Name);

    /// <summary>
    /// State for the direct clickable Results screen ruleset preview popover (Official RT OD conversion,
    /// Rhythm Judge R1–R13, Etterna J4–J9, osu!mania OD 0–10, and installed custom rulesets).
    /// </summary>
    public sealed record ResultsRulesetPickerView(
        bool IsOpen,
        bool IsRhythmTyperMode,
        double ChartOd,
        string? ActiveSelectionKey,
        IReadOnlyList<ResultsCustomRulesetItem> CustomRulesets);

    /// <summary>One judgement tier row for a temporary custom-ruleset rescore preview.</summary>
    public sealed record PlayResultJudgementRow(TextBuilt<string> NameWords, int Count, string ColorHex)
    {
        public string Name => NameWords.Value;
    }

    /// <summary>
    /// Non-destructive, in-memory live replay rescore preview under a selected ruleset.
    /// Displayed on the results screen only and discarded on exit without modifying saved plays or replays.
    /// </summary>
    public sealed record PlayResultRescoreView(
        string RulesetId,
        TextBuilt<string> RulesetWords,
        string Grade,
        long Score,
        double Accuracy,
        int DecimalPlaces,
        int MaxCombo,
        TextBuilt<string>? LampWords,
        IReadOnlyList<PlayResultJudgementRow> Judgements,
        IReadOnlyList<double> HitErrors,
        double MeanErrorMs,
        double UnstableRate,
        double TimingRangeMs,
        double PerfectWindowMs,
        double GreatWindowMs,
        double GoodWindowMs,
        bool BuiltIn = false,
        double MarvelousWindowMs = 0.0)
    {
        // As a play result does, a preview holds how to ask for its lines.
        public string RulesetName => RulesetWords.Value;
        public string? Lamp => LampWords?.Value;

        /// <summary>Player-facing non-destructive banner text shown while previewing this ruleset.</summary>
        public string BannerText => Texts.Results.TemporaryViewNotice(RulesetName);
    }

    /// <summary>What the results say about keeping the play, when there is something to say.</summary>
    public enum PlaySaveNotice
    {
        /// <summary>The play is saved, or nothing is known against it yet.</summary>
        None = 0,

        /// <summary>Neither the score nor the replay could be saved; the play can be saved again.</summary>
        PlayUnsaved,

        /// <summary>The score is saved and the replay is not; it can be saved again.</summary>
        ReplayUnsaved,

        /// <summary>The replay is saved and the score is not; it can be saved again, or comes with the next start.</summary>
        ScoreUnsaved,

        /// <summary>The play is being saved again.</summary>
        SavingAgain,

        /// <summary>No play on this chart can be saved, because the chart has no identity.</summary>
        ChartUnfit
    }

    /// <summary>A finished play judged again at Rhythm Judge R7, when it was not played at R7.</summary>
    public sealed record PlayResultR7View(
        string Grade,
        long Score,
        double Accuracy,
        int? Marvelous,
        int Perfect,
        int Great,
        int Good,
        int Bad,
        int Miss);

    /// <summary>
    /// What the results screen shows about one finished play. The gallery fills it with sample numbers; the game fills
    /// it from the play's score and judgements.
    /// </summary>
    /// <param name="Marvelous">The count of the tier above perfect, or null for a ruleset without it (the row is hidden).</param>
    /// <param name="RatingLabelWords">The heading of the rating tile.</param>
    /// <param name="RatingTextWords">Its value, or what stands for one that is missing or still being worked out.</param>
    /// <param name="HitErrors">Timing errors of the hit notes in milliseconds, negative when early.</param>
    /// <param name="TimingRangeMs">How far either side of zero the timing graph reaches: the bad window, so every judged hit lands where it was.</param>
    /// <param name="PerfectWindowMs">
    /// Errors within this are drawn in the perfect colour, within <paramref name="GreatWindowMs"/> in great, within
    /// <paramref name="GoodWindowMs"/> in good, beyond in bad.
    /// </param>
    /// <param name="ModsLabelWords">The mods chip, or null without mods.</param>
    /// <param name="HasReplay">Default availability for replay export when <paramref name="CanExport"/> is null.</param>
    /// <param name="JudgeLabelWords">
    /// The short name of the rules the play was judged by (see <see cref="PlayLabel"/>), or null when a chip already names
    /// them or they are unknown.
    /// </param>
    /// <param name="SaveNotice">Shown as a strip under the title, with a button where the play can be saved again.</param>
    /// <param name="Unsaved">The play itself while it is not saved in full, for that button; null while it is being saved.</param>
    public sealed record PlayResult(
        string Grade, long Score, double Accuracy, int MaxCombo,
        int? Marvelous, int Perfect, int Great, int Good, int Bad, int Miss,
        TextBuilt<string> RatingLabelWords, TextBuilt<string> RatingTextWords,
        IReadOnlyList<double> HitErrors, double TimingRangeMs, double PerfectWindowMs, double GreatWindowMs,
        TextBuilt<string>? ModsLabelWords, TextBuilt<string> PlayedTextWords, bool HasReplay,
        TextBuilt<string>? JudgeLabelWords = null,
        double GoodWindowMs = double.PositiveInfinity,
        PlayResultR7View? AlternateR7 = null,
        bool IsR7Selected = false,
        bool? CanExport = null,
        bool CanWatchReplay = false,
        string PrimaryActionLabel = PlayResult.RetryAction,
        TextBuilt<string>? TimingStatusWords = null,
        string? ReplayPath = null,
        double? StoredMeanErrorMs = null,
        double? StoredUnstableRate = null,
        TextBuilt<string>? PlayerNameWords = null,
        string? AvatarPath = null,
        long AvatarWriteTicks = 0,
        PlayResultRescoreView? TemporaryRescore = null,
        TextBuilt<string>? ActiveRulesetWords = null,
        IReadOnlyList<string>? AvailableRulesetNames = null,
        PlaySaveNotice SaveNotice = PlaySaveNotice.None,
        FinishedPlay? Unsaved = null,
        bool UseOfficialJudgmentColours = false,
        double MarvelousWindowMs = 0.0,
        bool IsOfficialRt = false,
        ResultsRulesetPickerView? RulesetPicker = null,
        bool IsEarlierReading = false)
    {
        // A play result holds how to ask for its lines, never the words, so that it follows the words in use.
        public string RatingLabel => RatingLabelWords.Value;
        public string RatingText => RatingTextWords.Value;
        public string? ModsLabel => ModsLabelWords?.Value;
        public string PlayedText => PlayedTextWords.Value;
        public string? JudgeLabel => JudgeLabelWords?.Value;
        public string? TimingStatusText => TimingStatusWords?.Value;
        public string? ActiveRulesetName => ActiveRulesetWords?.Value;
        public string? PlayerName => PlayerNameWords?.Value;

        // The actions of the results screen are ids; what a button says is ActionText.
        public const string RetryAction = "Retry";
        public const string PlayAction = "Play";
        public const string WatchReplayAction = "Watch replay";
        public const string ExportReplayAction = "Export replay";
        public const string SaveAgainAction = "saveAgain";
        public const string PlayedModeAction = "Played";
        public const string R7ModeAction = "scoreAtR7";

        /// <summary>What the R7 segment of the mode toggle says.</summary>
        public static string R7ModeLabel => Texts.Common.RhythmJudgeLevel(R7Evaluator.Level);
        public const string RescorePreviousAction = "RescorePrevious";
        public const string RescoreNextAction = "RescoreNext";
        public const string RescoreResetAction = "Reset ruleset";
        public const string RescoreTogglePickerAction = "RescoreTogglePicker";
        public const string RescorePickerAreaAction = "RescorePickerArea";
        public const string RescorePickerCloseAction = "RescorePickerClose";
        public const string RescoreOfficialChartOdAction = "RescoreOfficialChartOd";
        public const string RescoreOfficialOdPrefix = "RescoreOfficialOd:";
        public const string RescoreRhythmJudgePrefix = "RescoreRhythmJudge:";
        public const string RescoreEtternaPrefix = "RescoreEtterna:";
        public const string RescoreOsuChartOdAction = "RescoreOsuChartOd";
        public const string RescoreOsuOdPrefix = "RescoreOsuOd:";
        public const string RescoreCustomPrefix = "RescoreCustom:";
        public const string DoneAction = "Done";

        /// <summary>Whether <paramref name="action"/> belongs to the anchored Results ruleset picker popover.</summary>
        public static bool IsRescorePickerAction(string action) =>
            action is RescorePickerAreaAction or RescorePickerCloseAction
                or RescoreOfficialChartOdAction or RescoreOsuChartOdAction
            || action.StartsWith(RescoreOfficialOdPrefix, StringComparison.Ordinal)
            || action.StartsWith(RescoreRhythmJudgePrefix, StringComparison.Ordinal)
            || action.StartsWith(RescoreEtternaPrefix, StringComparison.Ordinal)
            || action.StartsWith(RescoreOsuOdPrefix, StringComparison.Ordinal)
            || action.StartsWith(RescoreCustomPrefix, StringComparison.Ordinal);

        /// <summary>The words on the button of <paramref name="action"/>.</summary>
        public static string ActionText(string action) => action switch
        {
            RetryAction => Texts.Common.PlayAgain(),
            PlayAction => Texts.Common.PlaySong(),
            WatchReplayAction => Texts.Results.ViewReplay(),
            ExportReplayAction => Texts.Results.SaveReplay(),
            SaveAgainAction => Texts.Results.SavePlayAgain(),
            DoneAction => Texts.Common.FinishViewing(),
            _ => action
        };

        /// <summary>Whether the play can be saved again from the results.</summary>
        public bool CanSaveAgain => SaveNotice is PlaySaveNotice.PlayUnsaved or PlaySaveNotice.ReplayUnsaved or PlaySaveNotice.ScoreUnsaved;

        /// <summary>What the strip under the title says about keeping the play, or null when there is nothing to say.</summary>
        public string? SaveNoticeText => SaveNotice switch
        {
            PlaySaveNotice.PlayUnsaved => Texts.Results.PlayUnsaved(),
            PlaySaveNotice.ReplayUnsaved => Texts.Results.ReplayUnsaved(),
            PlaySaveNotice.ScoreUnsaved => Texts.Results.ScoreUnsaved(),
            PlaySaveNotice.SavingAgain => Texts.Results.PlaySaving(),
            PlaySaveNotice.ChartUnfit => Texts.Results.ChartUnfit(),
            _ => null
        };

        /// <summary>Whether the replay package is present on disk and can be exported.</summary>
        public bool CanExportReplay => CanExport ?? HasReplay;

        /// <summary>The average timing error in milliseconds (negative = early on average); falls back to stored SQLite value before timing hydration, or 0 without finite hits.</summary>
        public double MeanError
        {
            get
            {
                ComputeFiniteTimingStats(out int count, out double mean, out _);
                if (count > 0 && double.IsFinite(mean))
                    return mean;
                return StoredMeanErrorMs is double m && double.IsFinite(m) ? m : 0.0;
            }
        }

        /// <summary>Ten times the standard deviation of the timing errors; falls back to stored SQLite value before timing hydration, or 0 without finite hits.</summary>
        public double UnstableRate
        {
            get
            {
                ComputeFiniteTimingStats(out int count, out _, out double ur);
                if (count > 0 && double.IsFinite(ur) && ur >= 0.0)
                    return ur;
                return StoredUnstableRate is double s && double.IsFinite(s) && s >= 0.0 ? s : 0.0;
            }
        }

        private void ComputeFiniteTimingStats(out int count, out double mean, out double unstableRate)
        {
            count = 0;
            mean = 0.0;
            double m2 = 0.0;
            for (int i = 0; i < HitErrors.Count; i++)
            {
                double x = HitErrors[i];
                if (!double.IsFinite(x)) continue;
                count++;
                double delta = x - mean;
                mean += delta / count;
                m2 += delta * (x - mean);
            }
            unstableRate = count > 0 ? Math.Sqrt(Math.Max(0.0, m2 / count)) * 10.0 : 0.0;
        }

        /// <summary>
        /// Rhythm Typer's letter grade: accuracy rounded to two decimals; SS needs 100% and S needs 95%, both without a
        /// miss; then A from 90%, B from 80%, C from 70%, D from 60%, and F below.
        /// </summary>
        public static string GradeOf(double accuracyPercent, int misses)
        {
            if (!double.IsFinite(accuracyPercent)) return "F";
            double rounded = Math.Round(accuracyPercent, 2, MidpointRounding.AwayFromZero);
            bool noMiss = misses == 0;
            if (rounded >= 100 && noMiss) return "SS";
            if (rounded >= 95 && noMiss) return "S";
            if (rounded >= 90) return "A";
            if (rounded >= 80) return "B";
            if (rounded >= 70) return "C";
            if (rounded >= 60) return "D";
            return "F";
        }
    }

    /// <summary>
    /// Manages temporary, strictly in-memory replay rescoring on the Results screen, using
    /// <see cref="CustomRulesetSession.RescoreReplay(OrtrReplay, IReadOnlyList{VsrgNoteEntry}, CustomRulesetDefinition, IReadOnlyList{TickJudgeTypingSection})"/>
    /// and, for Rhythm Judge, the judges the library evaluates saved plays with.
    /// Never writes to the play database or replay files; <see cref="Clear"/> reverts all state on exit.
    /// </summary>
    public sealed class ResultsLiveRescoreSession
    {
        private readonly object sync = new();
        private OrtrReplay? replay;
        private IReadOnlyList<VsrgNoteEntry>? notes;
        private BeatmapDifficulty? difficulty;
        private IReadOnlyList<RulesetEntry> rulesets = Array.Empty<RulesetEntry>();
        private string[] names = Array.Empty<string>();
        private int playedIndex = -1;
        private TextBuilt<string>? playedLabel;
        private int activeIndex = -1;
        private string? activeSelectionKey;
        private PlayResultRescoreView? currentPreview;

        public bool IsAvailable
        {
            get { lock (sync) return replay != null && notes != null && rulesets.Count > 1; }
        }

        public bool IsPreviewing
        {
            get { lock (sync) return currentPreview != null; }
        }

        public IReadOnlyList<string>? AvailableNames
        {
            get { lock (sync) return IsAvailableLocked() ? names : null; }
        }

        /// <summary>The ruleset the numbers are shown under, as a result holds it.</summary>
        public TextBuilt<string>? ActiveRuleset
        {
            get { lock (sync) return ActiveRulesetLocked(); }
        }

        public string? ActiveRulesetName => ActiveRuleset?.Value;

        public PlayResultRescoreView? CurrentPreview
        {
            get { lock (sync) return currentPreview; }
        }

        /// <summary>Builds the picker view snapshot for the Results screen popover, or null when unavailable.</summary>
        public ResultsRulesetPickerView? BuildPickerView(bool isOpen)
        {
            lock (sync)
            {
                if (!IsAvailableLocked()) return null;
                bool isTyping = difficulty?.Mode == GameMode.Typing || (difficulty == null && replay != null && !replay.IsVsrgRuleset);
                double chartOd = difficulty != null && double.IsFinite(difficulty.OverallDifficulty)
                    ? OfficialRtRules.ClampOd(difficulty.OverallDifficulty)
                    : 5.0;
                var custom = new List<ResultsCustomRulesetItem>();
                for (int i = 0; i < rulesets.Count; i++)
                {
                    var r = rulesets[i];
                    if (!r.IsBuiltIn)
                        custom.Add(new ResultsCustomRulesetItem(r.Id, ShippedNames.NameOf(r.Definition)));
                }
                return new ResultsRulesetPickerView(isOpen, isTyping, chartOd, activeSelectionKey, custom);
            }
        }

        /// <summary>
        /// Configures the session for a finished or hydrated replay. Resets any active preview. Rhythm Judge is offered when
        /// <paramref name="sourceDifficulty"/> is given and the replay holds the inputs its judge needs: at the level of a
        /// Rhythm Judge play, and at R7 for any other.
        /// </summary>
        public void Configure(
            OrtrReplay? sourceReplay,
            IReadOnlyList<VsrgNoteEntry>? sourceNotes,
            IReadOnlyList<RulesetEntry>? compatibleRulesets,
            string? playedRulesetId = null,
            TextBuilt<string>? playedRulesetLabel = null,
            BeatmapDifficulty? sourceDifficulty = null)
        {
            lock (sync)
            {
                currentPreview = null;

                var offered = sourceReplay == null ? null : OfferedFor(sourceReplay, sourceDifficulty, compatibleRulesets);
                if (sourceReplay == null || sourceNotes == null || offered == null || offered.Count <= 1)
                {
                    ClearLocked();
                    return;
                }

                replay = sourceReplay;
                notes = sourceNotes;
                difficulty = sourceDifficulty;
                rulesets = offered;
                names = new string[rulesets.Count];
                playedIndex = -1;
                for (int i = 0; i < rulesets.Count; i++)
                {
                    names[i] = ShippedNames.NameOf(rulesets[i].Definition);
                    if (!string.IsNullOrWhiteSpace(playedRulesetId)
                        && string.Equals(rulesets[i].Id, playedRulesetId, StringComparison.OrdinalIgnoreCase))
                    {
                        playedIndex = i;
                    }
                }
                playedLabel = playedRulesetLabel;
                activeIndex = playedIndex;
                activeSelectionKey = null;
            }
        }

        /// <summary>
        /// Cycles forward (<paramref name="direction"/> &gt;= 0) or backward (&lt; 0) across available rulesets,
        /// returning the updated temporary preview (or null when landing back on the original played ruleset).
        /// </summary>
        public bool TryCycle(int direction, out PlayResultRescoreView? preview, out string? activeName)
        {
            OrtrReplay? localReplay;
            IReadOnlyList<VsrgNoteEntry>? localNotes;
            BeatmapDifficulty? localDifficulty;
            RulesetEntry? targetEntry = null;
            int nextIdx;
            string? resolvedName;

            lock (sync)
            {
                if (!IsAvailableLocked())
                {
                    preview = null;
                    activeName = null;
                    return false;
                }

                int step = direction >= 0 ? 1 : -1;
                if (playedIndex >= 0)
                {
                    int current = activeIndex >= 0 ? activeIndex : playedIndex;
                    nextIdx = (current + step + rulesets.Count) % rulesets.Count;
                }
                else
                {
                    // Slot -1 represents the original played result when it is not one of the listed rulesets.
                    int slots = rulesets.Count + 1;
                    int pos = (activeIndex + 1 + step + slots) % slots;
                    nextIdx = pos - 1;
                }

                if (nextIdx == playedIndex || nextIdx < 0)
                {
                    activeIndex = playedIndex;
                    activeSelectionKey = null;
                    currentPreview = null;
                    preview = null;
                    activeName = ActiveRulesetLocked()?.Value;
                    return true;
                }

                localReplay = replay;
                localNotes = notes;
                localDifficulty = difficulty;
                targetEntry = rulesets[nextIdx];
            }

            PlayResultRescoreView computed = RescoreToView(localReplay!, localNotes!, targetEntry!, localDifficulty);
            lock (sync)
            {
                if (!ReferenceEquals(replay, localReplay))
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                activeIndex = nextIdx;
                activeSelectionKey = $"custom:{targetEntry!.Id}";
                currentPreview = computed;
                resolvedName = computed.RulesetName;
            }

            preview = computed;
            activeName = resolvedName;
            return true;
        }

        /// <summary>Previews the replay directly under Official RT at the chart's OD or an explicit <paramref name="overrideOd"/>.</summary>
        public bool TrySelectOfficialRt(double? overrideOd, bool speedScalesOd, out PlayResultRescoreView? preview, out string? activeName)
        {
            OrtrReplay? localReplay;
            BeatmapDifficulty? localDifficulty;
            double targetOd;
            string selectionKey;
            lock (sync)
            {
                if (!IsAvailableLocked() || replay!.IsVsrgRuleset || difficulty is not { IsLoaded: true })
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                localReplay = replay;
                localDifficulty = difficulty;
                targetOd = OfficialRtRules.ClampOd(overrideOd ?? localDifficulty.OverallDifficulty);
                selectionKey = overrideOd.HasValue
                    ? $"official:{(int)Math.Round(targetOd)}"
                    : "official:chart";
            }

            PlayResultRescoreView computed = RescoreAtOfficialRt(localReplay!, localDifficulty!, targetOd, speedScalesOd);
            return CommitDirectPreview(localReplay!, selectionKey, computed, out preview, out activeName);
        }

        /// <summary>Previews the replay directly at Rhythm Judge <paramref name="level"/> (R1..R13).</summary>
        public bool TrySelectRhythmJudge(int level, out PlayResultRescoreView? preview, out string? activeName)
        {
            int clamped = Math.Clamp(level, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel);
            OrtrReplay? localReplay;
            BeatmapDifficulty? localDifficulty;
            lock (sync)
            {
                if (!IsAvailableLocked() || difficulty is not { IsLoaded: true })
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                localReplay = replay;
                localDifficulty = difficulty;
            }

            GameMode mode = localReplay!.IsVsrgRuleset ? GameMode.Vsrg : GameMode.Typing;
            var def = CustomRulesetPresets.RhythmJudge(clamped, mode);
            string id = mode == GameMode.Vsrg ? VsrgRulesetChoice.IdOfRhythmJudge(clamped) : RulesetLibrary.IdTypingRhythmJudge;
            var entry = new RulesetEntry(id, IsBuiltIn: true, FilePath: null, def.CalculateFunctionalHash(), def);
            PlayResultRescoreView computed = RescoreAtRhythmJudge(localReplay, localDifficulty, entry, clamped);
            return CommitDirectPreview(localReplay, $"rj:{clamped}", computed, out preview, out activeName);
        }

        /// <summary>Previews a Mania replay directly at Etterna Judge <paramref name="judgeLevel"/> (J4..J9).</summary>
        public bool TrySelectEtterna(int judgeLevel, out PlayResultRescoreView? preview, out string? activeName)
        {
            int clamped = JudgeLevels.Clamp(judgeLevel);
            OrtrReplay? localReplay;
            IReadOnlyList<VsrgNoteEntry>? localNotes;
            BeatmapDifficulty? localDifficulty;
            lock (sync)
            {
                if (!IsAvailableLocked())
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                localReplay = replay;
                localNotes = notes;
                localDifficulty = difficulty;
            }

            var def = localReplay!.IsVsrgRuleset ? CustomRulesetPresets.VsrgContinuous(clamped) : CustomRulesetPresets.TypingStandard(clamped);
            var entry = new RulesetEntry(VsrgRulesetChoice.IdOfJudge(clamped), IsBuiltIn: true, FilePath: null, def.CalculateFunctionalHash(), def);
            PlayResultRescoreView computed = RescoreToView(localReplay, localNotes!, entry, localDifficulty);
            return CommitDirectPreview(localReplay, $"etterna:{clamped}", computed, out preview, out activeName);
        }

        /// <summary>Previews a Mania replay directly under osu!mania at the chart's OD or an explicit <paramref name="overrideOd"/>.</summary>
        public bool TrySelectOsuMania(double? overrideOd, out PlayResultRescoreView? preview, out string? activeName)
        {
            OrtrReplay? localReplay;
            IReadOnlyList<VsrgNoteEntry>? localNotes;
            BeatmapDifficulty? localDifficulty;
            double targetOd;
            string selectionKey;
            lock (sync)
            {
                if (!IsAvailableLocked() || !replay!.IsVsrgRuleset)
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                localReplay = replay;
                localNotes = notes;
                localDifficulty = difficulty;
                double rawOd = overrideOd ?? localDifficulty?.OverallDifficulty ?? 8.0;
                targetOd = double.IsFinite(rawOd) ? Math.Clamp(rawOd, 0.0, 10.0) : 8.0;
                selectionKey = overrideOd.HasValue
                    ? $"osu:{(int)Math.Round(targetOd)}"
                    : "osu:chart";
            }

            var def = CustomRulesetPresets.VsrgTimedOd(targetOd);
            var entry = new RulesetEntry($"builtin:vsrg-timed-od{(int)Math.Round(targetOd)}", IsBuiltIn: true, FilePath: null, def.CalculateFunctionalHash(), def);
            PlayResultRescoreView computed = RescoreToView(localReplay!, localNotes!, entry, localDifficulty);
            return CommitDirectPreview(localReplay!, selectionKey, computed, out preview, out activeName);
        }

        /// <summary>Previews the replay directly under an installed custom ruleset matching <paramref name="rulesetId"/>.</summary>
        public bool TrySelectById(string rulesetId, out PlayResultRescoreView? preview, out string? activeName)
        {
            OrtrReplay? localReplay;
            IReadOnlyList<VsrgNoteEntry>? localNotes;
            BeatmapDifficulty? localDifficulty;
            RulesetEntry? target = null;
            int idx = -1;
            lock (sync)
            {
                if (!IsAvailableLocked() || string.IsNullOrWhiteSpace(rulesetId))
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                for (int i = 0; i < rulesets.Count; i++)
                {
                    if (string.Equals(rulesets[i].Id, rulesetId, StringComparison.OrdinalIgnoreCase))
                    {
                        target = rulesets[i];
                        idx = i;
                        break;
                    }
                }
                if (target == null)
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                localReplay = replay;
                localNotes = notes;
                localDifficulty = difficulty;
            }

            PlayResultRescoreView computed = RescoreToView(localReplay!, localNotes!, target!, localDifficulty);
            return CommitDirectPreview(localReplay!, $"custom:{target!.Id}", computed, out preview, out activeName, idx);
        }

        private bool CommitDirectPreview(
            OrtrReplay expectedReplay,
            string selectionKey,
            PlayResultRescoreView computed,
            out PlayResultRescoreView? preview,
            out string? activeName,
            int nextIndex = -1)
        {
            lock (sync)
            {
                if (!ReferenceEquals(replay, expectedReplay))
                {
                    preview = currentPreview;
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                activeIndex = nextIndex;
                activeSelectionKey = selectionKey;
                currentPreview = computed;
                preview = computed;
                activeName = computed.RulesetName;
                return true;
            }
        }

        /// <summary>Reverts any active temporary rescore preview back to the original played result.</summary>
        public bool TryReset(out string? activeName)
        {
            lock (sync)
            {
                if (!IsAvailableLocked() || currentPreview == null)
                {
                    activeName = ActiveRulesetLocked()?.Value;
                    return false;
                }
                activeIndex = playedIndex;
                activeSelectionKey = null;
                currentPreview = null;
                activeName = ActiveRulesetLocked()?.Value;
                return true;
            }
        }

        /// <summary>Clears all session references and reverts preview state when leaving Results.</summary>
        public void Clear()
        {
            lock (sync) ClearLocked();
        }

        private bool IsAvailableLocked() => replay != null && notes != null && rulesets.Count > 1;

        private TextBuilt<string>? ActiveRulesetLocked()
        {
            if (!IsAvailableLocked()) return null;
            if (currentPreview != null) return currentPreview.RulesetWords;
            if (playedIndex >= 0 && playedIndex < rulesets.Count)
            {
                var definition = rulesets[playedIndex].Definition;
                return new TextBuilt<string>(() => ShippedNames.NameOf(definition));
            }
            return playedLabel != null && !string.IsNullOrWhiteSpace(playedLabel.Value)
                ? playedLabel
                : new TextBuilt<string>(Texts.Common.ShowRecordedResult);
        }

        private void ClearLocked()
        {
            replay = null;
            notes = null;
            difficulty = null;
            rulesets = Array.Empty<RulesetEntry>();
            names = Array.Empty<string>();
            playedIndex = -1;
            playedLabel = null;
            activeIndex = -1;
            activeSelectionKey = null;
            currentPreview = null;
        }

        /// <summary>
        /// Converts a loaded <see cref="BeatmapDifficulty"/> (VSRG or Typing) into <see cref="VsrgNoteEntry"/> items,
        /// applying replay VSRG mod transforms (mirror, random, no-ln, no-mines) when present. A typing note is a tap, as the
        /// game judges it.
        /// </summary>
        public static IReadOnlyList<VsrgNoteEntry> BuildNoteEntries(BeatmapDifficulty difficulty, IReadOnlyList<string>? replayMods = null,
            ulong? playedScratchMask = null)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            if (difficulty.Mode == GameMode.Vsrg)
            {
                var raw = new VsrgNoteEntry[difficulty.Notes.Count];
                for (int i = 0; i < difficulty.Notes.Count; i++)
                {
                    var n = difficulty.Notes[i];
                    raw[i] = new VsrgNoteEntry(i, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks, n.JudgingRank);
                }
                return replayMods != null && VsrgChartTransforms.TryParseFromMods(replayMods, out var transformOptions)
                    ? VsrgChartTransforms.ApplyToNoteEntries(raw, difficulty.KeyCount, playedScratchMask ?? difficulty.Keymode.ScratchMask, transformOptions)
                    : raw;
            }

            var typing = new List<VsrgNoteEntry>(difficulty.Notes.Count);
            for (int i = 0; i < difficulty.Notes.Count; i++)
            {
                var n = difficulty.Notes[i];
                byte column = FormatKeys.TryParse(n.Key, out byte parsed) ? parsed : n.Column;
                if (!FormatKeys.IsValidKey(column)) continue;
                typing.Add(new VsrgNoteEntry(typing.Count, column, n.Type == NoteType.Typing ? NoteType.Tap : n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks, n.JudgingRank));
            }
            return typing;
        }

        // The entries this replay can be shown under: none when it lacks what was typed in the sections of its chart. A Rhythm Judge
        // entry stands at the level of a Rhythm Judge play, so that the play itself is found in the list, and at R7 for any other.
        private static IReadOnlyList<RulesetEntry>? OfferedFor(
            OrtrReplay source, BeatmapDifficulty? chart, IReadOnlyList<RulesetEntry>? candidates)
        {
            if (candidates == null || !R7Evaluator.CanJudgeRules(source) || (chart != null && !R7Evaluator.CanJudge(source, chart))) return null;
            bool rhythmJudgeJudgeable = chart is { IsLoaded: true };
            int level = source.IsRhythmJudgeRuleset && source.RhythmJudgeLevel is int played && RhythmJudgeRules.IsValidLevel(played)
                ? played
                : RhythmJudgeRules.DefaultLevel;

            var offered = new List<RulesetEntry>(candidates.Count);
            foreach (var entry in candidates)
            {
                if (entry.Definition.RhythmJudgeLevel == null) offered.Add(entry);
                else if (rhythmJudgeJudgeable) offered.Add(entry with { Definition = entry.Definition.ApplyLevel(RhythmJudgeRules.LabelOf(level)) });
            }
            return offered;
        }

        /// <summary>
        /// Rescores <paramref name="replay"/> in memory under <paramref name="entry"/> into a display view. A Rhythm Judge entry is
        /// judged against <paramref name="difficulty"/> by the judge of Rhythm Judge for the replay's mode.
        /// </summary>
        /// <exception cref="InvalidDataException">The replay cannot be judged under <paramref name="entry"/>.</exception>
        public static PlayResultRescoreView RescoreToView(
            OrtrReplay replay,
            IReadOnlyList<VsrgNoteEntry> notes,
            RulesetEntry entry,
            BeatmapDifficulty? difficulty = null)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(entry);
            if (!R7Evaluator.CanJudgeRules(replay))
            {
                throw new InvalidDataException(
                    $"ERR_RESULTS_RESCORE_UNAVAILABLE: replay ruleset {replay.Ruleset} (version '{replay.RulesVersion}') cannot be rescored.");
            }

            CustomRulesetDefinition def = entry.Definition;
            if (def.RhythmJudgeLevel is int level) return RescoreAtRhythmJudge(replay, difficulty, entry, level);
            CustomRulesetSummary summary = CustomRulesetSession.RescoreReplay(
                replay, notes, def, difficulty == null ? null : PlayEvaluator.ConvertTypingSections(difficulty));
            VsrgJudgeSummary baseSummary = summary.BaseSummary;

            int ratePermille = replay.RatePermille > 0 && replay.RatePermille <= int.MaxValue
                ? (int)replay.RatePermille
                : InputTiming.RatePermilleScale;
            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            if (!double.IsFinite(rate) || rate <= 0.0) rate = 1.0;

            int missIndex = def.Judgements.Count - 1;
            var hitErrors = new List<double>(summary.CustomEvents.Count);
            for (int i = 0; i < summary.CustomEvents.Count; i++)
            {
                var ev = summary.CustomEvents[i];
                if (ev.IsMineHit || ev.IsGhostTap || ev.IsRelease || !ev.HasTiming) continue;
                if (ev.TierIndex == missIndex && def.Judgements[missIndex].BreaksCombo) continue;
                hitErrors.Add(InputTiming.TicksToMilliseconds(ev.ErrorTicks) / rate);
            }

            var (rows, timingRangeMs, marvelousMs, perfectMs, greatMs, goodMs) = TiersOf(def, summary.TierCounts);

            double accuracy = baseSummary.AccuracyE5 / 100_000.0;
            string grade = !string.IsNullOrWhiteSpace(summary.AchievedGrade)
                ? summary.AchievedGrade!
                : PlayResult.GradeOf(accuracy, baseSummary.Miss);

            return new PlayResultRescoreView(
                entry.Id,
                new TextBuilt<string>(() => ShippedNames.NameOf(def)),
                grade,
                baseSummary.Score,
                accuracy,
                Math.Clamp(def.DecimalPlaces, CustomRulesetDefinition.MinDecimalPlaces, CustomRulesetDefinition.MaxDecimalPlaces),
                baseSummary.MaxCombo,
                summary.AchievedLamp is { } lamp ? new TextBuilt<string>(() => ShippedNames.AwardOf(def, lamp)) : null,
                rows,
                hitErrors,
                double.IsFinite(baseSummary.MeanErrorMs) ? baseSummary.MeanErrorMs : 0.0,
                double.IsFinite(baseSummary.UnstableRate) && baseSummary.UnstableRate >= 0.0 ? baseSummary.UnstableRate : 0.0,
                timingRangeMs,
                perfectMs,
                greatMs,
                goodMs,
                entry.IsBuiltIn,
                marvelousMs);
        }

        // The judgment rows with their counts, and the windows the timing graph is drawn with.
        private static (PlayResultJudgementRow[] Rows, double TimingRangeMs, double MarvelousMs, double PerfectMs, double GreatMs, double GoodMs) TiersOf(
            CustomRulesetDefinition def, IReadOnlyList<int> counts)
        {
            var rows = new PlayResultJudgementRow[def.Judgements.Count];
            var windowMagnitudes = new List<double>(def.Judgements.Count);
            for (int i = 0; i < def.Judgements.Count; i++)
            {
                var tier = def.Judgements[i];
                int count = i < counts.Count ? counts[i] : 0;
                rows[i] = new PlayResultJudgementRow(new TextBuilt<string>(() => ShippedNames.TierOf(def, tier.Name)), count, tier.ColorHex);
                if (tier.TimingWindow is TimingWindowBounds w)
                    windowMagnitudes.Add(Math.Max(Math.Abs(w.EarlyMs), Math.Abs(w.LateMs)));
            }

            double timingRangeMs = windowMagnitudes.Count > 0 ? Math.Max(1.0, Math.Round(windowMagnitudes[^1])) : 180.0;
            double marvelousMs = windowMagnitudes.Count >= 1 ? windowMagnitudes[0] : 0.0;
            double perfectMs = windowMagnitudes.Count >= 2 ? windowMagnitudes[1] : (windowMagnitudes.Count == 1 ? windowMagnitudes[0] : 45.0);
            double greatMs = windowMagnitudes.Count >= 3 ? windowMagnitudes[2] : timingRangeMs;
            double goodMs = windowMagnitudes.Count >= 4 ? windowMagnitudes[3] : double.PositiveInfinity;
            return (rows, timingRangeMs, marvelousMs, perfectMs, greatMs, goodMs);
        }

        // Judged as the library judges a saved Rhythm Judge play, so the numbers are those the play would have had at this level.
        private static PlayResultRescoreView RescoreAtRhythmJudge(OrtrReplay replay, BeatmapDifficulty? difficulty, RulesetEntry entry, int level)
        {
            if (difficulty == null || !difficulty.IsLoaded || !R7Evaluator.CanJudge(replay, difficulty))
                throw new InvalidDataException("ERR_RESULTS_RESCORE_UNAVAILABLE: the play cannot be judged by Rhythm Judge.");

            // The copy is never written, so it needs no file hash of its own.
            // Nor is it rated: an R7 judging with no result keeps the evaluator from judging the play twice and rating the chart.
            var evaluation = PlayEvaluator.EvaluateDetailed(
                R7Evaluator.AsRhythmJudge(replay, level), "rescore", new string('0', 64), 0, 0, difficulty.ParentSet, difficulty,
                judged: new R7Judgement(null, Failed: false));
            if (!evaluation.Rejudged)
                throw new InvalidDataException("ERR_RESULTS_RESCORE_UNAVAILABLE: the play cannot be judged by Rhythm Judge.");

            PlayRecord record = evaluation.Record;
            CustomRulesetDefinition def = entry.Definition;
            var (rows, timingRangeMs, marvelousMs, perfectMs, greatMs, goodMs) = TiersOf(
                def, new[] { record.Marvelous, record.Perfect, record.Great, record.Good, record.Bad, record.Miss });

            return new PlayResultRescoreView(
                entry.Id,
                new TextBuilt<string>(() => ShippedNames.NameOf(def)),
                record.Grade,
                record.Score,
                record.Accuracy,
                def.DecimalPlaces,
                record.MaxCombo,
                LampWords: null,
                rows,
                evaluation.HitErrorsMs,
                record.MeanErrorMs ?? 0.0,
                record.UnstableRate ?? 0.0,
                timingRangeMs,
                perfectMs,
                greatMs,
                goodMs,
                entry.IsBuiltIn,
                marvelousMs);
        }

        /// <summary>Re-judges a RhythmTyper replay under Official RT 1:1 rules at <paramref name="overallDifficulty"/>.</summary>
        public static PlayResultRescoreView RescoreAtOfficialRt(
            OrtrReplay replay,
            BeatmapDifficulty difficulty,
            double overallDifficulty,
            bool speedScalesOd = true)
        {
            ArgumentNullException.ThrowIfNull(replay);
            ArgumentNullException.ThrowIfNull(difficulty);
            if (!difficulty.IsLoaded || !R7Evaluator.CanJudge(replay, difficulty))
                throw new InvalidDataException("ERR_RESULTS_RESCORE_UNAVAILABLE: the play cannot be judged under Official RT.");

            int ratePermille = replay.RatePermille > 0 && replay.RatePermille <= int.MaxValue
                ? (int)replay.RatePermille
                : InputTiming.RatePermilleScale;
            double rate = ratePermille / (double)InputTiming.RatePermilleScale;
            if (!double.IsFinite(rate) || rate <= 0.0) rate = 1.0;

            double clampedOd = OfficialRtRules.ClampOd(overallDifficulty);
            var pressWindows = OfficialRtRules.PressWindows(clampedOd, ratePermille, speedScalesOd);
            long pressOffset = InputTiming.PressOffsetTicks((int)replay.AudioOffsetMs, ratePermille);
            var keyEvents = PlayEvaluator.BuildKeyEvents(replay, pressOffset);
            var typingEvents = PlayEvaluator.BuildTypingEvents(replay);
            var notes = PlayEvaluator.ConvertNotes(difficulty);
            var sections = PlayEvaluator.ConvertTypingSections(difficulty);

            var hitErrors = new List<double>();
            var summary = TickJudge.Rejudge(
                notes,
                sections,
                pressWindows,
                ratePermille,
                (int)replay.AudioOffsetMs,
                (int)replay.ReleaseOffsetMs,
                keyEvents,
                typingEvents,
                rhythmJudge: null,
                onJudgment: judgment =>
                {
                    if (judgment.Kind == TickJudgeJudgmentKind.NoteHit
                        && judgment.Result != HitResult.Miss
                        && judgment.Result != HitResult.None)
                    {
                        hitErrors.Add(InputTiming.TicksToMilliseconds(judgment.ErrorTicks) / rate);
                    }
                });

            double mean = 0.0;
            double ur = 0.0;
            if (hitErrors.Count > 0)
            {
                double sum = 0.0;
                for (int i = 0; i < hitErrors.Count; i++) sum += hitErrors[i];
                mean = sum / hitErrors.Count;
                double variance = 0.0;
                for (int i = 0; i < hitErrors.Count; i++)
                {
                    double d = hitErrors[i] - mean;
                    variance += d * d;
                }
                ur = Math.Sqrt(variance / hitErrors.Count) * 10.0;
            }

            var preset = OfficialRtRules.Preset(clampedOd, rate, speedScalesOd);
            var (perfectMs, goodMs, okMs) = OfficialRtRules.RealTimeWindowsMs(clampedOd, rate, speedScalesOd);
            var rows = new PlayResultJudgementRow[]
            {
                new(new TextBuilt<string>(() => Texts.Common.SecondTier()), (int)Math.Min(int.MaxValue, summary.Perfect), Skinning.DefaultColours.OfficialPerfect),
                new(new TextBuilt<string>(() => Texts.Common.FourthTier()), (int)Math.Min(int.MaxValue, summary.Good), Skinning.DefaultColours.OfficialGood),
                new(new TextBuilt<string>(() => Texts.Common.OfficialOkTier()), (int)Math.Min(int.MaxValue, summary.Bad), Skinning.DefaultColours.OfficialBad),
                new(new TextBuilt<string>(() => Texts.Common.SixthTier()), (int)Math.Min(int.MaxValue, summary.Miss), Skinning.DefaultColours.OfficialMiss)
            };

            double accuracy = summary.AccuracyE5 / 100_000.0;
            int misses = (int)Math.Min(int.MaxValue, summary.Miss);
            string grade = PlayResult.GradeOf(accuracy, misses);
            string id = $"builtin:official-rt-od{clampedOd.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}";

            return new PlayResultRescoreView(
                id,
                new TextBuilt<string>(() => ShippedNames.NameOf(preset)),
                grade,
                summary.Score,
                accuracy,
                2,
                (int)Math.Min(int.MaxValue, summary.MaxCombo),
                LampWords: null,
                rows,
                hitErrors,
                mean,
                ur,
                Math.Max(1.0, Math.Round(okMs)),
                perfectMs,
                perfectMs,
                goodMs,
                BuiltIn: false);
        }
    }
}
