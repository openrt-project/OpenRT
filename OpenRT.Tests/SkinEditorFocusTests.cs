using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The skin editor's keyboard focus: Tab between its controls, arrows inside the rows and the rail, Ctrl+Tab for pages.</summary>
    [TestFixture]
    public class SkinEditorFocusTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private SkinEditorScreen screen = null!;
        private int closed;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skin-editor-focus-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            closed = 0;
            screen = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => closed++);
            Assert.That(screen.Open(), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            screen.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => screen.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        private List<string?> TabAround(int presses, ModifierKeys modifiers = ModifierKeys.None)
        {
            var seen = new List<string?>();
            for (int i = 0; i < presses; i++)
            {
                Press(Key.Tab, modifiers);
                seen.Add(screen.FocusedControl);
            }
            return seen;
        }

        [Test]
        public void TabWalksTheButtonsThenBackThenTheRailThenTheRowsAndWraps()
        {
            string row = screen.FocusedControl!;

            var seen = TabAround(7);

            Assert.That(seen, Is.EqualTo(new[] { "@reset", "@restore", "@import", "@export", "@back", "@tabs", row }));
        }

        [Test]
        public void ShiftTabWalksTheSameOrderBackwards()
        {
            string row = screen.FocusedControl!;

            var seen = TabAround(3, ModifierKeys.Shift);

            Assert.That(seen, Is.EqualTo(new[] { "@tabs", "@back", "@export" }));
            seen = TabAround(4, ModifierKeys.Shift);
            Assert.That(seen[^1], Is.EqualTo(row));
        }

        [Test]
        public void TabComesBackToTheRowTheFocusLeft()
        {
            Press(Key.Down, 3);
            string row = screen.FocusedControl!;

            TabAround(7);

            Assert.That(screen.FocusedControl, Is.EqualTo(row));
        }

        [Test]
        public void TabKeepsTheShownPage()
        {
            TabAround(3);

            Assert.That(screen.ShownPage, Is.EqualTo(Texts.Skins.KeysPage()));
        }

        [Test]
        public void TheKeyColoursPageHasTheScopeAndTheKeyboardAsStopsBeforeItsRows()
        {
            screen.SelectPage(Texts.Skins.KeyColoursPage());

            var order = TabAround(12);

            Assert.That(order, Does.Contain("@select"));
            Assert.That(order, Does.Contain("@keyboard"));
            Assert.That(order[0], Is.EqualTo("@keyboard"), "the page starts on the scope choice, so the keyboard comes next");
        }

        [Test]
        public void ArrowKeysInTheRailMoveItsFocusAndEnterOpensThatPage()
        {
            while (screen.FocusedControl != "@tabs") Press(Key.Tab);

            Press(Key.Down);
            Press(Key.Down);
            Assert.That(screen.FocusedPage, Is.EqualTo(Texts.Skins.NotesEffectsPage()));
            Assert.That(screen.ShownPage, Is.EqualTo(Texts.Skins.KeysPage()));

            Press(Key.Enter);

            Assert.That(screen.ShownPage, Is.EqualTo(Texts.Skins.NotesEffectsPage()));
        }

        [Test]
        public void TheRailDoesNotWrapWithTheArrowKeys()
        {
            while (screen.FocusedControl != "@tabs") Press(Key.Tab);

            Press(Key.Up, 3);
            Assert.That(screen.FocusedPage, Is.EqualTo(Texts.Skins.KeysPage()));

            Press(Key.Down, 30);
            Assert.That(screen.FocusedPage, Is.EqualTo(Texts.Skins.HitsoundsPage()));
        }

        [Test]
        public void ControlTabSwitchesThePage()
        {
            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(screen.ShownPage, Is.EqualTo(Texts.Skins.LabelsPage()));

            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(screen.ShownPage, Is.EqualTo(Texts.Skins.HitsoundsPage()));
        }

        [Test]
        public void SpaceActivatesLikeEnter()
        {
            Press(Key.Tab, ModifierKeys.Control);

            Press(Key.Space);

            Assert.That(skins.CurrentSkin.Value.Colors.KeyLabelEnabled, Is.False);
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        public void EnterAndSpacePressTheFocusedBackButton(Key key)
        {
            while (screen.FocusedControl != "@back") Press(Key.Tab);

            Press(key);

            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void ArrowKeysDoNothingOnTheBackButton()
        {
            while (screen.FocusedControl != "@back") Press(Key.Tab);

            Press(Key.Down);
            Press(Key.Up);
            Press(Key.Right);

            Assert.That(screen.FocusedControl, Is.EqualTo("@back"));
        }

        [Test]
        public void TheArrowKeysStillRunOnFromTheLastRowToTheButtons()
        {
            Press(Key.Down, 60);

            Assert.That(screen.FocusedControl, Is.EqualTo("@export"));
        }

        [Test]
        public void ChangingThePageReturnsTheFocusToTheFirstControlOfThePage()
        {
            while (screen.FocusedControl != "@tabs") Press(Key.Tab);

            Press(Key.Down);
            Press(Key.Space);

            Assert.That(screen.FocusedControl, Does.Not.StartWith("@"));
        }
    }
}
