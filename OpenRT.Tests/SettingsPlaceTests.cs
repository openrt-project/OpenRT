using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Where the player was in the settings, the section, the chosen row and the scroll position, after closing them and on the
    /// way between the panel and the page.
    /// </summary>
    [TestFixture]
    public class SettingsPlaceTests
    {
        private static readonly Vector2 OverTheRows = new(600f, 600f);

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
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private (string Section, string? Row, float Scroll) OnPanel() =>
            (rig.Panel.OpenSection, rig.Panel.FocusedRow, (float)ScreenRig.Peek(rig.Panel, "scroll")!);

        private (string Section, string? Row, float Scroll) OnPage() => (rig.Page.ShownSection, rig.Page.FocusedRow, rig.Page.ScrollPosition);

        private void OpenPanel()
        {
            rig.Press(Key.O, ModifierKeys.Control);
            Assert.That(rig.PanelOpen, Is.True);
            rig.Draw(canvas!);
        }

        // Over the results the settings shortcut opens the full page.
        private void OpenPageOverResults()
        {
            rig.Screen = ScreenState.Results;
            rig.Press(Key.O, ModifierKeys.Control);
            Assert.That(rig.PageOpen, Is.True);
            rig.Draw(canvas!);
        }

        // A place well down a long section: a chosen row by key, then the list scrolled on by the wheel.
        private void GoDownInto(string section, System.Func<string> shown)
        {
            for (int i = 0; i < 20 && shown() != section; i++) rig.Press(Key.Tab, ModifierKeys.Control);
            Assert.That(shown(), Is.EqualTo(section));
            rig.Draw(canvas!);
            for (int i = 0; i < 9; i++) rig.Press(Key.Down);
            rig.Draw(canvas!);
            rig.Wheel(-1f, OverTheRows);
            rig.Draw(canvas!);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThePanelOpensAgainWhereItWasClosed(bool byMouse)
        {
            OpenPanel();
            GoDownInto("Gameplay", () => rig.Panel.OpenSection);
            var left = OnPanel();
            Assert.That(left.Scroll, Is.GreaterThan(0f));

            if (byMouse) rig.Click(ScreenRig.Drawn<RectangleF>(rig.Panel, "Close"));
            else rig.Press(Key.Escape);
            Assert.That(rig.PanelOpen, Is.False);
            OpenPanel();

            Assert.That(OnPanel(), Is.EqualTo(left));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThePageOpensAgainWhereItWasClosed(bool byMouse)
        {
            OpenPageOverResults();
            GoDownInto("Gameplay", () => rig.Page.ShownSection);
            var left = OnPage();
            Assert.That(left.Scroll, Is.GreaterThan(0f));

            if (byMouse) rig.Click(ScreenRig.Drawn<RectangleF>(rig.Page, "Back"));
            else rig.Press(Key.Escape);
            Assert.That(rig.PageOpen, Is.False);
            rig.Press(Key.O, ModifierKeys.Control);
            rig.Draw(canvas!);

            Assert.That(OnPage(), Is.EqualTo(left));
        }

        private void ToPage(bool byMouse)
        {
            if (byMouse)
            {
                rig.Click(ScreenRig.Drawn<RectangleF>(rig.Panel, "OpenPage"));
            }
            else
            {
                for (int i = 0; i < 10 && rig.Panel.FocusedControl != SidebarFocus.OpenPage; i++) rig.Press(Key.Tab);
                rig.Press(Key.Enter);
            }

            Assert.That(rig.PageOpen, Is.True);
            rig.Draw(canvas!);
        }

        private void ToPanel(bool byMouse)
        {
            if (byMouse)
            {
                rig.Click(ScreenRig.Drawn<RectangleF>(rig.Page, "PanelButton"));
            }
            else
            {
                for (int i = 0; i < 10 && rig.Page.FocusedControl != SettingsFocus.Panel; i++) rig.Press(Key.Tab);
                rig.Press(Key.Enter);
            }

            Assert.That(rig.PanelOpen, Is.True);
            rig.Draw(canvas!);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ThePlaceGoesAlongFromThePanelToThePageAndBack(bool byMouse)
        {
            OpenPanel();
            GoDownInto("Gameplay", () => rig.Panel.OpenSection);
            var left = OnPanel();

            ToPage(byMouse);
            Assert.That(OnPage(), Is.EqualTo(left), "on the page");

            rig.Wheel(-1f, OverTheRows);
            rig.Draw(canvas!);
            var moved = OnPage();
            ToPanel(byMouse);

            Assert.That(OnPanel(), Is.EqualTo(moved), "back on the panel");
        }

        [Test]
        public void ThePanelOpensWhereThePageWasClosed()
        {
            OpenPanel();
            ToPage(byMouse: false);
            GoDownInto("Gameplay", () => rig.Page.ShownSection);
            var left = OnPage();

            rig.Press(Key.Escape);
            OpenPanel();

            Assert.That(OnPanel(), Is.EqualTo(left));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ASearchKeepsItsChosenResultAndScrollPositionOnTheOtherSide(bool byMouse)
        {
            OpenPanel();
            rig.Type("a");
            rig.Draw(canvas!);
            for (int i = 0; i < 14; i++) rig.Press(Key.Down);
            rig.Draw(canvas!);
            var left = OnPanel();
            Assert.That(left.Scroll, Is.GreaterThan(0f));

            ToPage(byMouse);

            Assert.That((rig.Page.Query, rig.Page.FocusedRow, rig.Page.ScrollPosition), Is.EqualTo(("a", left.Row, left.Scroll)));
        }

        // The settings of a game that has lane modes, with song select on the mode tab that many presses along.
        private void PlayLaneModes(int tabs)
        {
            rig.Dispose();
            rig = new ScreenRig(laneModes: true);
            SwitchModeTab(tabs);
        }

        private void SwitchModeTab(int by)
        {
            for (int i = 0; i < System.Math.Abs(by); i++)
                rig.Press(Key.Tab, by > 0 ? ModifierKeys.Control : ModifierKeys.Control | ModifierKeys.Shift);
        }

        private const int Typing = 0;
        private const int FourKeys = 1;

        // The button cycles RhythmTyper, VSRG and all modes.
        private void ShowOnly(object settings, GameMode? mode)
        {
            GameMode? Shown() => settings == rig.Page ? rig.Page.ModeFilter : rig.Panel.ModeFilter;
            for (int i = 0; i < 3 && Shown() != mode; i++)
            {
                rig.Click(ScreenRig.Drawn<RectangleF>(settings, "ModeFilterButton"));
                rig.Draw(canvas!);
            }

            Assert.That(Shown(), Is.EqualTo(mode));
        }

        private void Choose(string row, System.Func<string?> chosen)
        {
            for (int i = 0; i < 60 && chosen() != row; i++) rig.Press(Key.Down);
            Assert.That(chosen(), Is.EqualTo(row));
            rig.Draw(canvas!);
        }

        private void GoTo(string section, System.Func<string> shown)
        {
            for (int i = 0; i < 20 && shown() != section; i++) rig.Press(Key.Tab, ModifierKeys.Control);
            Assert.That(shown(), Is.EqualTo(section));
            rig.Draw(canvas!);
        }

        // Whether the last frame drew the whole height of the row inside the list.
        private static bool InView(object settings, string row)
        {
            var rows = ScreenRig.Drawn<IReadOnlyList<SettingRow?>>(settings, "Rows");
            return ScreenRig.Drawn<IReadOnlyList<KitControls.RowHit>>(settings, "Hits").Any(hit =>
                hit.Part == KitControls.HitPart.Row && rows[hit.Index]?.Label == row && hit.Rect.Height >= SettingsRowList.MinRowHeight);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheChosenRowIsInViewAfterTheModeFilterWasChanged(bool onThePage)
        {
            // RhythmTyper has many more rows above this one than the lane modes, so its place for it is far lower.
            const string row = "Player name";
            PlayLaneModes(Typing);
            OpenPanel();
            if (onThePage) ToPage(byMouse: true);
            object left = onThePage ? rig.Page : rig.Panel;
            ShowOnly(left, GameMode.Vsrg);
            GoTo("Gameplay", () => onThePage ? rig.Page.ShownSection : rig.Panel.OpenSection);
            Choose(row, () => onThePage ? rig.Page.FocusedRow : rig.Panel.FocusedRow);
            Assert.That(InView(left, row), Is.True);

            rig.Press(Key.Escape);
            if (onThePage) OpenPanel();
            else OpenPageOverResults();

            object opened = onThePage ? rig.Panel : rig.Page;
            Assert.That((onThePage ? rig.Panel.FocusedRow : rig.Page.FocusedRow, InView(opened, row)), Is.EqualTo((row, true)));
        }

        [Test]
        public void ARowTheModeDoesNotHaveLeavesTheListAtTheTopOfItsSection()
        {
            PlayLaneModes(FourKeys);
            OpenPanel();
            ToPage(byMouse: true);
            ShowOnly(rig.Page, null);
            GoTo("Gameplay", () => rig.Page.ShownSection);
            Choose("Free typing key", () => rig.Page.FocusedRow);
            Assert.That(rig.Page.ScrollPosition, Is.GreaterThan(0f));

            rig.Press(Key.Escape);
            OpenPanel();

            Assert.That(OnPanel(), Is.EqualTo(("Gameplay", "Instant pause", 0f)));
        }

        // Song select's mode tabs, cycled by their keys until the tab of that many lanes is the active one.
        private void SwitchToLanes(int keys)
        {
            for (int i = 0; i < 8 && !KeymodeKey.Vsrg(keys).Equals(rig.Call("ActiveSettingsKeymode")); i++) SwitchModeTab(1);
            Assert.That(rig.Call("ActiveSettingsKeymode"), Is.EqualTo(KeymodeKey.Vsrg(keys)));
        }

        // A library with charts of that many lanes has a tab for each.
        private void PlayWithTabsFor(params int[] lanes)
        {
            PlayLaneModes(Typing);
            foreach (int keys in lanes)
                rig.Sets[0].Difficulties.Add(new BeatmapDifficulty { Name = $"{keys}K", Mode = GameMode.Vsrg, KeyCount = keys, ParentSet = rig.Sets[0] });
            rig.Get<SongSelectKeymodeTabs>("keymodeTabs").Rebuild(rig.Sets);
        }

        [Test]
        public void ALaneTheKeyModeDoesNotHaveLeavesTheListAtTheTopOfItsSection()
        {
            // Twelve lanes still make a list that scrolls, so a kept scroll position would show.
            PlayWithTabsFor(12, 18);
            SwitchToLanes(18);
            OpenPanel();
            GoTo("Keybinds", () => rig.Panel.OpenSection);
            Choose("Lane 18", () => rig.Panel.FocusedRow);
            Assert.That(OnPanel().Scroll, Is.GreaterThan(0f));

            rig.Press(Key.Escape);
            SwitchToLanes(12);
            OpenPanel();

            Assert.That(OnPanel(), Is.EqualTo(("Keybinds", Texts.Settings.KeysKeymode(), 0f)));
        }

        [Test]
        public void TheChosenRowIsInViewAfterTheKeyModeGaveItAPlaceFurtherDown()
        {
            const string row = "Reset keybinds";
            PlayWithTabsFor(4, 10);
            SwitchToLanes(4);
            OpenPanel();
            GoTo("Keybinds", () => rig.Panel.OpenSection);
            Choose(row, () => rig.Panel.FocusedRow);
            Assert.That(InView(rig.Panel, row), Is.True);

            rig.Press(Key.Escape);
            SwitchToLanes(10);
            OpenPanel();

            Assert.That((rig.Panel.FocusedRow, InView(rig.Panel, row)), Is.EqualTo((row, true)));
        }
    }
}
