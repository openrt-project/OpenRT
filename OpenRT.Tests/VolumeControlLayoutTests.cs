using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class VolumeControlLayoutTests
    {
        private const float Height = 1080f;

        [Test]
        public void TheCardHangsAtTheLeftEdgeAndIsCenteredVertically()
        {
            var card = VolumeControlLayout.Card(Height);

            Assert.That(card.X, Is.EqualTo(VolumeControlLayout.CardX));
            Assert.That(card.Width, Is.EqualTo(VolumeControlLayout.CardWidth));
            Assert.That(card.Y + card.Height / 2f, Is.EqualTo(Height / 2f).Within(0.01f));
        }

        [Test]
        public void TheCardFitsA1080TallCanvas()
        {
            var card = VolumeControlLayout.Card(Height);

            Assert.That(card.Y, Is.GreaterThan(0f));
            Assert.That(card.Bottom, Is.LessThan(Height));
        }

        [Test]
        public void ThePlatesStackInOrderInsideTheCardWithoutOverlapping()
        {
            var card = VolumeControlLayout.Card(Height);
            float previousBottom = card.Y;
            foreach (var meter in new[] { VolumeMeter.Master, VolumeMeter.Music, VolumeMeter.Hitsounds, VolumeMeter.Buttons })
            {
                var plate = VolumeControlLayout.Plate(meter, Height);
                Assert.That(plate.Y, Is.GreaterThan(previousBottom), meter.ToString());
                Assert.That(plate.X, Is.GreaterThan(card.X));
                Assert.That(plate.Right, Is.LessThan(card.Right));
                previousBottom = plate.Bottom;
            }
            Assert.That(previousBottom, Is.LessThan(card.Bottom));
        }

        [Test]
        public void TheMasterDialIsLargerThanTheOthers()
        {
            Assert.That(VolumeControlLayout.DiameterOf(VolumeMeter.Master), Is.GreaterThan(VolumeControlLayout.DiameterOf(VolumeMeter.Music)));
            Assert.That(VolumeControlLayout.DiameterOf(VolumeMeter.Music), Is.EqualTo(VolumeControlLayout.DiameterOf(VolumeMeter.Buttons)));
        }

        [Test]
        public void TheMuteButtonSitsBelowTheMasterDialCenterInsideItsPlate()
        {
            var button = VolumeControlLayout.MuteButtonCentre(Height);
            var master = VolumeControlLayout.MeterCentre(VolumeMeter.Master, Height);
            var plate = VolumeControlLayout.Plate(VolumeMeter.Master, Height);

            Assert.That(button.X, Is.EqualTo(master.X));
            Assert.That(button.Y, Is.GreaterThan(master.Y));
            Assert.That(button.Y + VolumeControlLayout.MuteButtonRadius, Is.LessThan(plate.Bottom));
        }

        [Test]
        public void APointOverADialHitsItsMeter()
        {
            foreach (var meter in new[] { VolumeMeter.Master, VolumeMeter.Music, VolumeMeter.Hitsounds, VolumeMeter.Buttons })
            {
                var hit = VolumeControlLayout.HitCanvas(VolumeControlLayout.MeterCentre(meter, Height), Height);

                Assert.That(hit.Kind, Is.EqualTo(VolumeHitKind.Meter), meter.ToString());
                Assert.That(hit.Meter, Is.EqualTo(meter));
            }
        }

        [Test]
        public void APointOverTheMuteButtonHitsItAndNotTheMasterMeter()
        {
            var hit = VolumeControlLayout.HitCanvas(VolumeControlLayout.MuteButtonCentre(Height), Height);

            Assert.That(hit.Kind, Is.EqualTo(VolumeHitKind.Mute));
        }

        [Test]
        public void APointInTheCardPaddingHitsTheCardOnly()
        {
            var card = VolumeControlLayout.Card(Height);

            var hit = VolumeControlLayout.HitCanvas(new Vector2(card.X + 3f, card.Y + 3f), Height);

            Assert.That(hit.Kind, Is.EqualTo(VolumeHitKind.Card));
        }

        [Test]
        public void APointBetweenTwoPlatesHitsTheCardOnly()
        {
            var master = VolumeControlLayout.Plate(VolumeMeter.Master, Height);
            var music = VolumeControlLayout.Plate(VolumeMeter.Music, Height);
            var gap = new Vector2(master.X + master.Width / 2f, (master.Bottom + music.Y) / 2f);

            Assert.That(VolumeControlLayout.HitCanvas(gap, Height).Kind, Is.EqualTo(VolumeHitKind.Card));
        }

        [Test]
        public void APointOutsideTheCardHitsNothing()
        {
            var card = VolumeControlLayout.Card(Height);

            Assert.That(VolumeControlLayout.HitCanvas(new Vector2(card.Right + 5f, Height / 2f), Height).Kind, Is.EqualTo(VolumeHitKind.Outside));
            Assert.That(VolumeControlLayout.HitCanvas(new Vector2(card.X + 20f, card.Y - 5f), Height).Kind, Is.EqualTo(VolumeHitKind.Outside));
        }

        [Test]
        public void AWindowPointIsScaledToTheCanvasByTheFitOf1920By1080()
        {
            // A 960x540 window halves everything: the master dial's center is at half its canvas place.
            var centre = VolumeControlLayout.MeterCentre(VolumeMeter.Master, Height);

            var hit = VolumeControlLayout.Hit(centre / 2f, 960f, 540f, menuRailShown: false);

            Assert.That(hit.Kind, Is.EqualTo(VolumeHitKind.Meter));
            Assert.That(hit.Meter, Is.EqualTo(VolumeMeter.Master));
        }

        [Test]
        public void InATallerWindowTheCardStaysVerticallyCenteredInTheWindow()
        {
            // 1920x1440 fits at scale 1, so the canvas is 1440 tall and the card's middle is at y 720.
            var card = VolumeControlLayout.Card(VolumeControlLayout.CanvasHeight(1920f, 1440f));

            Assert.That(card.Y + card.Height / 2f, Is.EqualTo(720f).Within(0.01f));
            Assert.That(VolumeControlLayout.Hit(new Vector2(card.X + 5f, 720f), 1920f, 1440f, menuRailShown: false).Kind, Is.Not.EqualTo(VolumeHitKind.Outside));
        }

        [TestCase(1920f, 1080f)]
        [TestCase(1280f, 720f)]
        [TestCase(1440f, 1080f)]
        [TestCase(2160f, 1080f)]
        [TestCase(2560f, 1080f)]
        [TestCase(3840f, 1080f)]
        public void TheCardNeverCoversSongSelectsMenuRail(float windowWidth, float windowHeight)
        {
            var (scale, offsetX, offsetY) = VeldridRenderer.Letterbox(windowWidth, windowHeight, 1920f, 1080f);
            for (int i = 0; i < MenuRail.Entries.Count; i++)
            {
                var button = MenuRail.EntryRect(i, MenuRailStyle.IconsAndLabels, 1080f);
                for (float x = button.X; x <= button.Right; x += 4f)
                {
                    var window = new Vector2((x + offsetX) * scale, (button.Y + button.Height / 2f + offsetY) * scale);
                    Assert.That(VolumeControlLayout.Hit(window, windowWidth, windowHeight, menuRailShown: true).Kind, Is.EqualTo(VolumeHitKind.Outside), $"{MenuRail.Entries[i].Label} at {x}");
                }
            }
        }

        [Test]
        public void TheCardLeavesTheWindowsEdgeOnlyForTheRail()
        {
            var atEdge = new Vector2(30f, 540f);

            Assert.That(VolumeControlLayout.Card(Height, VolumeControlLayout.CardLeft(1920f, menuRailShown: false)).X, Is.EqualTo(24f));
            Assert.That(VolumeControlLayout.Card(Height, VolumeControlLayout.CardLeft(1920f, menuRailShown: true)).X, Is.EqualTo(108f));
            Assert.That(VolumeControlLayout.Hit(atEdge, 1920f, 1080f, menuRailShown: false).Kind, Is.Not.EqualTo(VolumeHitKind.Outside));
            Assert.That(VolumeControlLayout.Hit(atEdge, 1920f, 1080f, menuRailShown: true).Kind, Is.EqualTo(VolumeHitKind.Outside));
        }

        [Test]
        public void AnEmptyWindowHitsNothing()
        {
            Assert.That(VolumeControlLayout.Hit(new Vector2(30f, 500f), 0f, 0f, menuRailShown: false).Kind, Is.EqualTo(VolumeHitKind.Outside));
        }

        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(33, 1)]
        [TestCase(34, 2)]
        [TestCase(66, 2)]
        [TestCase(67, 3)]
        [TestCase(100, 3)]
        public void TheMuteSpeakerShowsAWavePerThirdOfTheMasterLevel(int level, int waves)
        {
            Assert.That(VolumeControlView.WavesFor(level), Is.EqualTo(waves));
        }
    }
}
