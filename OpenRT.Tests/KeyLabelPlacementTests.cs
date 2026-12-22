using System.Numerics;
using NUnit.Framework;
using OpenRT.Gameplay;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeyLabelPlacementTests
    {
        private static readonly string[] ShapeIds = { "circle", "rounded_square", "heart", "star", "hexagon", "diamond", "triangle", "triangle_flipped", "square", "donut" };

        private static float IndexOf(string shape) => new SkinVisual { ShapeType = shape }.GetShapeTypeIndex();

        [TestCase("circle")]
        [TestCase("rounded_square")]
        [TestCase("hexagon")]
        [TestCase("diamond")]
        [TestCase("star")]
        [TestCase("square")]
        [TestCase("donut")]
        public void ShapesSymmetricAboutTheKeyCentreKeepTheLabelThere(string shape)
        {
            Assert.That(KeyGeometry.LabelSpotOf(IndexOf(shape)).CentreY, Is.EqualTo(0f));
            Assert.That(KeyGeometry.LabelCentre(new Vector2(100f, 50f), 40f, IndexOf(shape)), Is.EqualTo(new Vector2(100f, 50f)));
        }

        [TestCase("heart", 1)]
        [TestCase("triangle", 1)]
        [TestCase("triangle_flipped", -1)]
        public void ShapesWhoseBulkIsOffCentreMoveTheLabelByTheirRadius(string shape, int direction)
        {
            float shapeIndex = IndexOf(shape);
            float offset = KeyGeometry.LabelSpotOf(shapeIndex).CentreY;
            Assert.That(System.Math.Sign(offset), Is.EqualTo(direction), "screen y grows downward, so a lowered label has a positive offset");

            var moved = KeyGeometry.LabelCentre(new Vector2(100f, 50f), 40f, shapeIndex);
            Assert.That(moved.X, Is.EqualTo(100f));
            Assert.That(moved.Y, Is.EqualTo(50f + offset * 40f).Within(1e-4));
        }

        [Test]
        public void TheTriangleTurnedHalfATurnIsTheTrianglesMirrorImage()
        {
            var upright = KeyGeometry.LabelSpotOf(IndexOf("triangle"));
            var flipped = KeyGeometry.LabelSpotOf(IndexOf("triangle_flipped"));
            Assert.That(flipped.CentreY, Is.EqualTo(-upright.CentreY));
            Assert.That(flipped.FitRadius, Is.EqualTo(upright.FitRadius));
            Assert.That(IndexOf("triangle_flipped"), Is.Not.EqualTo(IndexOf("triangle")));
        }

        [Test]
        public void EveryShapeHasALabelCircleInsideItsDrawnRadius()
        {
            foreach (string shape in ShapeIds)
            {
                var spot = KeyGeometry.LabelSpotOf(IndexOf(shape));
                Assert.That(spot.FitRadius, Is.InRange(0.3f, 1f), shape);
                Assert.That(System.Math.Abs(spot.CentreY) + spot.FitRadius, Is.LessThanOrEqualTo(1.1f).Within(1e-4), $"{shape}: the label circle stays within the quad, which spans 1.09 radii from the centre");
            }
        }

        [Test]
        public void AnUnknownShapeIsLabelledLikeACircle()
        {
            Assert.That(KeyGeometry.LabelSpotOf(0f), Is.EqualTo(KeyGeometry.LabelSpotOf(IndexOf("circle"))));
            Assert.That(KeyGeometry.LabelSpotOf(42f), Is.EqualTo(KeyGeometry.LabelSpotOf(IndexOf("circle"))));
        }

        [Test]
        public void ALabelThatFitsIsNotShrunk()
        {
            Assert.That(KeyGeometry.LabelFitScale(30f, 22f, 64f, IndexOf("circle")), Is.EqualTo(1f));
            Assert.That(KeyGeometry.LabelFitScale(30f, 22f, 64f, IndexOf("triangle")), Is.EqualTo(1f));
        }

        [TestCase("heart")]
        [TestCase("triangle")]
        [TestCase("triangle_flipped")]
        [TestCase("star")]
        [TestCase("diamond")]
        [TestCase("circle")]
        public void ALargeLabelIsShrunkUntilItsCornersAreInsideTheLabelCircle(string shape)
        {
            float shapeIndex = IndexOf(shape);
            const float radius = 64f;
            float scale = KeyGeometry.LabelFitScale(120f, 90f, radius, shapeIndex);
            Assert.That(scale, Is.LessThan(1f));

            float halfDiagonal = 0.5f * System.MathF.Sqrt(120f * 120f + 90f * 90f) * scale;
            float room = KeyGeometry.LabelFitMargin * KeyGeometry.LabelSpotOf(shapeIndex).FitRadius * radius;
            Assert.That(halfDiagonal, Is.EqualTo(room).Within(1e-3), "shrunk to exactly the room, no more");
        }

        [Test]
        public void NarrowShapesShrinkALabelMoreThanWideOnes()
        {
            float Scale(string shape) => KeyGeometry.LabelFitScale(100f, 75f, 64f, IndexOf(shape));
            Assert.That(Scale("star"), Is.LessThan(Scale("heart")));
            Assert.That(Scale("heart"), Is.LessThan(Scale("triangle")));
            Assert.That(Scale("triangle"), Is.LessThan(Scale("diamond")));
            Assert.That(Scale("diamond"), Is.LessThan(Scale("hexagon")));
            Assert.That(Scale("hexagon"), Is.LessThan(Scale("circle")));
        }

        [TestCase("heart")]
        [TestCase("triangle")]
        [TestCase("triangle_flipped")]
        [TestCase("star")]
        public void APressedKeyShrinksItsLabelByTheSameFractionAsTheKeyAtRest(string shape)
        {
            // The press animation scales the key's radius and the label's ink alike, so the fit must not change during it.
            float shapeIndex = IndexOf(shape);
            float rest = KeyGeometry.LabelFitScale(50f, 38f, 64f, shapeIndex);
            float pressed = KeyGeometry.LabelFitScale(50f * 0.9f, 38f * 0.9f, 64f * 0.9f, shapeIndex);
            Assert.That(pressed, Is.EqualTo(rest).Within(1e-5));
        }

        [Test]
        public void ThePressedLabelCentreMovesWithThePressedRadius()
        {
            float triangle = IndexOf("triangle");
            var key = new Vector2(200f, 300f);
            float restDrop = KeyGeometry.LabelCentre(key, 64f, triangle).Y - key.Y;
            float pressedDrop = KeyGeometry.LabelCentre(key, 64f * 0.9f, triangle).Y - key.Y;
            Assert.That(pressedDrop, Is.EqualTo(restDrop * 0.9f).Within(1e-4));
        }

        [TestCase(0f, 10f, 64f)]
        [TestCase(10f, 0f, 64f)]
        [TestCase(10f, 10f, 0f)]
        [TestCase(10f, 10f, -3f)]
        public void AnEmptyBoxOrNoRadiusLeavesTheLabelAlone(float width, float height, float radius)
        {
            Assert.That(KeyGeometry.LabelFitScale(width, height, radius, IndexOf("heart")), Is.EqualTo(1f));
        }

        [TestCase("W", true)]
        [TestCase("M", true)]
        [TestCase("Q", true)]
        [TestCase("7", true)]
        [TestCase("[ SPACE ]", true)]
        [TestCase(";", false)]
        [TestCase(",", false)]
        [TestCase(".", false)]
        [TestCase("/", false)]
        [TestCase("w", false)]
        [TestCase("-", false)]
        public void OnlyCapitalsAndDigitsSitByCapitalHeight(string label, bool byCapital)
        {
            Assert.That(KeyGeometry.LabelUsesCapitalHeight(label), Is.EqualTo(byCapital));
        }

        [Test]
        public void ACapitalLabelIsCentredByCapitalHeightAndItsInk()
        {
            // A "Q" whose tail runs below the baseline: its ink box reaches 30, the capital letters' box ends at 26.
            var ink = new InkBox(4f, 6f, 24f, 30f);
            var box = KeyGeometry.LabelBox("Q", ink, (6f, 26f));
            Assert.That(box, Is.EqualTo(new InkBox(4f, 6f, 24f, 26f)));
            Assert.That(KeyGeometry.LabelCentreInTexture(box), Is.EqualTo(new Vector2(14f, 16f)));
        }

        [Test]
        public void APunctuationLabelIsCentredByItsInk()
        {
            // A comma sits low in its line: its ink is far below the capital letters' middle.
            var ink = new InkBox(5f, 22f, 8f, 30f);
            var box = KeyGeometry.LabelBox(",", ink, (6f, 26f));
            Assert.That(box, Is.EqualTo(ink));
            Assert.That(KeyGeometry.LabelCentreInTexture(box), Is.EqualTo(new Vector2(6.5f, 26f)));
        }

        [Test]
        public void TheLabelBoxIsTheSizeTheFitIsTakenFrom()
        {
            var box = KeyGeometry.LabelBox("W", new InkBox(3f, 5f, 33f, 30f), (7f, 28f));
            Assert.That(box.Width, Is.EqualTo(30f));
            Assert.That(box.Height, Is.EqualTo(21f));
        }
    }
}
