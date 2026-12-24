using System;
using System.Collections.Generic;
using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Gameplay.Scoring
{
    /// <summary>
    /// Pure factory methods producing immutable built-in <see cref="CustomRulesetDefinition"/> templates
    /// for Typing and VSRG play.
    /// </summary>
    public static class CustomRulesetPresets
    {
        public const double DefaultMineHitWindowMs = 90.0;

        /// <summary>
        /// Pulse at <paramref name="level"/> (P1 to P13) for <paramref name="mode"/>, to show and to compare: its windows at
        /// normal speed and its grades. It cannot be judged with, see <see cref="CustomRulesetDefinition.PulseLevel"/>.
        /// </summary>
        public static CustomRulesetDefinition Pulse(int level = PulseRules.DefaultLevel, GameMode mode = GameMode.Vsrg)
        {
            int chosen = Math.Clamp(level, PulseRules.MinLevel, PulseRules.MaxLevel);
            bool lanes = mode == GameMode.Vsrg;
            var press = Milliseconds(PulseRules.PressWindows(chosen, InputTiming.RatePermilleScale));
            var release = Milliseconds(PulseRules.ReleaseWindows(chosen, InputTiming.RatePermilleScale));
            var levels = new List<CustomRulesetLevel>(PulseRules.MaxLevel);
            for (int i = PulseRules.MinLevel; i <= PulseRules.MaxLevel; i++)
                levels.Add(new CustomRulesetLevel(PulseRules.LabelOf(i), 1.0));

            string chosenLabel = PulseRules.LabelOf(chosen);
            return new CustomRulesetDefinition
            {
                PulseLevel = chosen,
                Name = $"{(lanes ? "Pulse" : "RhythmTyper Pulse")} ({chosenLabel})",
                Shipped = new ShippedRulesetTexts(
                    lanes ? () => Texts.Rulesets.NamePulseLanes(chosenLabel) : () => Texts.Rulesets.NamePulseTyping(chosenLabel),
                    Texts.Rulesets.BadgePulse,
                    Texts.Rulesets.PulseDescription),
                Abbreviation = "Pulse",
                Description = "OpenRT's own timing levels, P1 (easiest) to P13 (strictest)",
                TargetMode = mode,
                DecimalPlaces = 2,
                Levels = levels,
                Judgements = BuildContinuousJudgements(press, badBreaksCombo: !lanes),
                Accuracy = new CustomAccuracyModel
                {
                    Kind = CustomAccuracyKind.ContinuousCurve,
                    PointsPerJudgement = Array.Empty<double>()
                },
                HitMechanics = new CustomHitMechanics
                {
                    NotePriority = CustomNotePriority.EarliestWithLock,
                    GhostTapJudgement = null
                },
                HoldMechanics = new CustomHoldMechanics
                {
                    Kind = CustomHoldKind.JudgeReleasesSeparately,
                    ReleaseGraceMs = 0.0,
                    ReleaseWindows = new TimingWindowBounds?[]
                    {
                        TimingWindowBounds.Symmetric(release.Marvelous),
                        TimingWindowBounds.Symmetric(release.Perfect),
                        TimingWindowBounds.Symmetric(release.Great),
                        TimingWindowBounds.Symmetric(release.Good),
                        TimingWindowBounds.Symmetric(release.Bad),
                        null
                    },
                    OverheldJudgement = 5,
                    DroppedJudgement = 5
                },
                MineMechanics = new CustomMineMechanics
                {
                    Enabled = lanes,
                    HitWindowMs = DefaultMineHitWindowMs,
                    PenaltyPoints = VsrgContinuousRuleset.MinePenaltyPoints,
                    BreaksCombo = true
                },
                // PulseRules.GradeOf decides a play's grade; SS also needs nothing below Perfect.
                Grades = new List<CustomGradeThreshold>
                {
                    new() { MinAccuracy = 0.0, Name = "D", ColorHex = DefaultColours.Miss },
                    new() { MinAccuracy = 70.0, Name = "C", ColorHex = DefaultColours.Bad },
                    new() { MinAccuracy = 80.0, Name = "B", ColorHex = DefaultColours.Good },
                    new() { MinAccuracy = 90.0, Name = "A", ColorHex = DefaultColours.Great },
                    new() { MinAccuracy = 95.0, Name = "S", ColorHex = DefaultColours.Perfect },
                    new() { MinAccuracy = 95.0, Name = "SS", ColorHex = DefaultColours.Marvelous }
                },
                Lamps = new List<CustomLampRule>()
            };
        }

        private static JudgeWindows Milliseconds(TickJudgeWindows w) => new(
            InputTiming.TicksToMilliseconds(w.Marvelous), InputTiming.TicksToMilliseconds(w.Perfect),
            InputTiming.TicksToMilliseconds(w.Great), InputTiming.TicksToMilliseconds(w.Good), InputTiming.TicksToMilliseconds(w.Bad));

        /// <summary>Standard continuous-curve Typing ruleset at judge level <c>J4..J9</c>.</summary>
        public static CustomRulesetDefinition TypingStandard(int judgeLevel = JudgeLevels.Standard)
        {
            int level = JudgeLevels.Clamp(judgeLevel);
            var w = JudgeLevels.WindowsOf(level);
            return new CustomRulesetDefinition
            {
                Name = level == JudgeLevels.Standard ? "RhythmTyper" : $"RhythmTyper ({JudgeLevels.LabelOf(level)})",
                Shipped = new ShippedRulesetTexts(
                    level == JudgeLevels.Standard
                        ? Texts.Rulesets.NameTypingStandard
                        : () => Texts.Rulesets.NameTypingJudged(JudgeLevels.LabelOf(level)),
                    Texts.Rulesets.BadgeTyping,
                    Texts.Rulesets.TypingDescription),
                Abbreviation = "RT",
                Description = "RhythmTyper standard scoring",
                TargetMode = GameMode.Typing,
                DecimalPlaces = 2,
                Levels = BuildJudgeLevelsRelativeTo(level),
                Judgements = BuildContinuousJudgements(w, badBreaksCombo: true),
                Accuracy = new CustomAccuracyModel
                {
                    Kind = CustomAccuracyKind.ContinuousCurve,
                    PointsPerJudgement = Array.Empty<double>(),
                    JudgeLevel = level
                },
                HitMechanics = new CustomHitMechanics
                {
                    NotePriority = CustomNotePriority.EarliestWithLock,
                    GhostTapJudgement = null
                },
                HoldMechanics = new CustomHoldMechanics
                {
                    Kind = CustomHoldKind.OnlyRequireHold,
                    ReleaseGraceMs = JudgeLevels.BadWindowMs,
                    OverheldJudgement = 5,
                    DroppedJudgement = 5
                },
                MineMechanics = new CustomMineMechanics
                {
                    Enabled = false,
                    HitWindowMs = DefaultMineHitWindowMs,
                    PenaltyPoints = 0.0,
                    BreaksCombo = true
                },
                Grades = BuildDefaultGrades(),
                Lamps = BuildDefaultLamps()
            };
        }

        /// <summary>Continuous-curve VSRG ruleset at judge level <c>J4..J9</c> with hold-keep and mines.</summary>
        public static CustomRulesetDefinition VsrgContinuous(int judgeLevel = JudgeLevels.Standard)
        {
            int level = JudgeLevels.Clamp(judgeLevel);
            var w = JudgeLevels.WindowsOf(level);
            return new CustomRulesetDefinition
            {
                Name = $"Etterna Judge ({JudgeLevels.LabelOf(level)})",
                Shipped = new ShippedRulesetTexts(
                    () => Texts.Rulesets.NameEtterna(JudgeLevels.LabelOf(level)),
                    Texts.Rulesets.BadgeEtterna,
                    Texts.Common.EtternaScoringSummary),
                Abbreviation = "ET",
                Description = "Etterna Judge scoring (J4–J9)",
                TargetMode = GameMode.Vsrg,
                DecimalPlaces = 2,
                Levels = BuildJudgeLevelsRelativeTo(level),
                Judgements = BuildContinuousJudgements(w, badBreaksCombo: false),
                Accuracy = new CustomAccuracyModel
                {
                    Kind = CustomAccuracyKind.ContinuousCurve,
                    PointsPerJudgement = Array.Empty<double>(),
                    JudgeLevel = level
                },
                HitMechanics = new CustomHitMechanics
                {
                    NotePriority = CustomNotePriority.EarliestWithLock,
                    GhostTapJudgement = null
                },
                HoldMechanics = new CustomHoldMechanics
                {
                    Kind = CustomHoldKind.OnlyRequireHold,
                    ReleaseGraceMs = JudgeLevels.BadWindowMs,
                    OverheldJudgement = 5,
                    DroppedJudgement = 5
                },
                MineMechanics = new CustomMineMechanics
                {
                    Enabled = true,
                    HitWindowMs = DefaultMineHitWindowMs,
                    PenaltyPoints = VsrgContinuousRuleset.MinePenaltyPoints,
                    BreaksCombo = true
                },
                Grades = BuildDefaultGrades(),
                Lamps = BuildDefaultLamps()
            };
        }

        /// <summary>
        /// Discrete-weight VSRG timed-OD ruleset (<c>OD 0..10</c>) with 1.5x hold release windows and mines.
        /// </summary>
        public static CustomRulesetDefinition VsrgTimedOd(double overallDifficulty = 9.0, double windowScale = 1.0)
        {
            double od = double.IsFinite(overallDifficulty)
                ? Math.Clamp(overallDifficulty, VsrgJudgeConfig.MinOverallDifficulty, VsrgJudgeConfig.MaxOverallDifficulty)
                : 5.0;
            double ws = double.IsFinite(windowScale) && windowScale > 0.0
                ? Math.Clamp(windowScale, VsrgJudgeConfig.MinWindowScale, VsrgJudgeConfig.MaxWindowScale)
                : windowScale <= 0.0 && double.IsFinite(windowScale)
                    ? VsrgJudgeConfig.MinWindowScale
                    : 1.0;

            var tap = ComputeOdWindows(od, ws, multiplier: 1.0);
            var rel = ComputeOdWindows(od, ws, multiplier: VsrgTimedOdRuleset.ReleaseWindowMultiplier);

            string odText = od.ToString("0.##", CultureInfo.InvariantCulture);
            string? scaleText = Math.Abs(ws - 1.0) > 1e-6 ? ws.ToString("0.##", CultureInfo.InvariantCulture) : null;

            return new CustomRulesetDefinition
            {
                Name = $"osu!mania OD {odText}{(scaleText == null ? "" : $" x{scaleText}")}",
                Shipped = new ShippedRulesetTexts(
                    scaleText == null
                        ? () => Texts.Rulesets.NameOsumania(odText)
                        : () => Texts.Rulesets.NameOsumaniaScaled(odText, scaleText),
                    Texts.Rulesets.BadgeOsumania,
                    Texts.Rulesets.OsumaniaDescription),
                Abbreviation = "OM",
                Description = "osu!mania OD scoring (0–10)",
                TargetMode = GameMode.Vsrg,
                DecimalPlaces = 2,
                Judgements = new List<CustomJudgementTier>
                {
                    new() { Name = "Marvelous", ColorHex = DefaultColours.Marvelous, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(tap.Marv) },
                    new() { Name = "Perfect", ColorHex = DefaultColours.Perfect, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(tap.Perf) },
                    new() { Name = "Great", ColorHex = DefaultColours.Great, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(tap.Great) },
                    new() { Name = "Good", ColorHex = DefaultColours.Good, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(tap.Good) },
                    new() { Name = "Bad", ColorHex = DefaultColours.Bad, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(tap.Bad) },
                    new() { Name = "Miss", ColorHex = DefaultColours.Miss, BreaksCombo = true, TimingWindow = TimingWindowBounds.Symmetric(tap.Miss) }
                },
                Accuracy = new CustomAccuracyModel
                {
                    Kind = CustomAccuracyKind.DiscretePoints,
                    PointsPerJudgement = new[]
                    {
                        (double)VsrgTimedOdRuleset.WeightMarvelous,
                        (double)VsrgTimedOdRuleset.WeightPerfect,
                        (double)VsrgTimedOdRuleset.WeightGreat,
                        (double)VsrgTimedOdRuleset.WeightGood,
                        (double)VsrgTimedOdRuleset.WeightBad,
                        (double)VsrgTimedOdRuleset.WeightMiss
                    },
                    JudgeLevel = JudgeLevels.Standard
                },
                HitMechanics = new CustomHitMechanics
                {
                    NotePriority = CustomNotePriority.EarliestWithLock,
                    GhostTapJudgement = null
                },
                HoldMechanics = new CustomHoldMechanics
                {
                    Kind = CustomHoldKind.JudgeReleasesSeparately,
                    ReleaseGraceMs = 0.0,
                    ReleaseWindows = new TimingWindowBounds?[]
                    {
                        TimingWindowBounds.Symmetric(rel.Marv),
                        TimingWindowBounds.Symmetric(rel.Perf),
                        TimingWindowBounds.Symmetric(rel.Great),
                        TimingWindowBounds.Symmetric(rel.Good),
                        TimingWindowBounds.Symmetric(rel.Bad),
                        TimingWindowBounds.Symmetric(rel.Miss)
                    },
                    OverheldJudgement = 5,
                    DroppedJudgement = 5
                },
                MineMechanics = new CustomMineMechanics
                {
                    Enabled = true,
                    HitWindowMs = DefaultMineHitWindowMs,
                    PenaltyPoints = -(double)VsrgTimedOdRuleset.WeightMarvelous,
                    BreaksCombo = true
                },
                Grades = BuildDefaultGrades(),
                Lamps = BuildDefaultLamps()
            };
        }

        /// <summary>Builds a chart-native timed-OD VSRG ruleset resolved dynamically for <paramref name="chartOd"/>.</summary>
        public static CustomRulesetDefinition ResolveForChartOd(double chartOd, double windowScale = 1.0) =>
            VsrgTimedOd(chartOd, windowScale);

        private static (double Marv, double Perf, double Great, double Good, double Bad, double Miss) ComputeOdWindows(
            double od,
            double ws,
            double multiplier)
        {
            const double max = TimingWindowBounds.MaxMs;
            double miss = Math.Min(max, (188.0 - 3.0 * od) * Math.Max(1.0, ws) * multiplier);
            double marv = Math.Min(Math.Max(1.0, 16.0 * ws) * multiplier, miss);
            double perf = Math.Clamp((64.0 - 3.0 * od) * ws * multiplier, marv, miss);
            double great = Math.Clamp((97.0 - 3.0 * od) * ws * multiplier, perf, miss);
            double good = Math.Clamp((127.0 - 3.0 * od) * ws * multiplier, great, miss);
            double bad = Math.Clamp((151.0 - 3.0 * od) * ws * multiplier, good, miss);
            return (marv, perf, great, good, bad, miss);
        }

        private static IReadOnlyList<CustomRulesetLevel> BuildJudgeLevelsRelativeTo(int baseLevel)
        {
            double baseScale = JudgeLevels.ScaleOf(baseLevel);
            var list = new List<CustomRulesetLevel>(JudgeLevels.Max - JudgeLevels.Min + 1);
            for (int j = JudgeLevels.Min; j <= JudgeLevels.Max; j++)
            {
                double rel = Math.Clamp(Math.Round(JudgeLevels.ScaleOf(j) / baseScale, 4),
                    CustomRulesetDefinition.MinLevelWindowScale,
                    CustomRulesetDefinition.MaxLevelWindowScale);
                list.Add(new CustomRulesetLevel(JudgeLevels.LabelOf(j), rel));
            }
            return list;
        }

        private static List<CustomJudgementTier> BuildContinuousJudgements(JudgeWindows w, bool badBreaksCombo) => new()
        {
            new() { Name = "Marvelous", ColorHex = DefaultColours.Marvelous, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(w.Marvelous) },
            new() { Name = "Perfect", ColorHex = DefaultColours.Perfect, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(w.Perfect) },
            new() { Name = "Great", ColorHex = DefaultColours.Great, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(w.Great) },
            new() { Name = "Good", ColorHex = DefaultColours.Good, BreaksCombo = false, TimingWindow = TimingWindowBounds.Symmetric(w.Good) },
            new() { Name = "Bad", ColorHex = DefaultColours.Bad, BreaksCombo = badBreaksCombo, TimingWindow = TimingWindowBounds.Symmetric(w.Bad) },
            new() { Name = "Miss", ColorHex = DefaultColours.Miss, BreaksCombo = true, TimingWindow = null }
        };

        private static List<CustomGradeThreshold> BuildDefaultGrades() => new()
        {
            new() { MinAccuracy = 0.0, Name = "D", ColorHex = DefaultColours.Miss },
            new() { MinAccuracy = 60.0, Name = "C", ColorHex = DefaultColours.Bad },
            new() { MinAccuracy = 70.0, Name = "B", ColorHex = DefaultColours.Good },
            new() { MinAccuracy = 80.0, Name = "A", ColorHex = DefaultColours.Great },
            new() { MinAccuracy = 93.0, Name = "AA", ColorHex = DefaultColours.Perfect },
            new() { MinAccuracy = 99.7, Name = "AAA", ColorHex = DefaultColours.Marvelous },
            new() { MinAccuracy = 99.955, Name = "AAAA", ColorHex = "#FFFFFF" }
        };

        private static List<CustomLampRule> BuildDefaultLamps() => new()
        {
            new() { Name = "SDCB", ColorHex = DefaultColours.Bad, Kind = LampRuleKind.ComboBreaksAtMost, Threshold = 9, JudgementIndex = 0 },
            new() { Name = "FC", ColorHex = DefaultColours.Good, Kind = LampRuleKind.ComboBreaksAtMost, Threshold = 0, JudgementIndex = 0 },
            new() { Name = "GFC", ColorHex = DefaultColours.Great, Kind = LampRuleKind.JudgementAtMost, Threshold = 0, JudgementIndex = 3 },
            new() { Name = "PFC", ColorHex = DefaultColours.Perfect, Kind = LampRuleKind.JudgementAtMost, Threshold = 0, JudgementIndex = 2 },
            new() { Name = "MFC", ColorHex = DefaultColours.Marvelous, Kind = LampRuleKind.JudgementAtMost, Threshold = 0, JudgementIndex = 1 }
        };
    }
}
