using System;
using OpenRT.Framework.Graphics;
using OpenRT.Input;
using OpenRT.UI.Kit;

namespace OpenRT.UI.Screens
{
    /// <summary>
    /// The round meter that fills while Esc or the ` key is held during a play: a disc at the top center of the 1920x1080
    /// canvas with the symbol of what the hold will do inside it and an accent arc running clockwise from the top. Quick
    /// retry also darkens the whole screen in step with the meter. Every curve is an antialiased kit shape.
    /// </summary>
    public static class HoldMeterView
    {
        public const float CentreX = 960f;

        /// <summary>
        /// The disc's center on the canvas when the window is tall enough to leave the song title row above it (about 1100 px):
        /// under the title row and above the top judgment, which both meet the middle of the screen.
        /// </summary>
        public const float CentreY = 140f;

        /// <summary>The darkest quick retry makes the screen, at a full meter.</summary>
        public const float RetryDimAtFull = 0.6f;

        private const float ArcRadius = 26f;
        private const float ArcStroke = 5f;
        private const float BackingPad = 15f;

        /// <summary>How far the disc reaches above its center.</summary>
        private const float TopExtent = ArcRadius + ArcStroke / 2f + BackingPad;

        // The HUD draws the song title row in window pixels (title at y 56, about 36 px tall) while the meter lives on the
        // letterboxed canvas, so in a short window the row reaches further down the canvas and the disc must follow it.
        private const float HudTitleRowBottomPx = 92f;
        private const float HudGapPx = 6f;

        /// <summary>How dark the screen is while the retry meter stands at <paramref name="progress"/> (0 to 1).</summary>
        public static float RetryDimming(float progress) => RetryDimAtFull * Math.Clamp(progress, 0f, 1f);

        /// <summary>
        /// The disc's center on the canvas for a window that shows the canvas at <paramref name="scale"/> with
        /// <paramref name="offsetY"/> canvas units of letterbox above it: <see cref="CentreY"/>, or lower when the HUD's
        /// song title row would otherwise reach the disc.
        /// </summary>
        public static float CentreYFor(float scale, float offsetY) =>
            Math.Max(CentreY, (HudTitleRowBottomPx + HudGapPx) / scale - offsetY + TopExtent);

        /// <summary>Draws the meter for <paramref name="action"/> filled to <paramref name="progress"/>, centered at <paramref name="centreY"/> (draw thread, virtual viewport active).</summary>
        public static void Paint(UiPainter p, HoldAction action, float progress, float centreY)
        {
            var c = p.Skin.Colours;
            float outer = ArcRadius + ArcStroke / 2f + BackingPad;
            var track = UiPainter.Over(c.Text.MultiplyAlpha(0.16f), c.Surface);

            p.Circle(CentreX, centreY + 3f, outer + 2f, new Colour4(0f, 0f, 0f, 0.22f));
            p.Circle(CentreX, centreY, outer, track);
            p.Circle(CentreX, centreY, outer - 1.5f, c.Surface);

            // The track is opaque so the filled arc over it never builds a second layer of color at its round ends.
            p.Ring(CentreX, centreY, ArcRadius + ArcStroke / 2f, ArcStroke, track);
            p.Arc(CentreX, centreY, ArcRadius, ArcStroke, 0f, 360f * Math.Clamp(progress, 0f, 1f), c.Accent);

            if (action == HoldAction.Retry) p.RetryIcon(CentreX, centreY, 34f, c.Text);
            else p.PauseIcon(CentreX, centreY, 28f, c.Text);
        }
    }
}
