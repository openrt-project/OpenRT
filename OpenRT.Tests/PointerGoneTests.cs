using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;
using static OpenRT.UI.Kit.KitControls;

namespace OpenRT.Tests
{
    /// <summary>What the game lets go of when the pointer leaves the window or the window loses focus, on every screen.</summary>
    [TestFixture]
    public class PointerGoneTests
    {
        private static readonly Vector2 Somewhere = new(700f, 500f);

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

        // Brings a screen up and answers with the part of the game that holds its pointer.
        private object Show(string screen)
        {
            switch (screen)
            {
                case "settings panel":
                    rig.Press(Key.O, ModifierKeys.Control);
                    return rig.Panel;
                case "settings page":
                    rig.Call("OpenSettings");
                    return rig.Page;
                case "skin editor":
                    rig.Call("OpenSettings");
                    rig.Call("OpenSkinEditor");
                    return rig.SkinEditor;
                case "mods":
                    rig.Press(Key.F1);
                    return rig.Mods;
                case "music":
                    rig.Press(Key.M, ModifierKeys.Control);
                    return rig.Get<MusicScreen>("musicScreen");
                case "profile":
                    rig.Press(Key.P, ModifierKeys.Control);
                    return rig.Get<ProfileScreen>("profileScreen");
                case "rulesets":
                    rig.Call("OpenRulesetManager");
                    return rig.Manager;
                case "compare":
                    rig.Call("OpenRulesetManager");
                    rig.Manager.OpenCompareSelected();
                    return rig.Compare;
                case "ruleset editor":
                    EditARuleset();
                    return rig.Editor;
                case "results":
                    rig.Screen = ScreenState.Results;
                    return rig.Get<ResultsControls>("resultsControls");
                default:
                    rig.Screen = ScreenState.Gameplay;
                    rig.Set("paused", true);
                    return rig.Get<PauseMenu>("pauseMenu");
            }
        }

        private void EditARuleset()
        {
            rig.Call("OpenRulesetManager");
            var copy = rig.Rulesets.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Mine");
            Assert.That(rig.Editor.Open(copy.Id), Is.True);
        }

        [Test]
        public void NothingStaysLitAfterThePointerHasLeft(
            [Values("settings panel", "settings page", "skin editor", "mods", "music", "profile", "rulesets", "compare", "ruleset editor", "results", "pause menu")] string screen,
            [Values] bool focusLost)
        {
            var holder = Show(screen);
            rig.Move(Somewhere);
            Assert.That(ScreenRig.Peek(holder, "hover"), Is.Not.Null, "the pointer is on the screen");

            rig.Set(focusLost ? "focusLostPending" : "pointerLeftPending", 1);
            rig.Call("TakeLostInput", 5_000.0);

            Assert.That(ScreenRig.Peek(holder, "hover"), Is.Null);
        }

        // Opens the picker of a color row on the screen, by the row's swatch.
        private object OpenAPicker(string screen)
        {
            var holder = Show(screen);
            switch (screen)
            {
                case "settings panel":
                    rig.Panel.SelectSection("Appearance");
                    Assert.That(rig.Panel.OpenColourPicker("Background color"), Is.True);
                    break;
                case "settings page":
                    rig.Page.SelectSection("Appearance");
                    Assert.That(rig.Page.OpenColourPicker("Background color"), Is.True);
                    break;
                default:
                    rig.Press(Key.Tab, ModifierKeys.Control);
                    for (int i = 0; i < 10 && rig.Editor.FocusedControl != "Tier color"; i++) rig.Press(Key.Down);
                    rig.Press(Key.Enter);
                    break;
            }

            return holder;
        }

        private static ColourPickerSnapshot Picker(object holder) =>
            (ColourPickerSnapshot)ScreenRig.Peek(ScreenRig.Peek(holder, "colours")!, "shown")!;

        [Test]
        public void ThePickersHandleGoesOutWithThePointerAndAHeldDragGoesOn(
            [Values("settings panel", "settings page", "ruleset editor")] string screen)
        {
            var holder = OpenAPicker(screen);
            var open = Picker(holder);
            var handle = ColourPickerLayout.SquareHandle(open.Origin, open.Saturation, open.Brightness);
            rig.Move(handle);
            Assert.That(Picker(holder).SquareHandleHovered, Is.True);

            rig.Set("pointerLeftPending", 1);
            rig.Call("TakeLostInput", 5_000.0);

            Assert.That(Picker(holder).SquareHandleHovered, Is.False);

            // A drag held while the pointer is outside is still the player's: it follows where the pointer goes.
            rig.Down(handle);
            var held = Picker(holder);
            rig.Set("pointerLeftPending", 1);
            rig.Call("TakeLostInput", 5_100.0);
            rig.Move(ColourPickerLayout.SquareHandle(open.Origin, 0.5f, 0.5f));

            Assert.That(Picker(holder).Saturation, Is.Not.EqualTo(held.Saturation));
        }

        [Test]
        public void TheRulesetEditorLetsGoOfASliderWhenTheWindowLosesFocus()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            EditARuleset();
            RulesetEditorHits Hits() => ScreenRig.Drawn<RulesetEditorHits>(rig.Editor, "Hits");
            // The first page with a slider on it.
            for (int i = 0; i < RulesetEditorView.Spokes.Length; i++)
            {
                rig.Draw(canvas);
                if (Hits().Rows.Any(h => h.Part == HitPart.Slider)) break;
                rig.Press(Key.Tab, ModifierKeys.Control);
            }

            var track = Hits().Rows.First(h => h.Part == HitPart.Slider).Track;
            var middle = ScreenRig.Centre(track);
            var left = new Vector2(track.Left, middle.Y);
            var right = new Vector2(track.Right, middle.Y);
            string Definition() => rig.Editor.GetWorkingClone()!.ToJson();
            rig.Down(left);
            string atLeft = Definition();
            rig.Move(right);
            Assert.That(Definition(), Is.Not.EqualTo(atLeft), "the held slider follows the pointer");
            string held = Definition();

            rig.Set("focusLostPending", 1);
            rig.Call("TakeLostInput", 5_000.0);
            rig.Move(left);

            Assert.That(Definition(), Is.EqualTo(held));
        }
    }
}
