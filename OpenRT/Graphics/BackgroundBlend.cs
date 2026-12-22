using System;

namespace OpenRT.Graphics
{
    /// <summary>
    /// How strongly the map background image shows over the background colour for a dim setting. The renderer blends
    /// 8-bit colours as stored (no sRGB decode on textures, the swapchain or in the shader), so the weight of the image
    /// is directly the share of its encoded value. sRGB encoding is close to perceptually even, so equal steps of dim give
    /// roughly equal steps of CIE L*; the opacity needs no curve of its own.
    /// </summary>
    public static class BackgroundBlend
    {
        /// <summary>
        /// The opacity to draw the image with over the solid background colour, for the dim of the screen it is drawn on (the
        /// background dim during play, the song select dim on the song select). 0 % dim shows the image in full, 100 % shows
        /// the colour alone, and every whole percent between gives its own opacity: the opacity falls strictly as the dim rises.
        /// </summary>
        /// <param name="dimPercent">The dim setting, 0 to 100; values outside are limited to that range.</param>
        public static float ImageAlpha(double dimPercent) => (float)(1.0 - Math.Clamp(dimPercent, 0.0, 100.0) / 100.0);
    }
}
