using System;
using System.Numerics;
using OpenRT.Graphics;

namespace OpenRT.UI.Kit
{
    /// <summary>
    /// The room a colour picker may use on its surface's canvas, in canvas units: the edges it keeps clear of, and how far a
    /// panel's keycap lip hangs below its face.
    /// </summary>
    /// <param name="CanvasWidth">The canvas width.</param>
    /// <param name="CanvasHeight">The canvas height.</param>
    /// <param name="Margin">The distance the panel keeps from the left, right and top edges (the skin's margin).</param>
    /// <param name="BottomLimit">The lowest y the panel's and the open mode list's bottom edge, lip included, may reach: above the key hint strip.</param>
    /// <param name="Lip">
    /// How far a raised panel's lip hangs below it: 0 on a flat skin. On the update thread take it from
    /// <c>UiPainter.PanelDepthOf(skin, raised: true)</c>, which the painter's <c>PanelDepth</c> uses too.
    /// </param>
    public readonly record struct ColourPickerLimits(float CanvasWidth, float CanvasHeight, float Margin, float BottomLimit, float Lip)
    {
        /// <summary>The canvas of every screen that opens a picker.</summary>
        public const float StandardWidth = 1920f, StandardHeight = 1080f;

        // The key hint strip is 30 units high and the lists of the settings screens end 8 units above it.
        private const float HintStripClearance = 38f;

        /// <summary>
        /// The limits of a 1920 by 1080 canvas whose bottom edge holds the 30 unit key hint strip of the settings screens.
        /// <paramref name="lip"/> is <c>UiPainter.PanelDepthOf(skin, raised: true)</c> and <paramref name="margin"/> the skin's
        /// <c>Shape.Margin</c>.
        /// </summary>
        public static ColourPickerLimits ForStandardCanvas(float margin, float lip) =>
            new(StandardWidth, StandardHeight, margin, StandardHeight - margin - HintStripClearance, lip);
    }

    /// <summary>Where a colour picker's panel goes.</summary>
    public static class ColourPickerPlacement
    {
        /// <summary>The distance between the colour control and the panel's face, before the lip.</summary>
        public const float Gap = 8f;

        /// <summary>
        /// The top-left corner of a panel <paramref name="width"/> wide that opens beside <paramref name="anchor"/>, the whole
        /// colour control of a row: on the side with more room on the canvas (the right when both have the same), a gap and the
        /// lip away from it, and centred on it vertically. The panel is then kept inside the left, right and top margin and above
        /// the bottom limit. The result is whole pixels, so the edges of the square and the hue strip stay crisp, and never lies
        /// outside the limits.
        /// </summary>
        /// <param name="height">The panel's height; the vertical centring uses it.</param>
        /// <param name="growth">
        /// How much taller the panel gets while a number field's remark shows. The bottom limit leaves room for it, so the panel
        /// keeps its place when the remark appears.
        /// </param>
        public static Vector2 Place(RectangleF anchor, float width, float height, float growth, ColourPickerLimits limits)
        {
            float gap = Gap + limits.Lip;
            bool toTheLeft = anchor.X > limits.CanvasWidth - anchor.Right;
            float x = toTheLeft ? anchor.X - gap - width : anchor.Right + gap;
            float y = anchor.Y + anchor.Height / 2f - height / 2f;

            float largestX = Math.Max(limits.Margin, limits.CanvasWidth - limits.Margin - width);
            float largestY = Math.Max(limits.Margin, limits.BottomLimit - height - growth - limits.Lip);
            return new Vector2(Whole(x, limits.Margin, largestX), Whole(y, limits.Margin, largestY));
        }

        // Rounds, then pulls the result inside the bounds by whole pixels: a bound that is not a whole number must not be
        // crossed by the rounding.
        private static float Whole(float value, float lowest, float highest)
        {
            float low = MathF.Ceiling(lowest);
            float high = Math.Max(low, MathF.Floor(highest));
            return Math.Clamp(MathF.Round(value), low, high);
        }
    }
}
