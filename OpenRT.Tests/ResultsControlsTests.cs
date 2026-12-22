using NUnit.Framework;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ResultsControlsTests
    {
        private static readonly string[] Buttons = { PlayResult.RetryAction, PlayResult.DoneAction };

        [Test]
        public void DoneHasTheFocusToBeginWith()
        {
            Assert.That(new ResultsControls().FocusedAction, Is.EqualTo(PlayResult.DoneAction));
        }

        [Test]
        public void TabWalksTheButtonsInDrawnOrderAndWraps()
        {
            var controls = new ResultsControls();

            controls.MoveFocus(Buttons, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RetryAction));

            controls.MoveFocus(Buttons, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
        }

        [Test]
        public void ShiftTabWalksBackwardsAndWraps()
        {
            var controls = new ResultsControls();

            controls.MoveFocus(Buttons, -1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RetryAction));

            controls.MoveFocus(Buttons, -1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
        }

        [Test]
        public void AClickMovesTheFocusToTheButton()
        {
            var controls = new ResultsControls();

            controls.SetFocus(PlayResult.RetryAction);

            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RetryAction));
        }

        [Test]
        public void ANewResultsScreenStartsOnDoneAgain()
        {
            var controls = new ResultsControls();
            controls.SetFocus(PlayResult.RetryAction);

            controls.Reset();

            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
        }

        [Test]
        public void WithoutButtonsTheFocusStaysPut()
        {
            var controls = new ResultsControls();

            controls.MoveFocus(new string[0], 1);

            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
        }

        [Test]
        public void AFocusOnAButtonThatIsNoLongerDrawnEntersAtTheFirstGoingForward()
        {
            var controls = new ResultsControls();
            controls.SetFocus("Watch replay");

            controls.MoveFocus(Buttons, 1);

            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RetryAction));
        }

        [Test]
        public void TabWalksRescoreControlsBeforeDoneAndIdentifiesRescoreActions()
        {
            var actions = new[]
            {
                PlayResult.RetryAction,
                PlayResult.RescorePreviousAction,
                PlayResult.RescoreNextAction,
                PlayResult.RescoreResetAction,
                PlayResult.DoneAction
            };
            var controls = new ResultsControls();

            controls.MoveFocus(actions, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RetryAction));
            controls.MoveFocus(actions, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RescorePreviousAction));
            Assert.That(ResultsControls.IsRescoreAction(controls.FocusedAction), Is.True);
            controls.MoveFocus(actions, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RescoreNextAction));
            Assert.That(ResultsControls.IsRescoreAction(controls.FocusedAction), Is.True);
            controls.MoveFocus(actions, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.RescoreResetAction));
            Assert.That(ResultsControls.IsRescoreAction(controls.FocusedAction), Is.True);
            controls.MoveFocus(actions, 1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
            Assert.That(ResultsControls.IsRescoreAction(controls.FocusedAction), Is.False);
        }
    }
}
