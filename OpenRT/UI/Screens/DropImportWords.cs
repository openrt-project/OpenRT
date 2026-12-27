using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRT.Beatmaps;

namespace OpenRT.UI.Screens
{
    /// <summary>What the toasts say about the files dropped onto the window.</summary>
    public static class DropImportWords
    {
        /// <summary>A short summary for a notice, what was added first and what was refused last; empty when nothing was dropped.</summary>
        public static string Summary(IReadOnlyCollection<DroppedFile> results)
        {
            var parts = new List<string>();
            void Count(DropKind kind, DropOutcome outcome, Func<int, string> words)
            {
                int n = results.Count(r => r.Kind == kind && r.Outcome == outcome);
                if (n > 0) parts.Add(words(n));
            }
            Count(DropKind.Chart, DropOutcome.Added, Texts.Import.SummaryChartsAdded);
            Count(DropKind.Chart, DropOutcome.Replaced, Texts.Import.SummaryChartsUpdated);
            Count(DropKind.Chart, DropOutcome.AlreadyPresent, Texts.Import.SummaryChartsPresent);
            Count(DropKind.Skin, DropOutcome.Added, Texts.Import.SummarySkinsAdded);
            Count(DropKind.Skin, DropOutcome.Replaced, Texts.Import.SummarySkinsUpdated);
            Count(DropKind.Skin, DropOutcome.AlreadyPresent, Texts.Import.SummarySkinsPresent);
            Count(DropKind.Storyboard, DropOutcome.Added, Texts.Import.SummaryStoryboardsAdded);
            Count(DropKind.Storyboard, DropOutcome.Replaced, Texts.Import.SummaryStoryboardsUpdated);
            Count(DropKind.Storyboard, DropOutcome.AlreadyPresent, Texts.Import.SummaryStoryboardsPresent);
            Count(DropKind.Ruleset, DropOutcome.Added, Texts.Import.SummaryRulesetsAdded);
            Count(DropKind.Ruleset, DropOutcome.Replaced, Texts.Import.SummaryRulesetsUpdated);
            Count(DropKind.Ruleset, DropOutcome.AlreadyPresent, Texts.Import.SummaryRulesetsPresent);
            int refused = results.Count(r => r.Outcome is DropOutcome.Unreadable or DropOutcome.Failed or DropOutcome.Unsupported);
            if (refused > 0) parts.Add(Texts.Import.SummaryRefusedCount(refused));
            return string.Join(", ", parts);
        }

        /// <summary>The file's name and why it was not imported.</summary>
        public static string Refusal(DroppedFile file) =>
            Texts.Import.FailureLine(Path.GetFileName(file.Source), file.Error is { } reason ? Reason(reason) : "");

        /// <summary>Why a file was not imported, after the reader's error code where players see one.</summary>
        public static string Reason(DropReason reason)
        {
            string detail = reason.Detail ?? "";
            string words = reason.Fault switch
            {
                DropFault.Reported => detail,
                DropFault.TooLarge => Texts.Import.DroppedTooLarge(),
                DropFault.ChartUnreadable => Texts.Import.DroppedChartUnreadable(),
                DropFault.OrtsUnreadable => Texts.Import.DroppedOrtsUnreadable(detail),
                DropFault.SkinFileMisplaced => Texts.Import.DroppedSkinFileMisplaced(),
                DropFault.RtsUnreadable => Texts.Import.DroppedRtsUnreadable(detail),
                DropFault.StoryboardUnreadable => Texts.Import.DroppedStoryboardUnreadable(reason.Detail ?? Texts.Import.DroppedStoryboardUnexplained()),
                DropFault.OszUnreadable => Texts.Import.DroppedOszUnreadable(),
                DropFault.OszUnconvertible => Texts.Import.DroppedOszUnconvertible(),
                DropFault.OszEmpty => Texts.Import.DroppedOszEmpty(detail),
                DropFault.OszOtherModes => Texts.Import.DroppedOszOtherModes(detail),
                DropFault.OszAudioMissing => Texts.Import.DroppedOszAudioMissing(detail),
                DropFault.OszDamaged => Texts.Import.DroppedOszDamaged(detail),
                DropFault.OszUnwritten => Texts.Import.DroppedOszWriteFailed(detail),
                DropFault.RulesetMissing => Texts.Import.DroppedRulesetMissing(),
                DropFault.RulesetLink => Texts.Import.DroppedRulesetLink(),
                DropFault.RulesetPath => Texts.Import.DroppedRulesetPath(),
                DropFault.RulesetSize => Texts.Import.DroppedRulesetSize(),
                DropFault.RulesetUnreadable => Texts.Import.DroppedRulesetUnreadable(),
                DropFault.RulesetValues => Texts.Import.DroppedRulesetValues(),
                DropFault.RulesetUncopied => Texts.Import.DroppedRulesetUncopied(),
                DropFault.RulesetInvalid => Texts.Import.DroppedRulesetInvalid(),
                _ => throw new ArgumentOutOfRangeException(nameof(reason), reason.Fault, "ERR_DROP_FAULT_UNWORDED")
            };
            return reason.Code is null ? words : $"{reason.Code}: {words}";
        }
    }
}
