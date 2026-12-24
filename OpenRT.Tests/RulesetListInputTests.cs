using System.Linq;
using NUnit.Framework;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The list of the Rulesets screen in the game's own input path: its filter box, and where its choice is.</summary>
    [TestFixture]
    public class RulesetListInputTests
    {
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
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig = new ScreenRig();
            rig.Call("OpenRulesetManager");
            rig.Draw(canvas);
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private RulesetManagerHits Hits => ScreenRig.Drawn<RulesetManagerHits>(rig.Manager, "Hits");

        private (bool Compare, bool Editor, int Pinned) Commands => (rig.Compare.IsOpen, rig.Editor.IsOpen, rig.Rulesets.PinnedIds.Count);

        [Test]
        public void TheFilterBoxTakesTheLettersAfterAClick()
        {
            rig.Click(Hits.SearchBox);

            rig.Type("pec");

            Assert.That(rig.Manager.SearchQuery, Is.EqualTo("pec"));
            Assert.That(Commands, Is.EqualTo((false, false, 0)));
        }

        [Test]
        public void TheFilterBoxOpenedBySlashTakesTheLetters()
        {
            rig.Press(Key.Slash, ModifierKeys.None, '/');

            rig.Type("pe c");

            Assert.That(rig.Manager.SearchQuery, Is.EqualTo("pe c"));
            Assert.That(Commands, Is.EqualTo((false, false, 0)));
        }

        [TestCase(Key.Enter)]
        [TestCase(Key.Space)]
        [TestCase(null)]
        public void TheFilterBoxReachedByTabTakesTheLetters(Key? opener)
        {
            for (int i = 0; i < 20 && rig.Manager.FocusedControl != "@search"; i++) rig.Press(Key.Tab);
            Assert.That(rig.Manager.FocusedControl, Is.EqualTo("@search"));
            if (opener is { } key) rig.Press(key, ModifierKeys.None, key == Key.Space ? ' ' : null);

            rig.Type("c");

            Assert.That(rig.Manager.SearchQuery, Is.EqualTo("c"));
            Assert.That(Commands, Is.EqualTo((false, false, 0)));
        }

        [Test]
        public void ALetterThatIsNoShortcutStartsTheFilter()
        {
            rig.Type("j");

            Assert.That(rig.Manager.SearchQuery, Is.EqualTo("j"));
        }

        [Test]
        public void AShortcutOutsideTheBoxRunsItsCommandAndTypesNothing()
        {
            rig.Type("p");

            Assert.That((rig.Manager.SearchQuery, Commands), Is.EqualTo(("", (false, false, 1))));

            rig.Type("c");

            Assert.That((rig.Manager.SearchQuery, rig.Compare.IsOpen), Is.EqualTo(("", true)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheLettersAreShortcutsAgainOnceTheBoxIsLeft(bool byMouse)
        {
            rig.Click(Hits.SearchBox);
            rig.Draw(canvas!);

            if (byMouse) rig.Click(Hits.EntryRows[1]);
            else rig.Press(Key.Down);
            rig.Type("p");

            Assert.That((rig.Manager.SearchQuery, rig.Rulesets.PinnedIds.Count), Is.EqualTo(("", 1)));
        }

        // Whether the row of the chosen ruleset lies inside the list, as the last frame drew both.
        private bool ChoiceIsInView()
        {
            rig.Draw(canvas!);
            var visible = rig.Manager.VisibleEntries.Select(e => e.Id).ToList();
            var row = Hits.EntryRows[visible.IndexOf(rig.Manager.SelectedEntry!.Id)];
            return row.Top >= Hits.ListArea.Top - 0.5f && row.Bottom <= Hits.ListArea.Bottom + 0.5f;
        }

        [Test]
        public void TheArrowKeysKeepTheChoiceInView()
        {
            int count = rig.Manager.VisibleEntries.Count;
            Assert.That(Hits.EntryRows[^1].Bottom, Is.GreaterThan(Hits.ListArea.Bottom), "the list is longer than the screen");
            rig.Press(Key.Home);

            for (int i = 1; i < count; i++)
            {
                rig.Press(Key.Down);
                Assert.That(ChoiceIsInView(), Is.True, $"row {i} on the way down");
            }

            for (int i = count - 2; i >= 0; i--)
            {
                rig.Press(Key.Up);
                Assert.That(ChoiceIsInView(), Is.True, $"row {i} on the way up");
            }
        }

        [Test]
        public void HomeAndEndShowTheRowTheyChoose()
        {
            rig.Press(Key.End);
            Assert.That(ChoiceIsInView(), Is.True, "the last row");

            rig.Press(Key.Home);
            Assert.That(ChoiceIsInView(), Is.True, "the first row");
        }

        [Test]
        public void AnArrowKeyBringsBackAChoiceTheWheelLeftBehind()
        {
            rig.Press(Key.Home);
            rig.Wheel(-30f, ScreenRig.Centre(Hits.ListArea));
            Assert.That(ChoiceIsInView(), Is.False, "the wheel scrolls past the choice and leaves it there");

            rig.Press(Key.Down);

            Assert.That(ChoiceIsInView(), Is.True);
        }
    }
}
