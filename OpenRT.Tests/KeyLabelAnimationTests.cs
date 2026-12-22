using System.Numerics;
using NUnit.Framework;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeyLabelAnimationTests
    {
        private static readonly Vector2 Centre = new(300f, 200f);
        private const float RestRadius = 48f;
        private const float LabelPixels = 27f;

        private static float ShapeIndex(string shape) => new SkinVisual { ShapeType = shape }.GetShapeTypeIndex();

        // Every press scale a key has in a press followed by a release, one per millisecond of chart time.
        private static IEnumerable<float> AnimationScales()
        {
            for (int ms = 0; ms <= (int)KeyGeometry.PressShrinkMs; ms++) yield return KeyGeometry.PressScale(true, ms);
            for (int ms = 0; ms <= (int)KeyGeometry.ReleaseGrowMs; ms++) yield return KeyGeometry.PressScale(false, ms);
        }

        public static IEnumerable<TestCaseData> Labels() =>
            new[]
            {
                ("circle", "A", false), ("heart", "W", false), ("triangle", "M", false), ("hexagon", "[", false),
                ("star", "Space", false), ("rounded_square", "ENTER", true)
            }.Select(c => new TestCaseData(c.Item1, c.Item2, c.Item3).SetName($"{{m}}({c.Item1}, {c.Item2})"));

        [Test]
        public void TheRasterScaleIsOneOfTheTwoRestingScalesInEveryFrameOfTheAnimation()
        {
            foreach (float pressScale in AnimationScales())
            {
                var (raster, draw) = KeyGeometry.LabelRaster(pressScale);

                Assert.That(raster, Is.EqualTo(KeyGeometry.PressedRestScale).Or.EqualTo(1f), $"press scale {pressScale}");
                Assert.That(raster * draw, Is.EqualTo(pressScale).Within(1e-5), $"the drawn size is the key's");
                Assert.That(draw, Is.InRange(0.94f, 1.06f), "the texture is never stretched far");
            }
        }

        [Test]
        public void AKeyAtRestDrawsTheUnscaledTextureWhetherUpOrHeldDown()
        {
            Assert.That(KeyGeometry.LabelRaster(KeyGeometry.PressScale(false, 1000.0)), Is.EqualTo((1f, 1f)));
            Assert.That(KeyGeometry.LabelRaster(KeyGeometry.PressScale(true, 1000.0)), Is.EqualTo((KeyGeometry.PressedRestScale, 1f)));
            Assert.That(KeyGeometry.LabelRaster(KeyGeometry.PressScale(true, 0.0)), Is.EqualTo((1f, 1f)), "a press starts from the resting size");
            Assert.That(KeyGeometry.LabelRaster(KeyGeometry.PressScale(false, 0.0)), Is.EqualTo((KeyGeometry.PressedRestScale, 1f)), "a release starts from the held size");
            Assert.That(KeyGeometry.PressScale(true, 1000.0), Is.EqualTo(KeyGeometry.PressedRestScale), "the held scale is the one labels are rasterised at");
        }

        [Test]
        public void WithTheAnimationOffAHeldKeyKeepsItsRestingLabel()
        {
            Assert.That(KeyGeometry.LabelRaster(1f), Is.EqualTo((1f, 1f)));
        }

        [TestCaseSource(nameof(Labels))]
        public void EveryFrameOfThePressAndReleaseAsksForTheTextsOfTheTwoRestingScalesOnly(string shape, string label, bool isBox)
        {
            float shapeIdx = ShapeIndex(shape);
            var resting = new RecordingGlyphSource();
            foreach (float rest in new[] { 1f, KeyGeometry.PressedRestScale })
                VirtualKeyboardDrawable.PlaceKeyLabel(resting, label, shapeIdx, isBox, Centre, RestRadius, LabelPixels, rest, bold: true);
            var allowed = resting.TextRequests.Select(r => (r.Text, r.Size, r.Bold)).ToHashSet();

            var animated = new RecordingGlyphSource();
            foreach (float pressScale in AnimationScales())
                VirtualKeyboardDrawable.PlaceKeyLabel(animated, label, shapeIdx, isBox, Centre, RestRadius, LabelPixels, pressScale, bold: true);

            Assert.That(animated.TextRequests.Select(r => (r.Text, r.Size, r.Bold)).ToHashSet(), Is.SubsetOf(allowed));
            Assert.That(allowed.Count, Is.LessThanOrEqualTo(4), "a size for each resting scale, and a smaller fitted one for each");
        }

        [TestCaseSource(nameof(Labels))]
        public void ALabelAtRestHasTheSizeAndQuadOfThePlainPlacementAtItsPressScale(string shape, string label, bool isBox)
        {
            float shapeIdx = ShapeIndex(shape);
            foreach (float pressScale in new[] { 1f, KeyGeometry.PressScale(true, 1000.0) })
            {
                var glyphs = new RecordingGlyphSource();
                var placed = VirtualKeyboardDrawable.PlaceKeyLabel(glyphs, label, shapeIdx, isBox, Centre, RestRadius, LabelPixels, pressScale, bold: true);

                // The reference rasterises the label at the key's own size, font size and radius scaled by the press scale, and draws it unscaled.
                var reference = new RecordingGlyphSource();
                var expected = VirtualKeyboardDrawable.PlaceLabel(reference, label, shapeIdx, isBox, Centre, RestRadius * pressScale,
                    LabelPixels * pressScale * (isBox ? 0.55f : 1f), bold: true, drawScale: 1f);

                Assert.That(glyphs.TextRequests, Is.EqualTo(reference.TextRequests), $"press scale {pressScale}");
                Assert.That(placed.Rect, Is.EqualTo(expected.Rect), $"press scale {pressScale}");
            }
        }

        [TestCaseSource(nameof(Labels))]
        public void ALabelMidAnimationKeepsItsPlaceOnTheShrinkingKey(string shape, string label, bool isBox)
        {
            float shapeIdx = ShapeIndex(shape);
            foreach (float pressScale in new[] { 0.99f, 0.96f, 0.94f, 0.91f })
            {
                var glyphs = new RecordingGlyphSource();
                var placed = VirtualKeyboardDrawable.PlaceKeyLabel(glyphs, label, shapeIdx, isBox, Centre, RestRadius, LabelPixels, pressScale, bold: true);

                var (_, draw) = KeyGeometry.LabelRaster(pressScale);
                var box = KeyGeometry.LabelBox(label, placed.Glyph.Ink, placed.Glyph.Capital);
                var inkCentre = placed.Rect.TopLeft + KeyGeometry.LabelCentreInTexture(box) * draw;
                var target = isBox ? Centre : KeyGeometry.LabelCentre(Centre, RestRadius * pressScale, shapeIdx);

                Assert.That(inkCentre.X, Is.EqualTo(target.X).Within(1e-3), $"press scale {pressScale}");
                Assert.That(inkCentre.Y, Is.EqualTo(target.Y).Within(1e-3), $"press scale {pressScale}");
                Assert.That(placed.Rect.Width, Is.EqualTo(placed.Glyph.Width * draw).Within(1e-3));
                Assert.That(placed.Rect.Height, Is.EqualTo(placed.Glyph.Height * draw).Within(1e-3));
            }
        }
    }
}
