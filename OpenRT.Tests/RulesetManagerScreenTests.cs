using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Preview;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RulesetManagerScreenTests
    {
        private string root = "";
        private RulesetLibrary library = null!;
        private RulesetManagerScreen screen = null!;
        private GameMode activeMode;
        private string activeVsrgId = RulesetLibrary.IdVsrgContinuousJ4;
        private string activeTypingId = RulesetLibrary.IdTypingStandardJ4;
        private int typingLevel;
        private bool typingOfficial;
        private int closedCount;
        private readonly List<string> openedFolders = new();
        private readonly List<RulesetEntry> openedEditors = new();
        private readonly List<(RulesetEntry Left, RulesetEntry? Right)> openedCompares = new();
        private readonly List<(FilePickRequest Request, Action<string> Callback)> filePicks = new();

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-mgr-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            library = new RulesetLibrary(root);
            activeMode = GameMode.Vsrg;
            activeVsrgId = RulesetLibrary.IdVsrgContinuousJ4;
            activeTypingId = RulesetLibrary.IdTypingStandardJ4;
            typingLevel = 7;
            typingOfficial = false;
            closedCount = 0;
            openedFolders.Clear();
            openedEditors.Clear();
            openedCompares.Clear();
            filePicks.Clear();

            screen = new RulesetManagerScreen(
                new RulesetManagerEnvironment(
                    library,
                    () => activeMode,
                    mode => mode == GameMode.Vsrg ? activeVsrgId : activeTypingId,
                    (mode, id) => { if (mode == GameMode.Vsrg) activeVsrgId = id; else activeTypingId = id; },
                    () => true,
                    (req, cb) => filePicks.Add((req, cb)),
                    dir => openedFolders.Add(dir),
                    entry => openedEditors.Add(entry),
                    (l, r) => openedCompares.Add((l, r)),
                    TypingRhythmJudgeLevel: () => typingLevel,
                    SelectTypingRhythmJudgeLevel: level => typingLevel = level,
                    TypingIsOfficial: () => typingOfficial),
                () => closedCount++);
            screen.Open();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        [Test]
        public void ListsBuiltInsAndFiltersByModeIncludingModeAgnosticCustomRulesets()
        {
            var customAgnostic = CustomRulesetPresets.VsrgContinuous(4);
            customAgnostic.Name = "Universal Custom";
            customAgnostic.TargetMode = null;
            library.SaveCustom("universal-custom", customAgnostic);
            screen.Reload();

            screen.SetModeFilter(RulesetModeFilter.Vsrg);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == RulesetLibrary.IdTypingStandardJ4), Is.False);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == "universal-custom"), Is.True);

            screen.SetModeFilter(RulesetModeFilter.Typing);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == RulesetLibrary.IdTypingStandardJ4), Is.True);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == RulesetLibrary.IdVsrgContinuousJ4), Is.False);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == "universal-custom"), Is.True);
        }

        [TestCase("builtin:vsrg-timed-od0")]
        [TestCase("builtin:vsrg-timed-od7")]
        [TestCase("builtin:vsrg-timed-chart-od")]
        public void AnOsuManiaChoiceWithoutARowOpensOnOd8(string chosen)
        {
            activeVsrgId = chosen;
            screen.Close();
            screen.Open();

            Assert.That(screen.SelectedEntry!.Id, Is.EqualTo(RulesetLibrary.IdVsrgTimedOd8));
            Assert.That(activeVsrgId, Is.EqualTo(chosen), "opening changes nothing");
        }

        [Test]
        public void ActivatingAnOsuManiaRowTakesTheOdOnShow()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd8), Is.True);
            Assert.That(screen.SelectPreviewLevel("OD 6"), Is.True);
            Assert.That(screen.SelectActive(), Is.True);
            Assert.That(activeVsrgId, Is.EqualTo("builtin:vsrg-timed-od6"));
            Assert.That(screen.NoticeText, Is.EqualTo(Texts.Rulesets.RulesetActivated(Texts.Rulesets.NameOsumania("6"), Texts.Common.LaneMode())));

            // Another row shows its own OD again, so the last row's pick does not come with it.
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd9), Is.True);
            Assert.That(screen.SelectedPreviewLevel, Is.EqualTo("OD 9"));
            Assert.That(screen.SelectActive(), Is.True);
            Assert.That(activeVsrgId, Is.EqualTo(RulesetLibrary.IdVsrgTimedOd9));
        }

        [TestCase("builtin:vsrg-timed-od8", "OD 6", "builtin:vsrg-timed-od6")]
        [TestCase("builtin:vsrg-continuous-j4", "J7", "builtin:vsrg-continuous-j7")]
        public void TheActivateButtonFollowsTheLevelOnShow(string row, string previewed, string activated)
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];

            // The text drawn on the activate button.
            string Button()
            {
                var (_, texts) = canvas.DrawAndRecord("ruleset-manager", r => screen.Draw(r, theme, canvas.Images, chart));
                object frame = typeof(RulesetManagerScreen).GetField("drawn", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(screen)!;
                object hits = frame.GetType().GetProperty("Hits")!.GetValue(frame)!;
                var button = (RectangleF)hits.GetType().GetField("SelectButton")!.GetValue(hits)!;
                return string.Join(" ", texts.Where(t => button.Contains(new Vector2(t.Box.X + t.Box.Width / 2f, t.Box.Y + t.Box.Height / 2f))).Select(t => t.Text));
            }

            activeVsrgId = row;
            Assert.That(screen.SelectById(row), Is.True);
            Assert.That(Button(), Is.EqualTo(Texts.Rulesets.RulesetInUse()));

            Assert.That(screen.SelectPreviewLevel(previewed), Is.True);
            Assert.That(Button(), Is.EqualTo(Texts.Rulesets.UseRuleset()));

            Assert.That(screen.SelectActive(), Is.True);
            Assert.That(activeVsrgId, Is.EqualTo(activated));
            Assert.That(Button(), Is.EqualTo(Texts.Rulesets.RulesetInUse()));
        }

        [Test]
        public void AnEtternaRowStartsOnItsOwnLevel()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.SelectPreviewLevel("J7"), Is.True);

            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ5), Is.True);

            Assert.That(screen.SelectedPreviewLevel, Is.EqualTo("J5"));
            Assert.That(screen.SelectActive(), Is.True);
            Assert.That(activeVsrgId, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ5));
        }

        [Test]
        public void TheFocusLeavesTheActivateButtonOnARowThatHasNone()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd10), Is.True);
            var own = screen.CloneSelected("My Custom OD");
            Assert.That(own, Is.Not.Null);
            // The player's own rulesets are listed after the built-in ones.
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd10), Is.True);
            for (int i = 0; i < 12 && screen.FocusedControl != "@select"; i++) screen.HandleKey(Key.Tab, ModifierKeys.None);
            Assert.That(screen.FocusedControl, Is.EqualTo("@select"));

            screen.HandleKey(Key.Down, ModifierKeys.None);

            Assert.That(screen.SelectedEntry!.IsBuiltIn, Is.False);
            Assert.That(screen.FocusedControl, Is.EqualTo("@edit"));
        }

        private bool Press(Veldrid.Key key) => screen.HandleKey(key, ModifierKeys.None);

        [TestCase(RulesetModeFilter.Vsrg, RulesetLibrary.IdVsrgRhythmJudge, "Rhythm Judge (R7)")]
        [TestCase(RulesetModeFilter.Typing, RulesetLibrary.IdTypingRhythmJudge, "Rhythm Judge (R7, RhythmTyper)")]
        public void RhythmJudgeIsListedForBothModesWithTheWindowsOfEveryLevel(RulesetModeFilter filter, string id, string name)
        {
            screen.SetModeFilter(filter);
            Assert.That(screen.SelectById(id), Is.True);

            Assert.That(screen.SelectedEntry!.Definition.Name, Is.EqualTo(name));
            Assert.That(screen.AvailablePreviewLevels, Has.Count.EqualTo(13));
            Assert.That(screen.SelectPreviewLevel("R13"), Is.True);
            var inspected = screen.GetInspectedDefinition()!;
            Assert.That(inspected.RhythmJudgeLevel, Is.EqualTo(13));
            Assert.That(inspected.Judgements[0].TimingWindow!.Value.LateMs, Is.EqualTo(7.75).Within(1e-9));
            Assert.That(inspected.HoldMechanics.ReleaseWindows![0]!.Value.LateMs, Is.EqualTo(14.625).Within(1e-9));
        }

        [Test]
        public void LeftAndRightChooseARhythmJudgeLevelAndEnterMakesItActive()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgRhythmJudge), Is.True);
            Assert.That(screen.SelectedPreviewLevel, Is.EqualTo("R7"));

            Assert.That(Press(Veldrid.Key.Right), Is.True);
            Press(Veldrid.Key.Right);
            Assert.That(Press(Veldrid.Key.Enter), Is.True);

            Assert.That(activeVsrgId, Is.EqualTo("builtin:vsrg-rhythm-judge-r9"));
            Assert.That(screen.NoticeText, Is.EqualTo(Texts.Rulesets.RulesetActivated(Texts.Rulesets.NameRhythmJudgeLanes("R9"), Texts.Common.LaneMode())));

            // Opened again, the screen is on the row and the level in use.
            screen.Open();
            Assert.That((screen.SelectedEntry!.Id, screen.SelectedPreviewLevel), Is.EqualTo((RulesetLibrary.IdVsrgRhythmJudge, "R9")));
        }

        [Test]
        public void ATypingRhythmJudgeLevelIsSavedAsTheTypingModesLevel()
        {
            screen.SetModeFilter(RulesetModeFilter.Typing);
            Assert.That(screen.SelectById(RulesetLibrary.IdTypingRhythmJudge), Is.True);
            Press(Veldrid.Key.Left);
            Press(Veldrid.Key.Enter);

            Assert.That((activeTypingId, typingLevel), Is.EqualTo((RulesetLibrary.IdTypingRhythmJudge, 6)));
            Assert.That(screen.NoticeText, Is.EqualTo(Texts.Rulesets.RulesetActivated(Texts.Rulesets.NameRhythmJudgeTyping("R6"), Texts.Common.TypingMode())));
        }

        [Test]
        public void ATypingLevelChosenUnderOfficialRatingsIsNotCalledActive()
        {
            typingOfficial = true;
            screen.SetModeFilter(RulesetModeFilter.Typing);
            Assert.That(screen.SelectById(RulesetLibrary.IdTypingRhythmJudge), Is.True);
            Press(Veldrid.Key.Right);
            Press(Veldrid.Key.Right);
            Press(Veldrid.Key.Enter);

            Assert.That(typingLevel, Is.EqualTo(9), "the level is saved for when it is used");
            Assert.That(screen.NoticeText, Is.EqualTo(Texts.Common.RhythmJudgeRulesUnused()));
        }

        [Test]
        public void RhythmTypersJudgeLevelsCanNoLongerBeMadeActive()
        {
            screen.SetModeFilter(RulesetModeFilter.Typing);
            Assert.That(screen.SelectById(RulesetLibrary.IdTypingStandardJ4), Is.True);

            Assert.That(screen.SelectActive(), Is.False);
        }

        [Test]
        public void RhythmJudgeCannotBeEditedOrClonedAndTheScreenSaysSo()
        {
            int before = library.ListAll().Count;
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgRhythmJudge), Is.True);

            Press(Veldrid.Key.E);

            Assert.That(screen.NoticeText, Is.EqualTo(Texts.Rulesets.RhythmJudgeLocked()));
            Assert.That(screen.CloneSelected(), Is.Null);
            Assert.That(library.ListAll(), Has.Count.EqualTo(before));
            Assert.That(openedEditors, Is.Empty);
            Assert.That(() => library.Clone(RulesetLibrary.IdTypingRhythmJudge, "A copy"), Throws.InvalidOperationException);
            for (int i = 0; i < 12; i++)
            {
                Press(Veldrid.Key.Tab);
                Assert.That(screen.FocusedControl, Is.Not.EqualTo("@edit").And.Not.EqualTo("@clone"));
            }
        }

        [Test]
        public void RhythmJudgeIsComparedWithAnotherRuleset()
        {
            var compare = new RulesetCompareScreen(library, () => { });
            compare.Open(RulesetLibrary.IdVsrgRhythmJudge, RulesetLibrary.IdVsrgContinuousJ4);

            var snapshot = compare.BuildSnapshot();

            Assert.That(snapshot.LeftSegments, Has.Count.EqualTo(5));
            Assert.That(snapshot.LeftCurve[0].AccuracyPercent, Is.EqualTo(100.0));
            // A hit 120 ms off is still inside R7's Bad window and worth something; one past 124.5 ms is a miss.
            Assert.That(snapshot.LeftCurve.Where(p => p.Ms <= 110.0).All(p => p.AccuracyPercent > 0.0), Is.True);
            Assert.That(snapshot.LeftCurve.Where(p => p.Ms > 124.5).All(p => p.AccuracyPercent == 0.0), Is.True);
            Assert.That(snapshot.SummaryRows.Single(r => r.Label == Texts.Common.HitAccuracy()).LeftValue,
                Is.EqualTo(Texts.Rulesets.AccuracyCurveSummary("R7")));
        }

        [Test]
        public void SelectActiveUpdatesModeSpecificRuleset()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd9), Is.True);
            Assert.That(screen.SelectActive(), Is.True);
            Assert.That(activeVsrgId, Is.EqualTo(RulesetLibrary.IdVsrgTimedOd9));
            Assert.That(activeTypingId, Is.EqualTo(RulesetLibrary.IdTypingStandardJ4));
        }

        [Test]
        public void ARulesetOfThePlayersOwnCannotBeMadeActive()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.CloneSelected("My Custom J4"), Is.Not.Null);

            Assert.That(screen.SelectActive(), Is.False);
            screen.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(activeVsrgId, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ4));
        }

        [Test]
        public void BuiltInEditClonesFirstAndBuiltInDeleteIsProtected()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.RequestDeleteSelected(), Is.False);
            Assert.That(screen.HasDialog, Is.False);
            Assert.That(screen.NoticeText, Does.Not.Contain("ERR_"));

            var editable = screen.EditOrCloneSelected();
            Assert.That(editable, Is.Not.Null);
            Assert.That(editable!.IsBuiltIn, Is.False);
            Assert.That(openedEditors, Has.Count.EqualTo(1));
            Assert.That(openedEditors[0].Id, Is.EqualTo(editable.Id));
        }

        [Test]
        public void DeleteCustomRequiresConfirmation()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            var cloned = screen.CloneSelected("My Custom J4");
            Assert.That(cloned, Is.Not.Null);

            // Request delete opens confirmation dialog; cancel keeps the file.
            Assert.That(screen.RequestDeleteSelected(), Is.True);
            Assert.That(screen.HasDialog, Is.True);
            screen.CancelDialog();
            Assert.That(screen.HasDialog, Is.False);
            Assert.That(library.TryGetById(cloned.Id, out _), Is.True);

            // Confirming delete removes the file.
            Assert.That(screen.RequestDeleteSelected(), Is.True);
            Assert.That(screen.ConfirmDelete(), Is.True);
            Assert.That(library.TryGetById(cloned.Id, out _), Is.False);
        }

        [Test]
        public void OpenRulesetsFolderCreatesDirectoryAndNotifiesHost()
        {
            Assert.That(screen.OpenRulesetsFolder(), Is.True);
            Assert.That(Directory.Exists(library.RulesetsDirectory), Is.True);
            Assert.That(openedFolders, Is.EqualTo(new[] { library.RulesetsDirectory }));
        }

        [Test]
        public void ImportViaFilePickerHandlesValidAndInvalidFilesWithPlayerFacingCopy()
        {
            Assert.That(screen.RequestImport(), Is.True);
            // Cancelling the OS file picker never invokes the callback, so IsImporting must remain false while awaiting selection.
            Assert.That(screen.IsImporting, Is.False);
            Assert.That(filePicks, Has.Count.EqualTo(1));
            Assert.That(filePicks[0].Request.Patterns, Is.EqualTo(new[] { "*.ruleset" }));

            var goodDef = CustomRulesetPresets.VsrgContinuous(6);
            goodDef.Name = "Imported J6";
            string goodPath = Path.Combine(root, "imported-j6.ruleset");
            File.WriteAllText(goodPath, goodDef.ToJson());

            filePicks[0].Callback(goodPath);
            Assert.That(screen.IsImporting, Is.False);
            Assert.That(screen.NoticeIsError, Is.False);
            Assert.That(screen.SelectedEntry?.Definition.Name, Is.EqualTo("Imported J6"));

            // Invalid JSON produces plain player-facing error without any ERR_ code.
            string badPath = Path.Combine(root, "corrupt.ruleset");
            File.WriteAllText(badPath, "{ invalid json");
            Assert.That(screen.ImportFromPath(badPath), Is.False);
            Assert.That(screen.NoticeIsError, Is.True);
            Assert.That(screen.NoticeText, Is.Not.Null.And.Not.Empty);
            Assert.That(screen.NoticeText, Does.Not.Contain("ERR_"));
        }

        [Test]
        public void OpenCompareSelectedPassesSelectedAndDistinctCounterpart()
        {
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.OpenCompareSelected(), Is.True);
            Assert.That(openedCompares, Has.Count.EqualTo(1));
            Assert.That(openedCompares[0].Left.Id, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ4));
            Assert.That(openedCompares[0].Right, Is.Not.Null);
            Assert.That(openedCompares[0].Right!.Id, Is.Not.EqualTo(RulesetLibrary.IdVsrgContinuousJ4));
        }

        [Test]
        public void InputLayersRouteEscapeToDialogBeforeClosingManagerAndCycleFilters()
        {
            var compare = new RulesetCompareScreen(library, () => { });
            var editor = new RulesetEditorScreen(new RulesetEditorEnvironment(library), () => { });
            var stack = new InputStack(new NoOpRootLayer());
            RulesetInputLayers.PushAll(stack, (pt, _, _) => pt, screen, compare, editor);

            var cloned = screen.CloneSelected("Dialog Layer Test");
            Assert.That(cloned, Is.Not.Null);
            Assert.That(screen.RequestDeleteSelected(), Is.True);

            // Esc cancels delete dialog first; manager remains open.
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 10.0));
            Assert.That(screen.HasDialog, Is.False);
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(closedCount, Is.EqualTo(0));

            // Ctrl+Tab cycles filter tabs: All -> Pinned -> BuiltIn -> Custom -> Vsrg -> Typing.
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, down: true, ModifierKeys.Control, timestampMs: 20.0));
            Assert.That(screen.ModeFilter, Is.EqualTo(RulesetModeFilter.Pinned));
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, down: true, ModifierKeys.Control, timestampMs: 21.0));
            Assert.That(screen.ModeFilter, Is.EqualTo(RulesetModeFilter.BuiltIn));
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, down: true, ModifierKeys.Control, timestampMs: 22.0));
            Assert.That(screen.ModeFilter, Is.EqualTo(RulesetModeFilter.Custom));
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, down: true, ModifierKeys.Control, timestampMs: 23.0));
            Assert.That(screen.ModeFilter, Is.EqualTo(RulesetModeFilter.Vsrg));
            stack.KeyDown(new TimestampedKeyEvent(Key.Tab, down: true, ModifierKeys.Control, timestampMs: 24.0));
            Assert.That(screen.ModeFilter, Is.EqualTo(RulesetModeFilter.Typing));

            // Next Esc closes the manager.
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 30.0));
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(closedCount, Is.EqualTo(1));
        }

        [Test]
        public void AStarThatCannotBeSavedIsToldAndStaysAsItWas()
        {
            bool diskFull = true;
            library = new RulesetLibrary(root)
            {
                MovePinned = (from, to, overwrite) =>
                {
                    if (diskFull) throw new IOException("no space left");
                    File.Move(from, to, overwrite);
                }
            };
            screen = new RulesetManagerScreen(new RulesetManagerEnvironment(library, () => activeMode, _ => activeVsrgId, (_, _) => { },
                () => false, (_, _) => { }, _ => { }, _ => { }, (_, _) => { }), () => { });
            screen.Open();
            string id = screen.SelectedEntry!.Id;

            screen.HandleKey(Key.P, ModifierKeys.None);
            Assert.That((library.IsPinned(id), screen.NoticeText, screen.NoticeIsError), Is.EqualTo((false, Texts.Rulesets.StarFailed(), true)));
            UiCapture.EnsureVulkanLoader();
            using (var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate())
            {
                if (canvas != null)
                {
                    var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
                    var (_, texts) = canvas.DrawAndRecord("star", r => screen.Draw(r, theme, canvas.Images, UiCapture.BuildVsrgSampleCharts()[0]));
                    Assert.That(texts.Select(text => text.Text), Does.Contain(Texts.Rulesets.StarFailed()), "the notice has room");
                }
            }

            diskFull = false;
            screen.HandleKey(Key.P, ModifierKeys.None);
            Assert.That((library.IsPinned(id), screen.NoticeText, screen.NoticeIsError), Is.EqualTo((true, (string?)null, false)));
        }

        [Test]
        public void SupportsPinnedBuiltInCustomFiltersLiveSearchAndInspectorLevelPreview()
        {
            var custom = CustomRulesetPresets.VsrgContinuous(4);
            custom.Name = "Tournament Strict";
            custom.Abbreviation = "TS";
            custom.Levels = new[]
            {
                new CustomRulesetLevel("L1", 1.00),
                new CustomRulesetLevel("L2", 0.65)
            };
            var saved = library.SaveCustom("tournament-strict", custom);
            screen.Reload();

            // Built-in vs Custom filter tabs.
            screen.SetModeFilter(RulesetModeFilter.BuiltIn);
            Assert.That(screen.VisibleEntries.All(e => e.IsBuiltIn), Is.True);
            Assert.That(screen.VisibleEntries.Any(e => e.Id == saved.Id), Is.False);

            screen.SetModeFilter(RulesetModeFilter.Custom);
            Assert.That(screen.VisibleEntries.Select(e => e.Id), Is.EqualTo(new[] { saved.Id }));

            // Pinning toggles cleanly and populates the Pinned filter tab.
            Assert.That(screen.TogglePinById(saved.Id), Is.True);
            Assert.That(screen.TogglePinById(RulesetLibrary.IdVsrgTimedOd9), Is.True);
            screen.SetModeFilter(RulesetModeFilter.Pinned);
            Assert.That(screen.VisibleEntries.Select(e => e.Id), Is.EquivalentTo(new[] { saved.Id, RulesetLibrary.IdVsrgTimedOd9 }));

            // Live search matches by abbreviation and name; Esc clears search before closing.
            screen.SetModeFilter(RulesetModeFilter.All);
            screen.HandleText('T');
            screen.HandleText('S');
            Assert.That(screen.SearchQuery, Is.EqualTo("TS"));
            Assert.That(screen.VisibleEntries.Select(e => e.Id), Does.Contain(saved.Id));
            Assert.That(screen.VisibleEntries.Any(e => e.Id == RulesetLibrary.IdVsrgTimedOd9), Is.False);

            // Esc clears search while keeping manager open.
            Assert.That(screen.HandleKey(Key.Escape, ModifierKeys.None), Is.True);
            Assert.That(screen.SearchQuery, Is.Empty);
            Assert.That(screen.IsOpen, Is.True);

            // Inspector level preview chips resize shared UR bar bands for custom levels and osu!mania OD.
            Assert.That(screen.SelectById(saved.Id), Is.True);
            Assert.That(screen.SelectPreviewLevel("L1"), Is.True);
            var l1Bands = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(screen.SelectPreviewLevel("L2"), Is.True);
            var l2Bands = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(l2Bands[0].LateMs, Is.LessThan(l1Bands[0].LateMs));

            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgTimedOd9), Is.True);
            Assert.That(screen.SelectPreviewLevel("OD 0"), Is.True);
            var od0Bands = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(screen.SelectPreviewLevel("OD 10"), Is.True);
            var od10Bands = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(od10Bands[1].LateMs, Is.LessThan(od0Bands[1].LateMs));

            // Built-in Judge presets keep Bad fixed at ±180 ms across J4–J9 previews.
            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(screen.SelectPreviewLevel("J9"), Is.True);
            var j9FromJ4 = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(j9FromJ4[0].LateMs, Is.EqualTo(4.5).Within(1e-6));
            Assert.That(j9FromJ4[4].LateMs, Is.EqualTo(180.0).Within(1e-6));

            Assert.That(screen.SelectById(RulesetLibrary.IdVsrgContinuousJ6), Is.True);
            Assert.That(screen.SelectPreviewLevel("J4"), Is.True);
            var j4FromJ6 = TimingWindowBarRenderer.BuildBands(screen.GetInspectedDefinition());
            Assert.That(j4FromJ6[0].LateMs, Is.EqualTo(22.5).Within(1e-6));
            Assert.That(j4FromJ6[4].LateMs, Is.EqualTo(180.0).Within(1e-6));
        }

        private sealed class NoOpRootLayer : InputLayer
        {
        }
    }
}
