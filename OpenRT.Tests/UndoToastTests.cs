using System.Collections;
using System.Reflection;
using NUnit.Framework;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UndoToastTests
    {
        private const double Frame = 16.0;

        private static NotificationOverlay NewOverlay() => new(_ => null!);

        private static void PostUndo(NotificationOverlay overlay, System.Action? onAction = null) =>
            overlay.PostAction("Color changed", "Background color: #000000 to #FF6A3D", "Undo", "Ctrl+Z", onAction ?? (() => { }));

        private static IList Toasts(NotificationOverlay overlay)
        {
            var field = typeof(NotificationOverlay).GetField("activeToasts", BindingFlags.Instance | BindingFlags.NonPublic)!;
            return (IList)field.GetValue(overlay)!;
        }

        private static int ToastCount(NotificationOverlay overlay) => Toasts(overlay).Count;

        // The draw thread measures a toast's text before the update thread gives it a slot; a test that has no draw thread does it by hand.
        private static void GiveLines(NotificationOverlay overlay)
        {
            foreach (NotificationToast toast in Toasts(overlay))
                toast.Lines ??= new ToastLines(new[] { toast.Title }, new[] { toast.Description });
        }

        [Test]
        public void AnActionToastThatMovesToAnotherSlotForgetsThePointerOverIt()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            GiveLines(overlay);
            overlay.Update(0.0, Frame);
            overlay.ActionPointerMoved(overCard: true, overButton: true);

            // A newer plain toast takes the corner and pushes the action toast up, away from the still pointer.
            overlay.Post("Saved", "Skin saved");
            GiveLines(overlay);
            overlay.Update(100.0, Frame);

            var toast = (ActionToast)Toasts(overlay)[1]!;
            Assert.That(toast.CardHovered, Is.False);
            Assert.That(toast.ButtonHovered, Is.False);

            overlay.Update(8200.0, Frame);
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void AnActionToastThatStaysInItsSlotKeepsTheHover()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            GiveLines(overlay);
            overlay.Update(0.0, Frame);
            overlay.ActionPointerMoved(overCard: true, overButton: true);

            overlay.Update(100.0, Frame);
            overlay.Update(200.0, Frame);

            var toast = (ActionToast)Toasts(overlay)[0]!;
            Assert.That(toast.CardHovered, Is.True);
            Assert.That(toast.ButtonHovered, Is.True);
        }

        [Test]
        public void AStalledFrameWhileHoveredDoesNotAgeTheToast()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.Update(0.0, Frame);
            overlay.ActionPointerMoved(overCard: true, overButton: false);

            // The frame clock caps the elapsed time of a long stall at 100 ms, but the current time jumps the whole stall.
            overlay.Update(20000.0, 100.0);
            overlay.ActionPointerMoved(overCard: false, overButton: false);

            overlay.Update(27999.0, Frame);
            Assert.That(overlay.HasActionToast, Is.True);

            overlay.Update(28001.0, Frame);
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void AnActionToastShowsUntilEightSecondsHavePassed()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.Update(1000.0, Frame);

            overlay.Update(9000.0, Frame);
            Assert.That(overlay.HasActionToast, Is.True);

            overlay.Update(9001.0, Frame);
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void AnInfoToastStillLastsTwentyFourHundredMilliseconds()
        {
            var overlay = NewOverlay();
            overlay.Post("Saved", "Skin saved");
            overlay.Update(1000.0, Frame);

            overlay.Update(3400.0, Frame);
            Assert.That(ToastCount(overlay), Is.EqualTo(1));

            overlay.Update(3401.0, Frame);
            Assert.That(ToastCount(overlay), Is.EqualTo(0));
        }

        [Test]
        public void ThePointerOverTheToastHoldsItsTimerAndLeavingLetsItRunOn()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.Update(0.0, Frame);
            overlay.ActionPointerMoved(overCard: true, overButton: false);

            // Twenty seconds pass with the pointer over the card: the toast has not aged.
            for (double time = 1000.0; time <= 20000.0; time += 1000.0) overlay.Update(time, 1000.0);
            Assert.That(overlay.HasActionToast, Is.True);

            overlay.ActionPointerMoved(overCard: false, overButton: false);
            overlay.Update(27000.0, 7000.0);
            Assert.That(overlay.HasActionToast, Is.True);

            overlay.Update(28001.0, 1001.0);
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void ThePointerOverTheButtonAlsoHoldsTheTimer()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.Update(0.0, Frame);
            overlay.ActionPointerMoved(overCard: true, overButton: true);

            overlay.Update(30000.0, 30000.0);

            Assert.That(overlay.HasActionToast, Is.True);
        }

        [Test]
        public void ANewActionToastReplacesTheOldOneWithoutRunningItsAction()
        {
            var overlay = NewOverlay();
            int oldRuns = 0, newRuns = 0;
            PostUndo(overlay, () => oldRuns++);
            PostUndo(overlay, () => newRuns++);

            Assert.That(ToastCount(overlay), Is.EqualTo(1));
            Assert.That(overlay.InvokeAction(), Is.True);

            Assert.That(oldRuns, Is.EqualTo(0));
            Assert.That(newRuns, Is.EqualTo(1));
        }

        [Test]
        public void ANewActionToastStartsItsOwnTimer()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.Update(0.0, Frame);
            overlay.Update(7000.0, Frame);
            PostUndo(overlay);
            overlay.Update(7100.0, Frame);

            overlay.Update(15000.0, Frame);

            Assert.That(overlay.HasActionToast, Is.True);
        }

        [Test]
        public void TheActionToastIsNotCountedAmongTheFiveInfoToastsAndIsNeverPushedOut()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            for (int i = 0; i < 8; i++) overlay.Post("Info", $"Message {i}");

            Assert.That(overlay.HasActionToast, Is.True);
            Assert.That(ToastCount(overlay), Is.EqualTo(6));
        }

        [Test]
        public void InfoToastsAreStillCappedAtFiveWithoutAnActionToast()
        {
            var overlay = NewOverlay();
            for (int i = 0; i < 8; i++) overlay.Post("Info", $"Message {i}");

            Assert.That(ToastCount(overlay), Is.EqualTo(5));
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void AnInfoToastDoesNotReplaceTheActionToast()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);

            overlay.Post("Saved", "Skin saved");

            Assert.That(overlay.HasActionToast, Is.True);
            Assert.That(ToastCount(overlay), Is.EqualTo(2));
        }

        [Test]
        public void InvokingTheActionRunsItOnceRemovesTheToastAndReportsIt()
        {
            var overlay = NewOverlay();
            int runs = 0;
            PostUndo(overlay, () => runs++);

            Assert.That(overlay.InvokeAction(), Is.True);
            Assert.That(overlay.InvokeAction(), Is.False);

            Assert.That(runs, Is.EqualTo(1));
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void InvokingWithoutAnActionToastRunsNothing()
        {
            Assert.That(NewOverlay().InvokeAction(), Is.False);
        }

        [Test]
        public void TheActionMayPostTheNextActionToast()
        {
            var overlay = NewOverlay();
            PostUndo(overlay, () => PostUndo(overlay));

            overlay.InvokeAction();

            Assert.That(overlay.HasActionToast, Is.True);
        }

        [Test]
        public void DismissingRemovesTheToastWithoutRunningTheAction()
        {
            var overlay = NewOverlay();
            int runs = 0;
            PostUndo(overlay, () => runs++);

            Assert.That(overlay.DismissAction(), Is.True);
            Assert.That(overlay.DismissAction(), Is.False);

            Assert.That(runs, Is.EqualTo(0));
            Assert.That(overlay.HasActionToast, Is.False);
        }

        [Test]
        public void DismissingTheActionToastLeavesTheInfoToasts()
        {
            var overlay = NewOverlay();
            overlay.Post("Saved", "Skin saved");
            PostUndo(overlay);

            overlay.DismissAction();

            Assert.That(ToastCount(overlay), Is.EqualTo(1));
        }

        [Test]
        public void DismissAllAlsoTakesDownTheActionToastAndForgetsWhereItWasDrawn()
        {
            var overlay = NewOverlay();
            PostUndo(overlay);
            overlay.ActionRects = new ActionToastRects(new OpenRT.Graphics.RectangleF(0f, 0f, 10f, 10f), new OpenRT.Graphics.RectangleF(0f, 0f, 5f, 5f));

            overlay.DismissAll();

            Assert.That(overlay.HasActionToast, Is.False);
            Assert.That(overlay.ActionRects, Is.Null);
        }

        [Test]
        public void TheToastIsAsWideAsItsTextAndButtonNeedAndNeverNarrowerThanOtherToasts()
        {
            const float label = 44f, cap = 62f;
            float cluster = label + ToastMetrics.ActionButtonPadding + ToastMetrics.ActionKeyGap + cap;

            // Short text: the common width stands.
            Assert.That(ToastMetrics.ActionWidth(90f, 120f, label, cap), Is.EqualTo(ToastMetrics.Width));

            // Long text: the text, the gap and the button with its key hint, between the paddings.
            float expected = ToastMetrics.PaddingLeft + 300f + ToastMetrics.ActionClusterGap + cluster + ToastMetrics.PaddingRight;
            Assert.That(expected, Is.GreaterThan(ToastMetrics.Width));
            Assert.That(ToastMetrics.ActionWidth(120f, 300f, label, cap), Is.EqualTo(expected).Within(0.001f));
        }

        [Test]
        public void ALongerTitleWidensTheToastWhenItIsTheLongerLine()
        {
            Assert.That(ToastMetrics.ActionWidth(400f, 100f, 44f, 62f), Is.GreaterThan(ToastMetrics.ActionWidth(100f, 100f, 44f, 62f)));
        }

        [Test]
        public void TheButtonIsWiderThanItsLabelByTheButtonPadding()
        {
            Assert.That(ToastMetrics.ActionButtonWidth(44f), Is.EqualTo(44f + ToastMetrics.ActionButtonPadding));
        }
    }
}
