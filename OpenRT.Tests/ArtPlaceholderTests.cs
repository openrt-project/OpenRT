using NUnit.Framework;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ArtPlaceholderTests
    {
        [Test]
        public void TheSeedOfASongIsAStableHashOfItsTitleAndArtist()
        {
            // FNV-1a over "Alpha\nBeta", worked out by hand: a runtime hash code would change from one start to the next.
            Assert.That(ArtPlaceholder.SeedOf("Alpha", "Beta"), Is.EqualTo(1934508489u));
            Assert.That(ArtPlaceholder.SeedOf("Alpha", "Beta"), Is.EqualTo(ArtPlaceholder.SeedOf("Alpha", "Beta")));
        }

        [Test]
        public void TheTitleAndArtistAreNotInterchangeable()
        {
            Assert.That(ArtPlaceholder.SeedOf("Alpha", "Beta"), Is.Not.EqualTo(ArtPlaceholder.SeedOf("Beta", "Alpha")));
            Assert.That(ArtPlaceholder.SeedOf("AlphaBeta", ""), Is.Not.EqualTo(ArtPlaceholder.SeedOf("Alpha", "Beta")));
        }

        [Test]
        public void TheSameSongGivesTheSameColoursAtTheSameTime()
        {
            uint seed = ArtPlaceholder.SeedOf("Alpha", "Beta");

            Assert.That(ArtPlaceholder.TintOf(seed, 2.5, light: true), Is.EqualTo(ArtPlaceholder.TintOf(seed, 2.5, light: true)));
        }

        [Test]
        public void DifferentSongsGiveDifferentColours()
        {
            var first = ArtPlaceholder.TintOf(ArtPlaceholder.SeedOf("Alpha", "Beta"), 0.0, light: true);
            var second = ArtPlaceholder.TintOf(ArtPlaceholder.SeedOf("Gamma", "Delta"), 0.0, light: true);

            Assert.That(second.TopLeft, Is.Not.EqualTo(first.TopLeft));
            Assert.That(second.TopRight, Is.Not.EqualTo(first.TopRight));
        }

        [Test]
        public void TheLightTintIsPaleAndTheDarkTintIsDeep()
        {
            uint seed = ArtPlaceholder.SeedOf("Alpha", "Beta");
            var light = ArtPlaceholder.TintOf(seed, 0.0, light: true);
            var dark = ArtPlaceholder.TintOf(seed, 0.0, light: false);

            Assert.That(UiColourMath.Luminance(light.TopLeft), Is.GreaterThan(UiColourMath.Luminance(dark.TopLeft) + 0.2f));
            Assert.That(UiColourMath.Luminance(light.BottomRight), Is.GreaterThan(UiColourMath.Luminance(dark.BottomRight) + 0.1f));
        }

        [Test]
        public void TheTintIsLighterAtTheTopThanAtTheBottomAndHasTwoHues()
        {
            uint seed = ArtPlaceholder.SeedOf("Alpha", "Beta");
            foreach (bool light in new[] { true, false })
            {
                var tint = ArtPlaceholder.TintOf(seed, 0.0, light);

                Assert.That(UiColourMath.Luminance(tint.TopLeft), Is.GreaterThan(UiColourMath.Luminance(tint.BottomLeft)), $"light={light}: the shade darkens toward the bottom");
                Assert.That(UiColourMath.Luminance(tint.TopRight), Is.GreaterThan(UiColourMath.Luminance(tint.BottomRight)), $"light={light}");
                Assert.That(tint.TopLeft, Is.Not.EqualTo(tint.TopRight), $"light={light}: the left and right hues differ");
            }
        }

        [Test]
        public void TheTintHasNoTransparency()
        {
            var tint = ArtPlaceholder.TintOf(ArtPlaceholder.SeedOf("Alpha", "Beta"), 1.0, light: false);

            Assert.That(new[] { tint.TopLeft.A, tint.TopRight.A, tint.BottomLeft.A, tint.BottomRight.A }, Is.All.EqualTo(1f));
        }

        [Test]
        public void TheHuesDriftAndComeBackAfterOneLoop()
        {
            uint seed = ArtPlaceholder.SeedOf("Alpha", "Beta");
            var start = ArtPlaceholder.TintOf(seed, 0.0, light: true);

            Assert.That(ArtPlaceholder.TintOf(seed, ArtPlaceholder.HueLoopSeconds / 4.0, light: true), Is.Not.EqualTo(start), "a quarter loop in, the hues have moved");
            Assert.That(ArtPlaceholder.TintOf(seed, ArtPlaceholder.HueLoopSeconds, light: true), Is.EqualTo(start), "one loop later, they are back");
        }

        [Test]
        public void TheHueLoopIsSlow()
        {
            Assert.That(ArtPlaceholder.HueLoopSeconds, Is.EqualTo(6.0));
        }

        [Test]
        public void TheBandCrossesTheArtOverTheSweepTimeThenRests()
        {
            Assert.That(ArtPlaceholder.BandPhase(0.0), Is.EqualTo(0f));
            Assert.That(ArtPlaceholder.BandPhase(ArtPlaceholder.BandSweepSeconds / 2.0), Is.EqualTo(0.5f).Within(1e-6f));
            Assert.That(ArtPlaceholder.BandPhase(ArtPlaceholder.BandSweepSeconds + 0.01), Is.Null, "the band rests after a sweep");
            Assert.That(ArtPlaceholder.BandPhase(ArtPlaceholder.BandSweepSeconds + ArtPlaceholder.BandPauseSeconds - 0.01), Is.Null);
        }

        [Test]
        public void TheBandSweepsAgainAfterThePause()
        {
            double cycle = ArtPlaceholder.BandSweepSeconds + ArtPlaceholder.BandPauseSeconds;

            Assert.That(ArtPlaceholder.BandPhase(cycle + 0.4), Is.EqualTo(ArtPlaceholder.BandPhase(0.4)).Within(1e-5f));
            Assert.That(ArtPlaceholder.BandPhase(-0.4), Is.Null, "a clock before zero counts back from the end of the cycle, which is the pause");
        }

        [Test]
        public void TheBandSweepIsAboutOneAndAHalfSeconds()
        {
            Assert.That(ArtPlaceholder.BandSweepSeconds, Is.EqualTo(1.6));
        }

        [Test]
        public void TheHandOverStartsAtTheArtAloneBehindTheFullPlaceholder()
        {
            Assert.That(ArtPlaceholder.HandOverProgress(0.0), Is.EqualTo(0f));
            Assert.That(ArtPlaceholder.HandOverOpacity(0.0), Is.EqualTo(1f));
        }

        [Test]
        public void TheHandOverIsDoneAfter150Milliseconds()
        {
            Assert.That(ArtPlaceholder.HandOverSeconds, Is.EqualTo(0.15));
            Assert.That(ArtPlaceholder.HandOverProgress(0.15), Is.EqualTo(1f));
            Assert.That(ArtPlaceholder.HandOverOpacity(0.15), Is.EqualTo(0f));
            Assert.That(ArtPlaceholder.HandOverProgress(5.0), Is.EqualTo(1f), "it stays done");
        }

        [Test]
        public void TheHandOverFollowsASmoothstep()
        {
            Assert.That(ArtPlaceholder.HandOverProgress(0.075), Is.EqualTo(0.5f).Within(1e-6f), "halfway through, halfway across");
            // Smoothstep of a quarter is 0.15625 and of three quarters is 0.84375: slow at both ends.
            Assert.That(ArtPlaceholder.HandOverProgress(0.15 * 0.25), Is.EqualTo(0.15625f).Within(1e-5f));
            Assert.That(ArtPlaceholder.HandOverProgress(0.15 * 0.75), Is.EqualTo(0.84375f).Within(1e-5f));
        }

        [Test]
        public void TheHandOverNeverGoesBackwards()
        {
            Assert.That(ArtPlaceholder.HandOverProgress(-1.0), Is.EqualTo(0f), "a clock set back leaves the placeholder whole");

            float last = 0f;
            for (int step = 0; step <= 150; step++)
            {
                float progress = ArtPlaceholder.HandOverProgress(step / 1000.0);
                Assert.That(progress, Is.GreaterThanOrEqualTo(last));
                last = progress;
            }
        }
    }
}
