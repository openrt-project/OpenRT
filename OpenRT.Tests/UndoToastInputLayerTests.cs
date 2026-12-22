using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.UI.Notifications;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UndoToastInputLayerTests
    {
        // Where the draw thread would have put the toast on a 1920 by 1080 canvas.
        private static readonly ActionToastRects Rects = new(new RectangleF(1400f, 900f, 500f, 100f), new RectangleF(1700f, 920f, 100f, 38f));

        private static readonly Vector2 OnButton = new(1750f, 930f);
        private static readonly Vector2 OnCard = new(1450f, 950f);
        private static readonly Vector2 Away = new(500f, 500f);

        private sealed class Fixture
        {
            public readonly NotificationOverlay Overlay = new(_ => null!);
            public Vector2 WindowSize = new(1920f, 1080f);
            public readonly UndoToastInputLayer Layer;
            public int Runs;

            public Fixture(bool showing = true)
            {
                Layer = new UndoToastInputLayer(Overlay, () => WindowSize);
                if (showing) Show();
            }

            public void Show()
            {
                Overlay.PostAction("Color changed", "Background color: #000000 to #FF6A3D", "Undo", "Ctrl+Z", () => Runs++);
                Overlay.ActionRects = Rects;
            }
        }

        [Test]
        public void TheLayerIsOpenOnlyWhileTheActionToastShows()
        {
            var fixture = new Fixture(showing: false);
            Assert.That(fixture.Layer.IsOpen, Is.False);

            fixture.Show();
            Assert.That(fixture.Layer.IsOpen, Is.True);

            fixture.Overlay.DismissAction();
            Assert.That(fixture.Layer.IsOpen, Is.False);
        }

        [Test]
        public void TheLayerLetsEverythingElseThroughAndTakesNoKeys()
        {
            var fixture = new Fixture();

            Assert.That(fixture.Layer.IsModal, Is.False);
            Assert.That(fixture.Layer.IsClosable, Is.False);
            Assert.That(fixture.Layer.LightDismiss, Is.False);
        }

        [Test]
        public void TheLayerContainsTheCardAndNothingElse()
        {
            var fixture = new Fixture();

            Assert.That(fixture.Layer.Contains(OnCard), Is.True);
            Assert.That(fixture.Layer.Contains(OnButton), Is.True);
            Assert.That(fixture.Layer.Contains(Away), Is.False);
        }

        [Test]
        public void ThereIsNothingToContainBeforeTheToastHasBeenDrawn()
        {
            var fixture = new Fixture();
            fixture.Overlay.ActionRects = null;

            Assert.That(fixture.Layer.Contains(OnCard), Is.False);
            Assert.That(fixture.Layer.HandlePointerDown(OnButton, 0.0), Is.False);
            Assert.That(fixture.Runs, Is.EqualTo(0));
        }

        [Test]
        public void PressingTheButtonRunsTheActionOnceAndTakesTheToastDown()
        {
            var fixture = new Fixture();

            Assert.That(fixture.Layer.HandlePointerDown(OnButton, 0.0), Is.True);
            Assert.That(fixture.Runs, Is.EqualTo(1));
            Assert.That(fixture.Layer.IsOpen, Is.False);

            // A second press in the same place, before the toast is drawn away, must not run the action again.
            fixture.Layer.HandlePointerDown(OnButton, 1.0);
            Assert.That(fixture.Runs, Is.EqualTo(1));
        }

        [Test]
        public void PressingElsewhereOnTheCardIsKeptFromTheLayersBelowAndDoesNothing()
        {
            var fixture = new Fixture();

            Assert.That(fixture.Layer.HandlePointerDown(OnCard, 0.0), Is.True);

            Assert.That(fixture.Runs, Is.EqualTo(0));
            Assert.That(fixture.Overlay.HasActionToast, Is.True);
        }

        [Test]
        public void PressingOutsideTheCardIsLeftForTheLayersBelow()
        {
            var fixture = new Fixture();

            Assert.That(fixture.Layer.HandlePointerDown(Away, 0.0), Is.False);

            Assert.That(fixture.Runs, Is.EqualTo(0));
            Assert.That(fixture.Overlay.HasActionToast, Is.True);
        }

        [Test]
        public void MovingOverTheCardHoldsTheTimerAndMovingAwayReleasesIt()
        {
            var fixture = new Fixture();
            fixture.Overlay.Update(0.0, 16.0);

            Assert.That(fixture.Layer.HandlePointerMove(OnCard, 0.0), Is.True);
            fixture.Overlay.Update(20000.0, 20000.0);
            Assert.That(fixture.Overlay.HasActionToast, Is.True);

            Assert.That(fixture.Layer.HandlePointerMove(Away, 0.0), Is.False);
            fixture.Overlay.Update(29000.0, 9000.0);
            Assert.That(fixture.Overlay.HasActionToast, Is.False);
        }

        [Test]
        public void MovingOverTheButtonLightsItAndMovingOffTheButtonPutsItOut()
        {
            var fixture = new Fixture();
            var toast = HoverState(fixture);

            fixture.Layer.HandlePointerMove(OnButton, 0.0);
            Assert.That(toast(), Is.EqualTo((true, true)));

            fixture.Layer.HandlePointerMove(OnCard, 0.0);
            Assert.That(toast(), Is.EqualTo((true, false)));

            fixture.Layer.HandlePointerMove(Away, 0.0);
            Assert.That(toast(), Is.EqualTo((false, false)));
        }

        [TestCase(1920f, 1080f)]
        [TestCase(3840f, 2160f)]
        [TestCase(960f, 540f)]
        [TestCase(1920f, 2160f)]
        [TestCase(2560f, 1080f)]
        public void WindowPointsMapToTheWindowSizedCanvasWithoutALetterboxOffset(float windowWidth, float windowHeight)
        {
            float scale = System.Math.Min(windowWidth / 1920f, windowHeight / 1080f);
            var fixture = new Fixture { WindowSize = new Vector2(windowWidth, windowHeight) };

            Assert.That(fixture.Layer.Contains(OnButton * scale), Is.True, "button centre");
            Assert.That(fixture.Layer.HandlePointerDown(OnCard * scale, 0.0), Is.True, "card");
            Assert.That(fixture.Layer.Contains(new Vector2(Rects.Card.X - 2f, 950f) * scale), Is.False, "left of the card");
            Assert.That(fixture.Layer.Contains(new Vector2(Rects.Card.Right + 2f, 950f) * scale), Is.False, "right of the card");
            Assert.That(fixture.Layer.Contains(new Vector2(1450f, Rects.Card.Y - 2f) * scale), Is.False, "above the card");

            fixture.Layer.HandlePointerDown(OnButton * scale, 0.0);
            Assert.That(fixture.Runs, Is.EqualTo(1));
        }

        [Test]
        public void ThePointInWindowUnitsIsNotTheCanvasPointOnALargerWindow()
        {
            // The same window point is over the button on a 1920 by 1080 window and outside the toast on a 3840 by 2160 one.
            var fixture = new Fixture();
            Assert.That(fixture.Layer.Contains(OnButton), Is.True);

            fixture.WindowSize = new Vector2(3840f, 2160f);
            Assert.That(fixture.Layer.Contains(OnButton), Is.False);
        }

        [Test]
        public void ANonPositiveWindowSizeHitsNothing()
        {
            var fixture = new Fixture { WindowSize = Vector2.Zero };

            Assert.That(fixture.Layer.Contains(OnButton), Is.False);
        }

        private static System.Func<(bool Card, bool Button)> HoverState(Fixture fixture)
        {
            // The hover flags live on the toast object, where the update thread's timer and the draw thread's hover look read them.
            return () =>
            {
                var toast = (ActionToast)typeof(NotificationOverlay)
                    .GetMethod("FindActionToast", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(fixture.Overlay, null)!;
                return (toast.CardHovered, toast.ButtonHovered);
            };
        }
    }
}
