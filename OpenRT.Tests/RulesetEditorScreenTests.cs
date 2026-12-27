using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.UI;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RulesetEditorScreenTests
    {
        private string root = "";
        private RulesetLibrary library = null!;
        private RulesetEditorScreen editor = null!;
        private int closedCount;
        private readonly List<RulesetEntry> savedEntries = new();

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-edit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            library = new RulesetLibrary(root);
            closedCount = 0;
            savedEntries.Clear();
            editor = new RulesetEditorScreen(
                new RulesetEditorEnvironment(library, new Bindable<ColourPickerMode>(ColourPickerMode.Rgb), OnSaved: e => savedEntries.Add(e)),
                () => closedCount++);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        [Test]
        public void BuiltInRulesetsCannotBeOpenedDirectlyAndCloneOpensCleanly()
        {
            Assert.That(editor.Open(RulesetLibrary.IdVsrgContinuousJ4), Is.False);
            Assert.That(editor.IsOpen, Is.False);

            var cloned = editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Editable J4");
            Assert.That(cloned, Is.Not.Null);
            Assert.That(editor.IsOpen, Is.True);
            Assert.That(editor.IsDirty, Is.False);
            Assert.That(editor.IsValid, Is.True);
            Assert.That(editor.CanSave, Is.True);
        }

        [Test]
        public void HubEditsSaveAtomicallyAndRevertRestoresSavedState()
        {
            var cloned = editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Hub Test")!;
            editor.SetName("Custom Precision");
            editor.SetDescription("Tighter windows for practice");
            editor.SetTargetMode(GameMode.Typing);
            editor.SetDecimalPlaces(4);

            Assert.That(editor.IsDirty, Is.True);
            Assert.That(editor.TrySave(out var saved), Is.True);
            Assert.That(saved, Is.Not.Null);
            Assert.That(savedEntries, Has.Count.EqualTo(1));
            Assert.That(editor.IsDirty, Is.False);

            Assert.That(library.TryGetById(cloned.Id, out var reloaded), Is.True);
            Assert.That(reloaded.Definition.Name, Is.EqualTo("Custom Precision"));
            Assert.That(reloaded.Definition.Description, Is.EqualTo("Tighter windows for practice"));
            Assert.That(reloaded.Definition.TargetMode, Is.EqualTo(GameMode.Typing));
            Assert.That(reloaded.Definition.DecimalPlaces, Is.EqualTo(4));

            editor.SetName("Unsaved Temp");
            Assert.That(editor.IsDirty, Is.True);
            editor.Revert();
            Assert.That(editor.IsDirty, Is.False);
            Assert.That(editor.GetWorkingClone()!.Name, Is.EqualTo("Custom Precision"));
        }

        [Test]
        public void ReactiveValidationBlocksSaveAndExposesPlainPlayerMessagesWithoutErrCodes()
        {
            var cloned = editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Validation Test")!;

            editor.SetName("   ");
            Assert.That(editor.IsValid, Is.False);
            Assert.That(editor.CanSave, Is.False);
            Assert.That(editor.ValidationMessages, Is.Not.Empty);
            Assert.That(editor.ValidationMessages.All(m => !m.Contains("ERR_", StringComparison.OrdinalIgnoreCase)), Is.True);
            Assert.That(editor.TrySave(out var rejected), Is.False);
            Assert.That(rejected, Is.Null);

            // On disk remains untouched.
            Assert.That(library.TryGetById(cloned.Id, out var onDisk), Is.True);
            Assert.That(onDisk.Definition.Name, Is.EqualTo("Validation Test"));

            // Fixing the name immediately clears errors and re-enables save.
            editor.SetName("Valid Again");
            Assert.That(editor.IsValid, Is.True);
            Assert.That(editor.CanSave, Is.True);
            Assert.That(editor.ValidationMessages, Is.Empty);
            Assert.That(editor.TrySave(out _), Is.True);
        }

        [Test]
        public void JudgmentsSpokeDuplicateAndDeleteReindexReferencesAndRespectMinimumTiers()
        {
            editor.OpenCloneOf(RulesetLibrary.IdVsrgTimedOd9, "Tier Ops");
            editor.SelectSpoke(RulesetEditorSpoke.Judgments);

            // Set GhostTap to tier 3 (Good), then duplicate tier 1 (Perfect): GhostTap shifts to 4.
            editor.SetGhostTapJudgement(3);
            editor.SelectTier(1);
            Assert.That(editor.DuplicateSelectedTier(), Is.True);

            var afterDup = editor.GetWorkingClone()!;
            Assert.That(afterDup.Judgements, Has.Count.EqualTo(7));
            Assert.That(afterDup.Accuracy.PointsPerJudgement, Has.Length.EqualTo(7));
            Assert.That(afterDup.HoldMechanics.ReleaseWindows, Has.Length.EqualTo(7));
            Assert.That(afterDup.HitMechanics.GhostTapJudgement, Is.EqualTo(4));
            Assert.That(editor.IsValid, Is.True);

            // Delete the duplicated tier (index 2): GhostTap shifts back to 3.
            Assert.That(editor.DeleteSelectedTier(), Is.True);
            var afterDel = editor.GetWorkingClone()!;
            Assert.That(afterDel.Judgements, Has.Count.EqualTo(6));
            Assert.That(afterDel.HitMechanics.GhostTapJudgement, Is.EqualTo(3));

            // Deleting down to MinJudgementTiers (2) stops cleanly.
            editor.SelectTier(0);
            while (editor.GetWorkingClone()!.Judgements.Count > CustomRulesetDefinition.MinJudgementTiers)
                Assert.That(editor.DeleteSelectedTier(), Is.True);
            Assert.That(editor.DeleteSelectedTier(), Is.False);
            Assert.That(editor.GetWorkingClone()!.Judgements, Has.Count.EqualTo(CustomRulesetDefinition.MinJudgementTiers));
        }

        [Test]
        public void TimingWindowsEnforceAsymmetricMonotonicClampingInBothDirections()
        {
            editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Timing Clamp");
            editor.SelectSpoke(RulesetEditorSpoke.TimingWindows);

            // Widen inner tier 0 (Marvelous) late bound to +100 ms: outer tiers 1 (Perfect=45) and 2 (Great=90) must expand to >= +100 ms.
            editor.SetTapWindowLate(0, 100.0);
            var afterWiden = editor.GetWorkingClone()!;
            Assert.That(afterWiden.Judgements[0].TimingWindow!.Value.LateMs, Is.EqualTo(100.0));
            Assert.That(afterWiden.Judgements[1].TimingWindow!.Value.LateMs, Is.EqualTo(100.0));
            Assert.That(afterWiden.Judgements[2].TimingWindow!.Value.LateMs, Is.EqualTo(100.0));
            Assert.That(afterWiden.Judgements[3].TimingWindow!.Value.LateMs, Is.EqualTo(135.0));
            Assert.That(afterWiden.Judgements[0].TimingWindow!.Value.EarlyMs, Is.EqualTo(-22.5), "asymmetric edit leaves early bound untouched");
            Assert.That(editor.IsValid, Is.True);

            // Narrow outer tier 3 (Good) early bound to -30 ms: tighter tiers 1 (-45) and 2 (-90) must tighten to >= -30 ms.
            editor.SetTapWindowEarly(3, -30.0);
            var afterNarrow = editor.GetWorkingClone()!;
            Assert.That(afterNarrow.Judgements[3].TimingWindow!.Value.EarlyMs, Is.EqualTo(-30.0));
            Assert.That(afterNarrow.Judgements[2].TimingWindow!.Value.EarlyMs, Is.EqualTo(-30.0));
            Assert.That(afterNarrow.Judgements[1].TimingWindow!.Value.EarlyMs, Is.EqualTo(-30.0));
            Assert.That(afterNarrow.Judgements[0].TimingWindow!.Value.EarlyMs, Is.EqualTo(-22.5));
            Assert.That(editor.IsValid, Is.True);
        }

        [Test]
        public void NonFiniteInputsAreIgnoredWithoutCorruptingTimingOrNumericFields()
        {
            editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Non-Finite Guard");
            var before = editor.GetWorkingClone()!;

            editor.SetTapWindowEarly(0, double.NaN);
            editor.SetTapWindowLate(0, double.PositiveInfinity);
            editor.SetTapWindowSymmetric(1, double.NegativeInfinity);
            editor.SetHoldReleaseGraceMs(double.NaN);
            editor.SetMineHitWindowMs(double.PositiveInfinity);
            editor.SetGradeMinAccuracy(0, double.NaN);

            var after = editor.GetWorkingClone()!;
            Assert.That(after.Judgements[0].TimingWindow, Is.EqualTo(before.Judgements[0].TimingWindow));
            Assert.That(after.Judgements[1].TimingWindow, Is.EqualTo(before.Judgements[1].TimingWindow));
            Assert.That(after.HoldMechanics.ReleaseGraceMs, Is.EqualTo(before.HoldMechanics.ReleaseGraceMs));
            Assert.That(after.MineMechanics.HitWindowMs, Is.EqualTo(before.MineMechanics.HitWindowMs));
            Assert.That(after.Grades[0].MinAccuracy, Is.EqualTo(before.Grades[0].MinAccuracy));
            Assert.That(editor.IsValid, Is.True);
        }

        [Test]
        public void AccuracyAndMechanicsSpokeTransitionsKeepRulesetValidAndPersist()
        {
            var cloned = editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Mechanics Test")!;
            editor.SelectSpoke(RulesetEditorSpoke.AccuracyAndMechanics);

            // Switching Continuous -> Discrete initializes valid descending weights.
            editor.SetAccuracyKind(CustomAccuracyKind.DiscretePoints);
            Assert.That(editor.IsValid, Is.True);
            editor.SetDiscretePoints(0, 300.0);
            editor.SetDiscretePoints(1, 200.0);

            // Switching Hold -> JudgeReleasesSeparately initializes 1.5x monotonic release windows.
            editor.SetHoldKind(CustomHoldKind.JudgeReleasesSeparately);
            Assert.That(editor.IsValid, Is.True);
            editor.SetReleaseWindowLate(0, 120.0);
            Assert.That(editor.IsValid, Is.True);

            editor.SetNotePriority(CustomNotePriority.Nearest);
            editor.SetGhostTapJudgement(4);
            editor.SetMinesEnabled(true);
            editor.SetMineHitWindowMs(75.0);
            editor.SetMinePenaltyPoints(-150.0);
            editor.SetMineBreaksCombo(false);

            Assert.That(editor.TrySave(out _), Is.True);
            Assert.That(library.TryGetById(cloned.Id, out var saved), Is.True);
            Assert.That(saved.Definition.Accuracy.Kind, Is.EqualTo(CustomAccuracyKind.DiscretePoints));
            Assert.That(saved.Definition.Accuracy.PointsPerJudgement[0], Is.EqualTo(300.0));
            Assert.That(saved.Definition.HoldMechanics.Kind, Is.EqualTo(CustomHoldKind.JudgeReleasesSeparately));
            Assert.That(saved.Definition.HoldMechanics.ReleaseWindows![0]!.Value.LateMs, Is.EqualTo(120.0));
            Assert.That(saved.Definition.HitMechanics.NotePriority, Is.EqualTo(CustomNotePriority.Nearest));
            Assert.That(saved.Definition.HitMechanics.GhostTapJudgement, Is.EqualTo(4));
            Assert.That(saved.Definition.MineMechanics.HitWindowMs, Is.EqualTo(75.0));
            Assert.That(saved.Definition.MineMechanics.PenaltyPoints, Is.EqualTo(-150.0));
            Assert.That(saved.Definition.MineMechanics.BreaksCombo, Is.False);
        }

        [Test]
        public void GradesAndLampsSpokeEditsAndSortsThroughWithSortedGradesAndLamps()
        {
            editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Grades Test");
            editor.SelectSpoke(RulesetEditorSpoke.GradesAndLamps);

            editor.AddGrade();
            int newGradeIdx = editor.SelectedGradeIndex;
            editor.SetGradeName(newGradeIdx, "S+");
            editor.SetGradeMinAccuracy(newGradeIdx, 50.0);
            editor.SetGradeColor(newGradeIdx, "#ABCDEF");

            editor.AddLamp();
            int newLampIdx = editor.SelectedLampIndex;
            editor.SetLampName(newLampIdx, "XFC");
            editor.SetLampKind(newLampIdx, LampRuleKind.JudgementAtMost);
            editor.SetLampJudgementIndex(newLampIdx, 0);
            editor.SetLampThreshold(newLampIdx, 0);

            editor.SortGradesAndLamps();
            var def = editor.GetWorkingClone()!;

            // Grades must be sorted ascending by MinAccuracy.
            for (int i = 1; i < def.Grades.Count; i++)
                Assert.That(def.Grades[i].MinAccuracy, Is.GreaterThanOrEqualTo(def.Grades[i - 1].MinAccuracy));

            // Strictest lamp (0 Marvelous or worse) sorts to the end.
            Assert.That(def.Lamps[^1].Name, Is.EqualTo("XFC"));
            Assert.That(editor.IsValid, Is.True);
        }

        [Test]
        public void ColourPickerAndDiscardDialogRouteCorrectlyOnInputStack()
        {
            editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Input Test");
            var manager = new RulesetManagerScreen(
                new RulesetManagerEnvironment(library, () => GameMode.Vsrg, _ => RulesetLibrary.IdVsrgContinuousJ4, (_, _) => { }, () => false, (_, _) => { }),
                () => { });
            var compare = new RulesetCompareScreen(library, () => { });
            var stack = new InputStack(new NoOpRootLayer());
            RulesetInputLayers.PushAll(stack, (pt, _, _) => pt, manager, compare, editor);

            // Switch to Judgments spoke, move to Tier color row, open colour picker with Enter.
            editor.SelectSpoke(RulesetEditorSpoke.Judgments);
            string origColor = editor.GetWorkingClone()!.Judgements[0].ColorHex;
            stack.KeyDown(new TimestampedKeyEvent(Key.Down, down: true, ModifierKeys.None, timestampMs: 10.0));
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Rulesets.TierColour()));
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, down: true, ModifierKeys.None, timestampMs: 20.0));
            Assert.That(editor.HasColourPicker, Is.True);

            // Typing a new hex previews it live; first Esc reverts the typed hex draft, second Esc closes the picker without closing editor.
            foreach (char ch in "#FF00AA") stack.Text(ch);
            Assert.That(editor.GetWorkingClone()!.Judgements[0].ColorHex, Is.EqualTo("#FF00AA"));

            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 30.0));
            Assert.That(editor.HasColourPicker, Is.True);
            Assert.That(editor.GetWorkingClone()!.Judgements[0].ColorHex, Is.EqualTo(origColor));

            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 35.0));
            Assert.That(editor.HasColourPicker, Is.False);
            Assert.That(editor.IsOpen, Is.True);
            Assert.That(editor.GetWorkingClone()!.Judgements[0].ColorHex, Is.EqualTo(origColor));

            // Make a dirty change, press Esc -> discard dialog opens; Esc cancels dialog; Esc + Right + Enter discards and closes.
            editor.SetName("Dirty Name");
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 40.0));
            Assert.That(editor.HasDialog, Is.True);
            Assert.That(editor.IsOpen, Is.True);

            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 50.0));
            Assert.That(editor.HasDialog, Is.False);
            Assert.That(editor.IsOpen, Is.True);

            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 60.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Right, down: true, ModifierKeys.None, timestampMs: 70.0));
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, down: true, ModifierKeys.None, timestampMs: 80.0));
            Assert.That(editor.IsOpen, Is.False);
            Assert.That(closedCount, Is.EqualTo(1));
        }

        [Test]
        public void OverviewAbbreviationAndStrictnessLevelsValidateResizePreviewAndPersist()
        {
            var cloned = editor.OpenCloneOf(RulesetLibrary.IdVsrgTimedOd9, "Tournament Custom")!;
            Assert.That(editor.SelectedLevelIndex, Is.EqualTo(-1));

            // Invalid abbreviation (> 6 chars) blocks save with plain player copy (zero ERR_ codes).
            editor.SetAbbreviation("TOOLONG");
            Assert.That(editor.IsValid, Is.False);
            Assert.That(editor.CanSave, Is.False);
            Assert.That(editor.ValidationMessages.All(m => !m.Contains("ERR_", StringComparison.OrdinalIgnoreCase)), Is.True);

            // Valid abbreviation clears error.
            editor.SetAbbreviation("ts");
            Assert.That(editor.IsValid, Is.True);
            Assert.That(editor.GetWorkingClone()!.EffectiveAbbreviation(), Is.EqualTo("TS"));

            // Adding strictness levels updates preview definition and shared UR bands dynamically.
            Assert.That(editor.AddLevel("L1", 1.00), Is.True);
            Assert.That(editor.AddLevel("L2", 0.60), Is.True);
            Assert.That(editor.PreviewLevelLabel, Is.EqualTo("L2"));

            var l2Bands = TimingWindowBarRenderer.BuildBands(editor.GetPreviewDefinition());
            editor.SelectPreviewLevel(0);
            Assert.That(editor.PreviewLevelLabel, Is.EqualTo("L1"));
            var l1Bands = TimingWindowBarRenderer.BuildBands(editor.GetPreviewDefinition());
            Assert.That(l2Bands[0].LateMs, Is.LessThan(l1Bands[0].LateMs));

            // Editing level label & scale updates preview and persists cleanly on save.
            editor.SelectPreviewLevel(1);
            editor.SetLevelLabel(1, "Strict");
            editor.SetLevelWindowScale(1, 0.50);
            Assert.That(editor.TrySave(out var saved), Is.True);
            Assert.That(saved, Is.Not.Null);

            Assert.That(library.TryGetById(cloned.Id, out var reloaded), Is.True);
            Assert.That(reloaded.Definition.EffectiveAbbreviation(), Is.EqualTo("TS"));
            Assert.That(reloaded.Definition.Levels, Has.Count.EqualTo(2));
            Assert.That(reloaded.Definition.Levels![1], Is.EqualTo(new CustomRulesetLevel("Strict", 0.50)));

            // Removing a level shrinks the list cleanly.
            Assert.That(editor.RemoveSelectedLevel(), Is.True);
            Assert.That(editor.GetWorkingClone()!.Levels, Has.Count.EqualTo(1));
        }

        [Test]
        public void TheProblemsOfARulesetAreWordedOnceAndAgainInNewWords()
        {
            Assert.That(editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Wording Test"), Is.Not.Null);
            editor.SetName("   ");
            var worded = editor.ValidationMessages;
            Assert.That(worded, Has.Member(Texts.Rulesets.NameMissing()));
            Assert.That(editor.ValidationMessages, Is.SameAs(worded), "every frame asks, so nothing is worded again");

            using var folder = new TextFolder();
            folder.Write("en", "rulesets", "rulesets-name-missing = No name\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            Assert.That(editor.ValidationMessages, Has.Member("No name"));
        }

        [Test]
        public void ALevelThatWasShownOnceAllocatesNothing()
        {
            var shipped = CustomRulesetPresets.VsrgTimedOd(8);
            string[] levels = { "OD 8", "OD 10", "R7", "J4" };
            int length = 0;
            void Frame()
            {
                foreach (string level in levels) length += ShippedNames.LevelOf(shipped, level).Length;
            }
            Frame();

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) Frame();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
            Assert.That(length, Is.Positive);
        }

        private sealed class NoOpRootLayer : InputLayer
        {
        }
    }
}
