using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Notifications;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class NoticeToastTests
    {
        // Where the draw thread would have put the notice on a 1920 by 1080 canvas.
        private static readonly NoticeToastRects Rects = new(
            new RectangleF(1100f, 900f, 800f, 100f), new RectangleF(1450f, 920f, 120f, 38f), new RectangleF(1700f, 920f, 120f, 38f));

        private static readonly Vector2 OnButton = new(1500f, 930f);
        private static readonly Vector2 OnDismiss = new(1750f, 930f);
        private static readonly Vector2 OnCard = new(1150f, 950f);
        private static readonly Vector2 Away = new(500f, 500f);

        private NotificationOverlay overlay = null!;
        private NoticeToastInputLayer layer = null!;
        private Vector2 windowSize;
        private int opened, dismissed, expired;

        [SetUp]
        public void SetUp()
        {
            overlay = new NotificationOverlay(_ => null!);
            windowSize = new Vector2(1920f, 1080f);
            layer = new NoticeToastInputLayer(overlay, () => windowSize);
            opened = dismissed = expired = 0;
        }

        [TearDown]
        public void TearDown() => overlay.Dispose();

        private void Post()
        {
            overlay.PostNotice(new NoticeToast
            {
                Title = "Title",
                Description = "Text",
                ButtonLabel = "Open",
                KeyHint = "Ctrl+U",
                OnAction = () => opened++,
                DismissLabel = "Dismiss",
                DismissKeyHint = "Ctrl+D",
                OnDismiss = () => dismissed++,
                OnExpired = () => expired++
            });
            overlay.NoticeRects = Rects;
        }

        private static TimestampedKeyEvent Down(Key key, ModifierKeys modifiers = ModifierKeys.Control, bool repeat = false) =>
            new(key, true, modifiers, 0.0, repeat);

        [Test]
        public void TheLayerIsOpenOnlyWhileTheNoticeShowsAndTakesNoFocus()
        {
            Assert.That(layer.IsOpen, Is.False);

            Post();

            Assert.That((layer.IsOpen, layer.IsModal, layer.IsClosable, layer.LightDismiss), Is.EqualTo((true, false, false, false)));
            Assert.That(layer.HandleKeyDown(Down(Key.Enter, ModifierKeys.None)), Is.False);
            Assert.That(layer.HandleKeyDown(Down(Key.Escape, ModifierKeys.None)), Is.False);
        }

        [Test]
        public void APressOnTheButtonRunsItOnce()
        {
            Post();

            Assert.That(layer.HandlePointerDown(OnButton, 0.0), Is.True);
            layer.HandlePointerDown(OnButton, 1.0);

            Assert.That((opened, dismissed, overlay.HasNotice), Is.EqualTo((1, 0, false)));
        }

        [Test]
        public void APressOnDismissDismisses()
        {
            Post();

            Assert.That(layer.HandlePointerDown(OnDismiss, 0.0), Is.True);

            Assert.That((opened, dismissed, overlay.HasNotice), Is.EqualTo((0, 1, false)));
        }

        [Test]
        public void APressElsewhereOnTheCardIsKeptAndAPressOutsideIsLeftAlone()
        {
            Post();

            Assert.That(layer.HandlePointerDown(OnCard, 0.0), Is.True);
            Assert.That(layer.HandlePointerDown(Away, 0.0), Is.False);

            Assert.That((opened, dismissed, overlay.HasNotice), Is.EqualTo((0, 0, true)));
        }

        [TestCase(960f, 1080f)]
        [TestCase(2560f, 1080f)]
        [TestCase(3840f, 2160f)]
        public void WindowPointsMapToTheCanvasTheToastIsDrawnOn(float width, float height)
        {
            float scale = System.Math.Min(width / 1920f, height / 1080f);
            windowSize = new Vector2(width, height);
            Post();

            layer.HandlePointerDown(OnDismiss * scale, 0.0);

            Assert.That(dismissed, Is.EqualTo(1));
        }

        [Test]
        public void ControlUOpensAndControlDDismisses()
        {
            Post();
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.U)), Is.True);
            Post();
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.D)), Is.True);

            Assert.That((opened, dismissed), Is.EqualTo((1, 1)));
        }

        [Test]
        public void OtherKeysDoNothing()
        {
            Post();

            Assert.That(layer.HandleUnusedKeyDown(Down(Key.U, ModifierKeys.None)), Is.False);
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.U, ModifierKeys.Control | ModifierKeys.Shift)), Is.False);
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.U, ModifierKeys.Control | ModifierKeys.Alt)), Is.False);
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.D, ModifierKeys.Control | ModifierKeys.Alt)), Is.False);
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.D, repeat: true)), Is.False);
            Assert.That(layer.HandleUnusedKeyDown(Down(Key.Z)), Is.False);

            Assert.That((opened, dismissed, overlay.HasNotice), Is.EqualTo((0, 0, true)));
        }

        [Test]
        public void ItExpiresAfterEightSecondsAndSaysSoOnce()
        {
            Post();
            overlay.Update(0.0, 16.0);

            overlay.Update(8000.0, 16.0);
            Assert.That((overlay.HasNotice, expired), Is.EqualTo((true, 0)));

            overlay.Update(8001.0, 16.0);
            overlay.Update(9000.0, 16.0);
            Assert.That((overlay.HasNotice, expired, opened, dismissed), Is.EqualTo((false, 1, 0, 0)));
        }

        [Test]
        public void ThePointerOverItHoldsItsTime()
        {
            Post();
            overlay.Update(0.0, 16.0);

            Assert.That(layer.HandlePointerMove(OnCard, 0.0), Is.True);
            overlay.Update(20000.0, 20000.0);
            Assert.That(overlay.HasNotice, Is.True);

            Assert.That(layer.HandlePointerMove(Away, 0.0), Is.False);
            overlay.Update(29000.0, 9000.0);
            Assert.That(overlay.HasNotice, Is.False);
        }

        [Test]
        public void TheUndoToastAndTheNoticeNeverStandInForOneAnother()
        {
            int undone = 0;
            Post();
            Assert.That(overlay.HasActionToast, Is.False);
            Assert.That(overlay.InvokeAction(), Is.False, "Ctrl+Z on a screen must not open the notice");
            Assert.That(overlay.DismissAction(), Is.False);

            overlay.PostAction("Changed", "From a to b", "Undo", "Ctrl+Z", () => undone++);
            Assert.That((overlay.HasNotice, overlay.HasActionToast), Is.EqualTo((true, true)));

            Assert.That(overlay.InvokeAction(), Is.True);
            Assert.That((undone, opened, overlay.HasNotice), Is.EqualTo((1, 0, true)));
        }

        [Test]
        public void PlainToastsDoNotPushItOut()
        {
            Post();

            for (int i = 0; i < 10; i++) overlay.Post("Saved", "Skin saved");

            Assert.That(overlay.HasNotice, Is.True);
        }

        [Test]
        public void WithdrawingItRunsNothingAndLeavesNothingToHit()
        {
            Post();

            overlay.WithdrawNotice();

            Assert.That((overlay.HasNotice, opened, dismissed, expired), Is.EqualTo((false, 0, 0, 0)));
            Assert.That(overlay.NoticeRects, Is.Null);
        }

        [Test]
        public void ItsWidthHoldsTheTextAndBothButtons()
        {
            float two = ToastMetrics.ActionWidth(100f, 200f, 180f + ToastMetrics.ActionClusterGap + 180f);

            Assert.That(two, Is.EqualTo(ToastMetrics.PaddingLeft + 200f + ToastMetrics.ActionClusterGap + 360f + ToastMetrics.ActionClusterGap + ToastMetrics.PaddingRight));
        }
    }
}
