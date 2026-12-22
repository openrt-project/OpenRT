using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Mods;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ModSelectScreenTests
    {
        private ModManager manager = null!;
        private ModSelectScreen screen = null!;

        [SetUp]
        public void Setup()
        {
            manager = new ModManager();
            screen = new ModSelectScreen(manager);
            screen.Open();
        }

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => Assert.That(screen.HandleKey(key, modifiers), Is.True);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        [Test]
        public void TestEscapeCloses()
        {
            Press(Key.Escape);

            Assert.That(screen.IsOpen, Is.False);
        }

        [Test]
        public void TestToggleOpensAndCloses()
        {
            screen.Close();
            screen.Toggle();
            Assert.That(screen.IsOpen, Is.True);

            screen.Toggle();
            Assert.That(screen.IsOpen, Is.False);
        }

        [Test]
        public void TestEnterAndSpaceToggleTheFocusedMod()
        {
            Press(Key.Enter);
            Assert.That(manager.IsModActive("half-time"), Is.True);

            Press(Key.Space);
            Assert.That(manager.IsModActive("half-time"), Is.False);
        }

        [Test]
        public void TestArrowsMoveOverTheModsInOrder()
        {
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EqualTo(new[] { "daycore" }));

            Press(Key.Up);
            Press(Key.Enter);
            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EqualTo(new[] { "half-time" }));
        }

        [Test]
        public void TestIncompatibleModsStillExcludeEachOther()
        {
            Press(Key.Enter);
            Assert.That(manager.IsModActive("half-time"), Is.True);

            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(manager.IsModActive("daycore"), Is.True);
            Assert.That(manager.IsModActive("half-time"), Is.False);
        }

        [Test]
        public void TestTabWrapsFromTheCloseButtonToTheFirstMod()
        {
            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Enter);

            Assert.That(screen.IsOpen, Is.False);

            screen.Open();
            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Tab);
            Press(Key.Enter);
            Assert.That(manager.IsModActive("half-time"), Is.True);
        }

        [Test]
        public void TestDeselectAllButtonClearsTheMods()
        {
            manager.ToggleMod("autoplay");
            manager.ToggleMod("double-time");

            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Up);
            Press(Key.Enter);

            Assert.That(manager.GetActiveMods().Count, Is.EqualTo(0));
            Assert.That(screen.IsOpen, Is.True);
        }

        private int ModCount => System.Enum.GetValues<ModCategory>().SelectMany(manager.GetModsByCategory)
            .Count(m => m.Id != OdOverrideMod.Id || manager.OfficialMode);

        [Test]
        public void TabWalksTheModListThenDeselectAllThenCloseAndWraps()
        {
            Assert.That(screen.FocusedModId, Is.EqualTo("half-time"));

            Press(Key.Tab);
            Assert.That(screen.FocusOnDeselectAll, Is.True);
            Assert.That(screen.FocusedModId, Is.Null);

            Press(Key.Tab);
            Assert.That(screen.FocusOnClose, Is.True);

            Press(Key.Tab);
            Assert.That(screen.FocusedModId, Is.EqualTo("half-time"));
        }

        [Test]
        public void ShiftTabWalksTheSameOrderBackwards()
        {
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusOnClose, Is.True);

            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusOnDeselectAll, Is.True);

            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusedModId, Is.EqualTo("half-time"));
        }

        [Test]
        public void TabComesBackToTheModTheFocusLeft()
        {
            Press(Key.Down, 3);
            string mod = screen.FocusedModId!;

            Press(Key.Tab);
            Press(Key.Tab);
            Press(Key.Tab);

            Assert.That(screen.FocusedModId, Is.EqualTo(mod));
        }

        [Test]
        public void TheArrowKeysStillRunOnFromTheLastModToTheButtons()
        {
            Press(Key.Down, ModCount - 1);
            Assert.That(screen.FocusedModId, Is.Not.Null);

            Press(Key.Down);
            Assert.That(screen.FocusOnDeselectAll, Is.True);

            Press(Key.Down);
            Assert.That(screen.FocusOnClose, Is.True);

            Press(Key.Down);
            Assert.That(screen.FocusOnClose, Is.True, "no wrap with the arrow keys");
        }

        [Test]
        public void ControlTabIsUsedAndMovesNothing()
        {
            Assert.That(screen.HandleKey(Key.Tab, ModifierKeys.Control), Is.True);

            Assert.That(screen.FocusedModId, Is.EqualTo("half-time"));
        }

        private System.Numerics.Vector2? Hover() =>
            (System.Numerics.Vector2?)typeof(ModSelectScreen).GetField("hover", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(screen);

        [Test]
        public void OpeningAndClosingForgetTheHoverSoNoOldRowStaysWashed()
        {
            screen.PointerMoved(new System.Numerics.Vector2(10f, 10f));
            Assert.That(Hover(), Is.Not.Null);

            screen.Close();
            Assert.That(Hover(), Is.Null);

            screen.PointerMoved(new System.Numerics.Vector2(10f, 10f));
            screen.Open();
            Assert.That(Hover(), Is.Null);
        }

        [Test]
        public void ReopeningStartsOnTheFirstModAgain()
        {
            Press(Key.Down, 4);
            Press(Key.Tab);
            screen.Close();

            screen.Open();
            Press(Key.Tab);
            Press(Key.Tab);
            Press(Key.Tab);

            Assert.That(screen.FocusedModId, Is.EqualTo("half-time"));
        }

        [Test]
        public void TestEveryKeyIsUsedWhileOpen()
        {
            foreach (var key in new[] { Key.Left, Key.Right, Key.F5, Key.A, Key.BackSpace })
                Press(key);

            Assert.That(manager.GetActiveMods().Count, Is.EqualTo(0));
        }

        /// <summary>The ids the Down key walks over from the first mod to the last, in order.</summary>
        private System.Collections.Generic.List<string> WalkedMods()
        {
            screen.Open();
            var ids = new System.Collections.Generic.List<string>();
            while (screen.FocusedModId is { } id)
            {
                ids.Add(id);
                Press(Key.Down);
            }
            return ids;
        }

        private void FocusOdRow()
        {
            screen.Open();
            while (screen.FocusedModId != OdOverrideMod.Id) Press(Key.Down);
        }

        private void TurnOdOn(double? chartOd = 6.0)
        {
            manager.OfficialMode = true;
            manager.ChartOd = () => chartOd;
            screen.Open();
            FocusOdRow();
            Press(Key.Enter);
            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.True);
        }

        private void Type(string text)
        {
            foreach (char c in text) screen.HandleText(c);
        }

        [Test]
        public void TestTheOdOverrideRowIsAbsentInRhythmRatingMode()
        {
            Assert.That(WalkedMods(), Is.EqualTo(new[] { "half-time", "daycore", "double-time", "nightcore", "autoplay" }));
        }

        [Test]
        public void TestTheOdOverrideRowIsTheLastOneInOfficialMode()
        {
            manager.OfficialMode = true;

            Assert.That(WalkedMods(), Is.EqualTo(new[] { "half-time", "daycore", "double-time", "nightcore", "autoplay", "od-override" }));
        }

        [Test]
        public void TestEnterOnTheOdOverrideRowTurnsItOnAtTheSelectedChartsOd()
        {
            TurnOdOn(chartOd: 8.4);

            Assert.That(manager.OdOverride, Is.EqualTo(8.4));
        }

        [Test]
        public void TestRightOnTheOdOverrideRowStartsTheFieldWithItsValueSelected()
        {
            TurnOdOn(chartOd: 8.4);

            Press(Key.Right);

            Assert.That(screen.IsEditingNumber, Is.True);
            Assert.That(screen.NumberDraft, Is.EqualTo("8.4"));
        }

        [Test]
        public void TestRightDoesNotStartTheFieldOnAnotherRowOrWhileTheModIsOff()
        {
            manager.OfficialMode = true;
            screen.Open();
            Press(Key.Right);
            Assert.That(screen.IsEditingNumber, Is.False, "on the first mod");

            FocusOdRow();
            Press(Key.Right);
            Assert.That(screen.IsEditingNumber, Is.False, "the mod is off");
        }

        [Test]
        public void TestTypingReplacesTheSelectedValueAndEnterKeepsIt()
        {
            TurnOdOn();
            Press(Key.Right);

            Type("7.25");
            Assert.That(screen.NumberDraft, Is.EqualTo("7.25"));
            Assert.That(manager.OdValue, Is.EqualTo(6.0), "the setting changes on commit");

            Press(Key.Enter);

            Assert.That(screen.IsEditingNumber, Is.False);
            Assert.That(manager.OdOverride, Is.EqualTo(7.3), "rounded to a step of 0.1");
            Assert.That(screen.IsOpen, Is.True);
        }

        [Test]
        public void TestEnterInTheFieldDoesNotToggleTheMod()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("9");

            Press(Key.Enter);

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.True);
        }

        [Test]
        public void TestAValueOverElevenIsLimitedAndTheNoteSaysWhich()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("15");
            Press(Key.Enter);

            Assert.That(manager.OdOverride, Is.EqualTo(11.0));
            Assert.That(screen.NumberNote, Is.EqualTo("Limited to 11.0"));
        }

        [Test]
        public void TestANegativeValueIsLimitedToZero()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("-2");
            Press(Key.Enter);

            Assert.That(manager.OdOverride, Is.EqualTo(0.0));
            Assert.That(screen.NumberNote, Is.EqualTo("Limited to 0.0"));
        }

        [Test]
        public void TestEscapeRevertsTheFieldFirstAndTheScreenStaysOpen()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("9.9");

            Assert.That(screen.HandleEscape(), Is.True);

            Assert.That(screen.IsEditingNumber, Is.False);
            Assert.That(manager.OdOverride, Is.EqualTo(6.0));
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(screen.HandleEscape(), Is.False, "with no field open Esc is left to the stack, which closes the screen");
        }

        [Test]
        public void TestEscapeKeyWithNoFieldOpenStillClosesTheScreen()
        {
            TurnOdOn();

            Press(Key.Escape);

            Assert.That(screen.IsOpen, Is.False);
        }

        [Test]
        public void TestUpAndDownStepTheValueByATenthAndShiftByAWholePoint()
        {
            TurnOdOn(chartOd: 6.0);
            Press(Key.Right);

            Press(Key.Up);
            Assert.That(manager.OdOverride, Is.EqualTo(6.1));
            Assert.That(screen.NumberDraft, Is.EqualTo("6.1"));

            Press(Key.Down);
            Press(Key.Down);
            Assert.That(manager.OdOverride, Is.EqualTo(5.9));

            Press(Key.Up, ModifierKeys.Shift);
            Assert.That(manager.OdOverride, Is.EqualTo(6.9));
            Assert.That(screen.IsEditingNumber, Is.True);
        }

        [Test]
        public void TestSteppingStopsAtTheLimits()
        {
            TurnOdOn(chartOd: 10.9);
            Press(Key.Right);

            Press(Key.Up);
            Press(Key.Up);
            Press(Key.Up);

            Assert.That(manager.OdOverride, Is.EqualTo(11.0));
        }

        [Test]
        public void TestAFieldBeingTypedInKeepsTheArrowsFromMovingTheFocus()
        {
            TurnOdOn();
            Press(Key.Right);

            Press(Key.Up);

            Assert.That(screen.FocusedModId, Is.EqualTo(OdOverrideMod.Id));
        }

        [Test]
        public void TestTextOutsideAFieldGoesNowhere()
        {
            TurnOdOn();

            Type("9");

            Assert.That(screen.IsEditingNumber, Is.False);
            Assert.That(manager.OdOverride, Is.EqualTo(6.0));
        }

        [Test]
        public void TestClosingKeepsWhatWasTyped()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("2.5");

            screen.Close();

            Assert.That(manager.OdOverride, Is.EqualTo(2.5));
            Assert.That(screen.IsEditingNumber, Is.False);
        }

        [Test]
        public void TestTabKeepsTheTextAndLeavesTheField()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("3");

            Press(Key.Tab);

            Assert.That(manager.OdOverride, Is.EqualTo(3.0));
            Assert.That(screen.IsEditingNumber, Is.False);
            Assert.That(screen.FocusOnDeselectAll, Is.True);
        }

        [Test]
        public void TestTheRemarkIsForgottenWhenTheScreenOpensAgain()
        {
            TurnOdOn();
            Press(Key.Right);
            Type("99");
            Press(Key.Enter);
            Assert.That(screen.NumberNote, Is.Not.Null);

            screen.Close();
            screen.Open();

            Assert.That(screen.NumberNote, Is.Null);
        }

        [Test]
        public void TestSwitchingToRhythmRatingModeTakesTheRowAwayAndKeepsTheFocusOnItsButton()
        {
            manager.OfficialMode = true;
            screen.Open();
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusOnClose, Is.True);

            manager.OfficialMode = false;

            Assert.That(screen.FocusOnClose, Is.True);
        }

        [Test]
        public void TestTheHintStripAddsEditOdOnlyOnTheActiveOdRow()
        {
            var plain = new[] { ("Esc", "Close"), ("↑↓", "Select mod"), ("Enter", "Toggle") };

            Assert.That(ModSelectScreen.HintsFor(editingNumber: false, onActiveOdRow: false), Is.EqualTo(plain));
            Assert.That(ModSelectScreen.HintsFor(editingNumber: false, onActiveOdRow: true), Is.EqualTo(plain.Append(("→", "Edit OD"))));
        }

        [Test]
        public void TestTheHintStripShowsTheNumberFieldHintsWhileTheFieldIsTypedIn()
        {
            var numberHints = new[] { ("Enter", "Commit"), ("Esc", "Revert"), ("↑↓", "Step"), ("Shift", "Bigger step") };

            Assert.That(ModSelectScreen.HintsFor(editingNumber: true, onActiveOdRow: true), Is.EqualTo(numberHints));
            Assert.That(ModSelectScreen.HintsFor(editingNumber: true, onActiveOdRow: false), Is.EqualTo(numberHints));
        }

        // ---- the Judge row ----------------------------------------------------------------------------------------

        private OpenRT.Framework.Bindables.BindableInt judge = null!;
        private ModSelectScreen judgeScreen = null!;

        private void WithJudge()
        {
            judge = new OpenRT.Framework.Bindables.BindableInt(
                OpenRT.Gameplay.Scoring.JudgeLevels.Standard, OpenRT.Gameplay.Scoring.JudgeLevels.Min, OpenRT.Gameplay.Scoring.JudgeLevels.Max, 1);
            judgeScreen = new ModSelectScreen(manager, judge);
            judgeScreen.Open();
        }

        private System.Collections.Generic.List<string> Walked(ModSelectScreen s)
        {
            s.Open();
            var ids = new System.Collections.Generic.List<string>();
            while (s.FocusedModId is { } id)
            {
                ids.Add(id);
                Assert.That(s.HandleKey(Key.Down, ModifierKeys.None), Is.True);
            }
            return ids;
        }

        [Test]
        public void TestTheModMenuListsExactlyOneOfTheJudgeAndTheOdOverridePerMode()
        {
            WithJudge();
            var common = new[] { "half-time", "daycore", "double-time", "nightcore", "autoplay" };

            manager.OfficialMode = false;
            Assert.That(Walked(judgeScreen), Is.EqualTo(common.Append("judge")));

            manager.OfficialMode = true;
            Assert.That(Walked(judgeScreen), Is.EqualTo(common.Append("od-override")));

            manager.OfficialMode = false;
            Assert.That(Walked(judgeScreen), Is.EqualTo(common.Append("judge")));
        }

        [Test]
        public void TestWithoutAJudgeSettingThereIsNoJudgeRow()
        {
            manager.OfficialMode = false;

            Assert.That(WalkedMods(), Does.Not.Contain("judge"));
        }

        [Test]
        public void TestLeftAndRightStepTheJudgeAndStopAtTheEnds()
        {
            WithJudge();
            while (judgeScreen.FocusedModId != ModSelectScreen.JudgeId) Press(judgeScreen, Key.Down);

            Press(judgeScreen, Key.Left);
            Assert.That(judge.Value, Is.EqualTo(4), "J4 is the lowest");

            for (int i = 0; i < 7; i++) Press(judgeScreen, Key.Right);
            Assert.That(judge.Value, Is.EqualTo(9), "J9 is the highest");

            Press(judgeScreen, Key.Left);
            Assert.That(judge.Value, Is.EqualTo(8));
        }

        private void FocusJudge()
        {
            WithJudge();
            while (judgeScreen.FocusedModId != ModSelectScreen.JudgeId) Press(judgeScreen, Key.Down);
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void TestEnterAndSpaceOnTheJudgeRowOpenItsListOnTheCurrentLevel(Key key)
        {
            FocusJudge();
            judge.Value = 6;

            Press(judgeScreen, key);

            Assert.That(judgeScreen.HasOpenDropdown, Is.True);
            Assert.That(judgeScreen.DropdownHighlight, Is.EqualTo(2), "J6 is the third option");
            Assert.That(judge.Value, Is.EqualTo(6), "opening changes nothing");
            Assert.That(manager.GetActiveMods(), Is.Empty, "the Judge is a setting, not a mod");
        }

        [Test]
        public void TestUpAndDownMoveTheHighlightAndEnterPicksIt()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);

            Press(judgeScreen, Key.Up);
            Assert.That(judgeScreen.DropdownHighlight, Is.EqualTo(0), "no wrap above the first");
            for (int i = 0; i < 9; i++) Press(judgeScreen, Key.Down);
            Assert.That(judgeScreen.DropdownHighlight, Is.EqualTo(5), "no wrap below the last");
            Press(judgeScreen, Key.Up);
            Press(judgeScreen, Key.Up);
            Assert.That(judge.Value, Is.EqualTo(4), "the level changes only when picked");

            Press(judgeScreen, Key.Enter);

            Assert.That(judge.Value, Is.EqualTo(7));
            Assert.That(judgeScreen.HasOpenDropdown, Is.False);
            Assert.That(judgeScreen.IsOpen, Is.True);
        }

        [Test]
        public void TestSpacePicksTheHighlightToo()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);
            Press(judgeScreen, Key.Down);

            Press(judgeScreen, Key.Space);

            Assert.That(judge.Value, Is.EqualTo(5));
            Assert.That(judgeScreen.HasOpenDropdown, Is.False);
        }

        [Test]
        public void TestEscClosesTheListWithoutPickingAndTheScreenStaysOpen()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);
            Press(judgeScreen, Key.Down);

            Press(judgeScreen, Key.Escape);

            Assert.That(judgeScreen.HasOpenDropdown, Is.False);
            Assert.That(judge.Value, Is.EqualTo(4));
            Assert.That(judgeScreen.IsOpen, Is.True);
        }

        [Test]
        public void TestAnOpenListTakesEveryKeyAndLeftAndRightDoNotStepThen()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);

            foreach (var key in new[] { Key.Left, Key.Right, Key.Tab, Key.F5, Key.A })
                Press(judgeScreen, key);

            Assert.That(judge.Value, Is.EqualTo(4));
            Assert.That(judgeScreen.FocusedModId, Is.EqualTo(ModSelectScreen.JudgeId), "the focus did not move");
            Assert.That(judgeScreen.HasOpenDropdown, Is.True);
        }

        [Test]
        public void TestLeftAndRightStillStepWithoutOpeningTheList()
        {
            FocusJudge();

            Press(judgeScreen, Key.Right);

            Assert.That(judge.Value, Is.EqualTo(5));
            Assert.That(judgeScreen.HasOpenDropdown, Is.False);
        }

        [Test]
        public void TestClosingTheScreenClosesTheList()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);

            judgeScreen.Close();
            judgeScreen.Open();

            Assert.That(judgeScreen.HasOpenDropdown, Is.False);
        }

        [Test]
        public void TestTheListIsEmptyOfHitsBeforeAFrameIsDrawn()
        {
            FocusJudge();
            Press(judgeScreen, Key.Enter);

            Assert.That(judgeScreen.DropdownContains(new System.Numerics.Vector2(10f, 10f)), Is.False);
        }

        [Test]
        public void TestLeftAndRightDoNothingOnOtherRows()
        {
            WithJudge();

            Press(judgeScreen, Key.Right);
            Press(judgeScreen, Key.Left);

            Assert.That(judge.Value, Is.EqualTo(4));
            Assert.That(judgeScreen.IsEditingNumber, Is.False);
        }

        [Test]
        public void TestTheJudgeIsNeverAnActiveModOrAChip()
        {
            WithJudge();
            judge.Value = 7;

            Assert.That(manager.GetActiveMods(), Is.Empty);
            Assert.That(manager.GetAllMods().Select(m => m.Id), Does.Not.Contain("judge"));
        }

        [Test]
        public void TestTheHintStripAddsChangeJudgeOnlyOnTheJudgeRow()
        {
            var plain = new[] { ("Esc", "Close"), ("↑↓", "Select mod"), ("Enter", "Toggle") };

            Assert.That(ModSelectScreen.HintsFor(false, false, onJudgeRow: true), Is.EqualTo(plain.Append(("←→", "Change judge"))));
            Assert.That(ModSelectScreen.HintsFor(false, false, onJudgeRow: false), Is.EqualTo(plain));
        }

        [Test]
        public void TestTheHintStripShowsTheDropdownHintsWhileTheJudgeListIsOpen()
        {
            var dropdown = new[] { ("Esc", "Close"), ("↑↓", "Choose"), ("Enter", "Select") };

            Assert.That(ModSelectScreen.HintsFor(false, false, onJudgeRow: true, listOpen: true), Is.EqualTo(dropdown));
            Assert.That(ModSelectScreen.HintsFor(false, false, onJudgeRow: true, listOpen: false), Is.Not.EqualTo(dropdown));
        }

        private static void Press(ModSelectScreen s, Key key) => Assert.That(s.HandleKey(key, ModifierKeys.None), Is.True);

        [Test]
        public void TestCategoryNamesUseSentenceCase()
        {
            Assert.That(ModSelectScreen.CategoryName(ModCategory.DifficultyReduction), Is.EqualTo("Difficulty reduction"));
            Assert.That(ModSelectScreen.CategoryName(ModCategory.DifficultyIncrease), Is.EqualTo("Difficulty increase"));
            Assert.That(ModSelectScreen.CategoryName(ModCategory.Special), Is.EqualTo("Special"));
        }

        [Test]
        public void TestSwitchingActiveModeDynamicallyExposesAndHidesVsrgMods()
        {
            // Constructed while ActiveMode == Typing: VSRG mods must be hidden initially.
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.Mirror));
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.Random));
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.NoLongNotes));
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.NoMines));

            // Switching to VSRG must dynamically populate all VSRG mods without reconstructing ModSelectScreen.
            manager.ActiveMode = OpenRT.Beatmaps.GameMode.Vsrg;
            var vsrgWalked = WalkedMods();
            Assert.That(vsrgWalked, Does.Contain(VsrgModIds.Mirror));
            Assert.That(vsrgWalked, Does.Contain(VsrgModIds.Random));
            Assert.That(vsrgWalked, Does.Contain(VsrgModIds.NoLongNotes));
            Assert.That(vsrgWalked, Does.Contain(VsrgModIds.NoMines));

            // Focus Mirror and toggle it on, then focus Random and verify mutual exclusion.
            screen.Open();
            while (screen.FocusedModId != VsrgModIds.Mirror) Press(Key.Down);
            Press(Key.Enter);
            Assert.That(manager.IsModActive(VsrgModIds.Mirror), Is.True);

            while (screen.FocusedModId != VsrgModIds.Random) Press(Key.Down);
            Press(Key.Enter);
            Assert.That(manager.IsModActive(VsrgModIds.Random), Is.True);
            Assert.That(manager.IsModActive(VsrgModIds.Mirror), Is.False);

            // Switching back to Typing hides VSRG mods again.
            manager.ActiveMode = OpenRT.Beatmaps.GameMode.Typing;
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.Mirror));
            Assert.That(WalkedMods(), Does.Not.Contain(VsrgModIds.NoLongNotes));
        }
    }
}
