using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Closing the window while a ruleset is being edited asks about edits that are not saved, and the answer decides whether
    /// the game ends. The window's part of it is in <see cref="GameClosingTests"/>.
    /// </summary>
    [TestFixture]
    public class CloseWithRulesetEditsTests
    {
        private ScreenRig rig = null!;
        private long now;

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig();
            now = 1_000;
            rig.Call("set_CloseClockMs", (Func<long>)(() => Volatile.Read(ref now)));
            rig.Call("OpenRulesetManager");
            rig.Editor.OpenCloneOf(RulesetLibrary.IdVsrgContinuousJ4, "Own");
        }

        [TearDown]
        public void TearDown() => rig.Dispose();

        private bool Running => rig.Get<bool>("isRunning");

        // The window's thread hands a request on, and the update thread takes it with its next step.
        private void AskToClose()
        {
            rig.Call("RequestToClose");
            Step();
        }

        private void Step() => rig.Call("AnswerCloseRequest");

        [Test]
        public void WithoutUnsavedEditsTheGameEndsWithoutAQuestion()
        {
            AskToClose();
            Assert.That((Running, rig.Editor.HasDialog), Is.EqualTo((false, false)));
        }

        [Test]
        public void WithoutTheEditorTheGameEndsAtOnce()
        {
            rig.Editor.Close();
            rig.Call("RequestToClose");
            Assert.That(Running, Is.False, "no step of the update thread is needed");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheSystemWaitsForNoAnswer(bool questionOpen)
        {
            rig.Editor.SetDescription("not saved yet");
            if (questionOpen) AskToClose();
            Assert.That((Running, rig.Editor.HasDialog), Is.EqualTo((true, questionOpen)));

            rig.Call("QuitForTheSystem");
            Assert.That(Running, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheCloseButtonEndsAGameWhoseUpdatesHangOnlyAfterTheLimit(bool questionOpen)
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Editor.SetDescription("not saved yet");
            if (questionOpen) AskAndSeeTheQuestion(canvas!);
            now += Game.AnswerLimitMs * 10;

            // The update thread takes no more steps, and it holds the editor's lock.
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var hung = Task.Run(() =>
            {
                lock (ScreenRig.Peek(rig.Editor, "sync")!)
                {
                    held.Set();
                    release.Wait();
                }
            });
            try
            {
                HangGuard.Wait(held, "the lock to be taken");
                HangGuard.Wait("the presses of the close button to come back", Task.Run(() => PressUntilTheGameEnds(() => { })));
            }
            finally
            {
                release.Set();
                HangGuard.Wait("the lock to be let go", hung);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheCloseButtonEndsAGameWhoseDrawingHangsOnlyAfterTheLimit(bool questionOpen)
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Editor.SetDescription("not saved yet");
            rig.Draw(canvas!);
            if (questionOpen) AskAndSeeTheQuestion(canvas!);
            now += Game.AnswerLimitMs * 10;

            // Updates go on, and no frame shows the question any more.
            PressUntilTheGameEnds(Step);
            Assert.That(rig.Editor.HasDialog, Is.True);
        }

        // Quick presses and one at the limit end nothing; the first one after it ends the game.
        private void PressUntilTheGameEnds(Action afterEach)
        {
            foreach (long later in new[] { 0, 1, 50, Game.AnswerLimitMs - 51 })
            {
                now += later;
                rig.Call("RequestToClose");
                afterEach();
                Assert.That(Running, Is.True, $"{later} ms after the press before");
            }
            now++;
            rig.Call("RequestToClose");
            Assert.That(Running, Is.False);
        }

        private void AskAndSeeTheQuestion(Stage3UiAuditTests.HeadlessCanvas canvas)
        {
            AskToClose();
            rig.Draw(canvas);
            Step();
        }

        [Test]
        public void PressesWhileTheQuestionShowsEndNothingHoweverLate()
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Editor.SetDescription("not saved yet");
            for (int i = 0; i < 3; i++)
            {
                AskAndSeeTheQuestion(canvas!);
                now += Game.AnswerLimitMs * 2;
            }

            Assert.That((Running, rig.Editor.HasDialog, rig.Editor.IsDirty), Is.EqualTo((true, true, true)));
        }

        [Test]
        public void ARequestGivenUpIsNotHeldAgainstTheNextOne()
        {
            rig.Editor.SetDescription("not saved yet");
            AskToClose();
            rig.Press(Key.Enter);
            Step();
            now += Game.AnswerLimitMs * 2;
            AskToClose();

            Assert.That((Running, rig.Editor.HasDialog), Is.EqualTo((true, true)));
        }

        [Test]
        public void EditsKeepTheGameOpenUntilTheyAreGivenUp()
        {
            rig.Editor.SetDescription("not saved yet");
            AskToClose();
            Assert.That((Running, rig.Editor.HasDialog, rig.Editor.IsDirty), Is.EqualTo((true, true, true)));

            rig.Press(Key.Right);
            Step();
            Assert.That(Running, Is.True, "choosing a button is no answer yet");
            rig.Press(Key.Enter);
            Step();
            Assert.That((Running, rig.Editor.IsOpen), Is.EqualTo((false, false)));
        }

        [Test]
        public void TheQuestionIsAnsweredByMouseAsWell()
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            rig.Editor.SetDescription("not saved yet");
            AskToClose();
            rig.Draw(canvas!);
            rig.Click(ScreenRig.Drawn<RulesetEditorHits>(rig.Editor, "Hits").DialogButtons[1]);
            Step();

            Assert.That(Running, Is.False);
        }

        [Test]
        public void KeepEditingKeepsTheGameOpenAndForgetsTheRequest()
        {
            rig.Editor.SetDescription("not saved yet");
            AskToClose();
            rig.Press(Key.Enter);
            Step();
            Assert.That((Running, rig.Editor.IsOpen, rig.Editor.GetWorkingClone()!.Description), Is.EqualTo((true, true, "not saved yet")));

            // Leaving the editor later is not the end of the game.
            Assert.That(rig.Editor.TrySave(out _), Is.True);
            rig.Press(Key.Escape);
            Step();
            Assert.That((Running, rig.Editor.IsOpen), Is.EqualTo((true, false)));

            AskToClose();
            Assert.That(Running, Is.False, "a new request is a new one");
        }

        [Test]
        public void ASecondRequestIsNoAnswer()
        {
            rig.Editor.SetDescription("not saved yet");
            AskToClose();
            AskToClose();
            Assert.That((Running, rig.Editor.HasDialog), Is.EqualTo((true, true)));
        }

        [Test]
        public void TextStillBeingTypedIsAnEditToo()
        {
            rig.Press(Key.Enter);
            rig.Type("x");
            Assert.That((rig.Editor.IsEditingField, rig.Editor.IsDirty), Is.EqualTo((true, false)));

            AskToClose();
            Assert.That((Running, rig.Editor.HasDialog, rig.Editor.IsDirty), Is.EqualTo((true, true, true)));
        }

        [Test]
        public void EditsSavedBeforeTheQuestionShowsLetTheGameEnd()
        {
            rig.Editor.SetDescription("saved in time");
            rig.Call("RequestToClose");
            Assert.That(rig.Editor.TrySave(out _), Is.True);
            Step();

            Assert.That(Running, Is.False);
        }
    }
}
