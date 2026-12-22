using System;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The song tint shown where map art is not ready: a soft horizontal gradient from two hues taken from a stable hash of the
    /// song, with a vertical shade for depth, pale on a light interface and deep on a dark one. While the art loads the hues
    /// drift slowly and a light band sweeps across, then pauses; a song with no art shows the same tint still, without the
    /// band, because the band means "loading". Everything is computed from the clock, so a placeholder creates no texture and
    /// draws no text: at most two quads (one while the band rests), batched with the white-pixel fills around them.
    /// </summary>
    public static class ArtPlaceholder
    {
        /// <summary>Seconds for the hues to swing out and back once.</summary>
        public const double HueLoopSeconds = 6.0;

        /// <summary>Seconds the band takes to cross the art.</summary>
        public const double BandSweepSeconds = 1.6;

        /// <summary>Seconds the band rests, off the art, between two sweeps.</summary>
        public const double BandPauseSeconds = 1.0;

        /// <summary>Seconds the placeholder takes to fade off art that has arrived.</summary>
        public const double HandOverSeconds = 0.15;

        // How far the two hues swing from the song's own, in degrees; they swing in opposite directions.
        private const float HueSwingDegrees = 16f;

        // A face brighter than this reads as a light interface.
        private const float LightFaceLuminance = 0.4f;

        /// <summary>The four corner colours of the tint: the horizontal gradient with the vertical shade already mixed in.</summary>
        public readonly record struct Tint(Colour4 TopLeft, Colour4 TopRight, Colour4 BottomLeft, Colour4 BottomRight);

        /// <summary>
        /// A stable 32-bit hash of the song (FNV-1a over its title and artist). The runtime's string hash differs from process
        /// to process, which would give a song a new look on every start.
        /// </summary>
        public static uint SeedOf(string title, string artist)
        {
            uint hash = 2166136261u;
            foreach (char c in title + "\n" + artist)
            {
                hash = (hash ^ c) * 16777619u;
            }
            return hash;
        }

        /// <summary>
        /// The tint of a song at <paramref name="seconds"/>. Its two hues start a fixed distance apart, swing by a few degrees
        /// once per <see cref="HueLoopSeconds"/>, and are drawn pale (<paramref name="light"/>) or deep. The shade over the
        /// gradient (white fading to black) is mixed into each corner, which the shader's blend across the quad then
        /// reproduces, so one quad carries both.
        /// </summary>
        public static Tint TintOf(uint seed, double seconds, bool light)
        {
            float hueA = seed % 360u;
            float hueB = hueA + 40f + (seed >> 9) % 40u;
            double phase = seconds / HueLoopSeconds;
            phase -= Math.Floor(phase);
            float drift = HueSwingDegrees * MathF.Sin((float)(phase * 2.0 * Math.PI));
            var left = UiColourMath.FromHsl(hueA + drift, light ? 0.55f : 0.42f, light ? 0.80f : 0.30f);
            var right = UiColourMath.FromHsl(hueB - drift, light ? 0.55f : 0.42f, light ? 0.66f : 0.20f);

            var topShade = new Colour4(1f, 1f, 1f, light ? 0.20f : 0.05f);
            var bottomShade = new Colour4(0f, 0f, 0f, light ? 0.07f : 0.22f);
            return new Tint(UiPainter.Over(topShade, left), UiPainter.Over(topShade, right), UiPainter.Over(bottomShade, left), UiPainter.Over(bottomShade, right));
        }

        /// <summary>
        /// How far the band has crossed the art at <paramref name="seconds"/>, from 0 (entering) to 1 (gone); null while it rests.
        /// </summary>
        public static float? BandPhase(double seconds)
        {
            double cycle = BandSweepSeconds + BandPauseSeconds;
            double at = seconds - Math.Floor(seconds / cycle) * cycle;
            return at < BandSweepSeconds ? (float)(at / BandSweepSeconds) : null;
        }

        /// <summary>
        /// How far the hand-over has gone <paramref name="elapsedSeconds"/> after the art arrived: 0 at the start, 1 from
        /// <see cref="HandOverSeconds"/> on, eased by smoothstep so the fade starts and ends gently.
        /// </summary>
        public static float HandOverProgress(double elapsedSeconds)
        {
            float t = (float)Math.Clamp(elapsedSeconds / HandOverSeconds, 0.0, 1.0);
            return t * t * (3f - 2f * t);
        }

        /// <summary>The opacity of the placeholder over art that arrived <paramref name="elapsedSeconds"/> ago.</summary>
        public static float HandOverOpacity(double elapsedSeconds) => 1f - HandOverProgress(elapsedSeconds);

        /// <summary>
        /// Draws the placeholder filling <paramref name="rect"/>, clipped to the corner <paramref name="radius"/> of the art it
        /// stands for. The colours follow the interface's panel face, not the row's, so a song looks the same on a selected and
        /// an unselected row.
        /// </summary>
        /// <param name="animate">True while the art loads (hues drift, band sweeps); false for a song without art (still tint, no band).</param>
        /// <param name="seconds">The animation clock.</param>
        /// <param name="opacity">Scales every colour; below 1 while the placeholder fades off arrived art.</param>
        public static void Draw(UiPainter p, RectangleF rect, float radius, uint seed, bool animate, double seconds, float opacity)
        {
            if (opacity <= 0f || rect.Width <= 0f || rect.Height <= 0f) return;

            float faceLuminance = UiColourMath.Luminance(p.PanelFace().Fill);
            var tint = TintOf(seed, animate ? seconds : 0.0, faceLuminance > LightFaceLuminance);
            p.CornerGradient(rect, tint.TopLeft.MultiplyAlpha(opacity), tint.TopRight.MultiplyAlpha(opacity), tint.BottomLeft.MultiplyAlpha(opacity), tint.BottomRight.MultiplyAlpha(opacity), radius);

            if (!animate || BandPhase(seconds) is not { } phase) return;
            // A light face needs a nearly white band to differ from the tint; a dark face takes a faint one.
            float peak = (0.14f + 0.42f * faceLuminance) * opacity;
            p.SweepBand(rect, new Colour4(1f, 1f, 1f, peak), phase, radius);
        }
    }
}
