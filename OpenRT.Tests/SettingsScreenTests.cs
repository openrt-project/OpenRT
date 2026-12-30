using System;
using System.Collections.Generic;
using System.IO;
using OpenRT.Audio;
using OpenRT.Gameplay;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The settings screen's keyboard handling against the real setting bindables; nothing is drawn.</summary>
    [TestFixture]
    public class SettingsScreenTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen screen = null!;
        private int closed;
        private string uiSkin = "default";
        private int settingsImports;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-settings-screen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            closed = 0;
            settingsImports = 0;
            var names = new[] { "default", "other" };
            screen = new SettingsScreen(new SettingsEnvironment(
                skins, audio, () => names, () => uiSkin, name => uiSkin = name, () => true, () => settingsImports++, () => { }), () => closed++);
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => screen.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        [Test]
        public void TheRailHasTheMocksSectionsInOrder()
        {
            Assert.That(screen.SectionNames, Is.EqualTo(new[]
            {
                Texts.Settings.SectionMenuLook(), Texts.Settings.SectionSkin(), Texts.Settings.SectionTypingKeyboard(), Texts.Settings.SectionDuringPlay(), Texts.Settings.SectionNoteColours(), Texts.Settings.SectionSound(), Texts.Settings.SectionTiming(), Texts.Settings.SectionScreen(), Texts.Settings.SectionDifficultyNumbers(), Texts.Settings.SectionBringOver()
            }));
        }

        [Test]
        public void LeftAndRightMoveASliderByItsStep()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 3);

            Press(Key.Right);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1310));
            Press(Key.Left, 2);
            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(1290));
        }

        [Test]
        public void AVolumeSliderMovesTheLevelByOnePercent()
        {
            screen.SelectSection(Texts.Settings.SectionSound());

            Press(Key.Left);

            Assert.That(audio.MasterVolume.Value, Is.EqualTo(99.0));
        }

        [Test]
        public void EnterTogglesAndTheApproachStylesStayMutuallyExclusive()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());

            Press(Key.Down, 4);
            Press(Key.Enter);
            Assert.That(skins.ReverseApproachCircles.Value, Is.True);

            Press(Key.Down);
            Press(Key.Enter);
            Assert.That(skins.MixedApproach.Value, Is.True);

            Press(Key.Down);
            Press(Key.Enter);
            Assert.That(skins.CombinedApproach.Value, Is.True);
            Assert.That(skins.MixedApproach.Value, Is.False);
        }

        [Test]
        public void EnterOpensADropdownAndSelectsTheHighlightedOption()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 8);

            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.CubicIn));
            Assert.That(closed, Is.EqualTo(0));
        }

        [Test]
        public void EscapeClosesAnOpenDropdownFirstThenLeavesTheScreen()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 8);
            Press(Key.Enter);

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(0));
            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.Linear));

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void LeftAndRightStepADropdownWithoutOpeningIt()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 8);

            Press(Key.Right, 2);
            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.CubicOut));
            Press(Key.Left);
            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.CubicIn));
        }

        [Test]
        public void EscapeClearsTheSearchBeforeLeaving()
        {
            screen.SetQuery("fade");

            Press(Key.Escape);
            Assert.That(screen.Query, Is.EqualTo(""));
            Assert.That(closed, Is.EqualTo(0));

            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void TypingAndBackspaceEditTheSearch()
        {
            foreach (char c in "fadx") screen.HandleText(c);
            Assert.That(screen.Query, Is.EqualTo("fadx"));

            Press(Key.BackSpace);
            Assert.That(screen.Query, Is.EqualTo("fad"));

            Press(Key.BackSpace, ModifierKeys.Control);
            Assert.That(screen.Query, Is.EqualTo(""));
        }

        [Test]
        public void EnterOnASearchResultGoesToItsSettingAndClearsTheSearch()
        {
            screen.SetQuery(Texts.Settings.NoteVanishTime());

            Press(Key.Enter);
            Assert.That(screen.Query, Is.EqualTo(""));

            // The result's own row is focused in its section, so the arrow keys now adjust it.
            Press(Key.Right);
            Assert.That(skins.NoteFadeOutMs.Value, Is.EqualTo(160));
        }

        [Test]
        public void ADimmedRowIgnoresInputUntilItsSettingIsOn()
        {
            screen.SetQuery("Hidden fade");
            float before = skins.HiddenFadePoint.Value;

            Press(Key.Right);
            Assert.That(skins.HiddenFadePoint.Value, Is.EqualTo(before));

            skins.HiddenApproach.Value = true;
            Press(Key.Right);
            Assert.That(skins.HiddenFadePoint.Value, Is.EqualTo(before + 0.05f).Within(1e-4));
        }

        [Test]
        public void ShiftMovesTheSecondOffsetSlider()
        {
            screen.SelectSection(Texts.Settings.SectionTypingKeyboard());
            Press(Key.Down, 4);

            Press(Key.Right);
            Press(Key.Right, ModifierKeys.Shift);

            Assert.That(skins.OffsetX.Value, Is.EqualTo(1f));
            Assert.That(skins.OffsetY.Value, Is.EqualTo(1f));
        }

        [Test]
        public void ControlTabMovesToTheNextSectionAndWrapsAround()
        {
            screen.SelectSection(Texts.Settings.SectionBringOver());
            Press(Key.Tab, ModifierKeys.Control);
            // Back at Appearance, whose first row is the Menu theme dropdown: Right steps it to Dark.
            Press(Key.Right);
            Assert.That(skins.InterfaceMode.Value, Is.EqualTo(OpenRT.UI.Kit.ThemeMode.Dark));

            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            // Ctrl+Shift+Tab goes back to Import, whose first row runs the settings import.
            Press(Key.Enter);
            Assert.That(settingsImports, Is.EqualTo(1));
        }

        [Test]
        public void TheUiSkinRowReadsAndWritesTheGamesUiSkin()
        {
            screen.SelectSection(Texts.Settings.SectionMenuLook());
            Press(Key.Down);

            Press(Key.Right);

            Assert.That(uiSkin, Is.EqualTo("other"));
        }

        [Test]
        public void TheNewVersionRowSwitchesTheCheckOnAndOff()
        {
            screen.SelectSection(Texts.Settings.SectionMenuLook());
            for (int i = 0; i < 20 && screen.FocusedRow != Texts.Settings.NewVersionNotice(); i++) Press(Key.Down);
            Assert.That(screen.FocusedRow, Is.EqualTo(Texts.Settings.NewVersionNotice()));
            // What the switch shows before the player has chosen depends on the build: off between releases, on in one.
            Assert.That(skins.Updates.Check.Value, Is.EqualTo(OpenRT.Configuration.UpdateCheckChoice.Default));
            bool onByDefault = !OpenRT.Formats.GameVersion.Current.EndsWith(".dev", StringComparison.Ordinal);
            var (first, second) = onByDefault
                ? (OpenRT.Configuration.UpdateCheckChoice.Off, OpenRT.Configuration.UpdateCheckChoice.On)
                : (OpenRT.Configuration.UpdateCheckChoice.On, OpenRT.Configuration.UpdateCheckChoice.Off);

            Press(Key.Enter);
            Assert.That(skins.Updates.Check.Value, Is.EqualTo(first));

            Press(Key.Enter);
            Assert.That(skins.Updates.Check.Value, Is.EqualTo(second));
        }

        [Test]
        public void EnterOnTheImportButtonRunsTheSettingsImport()
        {
            screen.SelectSection(Texts.Settings.SectionBringOver());

            Press(Key.Enter);

            Assert.That(settingsImports, Is.EqualTo(1));
        }

        [Test]
        public void ShowMarvelousExplainsWhyItIsUnavailableWhenHidePerfectIsOn()
        {
            string Describe() => System.Linq.Enumerable.Single(screen.Settings, s => s.Label == Texts.Settings.TopJudgmentShown()).Description;

            Assert.That(Describe(), Is.EqualTo(Texts.Settings.TopJudgmentShownDescription()));

            skins.HidePerfectJudgments.Value = true;
            Assert.That(Describe(), Is.EqualTo(Texts.Settings.TopJudgmentShownUnavailable()));
        }

        [Test]
        public void JudgmentOffsetExplainsWhyItIsUnavailableWhenOnEachNoteIsSelected()
        {
            string Describe() => System.Linq.Enumerable.Single(screen.Settings, s => s.Label == Texts.Settings.JudgmentNudge()).Description;

            Assert.That(Describe(), Is.EqualTo(Texts.Settings.JudgmentNudgeDescription()));

            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            Assert.That(Describe(), Is.EqualTo(Texts.Settings.JudgmentNudgeUnavailable()));
        }
    }
}
