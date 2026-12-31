using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    // The menus' click around a play: none while it runs, one for each press on the pause menu.
    public partial class SettingsOverPlayTests
    {
        private int Clicks => menuSounds.Count("buttonsound");

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void TheKeysAndPressesOfARunningPlayGiveNoClicks(GameMode mode)
        {
            Start(ChartOf(mode));
            RunTo(800);

            Press(Key.A);
            Press(Key.Space);
            Press(Key.Enter);
            Click(InWindow(960f, 540f));

            Assert.That((Paused, Clicks), Is.EqualTo((false, 0)));
        }

        [TestCase(GameMode.Typing)]
        [TestCase(GameMode.Vsrg)]
        public void ThePauseMenuClicksWhenAButtonIsPressed(GameMode mode)
        {
            skins.InstantPause.Value = true;
            Start(ChartOf(mode));
            RunTo(800);
            Press(Key.Escape);
            Assert.That((Paused, Clicks), Is.EqualTo((true, 0)), "pausing is not a press on a menu");

            Press(Key.Down);
            Press(Key.Up);
            Assert.That(Clicks, Is.Zero, "moving between the buttons");
            // Resume has the focus, being the first button.
            Press(Key.Enter);

            Assert.That((Paused, Clicks), Is.EqualTo((false, 1)));
        }

        [Test]
        public void TheResultsScreenClicksForItsButtons()
        {
            Start(ChartOf(GameMode.Vsrg));
            while (double.IsNaN(Get<double>("resultsDueMs"))) RunTo(clock.CurrentTime + 100);
            Set("resultsDueMs", 0.0);
            Tick();
            Assert.That((Screen, Clicks), Is.EqualTo((ScreenState.Results, 0)));

            Press(Key.Tab);
            Assert.That(Clicks, Is.Zero, "moving between the buttons");
            Press(Key.Tab, ModifierKeys.Shift);
            Press(Key.Tab, ModifierKeys.Control);
            Assert.That(Clicks, Is.EqualTo(1), "the play judged by other rules");

            // Done has the focus.
            Press(Key.Enter);

            Assert.That((Screen, Clicks), Is.EqualTo((ScreenState.SongSelect, 2)));
        }

        [Test]
        public void TheSettingsOverAPausedPlayClickForTheirButtons()
        {
            Start(ChartOf(GameMode.Vsrg));
            RunTo(800);
            CtrlO();
            Assert.That(Clicks, Is.Zero, "the shortcut pressed while the play ran");

            CtrlO();

            Assert.That(Clicks, Is.EqualTo(1), "closing the panel");
        }
    }
}
