using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Storage;
using OpenRT.Timing;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.UI.Kit
{
    /// <summary>Filter tabs shown in the ruleset manager.</summary>
    public enum RulesetModeFilter
    {
        All = 0,
        Pinned = 1,
        BuiltIn = 2,
        Custom = 3,
        Vsrg = 4,
        Typing = 5
    }

    /// <summary>Hub and spoke sections of the custom ruleset editor.</summary>
    public enum RulesetEditorSpoke
    {
        Overview = 0,
        Judgments = 1,
        TimingWindows = 2,
        AccuracyAndMechanics = 3,
        GradesAndLamps = 4
    }

    /// <summary>One tier's disjoint early and late timing segments in real milliseconds.</summary>
    public readonly record struct TimingWindowSegment(
        int TierIndex,
        string Name,
        string ColorHex,
        double EarlyInnerMs,
        double EarlyOuterMs,
        double LateInnerMs,
        double LateOuterMs,
        bool BreaksCombo);

    /// <summary>One sampled point on a ruleset's accuracy curve at timing error <paramref name="Ms"/>.</summary>
    public readonly record struct AccuracyCurvePoint(
        double Ms,
        double AccuracyPercent,
        double NormalizedPointsPercent,
        int TierIndex);

    /// <summary>
    /// Pure geometry, curve-sampling, and player-facing formatting helpers shared by the ruleset manager,
    /// comparator, editor, and unit tests.
    /// </summary>
    public static class RulesetVisualMath
    {
        public const double DefaultCurveMaxMs = 200.0;
        public const int DefaultCurveSteps = 200;

        /// <summary>Returns a shared millisecond half-axis covering every hittable tier of <paramref name="definitions"/>.</summary>
        public static double ComputeSharedAxisMs(params CustomRulesetDefinition?[] definitions)
        {
            double maxMs = 50.0;
            for (int d = 0; d < definitions.Length; d++)
            {
                var def = definitions[d];
                if (def?.Judgements == null) continue;
                for (int i = 0; i < def.Judgements.Count; i++)
                {
                    if (def.Judgements[i]?.TimingWindow is not TimingWindowBounds w) continue;
                    double early = Math.Abs(w.EarlyMs);
                    double late = Math.Abs(w.LateMs);
                    if (double.IsFinite(early)) maxMs = Math.Max(maxMs, early);
                    if (double.IsFinite(late)) maxMs = Math.Max(maxMs, late);
                }
            }

            double rounded = Math.Ceiling(maxMs / 20.0) * 20.0;
            return Math.Clamp(rounded, 60.0, TimingWindowBounds.MaxMs);
        }

        /// <summary>Computes disjoint early and late millisecond bands for each hittable judgment tier.</summary>
        public static IReadOnlyList<TimingWindowSegment> ComputeTimingWindowSegments(CustomRulesetDefinition? definition)
        {
            var segments = new List<TimingWindowSegment>();
            if (definition?.Judgements == null) return segments;

            double prevEarly = 0.0;
            double prevLate = 0.0;
            for (int i = 0; i < definition.Judgements.Count; i++)
            {
                var tier = definition.Judgements[i];
                if (tier?.TimingWindow is not TimingWindowBounds w) continue;

                double earlyOuter = Math.Min(prevEarly, Math.Clamp(w.EarlyMs, TimingWindowBounds.MinMs, 0.0));
                double lateOuter = Math.Max(prevLate, Math.Clamp(w.LateMs, 0.0, TimingWindowBounds.MaxMs));
                segments.Add(new TimingWindowSegment(
                    i,
                    string.IsNullOrWhiteSpace(tier.Name) ? Texts.Rulesets.TierUnnamed(i + 1) : tier.Name,
                    tier.ColorHex,
                    prevEarly,
                    earlyOuter,
                    prevLate,
                    lateOuter,
                    tier.BreaksCombo));
                prevEarly = earlyOuter;
                prevLate = lateOuter;
            }
            return segments;
        }

        /// <summary>
        /// Samples single-note accuracy across <c>0..maxMs</c> milliseconds using the same continuous-curve
        /// (<see cref="TimingAccuracy"/>) and discrete-weight rules as <see cref="CustomRulesetSession"/>.
        /// </summary>
        public static IReadOnlyList<AccuracyCurvePoint> SampleAccuracyCurve(
            CustomRulesetDefinition? definition,
            double maxMs = DefaultCurveMaxMs,
            int steps = DefaultCurveSteps)
        {
            var points = new List<AccuracyCurvePoint>(Math.Max(1, steps) + 1);
            if (definition == null || definition.Judgements == null || definition.Judgements.Count == 0)
                return points;

            double clampedMax = double.IsFinite(maxMs) && maxMs > 0.0 ? Math.Clamp(maxMs, 1.0, TimingWindowBounds.MaxMs) : DefaultCurveMaxMs;
            int count = Math.Clamp(steps, 1, 2000);
            int tierCount = definition.Judgements.Count;
            int missTier = tierCount - 1;
            var acc = definition.Accuracy ?? new CustomAccuracyModel();

            double maxDiscrete = 0.0;
            if (acc.Kind == CustomAccuracyKind.DiscretePoints && acc.PointsPerJudgement is { Length: > 0 } pts)
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    if (double.IsFinite(pts[i]) && pts[i] > maxDiscrete) maxDiscrete = pts[i];
                }
            }

            double timingScale = Math.Clamp(
                JudgeLevels.ScaleOf(JudgeLevels.Clamp(acc.JudgeLevel)),
                TimingAccuracy.MinTimingScale,
                TimingAccuracy.MaxTimingScale);

            for (int s = 0; s <= count; s++)
            {
                double ms = clampedMax * s / count;
                int matchedTier = ClassifyAbsMs(definition.Judgements, ms, missTier);

                double accPct;
                double normPct;
                if (definition.PulseLevel is int pulse)
                {
                    bool miss = definition.Judgements[matchedTier]?.TimingWindow is null;
                    long worth = miss
                        ? 0L
                        : PulseRules.PressPoints(InputTiming.MillisecondsToTicks(ms), pulse, InputTiming.RatePermilleScale);
                    normPct = accPct = 100.0 * worth / PulseRules.FullPoints;
                }
                else if (acc.Kind == CustomAccuracyKind.DiscretePoints)
                {
                    double rawPts = acc.PointsPerJudgement != null && matchedTier >= 0 && matchedTier < acc.PointsPerJudgement.Length
                        ? acc.PointsPerJudgement[matchedTier]
                        : 0.0;
                    if (!double.IsFinite(rawPts) || maxDiscrete <= 0.0)
                    {
                        accPct = 0.0;
                        normPct = 0.0;
                    }
                    else
                    {
                        normPct = (rawPts / maxDiscrete) * 100.0;
                        accPct = Math.Clamp(normPct, 0.0, 100.0);
                    }
                }
                else
                {
                    var tier = definition.Judgements[matchedTier];
                    bool treatAsMiss = tier?.TimingWindow is null || (matchedTier == missTier && (tier?.BreaksCombo ?? false));
                    double rawPts = treatAsMiss
                        ? TimingAccuracy.MissPoints
                        : TimingAccuracy.HitPoints(ms, timingScale);
                    normPct = (rawPts / TimingAccuracy.MaxPointsPerJudgment) * 100.0;
                    accPct = TimingAccuracy.PercentFromPoints(rawPts, 1);
                }

                points.Add(new AccuracyCurvePoint(ms, accPct, normPct, matchedTier));
            }

            return points;
        }

        private static int ClassifyAbsMs(IReadOnlyList<CustomJudgementTier> tiers, double absMs, int fallback)
        {
            for (int i = 0; i < tiers.Count; i++)
            {
                if (tiers[i]?.TimingWindow is not TimingWindowBounds w) continue;
                if (absMs <= w.LateMs || (w.LateMs <= 0.0 && -absMs >= w.EarlyMs))
                    return i;
            }
            return fallback;
        }

        /// <summary>Converts a validation diagnostic into plain player-facing copy with zero internal codes.</summary>
        public static string FormatValidationMessage(RulesetValidationError error)
        {
            if (error == null) return Texts.Rulesets.SettingInvalid();
            return error.Code switch
            {
                "ERR_RULESET_NAME_EMPTY" => Texts.Rulesets.NameMissing(),
                "ERR_RULESET_DECIMAL_PLACES_RANGE" => Texts.Rulesets.DecimalsOutOfRange(CustomRulesetDefinition.MinDecimalPlaces, CustomRulesetDefinition.MaxDecimalPlaces),
                "ERR_RULESET_TARGET_MODE_INVALID" => Texts.Rulesets.GameModeInvalid(),
                "ERR_RULESET_MIN_TIERS" => Texts.Rulesets.TiersTooFew(CustomRulesetDefinition.MinJudgementTiers),
                "ERR_RULESET_TIER_NULL" => Texts.Rulesets.TierAbsent(),
                "ERR_RULESET_TIER_NAME_EMPTY" => Texts.Rulesets.TierNameMissing(),
                "ERR_RULESET_COLOR_INVALID" => Texts.Rulesets.ColourInvalid(),
                "ERR_RULESET_WINDOW_BOUNDS" => Texts.Rulesets.WindowsOutOfRange(),
                "ERR_RULESET_WINDOW_NON_MONOTONIC" => Texts.Rulesets.WindowsOutOfOrder(),
                "ERR_RULESET_NO_HITTABLE_TIER" => Texts.Rulesets.WindowsAllMissing(),
                "ERR_RULESET_ACCURACY_MISSING" or "ERR_RULESET_ACCURACY_KIND_INVALID" => Texts.Rulesets.AccuracyModelMissing(),
                "ERR_RULESET_POINTS_LENGTH_MISMATCH" => Texts.Rulesets.WeightsCountWrong(),
                "ERR_RULESET_POINTS_NON_FINITE" => Texts.Rulesets.WeightsNotNumbers(),
                "ERR_RULESET_POINTS_NO_POSITIVE" => Texts.Rulesets.WeightsNonePositive(),
                "ERR_RULESET_JUDGE_LEVEL_RANGE" => Texts.Rulesets.StrictnessOutOfRange(JudgeLevels.Min, JudgeLevels.Max),
                "ERR_RULESET_HIT_MECHANICS_MISSING" or "ERR_RULESET_NOTE_PRIORITY_INVALID" => Texts.Rulesets.NotePriorityInvalid(),
                "ERR_RULESET_GHOST_TAP_INDEX_INVALID" => Texts.Rulesets.StrayTierMissing(),
                "ERR_RULESET_HOLD_MECHANICS_MISSING" or "ERR_RULESET_HOLD_KIND_INVALID" => Texts.Rulesets.HoldRuleInvalid(),
                "ERR_RULESET_HOLD_GRACE_RANGE" => Texts.Rulesets.AllowanceOutOfRange(),
                "ERR_RULESET_RELEASE_WINDOWS_LENGTH_MISMATCH" => Texts.Rulesets.ReleaseCountWrong(),
                "ERR_RULESET_RELEASE_WINDOW_BOUNDS" => Texts.Rulesets.ReleaseOutOfRange(),
                "ERR_RULESET_RELEASE_WINDOW_NON_MONOTONIC" => Texts.Rulesets.ReleaseOutOfOrder(),
                "ERR_RULESET_NO_HITTABLE_RELEASE_WINDOW" => Texts.Rulesets.ReleaseAllMissing(),
                "ERR_RULESET_HOLD_DROPPED_INDEX_INVALID" => Texts.Rulesets.EarlyReleaseTierMissing(),
                "ERR_RULESET_HOLD_OVERHELD_INDEX_INVALID" => Texts.Rulesets.LateReleaseTierMissing(),
                "ERR_RULESET_MINE_MECHANICS_MISSING" => Texts.Rulesets.MineSettingsMissing(),
                "ERR_RULESET_MINE_WINDOW_RANGE" => Texts.Rulesets.MineWindowRange(),
                "ERR_RULESET_MINE_PENALTY_INVALID" => Texts.Rulesets.MinePenaltyPositive(),
                "ERR_RULESET_GRADES_MISSING" or "ERR_RULESET_GRADE_NULL" => Texts.Rulesets.GradeAbsent(),
                "ERR_RULESET_GRADE_NAME_EMPTY" => Texts.Rulesets.GradeNameMissing(),
                "ERR_RULESET_GRADE_ACCURACY_RANGE" => Texts.Rulesets.GradeLimitRange(),
                "ERR_RULESET_LAMPS_MISSING" or "ERR_RULESET_LAMP_NULL" => Texts.Rulesets.AwardAbsent(),
                "ERR_RULESET_LAMP_NAME_EMPTY" => Texts.Rulesets.AwardNameMissing(),
                "ERR_RULESET_LAMP_KIND_INVALID" => Texts.Rulesets.AwardRuleInvalid(),
                "ERR_RULESET_LAMP_THRESHOLD_NEGATIVE" => Texts.Rulesets.AwardLimitNegative(),
                "ERR_RULESET_LAMP_INDEX_INVALID" => Texts.Rulesets.AwardTierMissing(),
                "ERR_RULESET_ABBREVIATION_INVALID" => Texts.Rulesets.ShortBadgeInvalid(CustomRulesetDefinition.MinAbbreviationLength, CustomRulesetDefinition.MaxAbbreviationLength),
                "ERR_RULESET_LEVEL_LABEL_INVALID" => Texts.Rulesets.LevelNameInvalid(CustomRulesetDefinition.MaxLevelLabelLength),
                "ERR_RULESET_LEVEL_SCALE_INVALID" => Texts.Rulesets.LevelScaleRange($"{CustomRulesetDefinition.MinLevelWindowScale:0.##}", $"{CustomRulesetDefinition.MaxLevelWindowScale:0.##}"),
                "ERR_RULESET_LEVEL_DUPLICATE" => Texts.Rulesets.LevelNameRepeated(),
                _ => SanitizePlayerText(error.Message)
            };
        }

        private static string SanitizePlayerText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Texts.Rulesets.SettingUnclear();
            string trimmed = text.Trim();
            if (trimmed.Contains("ERR_", StringComparison.OrdinalIgnoreCase))
                return Texts.Rulesets.SettingUnclear();
            return trimmed;
        }

        public static string FormatModeLabel(GameMode? mode) => mode switch
        {
            GameMode.Vsrg => Texts.Common.LaneMode(),
            GameMode.Typing => Texts.Common.TypingMode(),
            _ => Texts.Rulesets.ModeTargetAny()
        };

        public static string FormatAccuracySummary(CustomRulesetDefinition def) => def.Accuracy.Kind switch
        {
            _ when def.PulseLevel is int pulse => Texts.Rulesets.AccuracyCurveSummary(PulseRules.LabelOf(pulse)),
            CustomAccuracyKind.ContinuousCurve => Texts.Rulesets.AccuracyCurveSummary(JudgeLevels.LabelOf(def.Accuracy.JudgeLevel)),
            CustomAccuracyKind.DiscretePoints => Texts.Rulesets.AccuracyModelPoints(),
            _ => Texts.Rulesets.AccuracyUnrecognised()
        };

        public static string FormatHoldSummary(CustomRulesetDefinition def) => def.HoldMechanics.Kind switch
        {
            CustomHoldKind.OnlyRequireHold => Texts.Rulesets.HoldsStaySummary($"{def.HoldMechanics.ReleaseGraceMs:0.#}"),
            CustomHoldKind.JudgeReleasesSeparately => Texts.Rulesets.HoldStyleGradedRelease(),
            CustomHoldKind.HeadOrDropPenalty => Texts.Rulesets.HoldsEarlyPenaltySummary($"{def.HoldMechanics.ReleaseGraceMs:0.#}"),
            _ => Texts.Rulesets.HoldStyleStayDown()
        };

        public static string FormatMinesSummary(CustomRulesetDefinition def) =>
            def.MineMechanics.Enabled
                ? Texts.Rulesets.MinesOnSummary($"{def.MineMechanics.HitWindowMs:0.#}")
                : Texts.Common.SwitchOff();

        // The numbers of the whole OD levels, so that drawing such a level cuts no new string out of its code.
        private static readonly string[] OdNumbers = Enumerable.Range(0, 11).Select(od => od.ToString(CultureInfo.InvariantCulture)).ToArray();

        /// <summary>
        /// A level of <paramref name="def"/> as a player reads it. The levels of a shipped ruleset are codes of the game and
        /// come from the texts; a player's are names and stay as written.
        /// </summary>
        internal static string ShownLevel(CustomRulesetDefinition def, string label)
        {
            if (def.Shipped == null) return label;
            if (label.StartsWith("OD ", StringComparison.Ordinal))
            {
                bool whole = int.TryParse(label.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int od) && od < OdNumbers.Length;
                return Texts.Common.OdValue(whole ? OdNumbers[od] : label[3..]);
            }
            if (label.Length > 1 && int.TryParse(label.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int level))
            {
                if (label[0] == 'P') return Texts.Common.PulseLevel(level);
                if (label[0] == 'J') return Texts.Common.JudgeLevel(level);
            }
            return label;
        }

        public static string FormatWindowRange(CustomRulesetDefinition def)
        {
            TimingWindowBounds? first = null;
            TimingWindowBounds? last = null;
            for (int i = 0; i < def.Judgements.Count; i++)
            {
                if (def.Judgements[i]?.TimingWindow is not TimingWindowBounds w) continue;
                first ??= w;
                last = w;
            }
            if (first is not TimingWindowBounds f || last is not TimingWindowBounds l)
                return Texts.Rulesets.WindowsMissing();

            static string One(TimingWindowBounds w)
            {
                double e = Math.Abs(w.EarlyMs);
                double lt = Math.Abs(w.LateMs);
                return Math.Abs(e - lt) < 0.05
                    ? Texts.Rulesets.WindowSymmetric(lt.ToString("0.#", CultureInfo.InvariantCulture))
                    : Texts.Rulesets.WindowUneven(e.ToString("0.#", CultureInfo.InvariantCulture), lt.ToString("0.#", CultureInfo.InvariantCulture));
            }

            return first == last ? One(f) : Texts.Rulesets.WindowSpan(One(f), One(l));
        }

        internal static Colour4 ParseHex(string? hex, Colour4 fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try
            {
                return Colour4.FromHex(hex.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return fallback;
            }
        }
    }

    /// <summary>A confirmation dialog shown over the ruleset manager or editor.</summary>
    internal sealed record RulesetDialogView(
        string Title,
        IReadOnlyList<string> Lines,
        string? ConfirmText,
        string CancelText,
        int Button,
        bool DangerConfirm = false);

    internal sealed record RulesetManagerScene(
        IReadOnlyList<RulesetEntry> Entries,
        int SelectedIndex,
        RulesetModeFilter ModeFilter,
        string ActiveTypingId,
        string ActiveVsrgId,
        IReadOnlySet<string> PinnedIds,
        string SearchQuery,
        string? PreviewLevelLabel,
        IReadOnlyList<string> PreviewLevels,
        CustomRulesetDefinition? InspectedDefinition,
        float Scroll,
        bool IsImporting,
        string? NoticeText,
        bool NoticeIsError,
        RulesetDialogView? Dialog,
        IReadOnlyList<(string Key, string Label)>? Hints = null,
        string? ActivationId = null,
        bool? IsSelectionActive = null,
        bool RevealSelection = false);

    internal sealed class RulesetManagerHits
    {
        public RectangleF Back;
        public List<RectangleF> Actions { get; } = new();
        public List<RectangleF> FilterTabs { get; } = new();
        public RectangleF SearchBox;
        public RectangleF ListArea;
        public List<RectangleF> EntryRows { get; } = new();
        public List<RectangleF> PinButtons { get; } = new();
        public List<(string Label, RectangleF Rect)> LevelChips { get; } = new();
        public RectangleF SelectButton;
        public RectangleF EditOrCloneButton;
        public RectangleF CloneButton;
        public RectangleF CompareButton;
        public RectangleF DeleteButton;
        public RectangleF DialogCard;
        public List<RectangleF> DialogButtons { get; } = new();
    }

    internal sealed record RulesetCompareScene(
        IReadOnlyList<RulesetEntry> Entries,
        RulesetEntry? Left,
        RulesetEntry? Right,
        int OpenDropdownSide,
        int DropdownHighlight,
        int DropdownFirst,
        IReadOnlyList<(string Label, string LeftValue, string RightValue)> SummaryRows,
        IReadOnlyList<(string Key, string Label)>? Hints = null);

    internal sealed class RulesetCompareHits
    {
        public RectangleF Back;
        public RectangleF Swap;
        public RectangleF LeftDropdown;
        public RectangleF RightDropdown;
        public RectangleF DropdownList;
        public List<(int Index, RectangleF Rect)> DropdownOptions { get; } = new();
    }

    internal sealed record RulesetEditorScene(
        CustomRulesetDefinition Definition,
        CustomRulesetDefinition PreviewDefinition,
        int SelectedLevelIndex,
        RulesetEditorSpoke Spoke,
        bool IsDirty,
        bool CanSave,
        IReadOnlyList<string> ValidationMessages,
        IReadOnlyList<Item> Items,
        int SelectedTier,
        int SelectedGrade,
        int SelectedLamp,
        string? OpenDropdown,
        int DropdownHighlight,
        int DropdownFirst,
        float Scroll,
        string? NoticeText,
        bool NoticeIsError,
        RulesetDialogView? Dialog,
        IReadOnlyList<(string Key, string Label)>? Hints = null);

    internal sealed class RulesetEditorHits
    {
        public RectangleF Back;
        public RectangleF Revert;
        public RectangleF Save;
        public List<RectangleF> Tabs { get; } = new();
        public List<RectangleF> SpokeCards { get; } = new();
        public RectangleF LevelBaseChip;
        public List<RectangleF> LevelChips { get; } = new();
        public RectangleF LevelAdd;
        public RectangleF LevelDelete;
        public List<RectangleF> TierChips { get; } = new();
        public RectangleF TierDuplicate;
        public RectangleF TierDelete;
        public List<RectangleF> GradeChips { get; } = new();
        public RectangleF GradeAdd;
        public RectangleF GradeDelete;
        public List<RectangleF> LampChips { get; } = new();
        public RectangleF LampAdd;
        public RectangleF LampDelete;
        public RectangleF SortGradesLamps;
        public List<RowHit> Rows { get; } = new();
        public RectangleF DialogCard;
        public List<RectangleF> DialogButtons { get; } = new();
    }

    /// <summary>
    /// UI-kit renderer for the Ruleset Manager, Ruleset Compare, and Hub-and-Spoke Ruleset Editor screens,
    /// including aligned color-coded timing window bars and continuous/discrete accuracy curve charts.
    /// </summary>
    internal static class RulesetEditorView
    {
        /// <summary>A filter tab of the list; its words are chosen as it is drawn.</summary>
        internal readonly record struct FilterTab(RulesetModeFilter Filter)
        {
            public string Label => Filter switch
            {
                RulesetModeFilter.Pinned => Texts.Rulesets.FilterStarred(),
                RulesetModeFilter.BuiltIn => Texts.Rulesets.SourceShipped(),
                RulesetModeFilter.Custom => Texts.Rulesets.SourceOwn(),
                RulesetModeFilter.Vsrg => Texts.Common.LaneMode(),
                RulesetModeFilter.Typing => Texts.Common.TypingMode(),
                _ => Texts.Rulesets.FilterEverything()
            };
        }

        /// <summary>A section of the editor; its words are chosen as it is drawn.</summary>
        internal readonly record struct SpokeTab(RulesetEditorSpoke Spoke)
        {
            public string Label => Spoke switch
            {
                RulesetEditorSpoke.Judgments => Texts.Common.JudgmentsHeading(),
                RulesetEditorSpoke.TimingWindows => Texts.Rulesets.TimingWindows(),
                RulesetEditorSpoke.AccuracyAndMechanics => Texts.Rulesets.ScoringSection(),
                RulesetEditorSpoke.GradesAndLamps => Texts.Rulesets.RewardsSection(),
                _ => Texts.Rulesets.SummarySection()
            };
        }

        internal static readonly FilterTab[] ModeFilters =
        {
            new(RulesetModeFilter.All),
            new(RulesetModeFilter.Pinned),
            new(RulesetModeFilter.BuiltIn),
            new(RulesetModeFilter.Custom),
            new(RulesetModeFilter.Vsrg),
            new(RulesetModeFilter.Typing)
        };

        internal static readonly SpokeTab[] Spokes =
        {
            new(RulesetEditorSpoke.Overview),
            new(RulesetEditorSpoke.Judgments),
            new(RulesetEditorSpoke.TimingWindows),
            new(RulesetEditorSpoke.AccuracyAndMechanics),
            new(RulesetEditorSpoke.GradesAndLamps)
        };

        internal static (string Text, bool Primary)[] ManagerActions => new[]
        {
            (Texts.Rulesets.AddFile(), false),
            (Texts.Common.OpenFolder(), false),
            (Texts.Rulesets.CompareRulesets(), false)
        };

        internal static (string Text, bool Primary)[] CompareActions => new[]
        {
            (Texts.Rulesets.ExchangeSides(), false)
        };

        private const float ManagerRowHeight = 84f;
        private const float ManagerRowGap = 10f;
        private const float DialogWidth = 720f;
        private const float DialogButtonHeight = 46f;
        private const float DialogButtonWidth = 190f;

        /// <summary>Draws the Ruleset Manager screen and returns the clamped list scroll offset.</summary>
        internal static float DrawManager(UiPainter p, RulesetManagerScene scene, string? backdrop, float width, float height, RulesetManagerHits? hits)
        {
            var c = p.Skin.Colours;
            float margin = p.Skin.Shape.Margin;
            float gap = p.Skin.Shape.Gap;

            p.FillScreen(c.Background);
            p.Backdrop(backdrop);

            var topbar = new RectangleF(margin, margin, width - margin * 2f, 48f);
            var actionRects = new List<RectangleF>();
            var back = Topbar(p, topbar, Texts.Rulesets.ScreenTitle(), Texts.Rulesets.ListCount(scene.Entries.Count), ManagerActions, actionRects);

            var hintBar = new RectangleF(margin, height - margin - 30f, width - margin * 2f, 30f);
            var chosen = scene.SelectedIndex >= 0 && scene.SelectedIndex < scene.Entries.Count ? scene.Entries[scene.SelectedIndex] : null;
            bool canActivate = chosen != null && RulesetLibrary.JudgesPlays(chosen.Id);
            bool canCopy = chosen == null || !RulesetLibrary.IsPulseId(chosen.Id);
            bool hasLevels = scene.PreviewLevels.Count > 0;
            Hints(p, hintBar, scene.Hints ?? new[]
            {
                ("Esc", Texts.Common.LeaveScreen()), ("Ctrl+Tab", Texts.Rulesets.ChangeFilter()), ("↑↓", Texts.Rulesets.ChooseRuleset()),
                ("←→", Texts.Common.ChangeLevel()), ("Enter", Texts.Rulesets.UseRuleset()), ("E", Texts.Rulesets.EditOrCopy()),
                ("C", Texts.Rulesets.CompareRulesets())
            }.Where(hint => (canActivate || hint.Item1 != "Enter") && (canCopy || hint.Item1 != "E") && (hasLevels || hint.Item1 != "←→")).ToArray());

            float middleTop = topbar.Bottom + p.PanelDepth(true) + gap * 1.5f;
            float middleBottom = hintBar.Y - gap * 1.5f;

            // Left filter rail.
            var filterRects = new List<RectangleF>();
            Rail(p, margin, middleTop, ModeFilters.Select(f => new RailTab(
                f.Label,
                f.Filter == scene.ModeFilter,
                Matches: f.Filter == RulesetModeFilter.Pinned ? scene.PinnedIds.Count : 0)).ToList(), filterRects);

            if (filterRects.Count > 1)
            {
                var pinTab = filterRects[1];
                bool pinActive = scene.ModeFilter == RulesetModeFilter.Pinned;
                float labelW = p.Measure(ModeFilters[1].Label, 17f, FontFace.Text, FontWeight.SemiBold);
                Colour4 starCol = pinActive ? p.PanelText(true) : p.Skin.Judgements.Perfect;
                p.Star(pinTab.X + 22f + labelW + 14f, pinTab.Y + pinTab.Height * 0.5f, 6.5f, starCol);
            }

            if (hits != null)
            {
                hits.Back = back;
                hits.Actions.AddRange(actionRects);
                hits.FilterTabs.AddRange(filterRects);
            }

            float contentX = margin + RailWidth + gap * 2f;
            float totalW = width - margin - contentX;
            float listW = MathF.Round(totalW * 0.56f);
            float detailX = contentX + listW + gap * 1.5f;
            float detailW = width - margin - detailX;
            float panelH = middleBottom - middleTop - p.PanelDepth();

            var listPanel = new RectangleF(contentX, middleTop, listW, panelH);
            var detailPanel = new RectangleF(detailX, middleTop, detailW, panelH);
            p.Panel(listPanel);
            p.Panel(detailPanel);

            float listTop = PanelHeader(p, listPanel, ModeFilters.First(f => f.Filter == scene.ModeFilter).Label, Texts.Rulesets.ListExplanation()) + 6f;

            var searchRect = new RectangleF(listPanel.X + 24f, listTop, listPanel.Width - 48f, 44f);
            SearchBox(p, searchRect, scene.SearchQuery, Texts.Rulesets.SearchBoxHint());
            if (hits != null) hits.SearchBox = searchRect;
            listTop = searchRect.Bottom + p.PanelDepth(true) + 12f;

            if (scene.IsImporting)
            {
                var statusBox = new RectangleF(listPanel.X + 24f, listTop, listPanel.Width - 48f, 64f);
                p.Panel(statusBox, raised: true);
                p.TextMiddle(Texts.Rulesets.FileReading(), statusBox.X + 24f, statusBox.Y + 24f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
                p.Bar(new RectangleF(statusBox.X + 24f, statusBox.Y + 44f, statusBox.Width - 48f, 6f), 0.6f, c.Accent);
                listTop += statusBox.Height + 12f;
            }
            else if (!string.IsNullOrWhiteSpace(scene.NoticeText))
            {
                var statusBox = new RectangleF(listPanel.X + 24f, listTop, listPanel.Width - 48f, 68f);
                StatusCard(p, statusBox, scene.NoticeIsError, scene.NoticeText!);
                listTop += statusBox.Height + 12f;
            }

            float settledScroll = DrawManagerList(p, listPanel, listTop, scene, hits);
            DrawManagerDetail(p, detailPanel, scene, hits);

            if (scene.Dialog is { } dialog)
            {
                DrawDialog(p, dialog, width, height, out var card, hits?.DialogButtons);
                if (hits != null) hits.DialogCard = card;
            }

            return settledScroll;
        }

        private static float DrawManagerList(UiPainter p, RectangleF panel, float listTop, RulesetManagerScene scene, RulesetManagerHits? hits)
        {
            var c = p.Skin.Colours;
            float listBottom = panel.Bottom - 16f;
            float listHeight = MathF.Max(40f, listBottom - listTop);
            var visible = new RectangleF(panel.X + 16f, listTop, panel.Width - 32f, listHeight);
            if (hits != null) hits.ListArea = visible;

            if (scene.IsImporting && scene.Entries.Count == 0)
            {
                for (int i = 0; i < 4; i++)
                    p.Skeleton(new RectangleF(visible.X + 8f, listTop + i * (ManagerRowHeight + ManagerRowGap), visible.Width - 20f, ManagerRowHeight), p.Skin.Shape.Radius);
                return 0f;
            }

            if (scene.Entries.Count == 0)
            {
                p.TextMiddle(Texts.Rulesets.ListEmpty(), visible.X + visible.Width / 2f, visible.Y + 60f, 18f, c.Muted, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                p.TextMiddle(Texts.Rulesets.ListEmptyAdvice(), visible.X + visible.Width / 2f, visible.Y + 92f, 15f, c.Faint, FontFace.Text, FontWeight.Regular, TextAlign.Centre);
                return 0f;
            }

            float contentHeight = scene.Entries.Count * ManagerRowHeight + Math.Max(0, scene.Entries.Count - 1) * ManagerRowGap;
            float maxOffset = MathF.Max(0f, contentHeight - listHeight);
            float offset = scene.Scroll;
            if (scene.RevealSelection && scene.SelectedIndex >= 0)
            {
                // Only as far as it takes to show the chosen row whole.
                float top = scene.SelectedIndex * (ManagerRowHeight + ManagerRowGap);
                offset = Math.Max(Math.Min(offset, top), top + ManagerRowHeight - listHeight);
            }
            offset = Math.Clamp(offset, 0f, maxOffset);
            float rowW = visible.Width - (contentHeight > listHeight ? 18f : 4f);

            p.Renderer.PushScissor(visible);
            for (int i = 0; i < scene.Entries.Count; i++)
            {
                var entry = scene.Entries[i];
                float ry = listTop + i * (ManagerRowHeight + ManagerRowGap) - offset;
                var rowRect = new RectangleF(visible.X, ry, rowW, ManagerRowHeight);
                var pinRect = new RectangleF(rowRect.Right - 46f, rowRect.Y + 11f, 32f, 32f);
                if (hits != null)
                {
                    hits.EntryRows.Add(rowRect);
                    hits.PinButtons.Add(pinRect);
                }
                if (ry + ManagerRowHeight < listTop || ry > listBottom) continue;

                bool selected = i == scene.SelectedIndex;
                bool isPinned = scene.PinnedIds.Contains(entry.Id);
                // Every Pulse level stands at one row; an osu!mania OD without a row of its own marks none.
                string activeVsrgRow = RulesetLibrary.IsPulseId(scene.ActiveVsrgId) ? VsrgRulesetChoice.RowIdOf(scene.ActiveVsrgId) : scene.ActiveVsrgId;
                bool isActive = string.Equals(entry.Id, activeVsrgRow, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entry.Id, scene.ActiveTypingId, StringComparison.OrdinalIgnoreCase);

                var faceFill = p.PanelFace(selected, selected).Fill;
                p.Panel(rowRect, raised: selected, highlighted: selected);
                var titleColour = selected ? p.PanelText(true) : c.Text;
                var mutedColour = selected ? p.PanelMuted(true) : c.Muted;

                string? rowLevel = entry.Definition.PulseLevel is int pulse ? PulseRules.LabelOf(pulse) : null;
                if (rowLevel == null && entry.Definition.Levels is { Count: > 0 } lvls)
                {
                    if (entry.Definition.Accuracy.Kind == CustomAccuracyKind.ContinuousCurve)
                    {
                        string judgeTag = JudgeLevels.LabelOf(entry.Definition.Accuracy.JudgeLevel);
                        rowLevel = lvls.FirstOrDefault(l => string.Equals(l?.Label?.Trim(), judgeTag, StringComparison.OrdinalIgnoreCase))?.Label?.Trim();
                    }
                    rowLevel ??= lvls[0]?.Label?.Trim();
                }
                string badgeText = ShippedNames.BadgeOf(entry.Definition, rowLevel == null ? null : RulesetVisualMath.ShownLevel(entry.Definition, rowLevel));
                var badgeBg = selected ? UiPainter.Over(p.PanelText(true).MultiplyAlpha(0.18f), faceFill) : c.Accent;
                var badgeFg = UiColourMath.ContrastText(badgeBg);
                float badgeW = p.Chip(badgeText, rowRect.X + 18f, rowRect.Y + 14f, 26f, badgeFg, badgeBg, FontWeight.SemiBold);

                // Right-aligned pin star, origin, and mode chips.
                Colour4 starColour = isPinned
                    ? (selected ? p.PanelText(true) : p.Skin.Judgements.Perfect)
                    : mutedColour.MultiplyAlpha(0.55f);
                p.Star(pinRect.X + pinRect.Width * 0.5f, pinRect.Y + pinRect.Height * 0.5f, 8f, starColour);

                float badgeRight = pinRect.X - 8f;
                float badgeY = rowRect.Y + 14f;
                string originLabel = entry.IsBuiltIn ? Texts.Rulesets.SourceShipped() : Texts.Rulesets.SourceOwn();
                var originBg = entry.IsBuiltIn
                    ? UiPainter.Over(c.Text.MultiplyAlpha(0.12f), faceFill)
                    : UiPainter.Over(c.Accent.MultiplyAlpha(0.24f), faceFill);
                var originFg = UiColourMath.ContrastText(originBg);
                float originW = p.Measure(originLabel, 14f, FontFace.Text, FontWeight.SemiBold) + 22f;
                p.Chip(originLabel, badgeRight - originW, badgeY, 26f, originFg, originBg);
                badgeRight -= originW + 8f;

                string modeLabel = RulesetVisualMath.FormatModeLabel(entry.Definition.TargetMode);
                float modeW = p.Measure(modeLabel, 14f, FontFace.Text, FontWeight.Medium) + 20f;
                var modeBg = UiPainter.Over(c.Text.MultiplyAlpha(0.10f), faceFill);
                p.Chip(modeLabel, badgeRight - modeW, badgeY, 26f, UiColourMath.ContrastText(modeBg), modeBg, FontWeight.Medium);
                badgeRight -= modeW + 12f;

                float titleX = rowRect.X + 18f + badgeW + 10f;
                float titleMaxW = MathF.Max(100f, badgeRight - titleX);
                string name = p.Fit(ShippedNames.NameOf(entry.Definition), titleMaxW, 18f, FontFace.Text, FontWeight.SemiBold);
                p.Text(name, titleX, rowRect.Y + 15f, 18f, titleColour, FontFace.Text, FontWeight.SemiBold);

                string sub = $"{RulesetVisualMath.FormatAccuracySummary(entry.Definition)} · {RulesetVisualMath.FormatWindowRange(entry.Definition)}";
                float subMaxW = isActive ? rowRect.Width - 130f : rowRect.Width - 40f;
                p.Text(p.Fit(sub, subMaxW, 14f), rowRect.X + 18f, rowRect.Y + 48f, 14f, mutedColour);

                if (isActive)
                {
                    float activeW = p.Measure(Texts.Rulesets.RulesetInUse(), 14f, FontFace.Text, FontWeight.SemiBold) + 22f;
                    p.Chip(Texts.Rulesets.RulesetInUse(), rowRect.Right - 16f - activeW, rowRect.Y + 48f, 24f, UiColourMath.ContrastText(p.Skin.Judgements.Great), p.Skin.Judgements.Great);
                }
            }
            p.Renderer.PopScissor();

            if (contentHeight > listHeight)
            {
                var track = new RectangleF(panel.Right - 18f, listTop, 6f, listHeight);
                p.Fill(track, UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace().Fill), 3f);
                float thumbH = MathF.Max(40f, listHeight * listHeight / contentHeight);
                float thumbY = track.Y + (track.Height - thumbH) * (offset / maxOffset);
                p.Fill(new RectangleF(track.X, thumbY, track.Width, thumbH), c.Muted, 3f);
            }

            return offset;
        }

        private static void DrawManagerDetail(UiPainter p, RectangleF panel, RulesetManagerScene scene, RulesetManagerHits? hits)
        {
            var c = p.Skin.Colours;
            if (scene.SelectedIndex < 0 || scene.SelectedIndex >= scene.Entries.Count)
            {
                PanelHeader(p, panel, Texts.Rulesets.DetailsHeading(), Texts.Rulesets.DetailsEmpty());
                return;
            }

            var entry = scene.Entries[scene.SelectedIndex];
            var def = entry.Definition;
            var inspected = scene.InspectedDefinition ?? def;
            bool isPulse = def.PulseLevel != null;
            string blurb = isPulse ? Texts.Rulesets.PulseExplanation() : string.IsNullOrWhiteSpace(def.Description)
                ? (entry.IsBuiltIn ? Texts.Rulesets.ShippedExplanation() : Texts.Rulesets.OwnExplanation())
                : ShippedNames.DescriptionOf(def);

            float y = PanelHeader(p, panel, p.Fit(ShippedNames.NameOf(isPulse ? inspected : def), panel.Width - 72f, 30f, p.Skin.Type.TitleFace, FontWeight.Bold), p.Fit(blurb, panel.Width - 72f, 16f)) + 8f;
            float x = panel.X + 32f;
            float innerW = panel.Width - 64f;

            // Live [ABBR · Level] badge + selectable level preview chips.
            string badge = ShippedNames.BadgeOf(def, scene.PreviewLevelLabel is { } shownLevel ? RulesetVisualMath.ShownLevel(def, shownLevel) : null);
            float bx = x + p.Chip(badge, x, y, 28f, UiColourMath.ContrastText(c.Accent), c.Accent, FontWeight.SemiBold) + 12f;
            if (scene.PreviewLevels.Count > 0)
            {
                float chipX = bx;
                float chipY = y;
                const float chipH = 28f;
                for (int i = 0; i < scene.PreviewLevels.Count; i++)
                {
                    string lvl = scene.PreviewLevels[i];
                    string shown = RulesetVisualMath.ShownLevel(def, lvl);
                    float cw = p.Measure(shown, 14f, FontFace.Text, FontWeight.SemiBold) + 20f;
                    if (chipX + cw > x + innerW)
                    {
                        chipX = x;
                        chipY += chipH + 6f;
                    }
                    var chipRect = new RectangleF(chipX, chipY, cw, chipH);
                    bool active = string.Equals(lvl, scene.PreviewLevelLabel, StringComparison.OrdinalIgnoreCase);
                    p.Panel(chipRect, raised: true, highlighted: active);
                    p.TextMiddle(shown, chipRect.X + chipRect.Width * 0.5f, chipRect.Y + chipH * 0.5f, 14f, active ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                    hits?.LevelChips.Add((lvl, chipRect));
                    chipX += cw + 6f;
                }
                y = chipY + chipH + 14f;
            }
            else
            {
                y += 38f;
            }

            // Live timing window preview bar on shared axis (>= 188 ms) so level switches visibly resize bands.
            p.Label(Texts.Rulesets.TimingWindows(), x, y);
            y += 22f;
            var barRect = new RectangleF(x, y, innerW, 78f);
            double axisMs = Math.Max(TimingWindowBarRenderer.DefaultSharedAxisMs, RulesetVisualMath.ComputeSharedAxisMs(def, inspected));
            DrawTimingWindowBar(p, barRect, inspected, axisMs, showLabels: true);
            y = barRect.Bottom + 14f;

            // Key attributes table.
            var facts = new (string Label, string Value)[]
            {
                (Texts.Rulesets.ShortBadge(), ShippedNames.BadgeOf(def)),
                (Texts.Rulesets.ModeLabel(), RulesetVisualMath.FormatModeLabel(def.TargetMode)),
                (Texts.Rulesets.SourceLabel(), entry.IsBuiltIn ? Texts.Rulesets.SourceLocked() : Texts.Rulesets.SourceOwn()),
                (Texts.Common.HitAccuracy(), RulesetVisualMath.FormatAccuracySummary(inspected)),
                (Texts.Rulesets.HoldsLabel(), RulesetVisualMath.FormatHoldSummary(inspected)),
                (Texts.Rulesets.MinesLabel(), RulesetVisualMath.FormatMinesSummary(inspected)),
                (Texts.Common.JudgmentsHeading(), Texts.Rulesets.CountsFull(inspected.Judgements.Count, inspected.Grades.Count, inspected.Lamps.Count))
            };

            foreach (var (label, value) in facts)
            {
                p.Text(label, x, y, 15f, c.Muted, FontFace.Text, FontWeight.Medium);
                p.Text(p.Fit(value, innerW - 140f, 15f, FontFace.Text, FontWeight.SemiBold), x + innerW, y, 15f, c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Right);
                y += 28f;
            }

            // Action buttons pinned cleanly at bottom of detail card.
            float btnH = 44f;
            float btnGap = 12f;
            float row2Y = panel.Bottom - 26f - btnH - p.PanelDepth(true);
            float row1Y = row2Y - btnGap - btnH - p.PanelDepth(true);
            float halfW = (innerW - btnGap) * 0.5f;

            // A ruleset of the player's own scores finished plays only, so it has no button to make it active.
            // Pulse has no copy or edit button at all, so its one button takes the whole row.
            bool selectable = RulesetLibrary.JudgesPlays(entry.Id);
            var selectRect = selectable ? new RectangleF(x, row1Y, isPulse ? innerW : halfW, btnH) : default;
            var editRect = isPulse ? default
                : selectable ? new RectangleF(x + halfW + btnGap, row1Y, halfW, btnH)
                : new RectangleF(x, row1Y, innerW, btnH);
            float thirdW = (innerW - btnGap * 2f) / 3f;
            var cloneRect = new RectangleF(x, row2Y, thirdW, btnH);
            var compareRect = new RectangleF(x + thirdW + btnGap, row2Y, thirdW, btnH);
            var deleteRect = new RectangleF(x + (thirdW + btnGap) * 2f, row2Y, thirdW, btnH);

            // The button says what pressing it does: a row can stand for another level than its own.
            string activates = scene.ActivationId ?? entry.Id;
            bool isActive = scene.IsSelectionActive
                ?? (string.Equals(activates, scene.ActiveVsrgId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(activates, scene.ActiveTypingId, StringComparison.OrdinalIgnoreCase));

            if (selectable) p.Button(selectRect, isActive ? Texts.Rulesets.RulesetInUse() : Texts.Rulesets.UseRuleset(), primary: !isActive);
            if (isPulse)
            {
                cloneRect = default;
                compareRect = new RectangleF(x, row2Y, innerW, btnH);
                deleteRect = default;
            }
            else
            {
                p.Button(editRect, entry.IsBuiltIn ? Texts.Rulesets.CopyToEdit() : Texts.Rulesets.EditRuleset(), primary: !selectable || isActive);
                p.Button(cloneRect, Texts.Rulesets.CopyRuleset());
            }
            p.Button(compareRect, Texts.Rulesets.CompareRulesets());
            if (entry.IsBuiltIn && !isPulse)
            {
                p.Panel(deleteRect, raised: false);
                p.TextMiddle(Texts.Rulesets.RemoveRuleset(), deleteRect.X + deleteRect.Width / 2f, deleteRect.Y + deleteRect.Height / 2f, 16f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }
            else if (!entry.IsBuiltIn)
            {
                p.Button(deleteRect, Texts.Rulesets.RemoveRuleset());
            }

            if (hits != null)
            {
                hits.SelectButton = selectRect;
                hits.EditOrCloneButton = editRect;
                hits.CloneButton = cloneRect;
                hits.CompareButton = compareRect;
                hits.DeleteButton = entry.IsBuiltIn ? default : deleteRect;
            }
        }

        /// <summary>Draws the side-by-side Ruleset Compare screen and returns the settled dropdown scroll index.</summary>
        internal static int DrawCompare(UiPainter p, RulesetCompareScene scene, string? backdrop, float width, float height, RulesetCompareHits? hits)
        {
            var c = p.Skin.Colours;
            float margin = p.Skin.Shape.Margin;
            float gap = p.Skin.Shape.Gap;

            p.FillScreen(c.Background);
            p.Backdrop(backdrop);

            var topbar = new RectangleF(margin, margin, width - margin * 2f, 48f);
            var actionRects = new List<RectangleF>();
            var back = Topbar(p, topbar, Texts.Rulesets.CompareTitle(), null, CompareActions, actionRects);

            var hintBar = new RectangleF(margin, height - margin - 30f, width - margin * 2f, 30f);
            Hints(p, hintBar, scene.Hints ?? new[]
            {
                ("Esc", Texts.Common.LeaveScreen()), ("Tab", Texts.Rulesets.FocusOtherSide()), ("↑↓", Texts.Rulesets.StepRuleset()),
                ("S", Texts.Rulesets.ExchangeSides())
            });

            if (hits != null)
            {
                hits.Back = back;
                if (actionRects.Count > 0) hits.Swap = actionRects[0];
            }

            float top = topbar.Bottom + p.PanelDepth(true) + gap * 1.5f;
            float contentW = width - margin * 2f;
            float halfW = (contentW - gap * 1.5f) * 0.5f;

            Colour4 leftColour = c.Accent;
            Colour4 rightColour = p.Skin.Judgements.Great;

            // Selector bar: Left and Right dropdown cards.
            var leftSelPanel = new RectangleF(margin, top, halfW, 74f);
            var rightSelPanel = new RectangleF(margin + halfW + gap * 1.5f, top, halfW, 74f);
            p.Panel(leftSelPanel);
            p.Panel(rightSelPanel);

            var leftDrop = new RectangleF(leftSelPanel.X + 160f, leftSelPanel.Y + 16f, leftSelPanel.Width - 180f, 42f);
            var rightDrop = new RectangleF(rightSelPanel.X + 160f, rightSelPanel.Y + 16f, rightSelPanel.Width - 180f, 42f);
            p.Circle(leftSelPanel.X + 30f, leftSelPanel.Y + 37f, 7f, leftColour);
            p.TextMiddle(Texts.Rulesets.SideFirst(), leftSelPanel.X + 48f, leftSelPanel.Y + 37f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
            DrawDropdown(p, leftDrop, scene.Left is { } first ? ShippedNames.NameOf(first.Definition) : Texts.Rulesets.ChooseRuleset(), scene.OpenDropdownSide == 0);

            p.Circle(rightSelPanel.X + 30f, rightSelPanel.Y + 37f, 7f, rightColour);
            p.TextMiddle(Texts.Rulesets.SideSecond(), rightSelPanel.X + 48f, rightSelPanel.Y + 37f, 17f, c.Text, FontFace.Text, FontWeight.SemiBold);
            DrawDropdown(p, rightDrop, scene.Right is { } second ? ShippedNames.NameOf(second.Definition) : Texts.Rulesets.ChooseRuleset(), scene.OpenDropdownSide == 1);

            if (hits != null)
            {
                hits.LeftDropdown = leftDrop;
                hits.RightDropdown = rightDrop;
            }

            float cardsTop = leftSelPanel.Bottom + p.PanelDepth() + gap * 1.5f;
            float bottomLimit = hintBar.Y - gap * 1.5f;
            float cardsH = MathF.Max(300f, bottomLimit - cardsTop - p.PanelDepth());

            // Left card: aligned timing window bars + differences summary.
            var windowsPanel = new RectangleF(margin, cardsTop, halfW, cardsH);
            p.Panel(windowsPanel);
            float wy = PanelHeader(p, windowsPanel, Texts.Rulesets.TimingWindows(), Texts.Rulesets.ScaleShared()) + 10f;
            float wx = windowsPanel.X + 28f;
            float ww = windowsPanel.Width - 56f;
            double sharedAxisMs = RulesetVisualMath.ComputeSharedAxisMs(scene.Left?.Definition, scene.Right?.Definition);

            if (scene.Left != null)
            {
                p.Circle(wx + 6f, wy + 11f, 5.5f, leftColour);
                float lw = p.Chip(ShippedNames.BadgeOf(scene.Left.Definition), wx + 18f, wy - 2f, 24f, UiColourMath.ContrastText(leftColour), leftColour, FontWeight.SemiBold);
                p.Text(p.Fit(ShippedNames.NameOf(scene.Left.Definition), ww - 30f - lw, 16f, FontFace.Text, FontWeight.SemiBold), wx + 26f + lw, wy, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                wy += 28f;
                DrawTimingWindowBar(p, new RectangleF(wx, wy, ww, 84f), scene.Left.Definition, sharedAxisMs, showLabels: true);
                wy += 98f;
            }
            if (scene.Right != null)
            {
                p.Circle(wx + 6f, wy + 11f, 5.5f, rightColour);
                float rw = p.Chip(ShippedNames.BadgeOf(scene.Right.Definition), wx + 18f, wy - 2f, 24f, UiColourMath.ContrastText(rightColour), rightColour, FontWeight.SemiBold);
                p.Text(p.Fit(ShippedNames.NameOf(scene.Right.Definition), ww - 30f - rw, 16f, FontFace.Text, FontWeight.SemiBold), wx + 26f + rw, wy, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                wy += 28f;
                DrawTimingWindowBar(p, new RectangleF(wx, wy, ww, 84f), scene.Right.Definition, sharedAxisMs, showLabels: true);
                wy += 102f;
            }

            // Key differences table below the bars.
            p.Divider(wx, wy, ww);
            wy += 14f;
            float colValW = (ww - 150f) * 0.5f;
            foreach (var (label, leftVal, rightVal) in scene.SummaryRows)
            {
                if (wy + 28f > windowsPanel.Bottom - 16f) break;
                p.Text(label, wx, wy, 15f, c.Muted, FontFace.Text, FontWeight.Medium);
                p.Text(p.Fit(leftVal, colValW - 8f, 15f, FontFace.Text, FontWeight.SemiBold), wx + 150f, wy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                p.Text(p.Fit(rightVal, colValW - 8f, 15f, FontFace.Text, FontWeight.SemiBold), wx + 150f + colValW, wy, 15f, c.Text, FontFace.Text, FontWeight.SemiBold);
                wy += 32f;
            }

            // Right card: Accuracy curve plot across 0..200 ms.
            var curvePanel = new RectangleF(margin + halfW + gap * 1.5f, cardsTop, halfW, cardsH);
            p.Panel(curvePanel);
            float cy = PanelHeader(p, curvePanel, Texts.Rulesets.CurveHeading(), Texts.Rulesets.CurveExplanation()) + 14f;
            var plotArea = new RectangleF(curvePanel.X + 32f, cy, curvePanel.Width - 64f, MathF.Max(220f, curvePanel.Bottom - cy - 32f));
            DrawAccuracyCurvePlot(p, plotArea, scene.Left?.Definition, scene.Right?.Definition, leftColour, rightColour);

            // Open dropdown rendered last on top.
            int settledFirst = scene.DropdownFirst;
            if (scene.OpenDropdownSide is 0 or 1 && scene.Entries.Count > 0)
            {
                var anchor = scene.OpenDropdownSide == 0 ? leftDrop : rightDrop;
                var names = scene.Entries.Select(e => ShippedNames.NameOf(e.Definition)).ToList();
                int selected = scene.OpenDropdownSide == 0
                    ? scene.Entries.ToList().FindIndex(e => e.Id == scene.Left?.Id)
                    : scene.Entries.ToList().FindIndex(e => e.Id == scene.Right?.Id);
                var geometry = DropdownListGeometry(p, anchor, names.Count, scene.DropdownHighlight, scene.DropdownFirst, top, bottomLimit);
                DrawDropdownList(p, geometry, names, selected, scene.DropdownHighlight);
                settledFirst = geometry.First;
                if (hits != null)
                {
                    hits.DropdownList = geometry.List;
                    for (int i = 0; i < geometry.Visible; i++)
                    {
                        int idx = geometry.First + i;
                        hits.DropdownOptions.Add((idx, DropdownOptionRect(geometry.List, i)));
                    }
                }
            }

            return settledFirst;
        }

        /// <summary>Draws the Hub-and-Spoke Ruleset Editor screen and returns its row layout.</summary>
        internal static RowsLayout DrawEditor(UiPainter p, RulesetEditorScene scene, string? backdrop, float width, float height, RulesetEditorHits? hits)
        {
            var c = p.Skin.Colours;
            float margin = p.Skin.Shape.Margin;
            float gap = p.Skin.Shape.Gap;

            p.FillScreen(c.Background);
            p.Backdrop(backdrop);

            string? activeLevelLabel = scene.Definition.Levels is { Count: > 0 } lvls
                && scene.SelectedLevelIndex >= 0
                && scene.SelectedLevelIndex < lvls.Count
                ? lvls[scene.SelectedLevelIndex]?.Label
                : null;
            string badge = ShippedNames.BadgeOf(scene.Definition, activeLevelLabel);
            string baseDetail = string.IsNullOrWhiteSpace(scene.Definition.Name)
                ? Texts.Rulesets.RulesetUnnamed()
                : scene.IsDirty ? Texts.Rulesets.RulesetUnsaved(scene.Definition.Name) : scene.Definition.Name;
            string detail = $"[{badge}] {baseDetail}";

            var topbar = new RectangleF(margin, margin, width - margin * 2f, 48f);
            var actionRects = new List<RectangleF>();
            var editorActions = new (string Text, bool Primary)[]
            {
                (Texts.Rulesets.ResetChanges(), false),
                (Texts.Common.SaveChanges(), scene.CanSave)
            };
            var back = Topbar(p, topbar, Texts.Rulesets.EditorTitle(), detail, editorActions, actionRects);
            if (!scene.CanSave && actionRects.Count >= 2)
            {
                // Dim the Save button while validation errors exist so the blocked state is unmistakable.
                var saveRect = actionRects[1];
                p.Panel(saveRect, raised: false);
                p.TextMiddle(Texts.Common.SaveChanges(), saveRect.X + saveRect.Width / 2f, saveRect.Y + saveRect.Height / 2f, 16f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
            }

            var hintBar = new RectangleF(margin, height - margin - 30f, width - margin * 2f, 30f);
            Hints(p, hintBar, scene.Hints ?? new[]
            {
                ("Esc", Texts.Common.LeaveScreen()), ("Ctrl+Tab", Texts.Common.ChangeSection()), ("↑↓", Texts.Rulesets.ChooseRow()),
                ("←→", Texts.Common.ChangeValue()), ("Ctrl+S", Texts.Common.SaveChanges())
            });

            float middleTop = topbar.Bottom + p.PanelDepth(true) + gap * 1.5f;
            float middleBottom = hintBar.Y - gap * 1.5f;

            var tabRects = new List<RectangleF>();
            Rail(p, margin, middleTop, Spokes.Select(s => new RailTab(s.Label, s.Spoke == scene.Spoke)).ToList(), tabRects);

            if (hits != null)
            {
                hits.Back = back;
                if (actionRects.Count >= 1) hits.Revert = actionRects[0];
                if (actionRects.Count >= 2) hits.Save = scene.CanSave ? actionRects[1] : default;
                hits.Tabs.AddRange(tabRects);
            }

            float panelX = margin + RailWidth + gap * 2f;
            var panel = new RectangleF(panelX, middleTop, width - margin - panelX, middleBottom - middleTop - p.PanelDepth());
            p.Panel(panel);

            string title = Spokes.First(s => s.Spoke == scene.Spoke).Label;
            string blurb = scene.Spoke switch
            {
                RulesetEditorSpoke.Overview => Texts.Rulesets.SummaryExplanation(),
                RulesetEditorSpoke.Judgments => Texts.Rulesets.JudgmentsExplanation(),
                RulesetEditorSpoke.TimingWindows => Texts.Rulesets.WindowsExplanation(),
                RulesetEditorSpoke.AccuracyAndMechanics => Texts.Rulesets.ScoringExplanation(),
                RulesetEditorSpoke.GradesAndLamps => Texts.Rulesets.RewardsExplanation(),
                _ => ""
            };

            float textX = panel.X + 36f;
            float controlRight = panel.Right - 48f;
            float innerW = controlRight - textX;
            float y = PanelHeader(p, panel, title, blurb);

            // Live reactive validation banner (plain player-facing copy, zero internal codes).
            if (scene.ValidationMessages.Count > 0)
            {
                string headline = scene.ValidationMessages.Count == 1
                    ? scene.ValidationMessages[0]
                    : Texts.Rulesets.IssuesSummary(scene.ValidationMessages.Count, scene.ValidationMessages[0]);
                var banner = new RectangleF(textX, y, innerW, 68f);
                StatusCard(p, banner, failed: true, headline);
                y += banner.Height + 12f;
            }
            else if (!string.IsNullOrWhiteSpace(scene.NoticeText))
            {
                var banner = new RectangleF(textX, y, innerW, 64f);
                StatusCard(p, banner, failed: scene.NoticeIsError, scene.NoticeText!);
                y += banner.Height + 12f;
            }

            // Spoke-specific header widgets above the scrollable row list.
            y = DrawSpokeHeader(p, scene, textX, y, innerW, hits);

            float bottomLimit = hintBar.Y - 8f;
            var rowScene = new RowScene(null, "", scene.OpenDropdown, scene.DropdownHighlight, null, scene.Scroll, scene.DropdownFirst);
            var layout = DrawRows(p, panel, y, scene.Items, rowScene, bottomLimit, textX, controlRight, hits?.Rows);

            if (scene.Dialog is { } dialog)
            {
                DrawDialog(p, dialog, width, height, out var card, hits?.DialogButtons);
                if (hits != null) hits.DialogCard = card;
            }

            return layout;
        }

        private static float DrawSpokeHeader(UiPainter p, RulesetEditorScene scene, float x, float y, float width, RulesetEditorHits? hits)
        {
            var c = p.Skin.Colours;
            var def = scene.Definition;

            if (scene.Spoke == RulesetEditorSpoke.Overview)
            {
                string? activeLvl = def.Levels is { Count: > 0 } lvls && scene.SelectedLevelIndex >= 0 && scene.SelectedLevelIndex < lvls.Count
                    ? lvls[scene.SelectedLevelIndex]?.Label
                    : null;

                // Badge preview + strictness level controls strip.
                const float stripH = 36f;
                float cx = x;
                string badgeText = ShippedNames.BadgeOf(def, activeLvl);
                cx += p.Chip(badgeText, cx, y + 4f, 28f, UiColourMath.ContrastText(c.Accent), c.Accent, FontWeight.SemiBold) + 14f;
                cx += p.TextMiddle(Texts.Rulesets.LevelsLabel(), cx, y + stripH * 0.5f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold) + 10f;

                float delW = 94f;
                float addW = 122f;
                var delLvlRect = new RectangleF(x + width - delW, y, delW, stripH);
                var addLvlRect = new RectangleF(delLvlRect.X - addW - 8f, y, addW, stripH);
                float chipLimit = addLvlRect.X - 10f;

                cx = DrawLevelPreviewChips(p, def, scene.SelectedLevelIndex, cx, y, chipLimit, stripH, hits);

                p.Button(addLvlRect, Texts.Rulesets.AddLevel());
                bool canDeleteLevel = def.Levels is { Count: > 0 } && scene.SelectedLevelIndex >= 0 && scene.SelectedLevelIndex < def.Levels.Count;
                if (canDeleteLevel) p.Button(delLvlRect, Texts.Common.RemoveEntry());
                else
                {
                    p.Panel(delLvlRect, raised: false);
                    p.TextMiddle(Texts.Common.RemoveEntry(), delLvlRect.X + delLvlRect.Width * 0.5f, delLvlRect.Y + stripH * 0.5f, 15f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                }

                if (hits != null)
                {
                    hits.LevelAdd = addLvlRect;
                    hits.LevelDelete = canDeleteLevel ? delLvlRect : default;
                }

                y += stripH + p.PanelDepth(true) + 10f;

                // Live shared UR bar reflecting the selected strictness level.
                var barRect = new RectangleF(x, y, width, 74f);
                double axisMs = Math.Max(TimingWindowBarRenderer.DefaultSharedAxisMs, RulesetVisualMath.ComputeSharedAxisMs(def, scene.PreviewDefinition));
                DrawTimingWindowBar(p, barRect, scene.PreviewDefinition, axisMs, showLabels: true);
                y = barRect.Bottom + 12f;

                // Compact 4-card spoke summary grid under the UR bar.
                const float cardH = 74f;
                const float cardGap = 14f;
                float cardW = (width - cardGap * 3f) / 4f;
                var summaries = new (string Title, string Detail)[]
                {
                    (Texts.Common.JudgmentsHeading(), Texts.Rulesets.CountsTiers(def.Judgements.Count)),
                    (Texts.Rulesets.TimingWindows(), RulesetVisualMath.FormatWindowRange(scene.PreviewDefinition)),
                    (Texts.Rulesets.ScoringSection(), RulesetVisualMath.FormatAccuracySummary(def)),
                    (Texts.Rulesets.RewardsSection(), Texts.Rulesets.CountsRewards(def.Grades.Count, def.Lamps.Count))
                };

                for (int i = 0; i < summaries.Length; i++)
                {
                    var card = new RectangleF(x + i * (cardW + cardGap), y, cardW, cardH);
                    p.Panel(card, raised: true);
                    p.Text(summaries[i].Title, card.X + 16f, card.Y + 12f, 16f, c.Text, FontFace.Text, FontWeight.SemiBold);
                    p.Text(p.Fit(summaries[i].Detail, card.Width - 32f, 14f), card.X + 16f, card.Y + 40f, 14f, c.Muted);
                    hits?.SpokeCards.Add(card);
                }
                return y + cardH + p.PanelDepth(true) + 14f;
            }

            if (scene.Spoke == RulesetEditorSpoke.Judgments)
            {
                float cx = x;
                float chipH = 38f;
                for (int i = 0; i < def.Judgements.Count; i++)
                {
                    var tier = def.Judgements[i];
                    string label = string.IsNullOrWhiteSpace(tier.Name) ? Texts.Rulesets.TierUnnamed(i + 1) : tier.Name;
                    float w = MathF.Min(180f, p.Measure(label, 15f, FontFace.Text, FontWeight.SemiBold) + 46f);
                    var chip = new RectangleF(cx, y, w, chipH);
                    bool selected = i == scene.SelectedTier;
                    p.Panel(chip, raised: true, highlighted: selected);
                    p.Circle(chip.X + 16f, chip.Y + chipH / 2f, 6f, RulesetVisualMath.ParseHex(tier.ColorHex, Colour4.White));
                    p.TextMiddle(p.Fit(label, w - 34f, 15f, FontFace.Text, FontWeight.SemiBold), chip.X + 28f, chip.Y + chipH / 2f, 15f, selected ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold);
                    hits?.TierChips.Add(chip);
                    cx += w + 8f;
                    if (cx > x + width - 300f) break;
                }

                float btnW = 128f;
                var delRect = new RectangleF(x + width - btnW, y, btnW, chipH);
                var dupRect = new RectangleF(delRect.X - btnW - 10f, y, btnW, chipH);
                p.Button(dupRect, Texts.Rulesets.CopyTier());
                bool canDelete = def.Judgements.Count > CustomRulesetDefinition.MinJudgementTiers;
                if (canDelete) p.Button(delRect, Texts.Common.RemoveEntry());
                else
                {
                    p.Panel(delRect, raised: false);
                    p.TextMiddle(Texts.Common.RemoveEntry(), delRect.X + delRect.Width / 2f, delRect.Y + delRect.Height / 2f, 15f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                }

                if (hits != null)
                {
                    hits.TierDuplicate = dupRect;
                    hits.TierDelete = canDelete ? delRect : default;
                }
                return y + chipH + p.PanelDepth(true) + 14f;
            }

            if (scene.Spoke == RulesetEditorSpoke.TimingWindows)
            {
                if (def.Levels is { Count: > 0 })
                {
                    const float chipH = 34f;
                    float cx = x + p.TextMiddle(Texts.Rulesets.ShownLevel(), x, y + chipH * 0.5f, 14f, c.Muted, FontFace.Text, FontWeight.SemiBold) + 12f;
                    DrawLevelPreviewChips(p, def, scene.SelectedLevelIndex, cx, y, x + width, chipH, hits);
                    y += chipH + p.PanelDepth(true) + 10f;
                }

                var barRect = new RectangleF(x, y, width, 90f);
                double axisMs = Math.Max(TimingWindowBarRenderer.DefaultSharedAxisMs, RulesetVisualMath.ComputeSharedAxisMs(def, scene.PreviewDefinition));
                DrawTimingWindowBar(p, barRect, scene.PreviewDefinition, axisMs, showLabels: true);
                return barRect.Bottom + 14f;
            }

            if (scene.Spoke == RulesetEditorSpoke.GradesAndLamps)
            {
                const float chipH = 36f;
                float cx = x;
                p.TextMiddle(Texts.Rulesets.GradesLabel(), cx, y + chipH / 2f, 15f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                cx += 76f;
                for (int i = 0; i < def.Grades.Count; i++)
                {
                    var g = def.Grades[i];
                    string label = string.IsNullOrWhiteSpace(g.Name) ? $"G{i + 1}" : g.Name;
                    float w = MathF.Max(64f, p.Measure(label, 14f, FontFace.Text, FontWeight.SemiBold) + 34f);
                    if (cx + w > x + width - 370f) break;
                    var chip = new RectangleF(cx, y, w, chipH);
                    bool selected = i == scene.SelectedGrade;
                    p.Panel(chip, raised: true, highlighted: selected);
                    p.Circle(chip.X + 13f, chip.Y + chipH / 2f, 5f, RulesetVisualMath.ParseHex(g.ColorHex, Colour4.White));
                    p.TextMiddle(label, chip.X + 24f, chip.Y + chipH / 2f, 14f, selected ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold);
                    hits?.GradeChips.Add(chip);
                    cx += w + 8f;
                }

                var sortRect = new RectangleF(x + width - 148f, y, 148f, chipH);
                var delGRect = new RectangleF(sortRect.X - 102f, y, 94f, chipH);
                var addGRect = new RectangleF(delGRect.X - 102f, y, 94f, chipH);
                p.Button(addGRect, Texts.Rulesets.AddGrade());
                if (def.Grades.Count > 0) p.Button(delGRect, Texts.Common.RemoveEntry());
                else
                {
                    p.Panel(delGRect, raised: false);
                    p.TextMiddle(Texts.Common.RemoveEntry(), delGRect.X + delGRect.Width / 2f, delGRect.Y + delGRect.Height / 2f, 15f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                }
                p.Button(sortRect, Texts.Rulesets.OrderRewards());

                float row2Y = y + chipH + 12f;
                float lx = x;
                p.TextMiddle(Texts.Rulesets.AwardsLabel(), lx, row2Y + chipH / 2f, 15f, c.Muted, FontFace.Text, FontWeight.SemiBold);
                lx += 76f;
                for (int i = 0; i < def.Lamps.Count; i++)
                {
                    var l = def.Lamps[i];
                    string label = string.IsNullOrWhiteSpace(l.Name) ? $"L{i + 1}" : l.Name;
                    float w = MathF.Max(68f, p.Measure(label, 14f, FontFace.Text, FontWeight.SemiBold) + 34f);
                    if (lx + w > x + width - 220f) break;
                    var chip = new RectangleF(lx, row2Y, w, chipH);
                    bool selected = i == scene.SelectedLamp;
                    p.Panel(chip, raised: true, highlighted: selected);
                    p.Circle(chip.X + 13f, chip.Y + chipH / 2f, 5f, RulesetVisualMath.ParseHex(l.ColorHex, Colour4.White));
                    p.TextMiddle(label, chip.X + 24f, chip.Y + chipH / 2f, 14f, selected ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold);
                    hits?.LampChips.Add(chip);
                    lx += w + 8f;
                }

                var delLRect = new RectangleF(x + width - 94f, row2Y, 94f, chipH);
                var addLRect = new RectangleF(delLRect.X - 102f, row2Y, 94f, chipH);
                p.Button(addLRect, Texts.Rulesets.AddAward());
                if (def.Lamps.Count > 0) p.Button(delLRect, Texts.Common.RemoveEntry());
                else
                {
                    p.Panel(delLRect, raised: false);
                    p.TextMiddle(Texts.Common.RemoveEntry(), delLRect.X + delLRect.Width / 2f, delLRect.Y + delLRect.Height / 2f, 15f, c.Faint, FontFace.Text, FontWeight.Medium, TextAlign.Centre);
                }

                if (hits != null)
                {
                    hits.GradeAdd = addGRect;
                    hits.GradeDelete = def.Grades.Count > 0 ? delGRect : default;
                    hits.SortGradesLamps = sortRect;
                    hits.LampAdd = addLRect;
                    hits.LampDelete = def.Lamps.Count > 0 ? delLRect : default;
                }

                return row2Y + chipH + p.PanelDepth(true) + 14f;
            }

            return y;
        }

        private static float DrawLevelPreviewChips(
            UiPainter p,
            CustomRulesetDefinition def,
            int selectedLevelIndex,
            float startX,
            float y,
            float maxRight,
            float chipH,
            RulesetEditorHits? hits)
        {
            var c = p.Skin.Colours;
            float cx = startX;

            if (def.Levels is not { Count: > 0 } lvls)
            {
                p.TextMiddle(Texts.Rulesets.LevelsEmpty(), cx, y + chipH * 0.5f, 14f, c.Muted, FontFace.Text, FontWeight.Regular);
                return cx;
            }

            float baseW = p.Measure(Texts.Rulesets.LevelUnscaled(), 14f, FontFace.Text, FontWeight.SemiBold) + 20f;
            if (cx + baseW <= maxRight)
            {
                var baseRect = new RectangleF(cx, y, baseW, chipH);
                bool baseSelected = selectedLevelIndex < 0;
                p.Panel(baseRect, raised: true, highlighted: baseSelected);
                p.TextMiddle(Texts.Rulesets.LevelUnscaled(), baseRect.X + baseRect.Width * 0.5f, baseRect.Y + chipH * 0.5f, 14f, baseSelected ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                if (hits != null) hits.LevelBaseChip = baseRect;
                cx += baseW + 6f;
            }

            for (int i = 0; i < lvls.Count; i++)
            {
                var lvl = lvls[i];
                string label = string.IsNullOrWhiteSpace(lvl?.Label) ? $"L{i + 1}" : lvl.Label.Trim();
                string chipText = Texts.Rulesets.LevelChip(label, lvl?.WindowScale.ToString("0.##", CultureInfo.InvariantCulture) ?? "1");
                float cw = p.Measure(chipText, 14f, FontFace.Text, FontWeight.SemiBold) + 20f;
                if (cx + cw > maxRight) break;
                var chipRect = new RectangleF(cx, y, cw, chipH);
                bool selected = i == selectedLevelIndex;
                p.Panel(chipRect, raised: true, highlighted: selected);
                p.TextMiddle(chipText, chipRect.X + chipRect.Width * 0.5f, chipRect.Y + chipH * 0.5f, 14f, selected ? p.PanelText(true) : c.Text, FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                hits?.LevelChips.Add(chipRect);
                cx += cw + 6f;
            }

            return cx;
        }

        /// <summary>Draws a color-coded proportional timing window bar on <c>[-axisMaxMs, +axisMaxMs]</c> via <see cref="TimingWindowBarRenderer"/>.</summary>
        internal static void DrawTimingWindowBar(UiPainter p, RectangleF area, CustomRulesetDefinition def, double axisMaxMs, bool showLabels = true)
        {
            var c = p.Skin.Colours;
            p.Panel(area, raised: true);

            double maxMs = Math.Clamp(axisMaxMs, 20.0, TimingWindowBounds.MaxMs);
            float padX = 18f;
            float barX = area.X + padX;
            float barW = MathF.Max(40f, area.Width - padX * 2f);
            float barY = area.Y + 12f;
            float barH = showLabels ? Math.Clamp(area.Height - 44f, 18f, 30f) : MathF.Max(18f, area.Height - 24f);

            var barRect = new RectangleF(barX, barY, barW, barH);
            var innerTrack = TimingWindowBarRenderer.ComputeInnerTrack(barRect, scale: 1f);
            var bands = TimingWindowBarRenderer.BuildBands(def);
            var trackBg = UiPainter.Over(c.Text.MultiplyAlpha(0.10f), p.PanelFace(raised: true).Fill);
            TimingWindowBarRenderer.DrawBar(
                p.Renderer,
                barRect,
                bands,
                maxMs,
                alpha: 1f,
                scale: 1f,
                drawCenterLine: true,
                backgroundColor: trackBg,
                centerLineColor: c.Text);

            if (!showLabels) return;

            float MapX(double ms) => TimingWindowBarRenderer.ProjectOffsetX(innerTrack, ms, maxMs);
            float tickY = barY + barH + 8f;
            double halfMs = Math.Round(maxMs * 0.5);
            var ticks = new (double Ms, string Text, TextAlign Align)[]
            {
                (-maxMs, Texts.Common.TimeMilliseconds($"-{maxMs:0}"), TextAlign.Left),
                (-halfMs, $"-{halfMs:0}", TextAlign.Centre),
                (0.0, Texts.Common.TimeMilliseconds("0"), TextAlign.Centre),
                (halfMs, $"+{halfMs:0}", TextAlign.Centre),
                (maxMs, Texts.Common.TimeMilliseconds($"+{maxMs:0}"), TextAlign.Right)
            };

            foreach (var (ms, label, align) in ticks)
            {
                float tx = MapX(ms);
                p.Text(label, tx, tickY, 14f, c.Muted, p.Skin.Type.NumberFace, FontWeight.Medium, align, tabular: true);
            }
        }

        /// <summary>Draws one or two accuracy curves sampled across 0..200 ms with gridlines and legend.</summary>
        internal static void DrawAccuracyCurvePlot(
            UiPainter p,
            RectangleF area,
            CustomRulesetDefinition? left,
            CustomRulesetDefinition? right,
            Colour4 leftColour,
            Colour4 rightColour)
        {
            var c = p.Skin.Colours;
            p.Panel(area, raised: true);

            float padLeft = 64f;
            float padRight = 24f;
            float padTop = 44f;
            float padBottom = 42f;
            var plot = new RectangleF(
                area.X + padLeft,
                area.Y + padTop,
                MathF.Max(80f, area.Width - padLeft - padRight),
                MathF.Max(80f, area.Height - padTop - padBottom));

            // Legend row at top of card.
            float lx = area.X + 20f;
            float ly = area.Y + 14f;
            if (left != null)
            {
                p.Circle(lx + 6f, ly + 8f, 6f, leftColour);
                float w = p.Text(p.Fit(ShippedNames.NameOf(left), area.Width * 0.42f, 14f, FontFace.Text, FontWeight.SemiBold), lx + 18f, ly, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
                lx += w + 38f;
            }
            if (right != null)
            {
                p.Circle(lx + 6f, ly + 8f, 6f, rightColour);
                p.Text(p.Fit(ShippedNames.NameOf(right), area.Width * 0.42f, 14f, FontFace.Text, FontWeight.SemiBold), lx + 18f, ly, 14f, c.Text, FontFace.Text, FontWeight.SemiBold);
            }

            // Horizontal accuracy gridlines (0%, 25%, 50%, 75%, 100%).
            for (int pct = 0; pct <= 100; pct += 25)
            {
                float gy = plot.Bottom - (pct / 100f) * plot.Height;
                p.Fill(new RectangleF(plot.X, gy, plot.Width, 1f), c.Edge);
                p.TextMiddle($"{pct}%", plot.X - 10f, gy, 14f, c.Muted, p.Skin.Type.NumberFace, FontWeight.Medium, TextAlign.Right, tabular: true);
            }

            // Vertical ms gridlines (0, 50, 100, 150, 200 ms).
            for (int ms = 0; ms <= 200; ms += 50)
            {
                float gx = plot.X + (ms / 200f) * plot.Width;
                p.Fill(new RectangleF(gx, plot.Y, 1f, plot.Height), c.Edge);
                p.Text(Texts.Common.TimeMilliseconds($"{ms}"), gx, plot.Bottom + 10f, 14f, c.Muted, p.Skin.Type.NumberFace, FontWeight.Medium, TextAlign.Centre, tabular: true);
            }

            void DrawCurve(CustomRulesetDefinition? def, Colour4 colour)
            {
                if (def == null) return;
                var samples = RulesetVisualMath.SampleAccuracyCurve(def, RulesetVisualMath.DefaultCurveMaxMs, RulesetVisualMath.DefaultCurveSteps);
                if (samples.Count < 2) return;

                Vector2 PointOf(AccuracyCurvePoint pt) => new(
                    plot.X + (float)(pt.Ms / RulesetVisualMath.DefaultCurveMaxMs) * plot.Width,
                    plot.Bottom - (float)(pt.AccuracyPercent / 100.0) * plot.Height);

                var prev = PointOf(samples[0]);
                for (int i = 1; i < samples.Count; i++)
                {
                    var next = PointOf(samples[i]);
                    p.Capsule(prev, next, 3f, colour);
                    prev = next;
                }
            }

            DrawCurve(left, leftColour);
            DrawCurve(right, rightColour);
        }

        /// <summary>Draws a centered modal confirmation dialog.</summary>
        internal static void DrawDialog(UiPainter p, RulesetDialogView dialog, float width, float height, out RectangleF card, IList<RectangleF>? buttons)
        {
            var c = p.Skin.Colours;
            p.FillScreen(new Colour4(0f, 0f, 0f, 0.55f));

            float cardHeight = 36f + 34f + dialog.Lines.Count * 28f + 28f + DialogButtonHeight + 32f;
            card = new RectangleF((width - DialogWidth) / 2f, (height - cardHeight) / 2f, DialogWidth, cardHeight);
            p.Panel(card);

            float x = card.X + 36f;
            float y = card.Y + 36f;
            p.TextMiddle(dialog.Title, x, y + 17f, 24f, c.Text, FontFace.Text, FontWeight.SemiBold);
            y += 40f;
            foreach (string line in dialog.Lines)
            {
                p.TextMiddle(p.Fit(line, DialogWidth - 72f, 17f), x, y + 10f, 17f, c.Muted);
                y += 28f;
            }

            y = card.Bottom - 32f - DialogButtonHeight;
            var placed = new List<(RectangleF Rect, string Text, bool Primary, bool Danger)>();
            float right = card.Right - 36f;
            if (dialog.ConfirmText != null)
            {
                placed.Add((new RectangleF(right - DialogButtonWidth, y, DialogButtonWidth, DialogButtonHeight), dialog.ConfirmText, true, dialog.DangerConfirm));
                right -= DialogButtonWidth + 16f;
            }
            placed.Insert(0, (new RectangleF(right - DialogButtonWidth, y, DialogButtonWidth, DialogButtonHeight), dialog.CancelText, false, false));

            for (int i = 0; i < placed.Count; i++)
            {
                var (rect, text, primary, danger) = placed[i];
                if (primary && danger)
                {
                    p.Fill(rect, c.Danger, p.Skin.Shape.Radius);
                    p.TextMiddle(text, rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f, 16f, UiColourMath.ContrastText(c.Danger), FontFace.Text, FontWeight.SemiBold, TextAlign.Centre);
                }
                else
                {
                    p.Button(rect, text, primary);
                }
                if (i == dialog.Button)
                    FocusLook.Ring(p, new FocusTarget(rect, p.Skin.Shape.Radius, primary ? (p.Skin.Shape.Style == SurfaceStyle.Keycap ? 4f : 0f) : p.PanelDepth(true)));
                buttons?.Add(rect);
            }
        }
    }
}
