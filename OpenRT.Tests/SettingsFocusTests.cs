using System;
using System.IO;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Gameplay;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The settings screen's keyboard focus: Tab between its controls, arrows inside the lists, Ctrl+Tab for sections.</summary>
    [TestFixture]
    public class SettingsFocusTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen screen = null!;
        private int closed;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-settings-focus-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            closed = 0;
            var names = new[] { "default", "other" };
            screen = new SettingsScreen(new SettingsEnvironment(
                skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => closed++);
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => screen.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        private void Type(string text)
        {
            foreach (char character in text) screen.HandleText(character);
        }

        [Test]
        public void TheFocusStartsInTheRows()
        {
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
        }

        [Test]
        public void TabWalksTheControlsInOrderAndWraps()
        {
            var seen = new System.Collections.Generic.List<SettingsFocus>();
            for (int i = 0; i < 5; i++)
            {
                Press(Key.Tab);
                seen.Add(screen.FocusedControl);
            }

            Assert.That(seen, Is.EqualTo(new[]
            {
                SettingsFocus.Back, SettingsFocus.Search, SettingsFocus.Sections, SettingsFocus.Rows, SettingsFocus.Back
            }));
        }

        [Test]
        public void ShiftTabWalksTheControlsBackwardsAndWraps()
        {
            var seen = new System.Collections.Generic.List<SettingsFocus>();
            for (int i = 0; i < 5; i++)
            {
                Press(Key.Tab, ModifierKeys.Shift);
                seen.Add(screen.FocusedControl);
            }

            Assert.That(seen, Is.EqualTo(new[]
            {
                SettingsFocus.Sections, SettingsFocus.Search, SettingsFocus.Back, SettingsFocus.Rows, SettingsFocus.Sections
            }));
        }

        [Test]
        public void TabIsUsedByTheScreen()
        {
            Assert.That(Press(Key.Tab), Is.True);
            Assert.That(Press(Key.Tab, ModifierKeys.Control), Is.True);
        }

        [Test]
        public void TabKeepsTheShownSection()
        {
            Press(Key.Tab);
            Press(Key.Tab);

            Assert.That(screen.ShownSection, Is.EqualTo(Texts.Settings.SectionMenuLook()));
        }

        [Test]
        public void ArrowKeysMoveInsideTheRows()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            string first = screen.FocusedRow!;

            Press(Key.Down, 2);
            string third = screen.FocusedRow!;
            Press(Key.Up);

            Assert.That(third, Is.Not.EqualTo(first));
            Assert.That(screen.FocusedRow, Is.Not.EqualTo(third));
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
        }

        [Test]
        public void TheRowsKeepTheirFocusWhileAnotherControlHasIt()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 3);
            string row = screen.FocusedRow!;

            Press(Key.Tab);
            Press(Key.Tab);
            Press(Key.Tab);
            Press(Key.Tab);

            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
            Assert.That(screen.FocusedRow, Is.EqualTo(row));
        }

        [Test]
        public void AnArrowKeyFromAnotherControlGoesBackIntoTheRows()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            string first = screen.FocusedRow!;
            Press(Key.Tab);
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Back));

            Press(Key.Down);

            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
            Assert.That(screen.FocusedRow, Is.Not.EqualTo(first));
        }

        [Test]
        public void LeftAndRightAdjustOnlyWhileTheRowsHaveTheFocus()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            int before = skins.ApproachTimeMs.Value;
            Press(Key.Tab);

            Press(Key.Right);

            Assert.That(skins.ApproachTimeMs.Value, Is.EqualTo(before));
        }

        [Test]
        public void ArrowKeysInTheRailMoveItsFocusWithoutLeavingTheShownSection()
        {
            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Sections));
            Assert.That(screen.FocusedSection, Is.EqualTo(Texts.Settings.SectionMenuLook()));

            Press(Key.Down);
            Press(Key.Down);

            Assert.That(screen.FocusedSection, Is.EqualTo(Texts.Settings.SectionTypingKeyboard()));
            Assert.That(screen.ShownSection, Is.EqualTo(Texts.Settings.SectionMenuLook()));
        }

        [Test]
        public void TheRailDoesNotWrapWithTheArrowKeys()
        {
            Press(Key.Tab, ModifierKeys.Shift);

            Press(Key.Up);
            Assert.That(screen.FocusedSection, Is.EqualTo(Texts.Settings.SectionMenuLook()));

            Press(Key.Down, 40);
            Assert.That(screen.FocusedSection, Is.EqualTo(Texts.Settings.SectionBringOver()));
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void EnterAndSpaceOpenTheFocusedSectionOfTheRail(Key key)
        {
            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Down, 3);

            Press(key);

            Assert.That(screen.ShownSection, Is.EqualTo(Texts.Settings.SectionDuringPlay()));
        }

        [Test]
        public void ControlTabSwitchesTheSectionFromAnyControl()
        {
            Press(Key.Tab);
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Back));

            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(screen.ShownSection, Is.EqualTo(Texts.Settings.SectionSkin()));

            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(screen.ShownSection, Is.EqualTo(Texts.Settings.SectionBringOver()), "the rail wraps");
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Back), "the focus stays where it was");
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void EnterAndSpaceToggleTheFocusedRow(Key key)
        {
            screen.SelectSection(Texts.Settings.SectionDifficultyNumbers());

            Press(key);

            Assert.That(skins.ShowOfficialRatings.Value, Is.True);
        }

        [Test]
        public void ThePressingSpaceDoesNotTypeIntoTheSearch()
        {
            screen.SelectSection(Texts.Settings.SectionDifficultyNumbers());

            Assert.That(Press(Key.Space), Is.True);
            Type(" ");

            Assert.That(screen.Query, Is.EqualTo(""));
            Assert.That(skins.ShowOfficialRatings.Value, Is.True);
        }

        [Test]
        public void ASpaceAfterTheFirstCharactersIsSearchText()
        {
            Type("approach");

            Assert.That(Press(Key.Space), Is.False, "the key is left for the text");
            Type(" ");
            Type("time");

            Assert.That(screen.Query, Is.EqualTo("approach time"));
        }

        [Test]
        public void ASpaceDoesNotStartASearch()
        {
            Type(" ");

            Assert.That(screen.Query, Is.EqualTo(""));
        }

        [Test]
        public void SpaceWithTheSearchBoxFocusedIsTextNotAnActivation()
        {
            screen.SelectSection(Texts.Settings.SectionDifficultyNumbers());
            Press(Key.Tab);
            Press(Key.Tab);
            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Search));

            Assert.That(Press(Key.Space), Is.False);
            Assert.That(skins.ShowOfficialRatings.Value, Is.False);
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void EnterAndSpacePressTheFocusedBackButton(Key key)
        {
            Press(Key.Tab);

            Press(key);

            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void SpaceSelectsTheHighlightedOptionOfAnOpenDropdownAndTypesNothing()
        {
            screen.SelectSection(Texts.Settings.SectionDuringPlay());
            Press(Key.Down, 8);
            Press(Key.Enter);
            Press(Key.Down);

            Press(Key.Space);
            Type(" ");

            Assert.That(skins.ApproachEasing.Value, Is.EqualTo(ApproachEasing.CubicIn));
            Assert.That(screen.HasOpenDropdown, Is.False);
            Assert.That(screen.Query, Is.EqualTo(""));
        }

        [Test]
        public void ControlTabInASearchGoesToTheFirstResultOfTheNextSectionWithResults()
        {
            Type("a");
            string first = screen.FocusedRow!;

            Press(Key.Tab, ModifierKeys.Control);

            Assert.That(screen.Query, Is.EqualTo("a"), "the search stays");
            Assert.That(screen.FocusedRow, Is.Not.EqualTo(first));
        }

        [Test]
        public void OpeningTheScreenForgetsTheHoverAndClearHoverDoesToo()
        {
            var field = typeof(SettingsScreen).GetField("hover", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

            screen.PointerMoved(new System.Numerics.Vector2(10f, 10f), 0.0);
            Assert.That(field.GetValue(screen), Is.Not.Null);
            screen.Open();
            Assert.That(field.GetValue(screen), Is.Null);

            screen.PointerMoved(new System.Numerics.Vector2(10f, 10f), 0.0);
            screen.ClearHover();
            Assert.That(field.GetValue(screen), Is.Null);
        }

        [Test]
        public void OpeningTheScreenFreshReturnsTheFocusToTheRows()
        {
            Press(Key.Tab);

            screen.Open();

            Assert.That(screen.FocusedControl, Is.EqualTo(SettingsFocus.Rows));
        }
    }
}
