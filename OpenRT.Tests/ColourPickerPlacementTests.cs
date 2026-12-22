using System;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>Where a colour picker's panel opens beside the colour control it was opened from.</summary>
    [TestFixture]
    public class ColourPickerPlacementTests
    {
        private const float Width = 298f;
        private const float Height = 424f;
        private const float Growth = 30f;

        private static readonly ColourPickerLimits Flat = ColourPickerLimits.ForStandardCanvas(margin: 40f, lip: 0f);
        private static readonly ColourPickerLimits Keycap = ColourPickerLimits.ForStandardCanvas(margin: 40f, lip: 6f);

        private static Vector2 Place(RectangleF anchor, ColourPickerLimits limits) =>
            ColourPickerPlacement.Place(anchor, Width, Height, Growth, limits);

        [Test]
        public void ItOpensLeftWhenTheLeftSideHasMoreRoom()
        {
            var anchor = new RectangleF(1400f, 500f, 220f, 40f);

            var origin = Place(anchor, Flat);

            Assert.That(origin.X, Is.EqualTo(1400f - 8f - Width));
        }

        [Test]
        public void ItOpensRightWhenTheRightSideHasMoreRoom()
        {
            var anchor = new RectangleF(60f, 500f, 220f, 40f);

            var origin = Place(anchor, Flat);

            Assert.That(origin.X, Is.EqualTo(280f + 8f));
        }

        [Test]
        public void ItOpensRightWhenBothSidesHaveTheSameRoom()
        {
            var anchor = new RectangleF(860f, 500f, 200f, 40f);

            var origin = Place(anchor, Flat);

            Assert.That(origin.X, Is.EqualTo(1060f + 8f));
        }

        [Test]
        public void TheLipWidensTheGapOnBothSides()
        {
            var left = Place(new RectangleF(1400f, 500f, 220f, 40f), Keycap);
            var right = Place(new RectangleF(60f, 500f, 220f, 40f), Keycap);

            Assert.That(left.X, Is.EqualTo(1400f - 14f - Width));
            Assert.That(right.X, Is.EqualTo(280f + 14f));
        }

        [Test]
        public void ItIsCentredOnTheControlVertically()
        {
            var origin = Place(new RectangleF(1400f, 500f, 220f, 40f), Flat);

            Assert.That(origin.Y, Is.EqualTo(520f - Height / 2f));
        }

        [Test]
        public void ItStaysBelowTheTopMargin()
        {
            var origin = Place(new RectangleF(1400f, 10f, 220f, 40f), Flat);

            Assert.That(origin.Y, Is.EqualTo(40f));
        }

        [Test]
        public void ItStaysAboveTheKeyHintStripWithRoomForTheNoteRow()
        {
            var origin = Place(new RectangleF(1400f, 1000f, 220f, 40f), Flat);

            float bottomLimit = 1080f - 40f - 38f;
            Assert.That(origin.Y, Is.EqualTo(bottomLimit - Height - Growth));
        }

        [Test]
        public void TheLipCountsTowardTheBottomLimit()
        {
            var origin = Place(new RectangleF(1400f, 1000f, 220f, 40f), Keycap);

            float bottomLimit = 1080f - 40f - 38f;
            Assert.That(origin.Y + Height + Growth + 6f, Is.EqualTo(bottomLimit));
        }

        [Test]
        public void AControlAtTheCanvasEdgeKeepsThePanelInsideTheSideMargins()
        {
            var atRight = Place(new RectangleF(0f, 500f, 1900f, 40f), Flat);
            var atLeft = Place(new RectangleF(20f, 500f, 1900f, 40f), Flat);

            Assert.That(atRight.X, Is.EqualTo(1920f - 40f - Width));
            Assert.That(atLeft.X, Is.EqualTo(40f));
        }

        [Test]
        public void TheResultIsWholePixelsForAFractionalControl()
        {
            var origin = Place(new RectangleF(1400.4f, 500.3f, 220.2f, 39.7f), Flat);

            Assert.That(origin.X, Is.EqualTo(MathF.Round(origin.X)));
            Assert.That(origin.Y, Is.EqualTo(MathF.Round(origin.Y)));
        }

        [Test]
        public void RoundingNeverCrossesAFractionalLimit()
        {
            var limits = ColourPickerLimits.ForStandardCanvas(margin: 40.5f, lip: 0f);

            var top = Place(new RectangleF(1400f, 0f, 220f, 40f), limits);
            var bottom = Place(new RectangleF(1400f, 1050f, 220f, 40f), limits);

            Assert.That(top.Y, Is.GreaterThanOrEqualTo(40.5f));
            Assert.That(bottom.Y + Height + Growth, Is.LessThanOrEqualTo(limits.BottomLimit));
            Assert.That(top.Y, Is.EqualTo(MathF.Round(top.Y)));
            Assert.That(bottom.Y, Is.EqualTo(MathF.Round(bottom.Y)));
        }
    }
}
