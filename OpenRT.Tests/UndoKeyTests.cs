using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The Ctrl+Z a message offers, pressed after the screen that showed the message has been closed, on each screen the
    /// player can be on by then.
    /// </summary>
    [TestFixture]
    public class UndoKeyTests
    {
        private const string Color = "Tier color";

        private static Stage3UiAuditTests.HeadlessCanvas? canvas;
        private ScreenRig rig = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp() => rig = new ScreenRig();

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private void Show(string screen)
        {
            switch (screen)
            {
                case "song select":
                    break;
                case "results":
                    rig.Screen = ScreenState.Results;
                    break;
                case "pause menu":
                    rig.Screen = ScreenState.Gameplay;
                    rig.Set("paused", true);
                    break;
                case "mods":
                    rig.Press(Key.F1);
                    break;
                case "music":
                    rig.Press(Key.M, ModifierKeys.Control);
                    break;
                case "profile":
                    rig.Press(Key.P, ModifierKeys.Control);
                    break;
                case "rulesets":
                    rig.Call("OpenRulesetManager");
                    break;
                case "compare":
                    rig.Call("OpenRulesetManager");
                    rig.Manager.OpenCompareSelected();
                    break;
                default:
                    EditANewCopy("Mine");
                    break;
            }
        }

        private void TypeAColor(string hex)
        {
            foreach (char c in hex) rig.Press(c == '#' ? Key.Number3 : Key.Number0 + (c - '0'), c == '#' ? ModifierKeys.Shift : ModifierKeys.None, c);
        }

        // Changes the background color in the settings panel and closes it: the message stays, offering the old color.
        private string ChangeTheBackgroundColorAndClose()
        {
            string before = rig.Skins.BackgroundColour.Value;
            rig.Press(Key.O, ModifierKeys.Control);
            rig.Panel.SelectSection("Appearance");
            Assert.That(rig.Panel.EditColour("Background color"), Is.True);
            for (int i = 0; i < 9; i++) rig.Press(Key.BackSpace);
            TypeAColor("#123456");
            rig.Press(Key.Enter);
            Assert.That((rig.Skins.BackgroundColour.Value, rig.Toasts.HasActionToast), Is.EqualTo(("#123456", true)));
            rig.Press(Key.Escape);
            Assert.That(rig.PanelOpen, Is.False);
            return before;
        }

        [TestCase("song select")]
        [TestCase("results")]
        [TestCase("pause menu")]
        [TestCase("mods")]
        [TestCase("music")]
        [TestCase("profile")]
        [TestCase("rulesets")]
        [TestCase("compare")]
        [TestCase("ruleset editor")]
        public void TheColorChangedInTheSettingsComesBackByControlZ(string screen)
        {
            string before = ChangeTheBackgroundColorAndClose();
            Show(screen);

            rig.Press(Key.Z, ModifierKeys.Control);
            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That((rig.Skins.BackgroundColour.Value, rig.Toasts.HasActionToast), Is.EqualTo((before, false)));
        }

        [Test]
        public void ClosingTheRulesetEditorLeavesTheMessageOfTheSettings()
        {
            string before = ChangeTheBackgroundColorAndClose();
            EditANewCopy("Mine");
            rig.Press(Key.Escape);
            Assert.That(rig.Editor.IsOpen, Is.False);

            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That(rig.Skins.BackgroundColour.Value, Is.EqualTo(before));
        }

        // ---------------------------------------------------------------- a color of a ruleset, whose undo ends with the editor's copy

        private string EditANewCopy(string name)
        {
            rig.Call("OpenRulesetManager");
            var copy = rig.Rulesets.Clone(RulesetLibrary.IdVsrgContinuousJ4, name);
            Assert.That(rig.Editor.Open(copy.Id), Is.True);
            return copy.Id;
        }

        private string TierColor() => rig.Editor.GetWorkingClone()!.Judgements[0].ColorHex;

        private string SavedTierColor(string id)
        {
            Assert.That(rig.Rulesets.TryGetById(id, out var entry), Is.True);
            return entry.Definition.Judgements[0].ColorHex;
        }

        // By the keys: the judgments page, its color row, the picker's hex field.
        private void ChangeTierColor(string hex)
        {
            if (rig.Editor.Spoke != RulesetEditorSpoke.Judgments) rig.Press(Key.Tab, ModifierKeys.Control);
            FocusRow(Color);
            rig.Press(Key.Enter);
            TypeAColor(hex);
            rig.Press(Key.Enter);
            Assert.That((TierColor(), rig.Toasts.HasActionToast, rig.Editor.HasColourPicker), Is.EqualTo((hex, true, false)));
        }

        [Test]
        public void TheRulesetEditorStillUndoesAColorItShows()
        {
            EditANewCopy("Mine");
            if (rig.Editor.Spoke != RulesetEditorSpoke.Judgments) rig.Press(Key.Tab, ModifierKeys.Control);
            string before = TierColor();
            ChangeTierColor("#123456");
            rig.Press(Key.S, ModifierKeys.Control);

            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That((TierColor(), rig.Toasts.HasActionToast), Is.EqualTo((before, false)));
        }

        [Test]
        public void ASavedColorStaysAfterTheEditorClosedAndNoUndoIsOffered()
        {
            string id = EditANewCopy("Mine");
            ChangeTierColor("#123456");
            rig.Press(Key.S, ModifierKeys.Control);

            rig.Press(Key.Escape);

            Assert.That((rig.Editor.IsOpen, rig.Toasts.HasActionToast), Is.EqualTo((false, false)));
            rig.Press(Key.Z, ModifierKeys.Control);
            Assert.That(SavedTierColor(id), Is.EqualTo("#123456"));
        }

        [Test]
        public void DiscardedEditsOfferNoUndo()
        {
            EditANewCopy("Mine");
            ChangeTierColor("#123456");

            rig.Press(Key.Escape);
            rig.Press(Key.Tab);
            rig.Press(Key.Enter);

            Assert.That((rig.Editor.IsOpen, rig.Toasts.HasActionToast), Is.EqualTo((false, false)));
        }

        [Test]
        public void AnotherRulesetKeepsItsColorUnderControlZ()
        {
            EditANewCopy("Mine");
            // The color the last message offers to put back is one the other ruleset does not have.
            ChangeTierColor("#111111");
            ChangeTierColor("#123456");
            rig.Press(Key.S, ModifierKeys.Control);
            rig.Press(Key.Escape);
            string other = EditANewCopy("Other");
            string color = TierColor();

            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That((TierColor(), rig.Editor.IsDirty, SavedTierColor(other)), Is.EqualTo((color, false, color)));
        }

        [Test]
        public void RevertBringsNoUnsavedColorBackUnderControlZ()
        {
            EditANewCopy("Mine");
            if (rig.Editor.Spoke != RulesetEditorSpoke.Judgments) rig.Press(Key.Tab, ModifierKeys.Control);
            string saved = TierColor();
            ChangeTierColor("#123456");
            ChangeTierColor("#654321");
            for (int i = 0; i < 20 && rig.Editor.FocusedControl != "@revert"; i++) rig.Press(Key.Tab);
            rig.Press(Key.Enter);
            Assert.That(TierColor(), Is.EqualTo(saved));

            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That((TierColor(), rig.Editor.IsDirty, rig.Toasts.HasActionToast), Is.EqualTo((saved, false, false)));
        }

        private void FocusRow(string row)
        {
            for (int i = 0; i < 20 && rig.Editor.FocusedControl != row; i++) rig.Press(Key.Down);
            Assert.That(rig.Editor.FocusedControl, Is.EqualTo(row));
        }

        // The controls of the frame as it is now, for the mouse.
        private RulesetEditorHits Drawn()
        {
            rig.Draw(canvas!);
            return ScreenRig.Drawn<RulesetEditorHits>(rig.Editor, "Hits");
        }

        private void ChangeColor(string row, string hex)
        {
            rig.Draw(canvas!);
            FocusRow(row);
            rig.Press(Key.Enter);
            TypeAColor(hex);
            rig.Press(Key.Enter);
            Assert.That((rig.Toasts.HasActionToast, rig.Editor.HasColourPicker), Is.EqualTo((true, false)));
        }

        private string Definition() => rig.Editor.GetWorkingClone()!.ToJson();

        // A color undo knows its entry by the position in the list, which these change.
        [TestCase("an earlier tier deleted")]
        [TestCase("the last grade deleted")]
        [TestCase("the last lamp deleted")]
        [TestCase("grades sorted")]
        public void ControlZChangesNothingAfterAnEntryWasRemovedOrMoved(string change)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            EditANewCopy("Mine");
            if (change == "an earlier tier deleted")
            {
                rig.Press(Key.Tab, ModifierKeys.Control);
                rig.Click(Drawn().TierChips[1]);
                ChangeColor(Color, "#123456");
                rig.Click(Drawn().TierChips[0]);
                rig.Click(Drawn().TierDelete);
            }
            else
            {
                for (int i = 0; i < 4; i++) rig.Press(Key.Tab, ModifierKeys.Control);
                Assert.That(rig.Editor.Spoke, Is.EqualTo(RulesetEditorSpoke.GradesAndLamps));
                switch (change)
                {
                    case "the last grade deleted":
                        rig.Click(Drawn().GradeChips[^1]);
                        ChangeColor("Grade color", "#123456");
                        rig.Click(Drawn().GradeDelete);
                        break;
                    case "the last lamp deleted":
                        rig.Click(Drawn().LampChips[^1]);
                        ChangeColor("Lamp color", "#123456");
                        rig.Click(Drawn().LampDelete);
                        break;
                    default:
                        // A new grade stands at the end, out of the order of its accuracy.
                        rig.Click(Drawn().GradeAdd);
                        ChangeColor("Grade color", "#123456");
                        rig.Click(Drawn().SortGradesLamps);
                        break;
                }
            }

            string changed = Definition();

            rig.Press(Key.Z, ModifierKeys.Control);

            Assert.That((Definition(), rig.Toasts.HasActionToast), Is.EqualTo((changed, false)));
        }

        [Test]
        public void TheSkinEditorOpenedAnewOffersNoUndoOfTheSessionBefore()
        {
            rig.Call("OpenSettings");
            rig.Call("OpenSkinEditor");
            rig.SkinEditor.SelectPage("Typing");
            Assert.That(rig.SkinEditor.OpenColourPicker("Typed character color", editHex: true), Is.True);
            TypeAColor("#123456");
            rig.Press(Key.Enter);
            rig.Press(Key.Escape);
            Assert.That((rig.Get<bool>("skinEditorOpen"), rig.Toasts.HasActionToast), Is.EqualTo((false, true)));

            rig.Call("OpenSkinEditor");

            Assert.That((rig.Get<bool>("skinEditorOpen"), rig.Toasts.HasActionToast), Is.EqualTo((true, false)));
        }

        [Test]
        public void ControlZWithNothingToUndoInTheSkinEditorLeavesTheMessage()
        {
            ChangeTheBackgroundColorAndClose();
            rig.Call("OpenSettings");
            rig.Call("OpenSkinEditor");
            Assert.That(rig.Get<bool>("skinEditorOpen"), Is.True);

            rig.Press(Key.Z, ModifierKeys.Control);
            rig.Press(Key.Y, ModifierKeys.Control);

            Assert.That((rig.Skins.BackgroundColour.Value, rig.Toasts.HasActionToast), Is.EqualTo(("#123456", true)));
        }
    }
}
