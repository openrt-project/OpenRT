using System.Numerics;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeyGeometryTests
    {
        private static VirtualKeyboardDrawable Keyboard(SkinManager skins, Vector2 canvas, float split = 0f, float keySize = 1f)
        {
            skins.KeySize.Value = keySize;
            skins.KeySpacing.Value = 1f;
            skins.RowSpacing.Value = 1f;
            skins.OffsetX.Value = 0f;
            skins.OffsetY.Value = 0f;
            skins.Split.Value = split;
            var keyboard = new VirtualKeyboardDrawable(skins);
            keyboard.UpdateLayout(canvas, Vector2.Zero);
            return keyboard;
        }

        [Test]
        public void TheDrawnRadiusIsHalfTheKeySizeLessOnePixelOfTheCanvas()
        {
            Assert.That(KeyGeometry.DrawnRadius(130f, 1f), Is.EqualTo(64f));
            Assert.That(KeyGeometry.DrawnRadius(65f, 0.5f), Is.EqualTo(32f));
            Assert.That(KeyGeometry.DrawnRadius(1f, 1f), Is.EqualTo(0f), "a key smaller than its inset has no radius, never a negative one");
        }

        [TestCase(1f, 0.46f)]
        [TestCase(2f, 0.46f)]
        [TestCase(5f, 0.46f)]
        [TestCase(9f, 0.5f)]
        public void TheShapeShaderDrawsAShapeToAFractionOfItsQuad(float shape, float extent)
        {
            Assert.That(KeyGeometry.ShapeExtent(shape), Is.EqualTo(extent));
            Assert.That(KeyGeometry.FillQuadSide(64f, shape) * extent, Is.EqualTo(64f).Within(1e-3), "the drawn shape reaches the radius");
        }

        [Test]
        public void AStrokeIsCentredOnTheRadiusLikeACanvasStroke()
        {
            var (side, thickness) = KeyGeometry.StrokeQuad(64f, 8f, 1f);

            // The band is twice the thickness wide and its outer edge is at the shape extent of the quad.
            Assert.That(side * 0.46f, Is.EqualTo(64f + 4f).Within(1e-3), "the outer edge is half a stroke outside the radius");
            Assert.That(2f * thickness * side, Is.EqualTo(8f).Within(1e-3), "the band is the stroke's width");

            var (squareSide, _) = KeyGeometry.StrokeQuad(64f, 8f, 9f);
            Assert.That(squareSide * 0.5f, Is.EqualTo(68f).Within(1e-3), "squares reach the quad's edge, so the same stroke needs a smaller quad");
        }

        [Test]
        public void AVeryThickStrokeOnATinyShapeIsCapped()
        {
            var (_, thickness) = KeyGeometry.StrokeQuad(1f, 40f, 1f);
            Assert.That(thickness, Is.EqualTo(0.2f));
        }

        [Test]
        public void TheSplitMovesTheLeftHandLeftAndTheRightHandRightByHalfItsGapInKeyPitches()
        {
            Assert.That(KeyGeometry.SplitShift(2f, 145f, 0), Is.EqualTo(-145f));
            Assert.That(KeyGeometry.SplitShift(2f, 145f, 4), Is.EqualTo(-145f));
            Assert.That(KeyGeometry.SplitShift(2f, 145f, 5), Is.EqualTo(145f));
            Assert.That(KeyGeometry.SplitShift(2f, 145f, 9), Is.EqualTo(145f));
            Assert.That(KeyGeometry.SplitShift(0f, 145f, 5), Is.EqualTo(0f));
        }

        [TestCase(1920f, 1080f)]
        [TestCase(960f, 540f)]
        [TestCase(2560f, 1440f)]
        public void TheSplitOpensTheGapByThatManyKeyPitchesAtAnyCanvasSize(float width, float height)
        {
            var skins = new SkinManager("TestSkins");
            float pitch = 145f * (width / 1920f);

            var plain = Keyboard(skins, new Vector2(width, height)).Keys;
            var split = Keyboard(skins, new Vector2(width, height), split: 2f).Keys;

            float plainGap = plain["Y"].Position.X - plain["T"].Position.X;
            float splitGap = split["Y"].Position.X - split["T"].Position.X;
            Assert.That(plainGap, Is.EqualTo(pitch).Within(1e-2));
            Assert.That(splitGap - plainGap, Is.EqualTo(2f * pitch).Within(1e-2));
            // The hands move as a whole: keys within one hand keep their spacing.
            Assert.That(split["W"].Position.X - split["Q"].Position.X, Is.EqualTo(pitch).Within(1e-2));
            Assert.That(split["U"].Position.X - split["Y"].Position.X, Is.EqualTo(pitch).Within(1e-2));
        }

        [Test]
        public void AKeysDrawnRadiusFollowsItsSizeAndTheCanvas()
        {
            var skins = new SkinManager("TestSkins");

            Assert.That(Keyboard(skins, new Vector2(1920f, 1080f)).GetKeyRadius("q"), Is.EqualTo(64f).Within(1e-3));
            Assert.That(Keyboard(skins, new Vector2(960f, 540f)).GetKeyRadius("Q"), Is.EqualTo(32f).Within(1e-3));
            Assert.That(Keyboard(skins, new Vector2(1920f, 1080f), keySize: 2f).GetKeyRadius("q"), Is.EqualTo(129f).Within(1e-3));
        }

        [Test]
        public void TheSpaceBarsRingsFollowItsShorterSide()
        {
            var skins = new SkinManager("TestSkins");
            var keyboard = new VirtualKeyboardDrawable(skins);
            keyboard.ConfigureKeysForBeatmap(new[] { new OpenRT.Beatmaps.HitNote { Key = "SPACE", StartTime = OpenRT.Beatmaps.ChartTime.FromMilliseconds(1000), TypeString = "tap" } });
            skins.KeySize.Value = 1f;
            keyboard.UpdateLayout(new Vector2(1920f, 1080f), Vector2.Zero);

            Assert.That(keyboard.GetKeyRadius(" "), Is.EqualTo(0.3f * 130f).Within(1e-3));
        }

        [Test]
        public void APressedKeyShrinksToNinetyPercentOverFiftyMilliseconds()
        {
            Assert.That(KeyGeometry.PressScale(true, 0), Is.EqualTo(1f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(true, 25), Is.EqualTo(0.95f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(true, 50), Is.EqualTo(0.9f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(true, 5000), Is.EqualTo(0.9f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(true, -30), Is.EqualTo(1f).Within(1e-6), "a clock that ran backwards counts as the press instant");
        }

        [Test]
        public void AReleasedKeyGrowsBackFromNinetyPercentOverAHundredMilliseconds()
        {
            Assert.That(KeyGeometry.PressScale(false, 0), Is.EqualTo(0.9f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(false, 50), Is.EqualTo(0.95f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(false, 100), Is.EqualTo(1f).Within(1e-6));
            Assert.That(KeyGeometry.PressScale(false, double.PositiveInfinity), Is.EqualTo(1f).Within(1e-6));
        }

        [Test]
        public void AHitGlowStartsAtTheSettingAndFallsLinearlyToNothing()
        {
            Assert.That(KeyGeometry.HitGlowBlur(0, 150, 80f), Is.EqualTo(80f).Within(1e-4));
            Assert.That(KeyGeometry.HitGlowBlur(75, 150, 80f), Is.EqualTo(40f).Within(1e-4));
            Assert.That(KeyGeometry.HitGlowBlur(120, 150, 100f), Is.EqualTo(20f).Within(1e-4));
            Assert.That(KeyGeometry.HitGlowBlur(150, 150, 80f), Is.EqualTo(0f));
            Assert.That(KeyGeometry.HitGlowBlur(5000, 150, 80f), Is.EqualTo(0f));
            Assert.That(KeyGeometry.HitGlowBlur(-30, 150, 80f), Is.EqualTo(80f).Within(1e-4), "a clock that ran backwards counts as the hit instant");
        }

        [Test]
        public void AHitGlowIsGoneOnceItsBlurIsDownToOne()
        {
            // The game draws a hit glow only while its value is above 1.
            Assert.That(KeyGeometry.HitGlowBlur(99.5, 100, 100f), Is.EqualTo(0f));
            Assert.That(KeyGeometry.HitGlowBlur(98, 100, 100f), Is.EqualTo(2f).Within(1e-4));
            Assert.That(KeyGeometry.HitGlowBlur(0, 100, 1f), Is.EqualTo(0f), "a setting of 1% never rises above the threshold");
        }

        [Test]
        public void AHitGlowSettingOfZeroOrAnEmptyDurationDrawsNothing()
        {
            Assert.That(KeyGeometry.HitGlowBlur(0, 150, 0f), Is.EqualTo(0f));
            Assert.That(KeyGeometry.HitGlowBlur(0, 0, 80f), Is.EqualTo(0f));
            Assert.That(KeyGeometry.HitGlowBlur(0, 150, float.NaN), Is.EqualTo(0f));
        }

        [Test]
        public void TheKeyboardFadesAKeysHitGlowOverItsDurationAndTheNewestHitWins()
        {
            var skins = new SkinManager("TestSkins");
            skins.HitGlowIntensity.Value = 80f;
            var keyboard = Keyboard(skins, new Vector2(1920f, 1080f));
            var red = new Colour4(1f, 0f, 0f, 1f);
            var green = new Colour4(0f, 1f, 0f, 1f);

            keyboard.Update(1000, 16);
            keyboard.ShowHitGlow("Q", red, 150);
            keyboard.Update(1000, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(80f).Within(1e-3));
            keyboard.Update(1075, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(40f).Within(1e-3));
            Assert.That(keyboard.Keys["W"].HitGlowBlur, Is.EqualTo(0f), "other keys stay dark");

            keyboard.ShowHitGlow("Q", green, 150);
            Assert.That(keyboard.Keys["Q"].HitGlow!.Colour, Is.EqualTo(green));
            keyboard.Update(1075, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(80f).Within(1e-3), "a second hit restarts the glow");

            keyboard.Update(1300, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(0f));
        }

        [Test]
        public void AHitGlowSettingOfZeroCreatesNoGlowAndClearingEndsOne()
        {
            var skins = new SkinManager("TestSkins");
            skins.HitGlowIntensity.Value = 0f;
            var keyboard = Keyboard(skins, new Vector2(1920f, 1080f));

            keyboard.ShowHitGlow("Q", Colour4.White, 150);
            Assert.That(keyboard.Keys["Q"].HitGlow, Is.Null);

            skins.HitGlowIntensity.Value = 80f;
            keyboard.ShowHitGlow("Q", Colour4.White, 150);
            keyboard.Update(0, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.GreaterThan(0f));

            keyboard.ClearHitGlows();
            keyboard.Update(0, 16);
            Assert.That(keyboard.Keys["Q"].HitGlow, Is.Null);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(0f));
        }

        [Test]
        public void AHitInANewPlaysFirstTickFadesFromTheNewClock()
        {
            var skins = new SkinManager("TestSkins");
            skins.HitGlowIntensity.Value = 80f;
            var keyboard = Keyboard(skins, new Vector2(1920f, 1080f));

            // The last play ended a minute in; the next play's first hit is judged before the keyboard sees the new clock.
            keyboard.Update(60_000, 16);
            keyboard.ShowHitGlow("Q", Colour4.White, 150);

            keyboard.Update(0, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.GreaterThan(0f));
            keyboard.Update(200, 16);
            Assert.That(keyboard.Keys["Q"].HitGlowBlur, Is.EqualTo(0f), "the glow ends 150 ms after the new clock's start");
        }

        [Test]
        public void TheKeyboardAnimatesKeysInChartTimeOnlyWhenTheSettingIsOn()
        {
            var skins = new SkinManager("TestSkins");
            var keyboard = Keyboard(skins, new Vector2(1920f, 1080f));

            skins.KeyPressAnimation.Value = true;
            keyboard.Update(1000, 16);
            Assert.That(keyboard.Keys["Q"].PressScale, Is.EqualTo(1f), "a key never touched rests at full size");

            keyboard.PressKey("Q");
            keyboard.Update(1025, 16);
            Assert.That(keyboard.Keys["Q"].PressScale, Is.EqualTo(0.95f).Within(1e-6));
            keyboard.Update(1200, 16);
            Assert.That(keyboard.Keys["Q"].PressScale, Is.EqualTo(0.9f).Within(1e-6));

            keyboard.ReleaseKey("Q");
            keyboard.Update(1250, 16);
            Assert.That(keyboard.Keys["Q"].PressScale, Is.EqualTo(0.95f).Within(1e-6), "a release is stamped at the last update, 50 ms back");
            keyboard.Update(1400, 16);
            Assert.That(keyboard.Keys["Q"].PressScale, Is.EqualTo(1f).Within(1e-6));

            skins.KeyPressAnimation.Value = false;
            keyboard.PressKey("W");
            keyboard.Update(1500, 16);
            keyboard.Update(1600, 16);
            Assert.That(keyboard.Keys["W"].PressScale, Is.EqualTo(1f));
        }

        [Test]
        public void APressedKeyIsOpaqueAndAnIdleKeyBrightensWithItsApproach()
        {
            Assert.That(KeyGeometry.KeyAlpha(pressed: true, 0.3f, 0f), Is.EqualTo(1f));
            Assert.That(KeyGeometry.KeyAlpha(pressed: false, 0.3f, 0f), Is.EqualTo(0.3f).Within(1e-6));
            Assert.That(KeyGeometry.KeyAlpha(pressed: false, 0.5f, 0.5f), Is.EqualTo(0.75f).Within(1e-6));
            Assert.That(KeyGeometry.KeyAlpha(pressed: false, 0.5f, 1f), Is.EqualTo(1f).Within(1e-6));
            Assert.That(KeyGeometry.KeyAlpha(pressed: false, 0f, 0.2f), Is.EqualTo(0.2f).Within(1e-6));
        }
    }
}
