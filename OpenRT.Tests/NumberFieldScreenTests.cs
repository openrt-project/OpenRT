using System;
using System.IO;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Typed entry of numbers on the settings screen and the skin editor: how a field opens, what typing and the keys do to
    /// it, when it commits, and what reaches the settings. The screens are the real ones, fed keys and characters as the
    /// window feeds them.
    /// </summary>
    [TestFixture]
    public class NumberFieldScreenTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen settings = null!;
        private SkinEditorScreen editor = null!;
        private int closed;
        private int editorClosed;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-number-field-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            closed = 0;
            editorClosed = 0;
            var names = new[] { "default", "other" };
            settings = new SettingsScreen(new SettingsEnvironment(
                skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => closed++);
            editor = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => editorClosed++);
        }

        [TearDown]
        public void TearDown()
        {
            editor.Dispose();
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => settings.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        private void Type(string text)
        {
            foreach (char character in text) settings.HandleText(character);
        }

        // The window sends a key press for a character key, then the character it types.
        private void Strike(Key key, char character)
        {
            Press(key);
            settings.HandleText(character);
        }

        private void OpenApproachTime()
        {
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            // The section opens on Instant pause; Hold to pause and Hold to retry come before Approach time.
            Press(Key.Down, 3);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.NoteLeadTime()));
            Press(Key.Enter);
        }

        // ---------------------------------------------------------------- opening and typing

        [Test]
        public void EnterOnASliderRowOpensItsFieldWithTheValueSelected()
        {
            OpenApproachTime();

            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("1300"));
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
        }

        [Test]
        public void SpaceOpensTheFieldAndItsSpaceIsNoPartOfTheText()
        {
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 3);

            Press(Key.Space);
            settings.HandleText(' ');

            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("1300"));
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void TypedCharactersGoToTheFieldAndNotToTheSearch()
        {
            OpenApproachTime();

            Type("25");

            Assert.That(settings.NumberDraft, Is.EqualTo("25"));
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void ACharacterKeyDoesNotLeaveTheFieldBeforeItsCharacterArrives()
        {
            OpenApproachTime();

            Strike(Key.Number2, '2');
            Strike(Key.Number5, '5');

            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("25"));
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void TextTypedOutsideAFieldStillGoesToTheSearch()
        {
            settings.SelectSection(Texts.Settings.SectionDuringPlay());

            Type("fade");

            Assert.That(settings.Query, Is.EqualTo("fade"));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void HoldingAModifierDoesNotLeaveTheField()
        {
            OpenApproachTime();

            Assert.That(Press(Key.ShiftLeft), Is.True);
            Type("5");
            Assert.That(Press(Key.ControlLeft), Is.True);

            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("5"));
        }

        [Test]
        public void BackspaceDeletesTheLastCharacterAndEverythingWhenAllIsSelected()
        {
            OpenApproachTime();
            Press(Key.BackSpace);
            Assert.That(settings.NumberDraft, Is.Empty);

            Type("123");
            Press(Key.BackSpace);
            Assert.That(settings.NumberDraft, Is.EqualTo("12"));

            Press(Key.BackSpace, 2);
            Assert.That(settings.NumberDraft, Is.Empty);
            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.Query, Is.Empty);
        }

        [Test]
        public void LeftAndRightDoNotStepTheRowWhileTheFieldIsOpen()
        {
            OpenApproachTime();

            Press(Key.Right);
            Press(Key.Left);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
            Assert.That(settings.IsEditingNumber, Is.True);
        }

        // ---------------------------------------------------------------- committing and reverting

        [Test]
        public void EnterCommitsTheTypedValue()
        {
            OpenApproachTime();
            Type("2000");
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));

            Press(Key.Enter);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void EscRevertsTheFieldAndOnlyTheNextEscLeavesTheScreen()
        {
            OpenApproachTime();
            Type("2000");

            Press(Key.Escape);
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
            Assert.That(closed, Is.Zero);

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void EmptyTextCommitsSilentlyToTheLastValue()
        {
            OpenApproachTime();
            Press(Key.BackSpace);

            Press(Key.Enter);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.Null);
        }

        [Test]
        public void TextThatIsNoNumberKeepsTheValueAndSaysSo()
        {
            OpenApproachTime();
            Type("abc");

            Press(Key.Enter);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1300));
            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.EqualTo("Enter a number"));
        }

        [Test]
        public void AValueAboveOrBelowTheRangeIsLimitedAndNamesTheLimit()
        {
            OpenApproachTime();
            Type("99999");
            Press(Key.Enter);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(10000));
            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.EqualTo("Limited to 10000 ms"));

            Press(Key.Enter);
            Type("5");
            Press(Key.Enter);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(200));
            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.EqualTo("Limited to 200 ms"));
        }

        [Test]
        public void ARemarkStaysUntilTheFieldIsEditedAgain()
        {
            OpenApproachTime();
            Type("99999");
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Up);
            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.EqualTo("Limited to 10000 ms"));

            Press(Key.Enter);

            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.Null);
        }

        [Test]
        public void SteppingTheSliderAnotherWayClearsTheRemark()
        {
            OpenApproachTime();
            Type("99999");
            Press(Key.Enter);

            Press(Key.Left);

            Assert.That(settings.NumberNote(Texts.Settings.NoteLeadTime()), Is.Null);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(9990));
        }

        [Test]
        public void ThePercentVolumeIsTypedAsThePosition()
        {
            settings.SelectSection(Texts.Settings.SectionSound());
            Press(Key.Enter);
            Assert.That(settings.NumberDraft, Is.EqualTo("100"));

            Type("35%");
            Press(Key.Enter);

            Assert.That(audio.MasterVolume.Value, Is.EqualTo(35.0));
        }

        [Test]
        public void ASecondsFieldKeepsWholeMilliseconds()
        {
            settings.SelectSection(Texts.Settings.SectionTiming());
            Press(Key.Down, 3);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.StartWaitTime()));
            Press(Key.Enter);
            Assert.That(settings.NumberDraft, Is.EqualTo("1.5"));

            Type("2");
            Press(Key.Enter);
            Assert.That(skins.InitialDelayMs.Value, Is.EqualTo(2000));

            Press(Key.Enter);
            Type("1500ms");
            Press(Key.Enter);
            Assert.That(skins.InitialDelayMs.Value, Is.EqualTo(1500));

            Press(Key.Enter);
            Type("0,7");
            Press(Key.Enter);
            Assert.That(skins.InitialDelayMs.Value, Is.EqualTo(700));
        }

        // ---------------------------------------------------------------- steps

        [Test]
        public void UpAndDownStepTheValueAtOnceAndKeepTheFocusOnTheRow()
        {
            OpenApproachTime();

            Press(Key.Up);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1310));
            Assert.That(settings.NumberDraft, Is.EqualTo("1310"));

            Press(Key.Down, 2);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1290));
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.NoteLeadTime()));
            Assert.That(settings.IsEditingNumber, Is.True);
        }

        [Test]
        public void ShiftWithUpAndDownStepsByTenSteps()
        {
            OpenApproachTime();

            Press(Key.Up, ModifierKeys.Shift);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1400));

            Press(Key.Down, ModifierKeys.Shift);
            Press(Key.Down, ModifierKeys.Shift);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1200));
        }

        // ---------------------------------------------------------------- leaving the field

        [Test]
        public void TabMovesBetweenTheFieldsOfARowThenOnToTheNextControl()
        {
            settings.SelectSection(Texts.Settings.SectionTypingKeyboard());
            Press(Key.Down, 4);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.KeyboardPosition()));
            Press(Key.Enter);
            Assert.That(settings.NumberDraft, Is.EqualTo("0"));

            Type("5");
            Press(Key.Tab);
            Assert.That(skins.OffsetX.Value, Is.EqualTo(5f));
            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("0"));

            Type("7");
            Press(Key.Tab);
            Assert.That(skins.OffsetY.Value, Is.EqualTo(7f));
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(settings.FocusedControl, Is.EqualTo(SettingsFocus.Back));
        }

        [Test]
        public void ShiftTabGoesBackToTheFirstFieldOfTheRow()
        {
            settings.SelectSection(Texts.Settings.SectionTypingKeyboard());
            Press(Key.Down, 4);
            Assert.That(settings.EditNumber(Texts.Settings.KeyboardPosition(), 1), Is.True);
            Type("9");

            Press(Key.Tab, ModifierKeys.Shift);

            Assert.That(skins.OffsetY.Value, Is.EqualTo(9f));
            Assert.That(settings.IsEditingNumber, Is.True);
            Assert.That(settings.NumberDraft, Is.EqualTo("0"));
        }

        [Test]
        public void TabOnASingleFieldCommitsItAndMovesOn()
        {
            OpenApproachTime();
            Type("2000");

            Press(Key.Tab);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(settings.FocusedControl, Is.EqualTo(SettingsFocus.Back));
        }

        [Test]
        public void APressAnywhereElseCommitsTheField()
        {
            OpenApproachTime();
            Type("2000");

            settings.PointerDown(new Vector2(5f, 5f), 0.0);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void SwitchingSectionCommitsTheField()
        {
            OpenApproachTime();
            Type("2000");

            Press(Key.Tab, ModifierKeys.Control);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);
            Assert.That(settings.ShownSection, Is.EqualTo(Texts.Settings.SectionNoteColours()));
        }

        [Test]
        public void TypingASearchOrReopeningTheScreenCommitsTheField()
        {
            OpenApproachTime();
            Type("2000");

            settings.SetQuery("fade");
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2000));
            Assert.That(settings.IsEditingNumber, Is.False);

            settings.SetQuery("");
            settings.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 3);
            Press(Key.Enter);
            Type("3000");

            settings.Open();

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(3000));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void CommitNumberEditKeepsTheTypedValueForAScreenThatCloses()
        {
            OpenApproachTime();
            Type("2500");

            settings.CommitNumberEdit();

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(2500));
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void ADisabledRowOpensNoField()
        {
            settings.SelectSection(Texts.Settings.SectionDuringPlay());

            Assert.That(settings.EditNumber(Texts.Settings.RingVanishPoint()), Is.False);
            Assert.That(settings.IsEditingNumber, Is.False);
        }

        [Test]
        public void ARowWithoutANumberOpensNoField()
        {
            settings.SelectSection(Texts.Settings.SectionDuringPlay());

            Assert.That(settings.EditNumber(Texts.Settings.BackwardTimingRing()), Is.False);
        }

        // ---------------------------------------------------------------- the skin editor

        private bool EditorPress(Key key, ModifierKeys modifiers = ModifierKeys.None) => editor.HandleKey(key, modifiers);

        private void EditorType(string text)
        {
            foreach (char character in text) editor.HandleText(character);
        }

        private float BorderThickness() => skins.CurrentSkin.Value.Colors.KeyBorderThickness;

        private void OpenBorderThickness()
        {
            Assert.That(editor.Open(), Is.True);
            editor.SelectPage(Texts.Skins.KeysPage());
            // Key shape, Key size, Key spacing, Key color, Key opacity, Border color, then Border thickness.
            for (int i = 0; i < 6; i++) EditorPress(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.BorderThickness()));
            EditorPress(Key.Enter);
        }

        [Test]
        public void EnterOnANumberRowOfTheSkinEditorOpensItsField()
        {
            OpenBorderThickness();

            Assert.That(editor.IsEditingNumber, Is.True);
            Assert.That(editor.NumberDraft, Is.EqualTo("2"));
        }

        [Test]
        public void ATypedNumberReachesTheSkin()
        {
            OpenBorderThickness();

            EditorPress(Key.Number7);
            EditorType("7");
            EditorPress(Key.Enter);

            Assert.That(BorderThickness(), Is.EqualTo(7f));
            Assert.That(editor.IsEditingNumber, Is.False);
        }

        [Test]
        public void TheSkinEditorLimitsANumberToTheRowsRange()
        {
            OpenBorderThickness();

            EditorType("99");
            EditorPress(Key.Enter);

            Assert.That(BorderThickness(), Is.EqualTo(10f));
            Assert.That(editor.NumberNote(Texts.Skins.BorderThickness()), Is.EqualTo("Limited to 10"));
        }

        [Test]
        public void EscRevertsASkinEditorFieldAndOnlyTheNextEscLeavesTheEditor()
        {
            OpenBorderThickness();
            EditorType("9");

            EditorPress(Key.Escape);
            Assert.That(editor.IsEditingNumber, Is.False);
            Assert.That(BorderThickness(), Is.EqualTo(2f));
            Assert.That(editorClosed, Is.Zero);

            EditorPress(Key.Escape);
            Assert.That(editorClosed, Is.EqualTo(1));
        }

        [Test]
        public void UpAndDownStepASkinEditorFieldAndDoNotMoveTheRow()
        {
            OpenBorderThickness();

            EditorPress(Key.Up);
            EditorPress(Key.Up, ModifierKeys.Shift);

            Assert.That(BorderThickness(), Is.EqualTo(10f));
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.BorderThickness()));
            Assert.That(editor.IsEditingNumber, Is.True);
        }

        [Test]
        public void ChangingPageCommitsASkinEditorField()
        {
            OpenBorderThickness();
            EditorType("6");

            EditorPress(Key.Tab, ModifierKeys.Control);

            Assert.That(BorderThickness(), Is.EqualTo(6f));
            Assert.That(editor.IsEditingNumber, Is.False);
        }

        [Test]
        public void APressElsewhereCommitsASkinEditorField()
        {
            OpenBorderThickness();
            EditorType("4");

            editor.PointerDown(new Vector2(5f, 5f));

            Assert.That(BorderThickness(), Is.EqualTo(4f));
            Assert.That(editor.IsEditingNumber, Is.False);
        }

        [Test]
        public void TypedCharactersAreNotHexDigitsWhileANumberIsEdited()
        {
            OpenBorderThickness();

            EditorType("a");

            Assert.That(editor.IsEditingHex, Is.False);
            Assert.That(editor.NumberDraft, Is.EqualTo("a"));
        }

        [Test]
        public void ADisabledOpacityStillWordsItsFieldAsAPercentage()
        {
            Assert.That(editor.Open(), Is.True);
            editor.SelectPage(Texts.Skins.KeysPage());
            Assert.That(editor.EditNumber(Texts.Skins.PressedOpacity()), Is.True);
            EditorType("-5");
            EditorPress(Key.Enter);
            Assert.That(editor.NumberNote(Texts.Skins.PressedOpacity()), Is.EqualTo("Limited to 0%"));

            Assert.That(editor.EditNumber(Texts.Skins.PressedOpacity()), Is.True);

            Assert.That(editor.NumberDraft, Is.EqualTo("0"));
        }

        [Test]
        public void ARowWithoutANumberOpensNoSkinEditorField()
        {
            Assert.That(editor.Open(), Is.True);
            editor.SelectPage(Texts.Skins.KeysPage());

            Assert.That(editor.EditNumber(Texts.Skins.KeyColour()), Is.False);
            Assert.That(editor.EditNumber(Texts.Skins.BorderThickness()), Is.True);
        }
    }
}
