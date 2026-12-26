using System;

namespace OpenRT.Graphics
{
    /// <summary>
    /// How strongly the map background image shows for a dim setting. The renderer blends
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

        /// <summary>The song select dim a player starts with, at which the song's picture is as dark as the skin makes it.</summary>
        public const double SongSelectDimStart = 50.0;

        /// <summary>
        /// The opacity of the layer that dims the song's picture on song select: the skin's own at
        /// <see cref="SongSelectDimStart"/> percent, none at 0 and the whole layer at 100, linear to each side.
        /// </summary>
        /// <param name="skinDim">The opacity the skin dims a menu's picture with, 0 to 1.</param>
        /// <param name="dimPercent">The song select dim setting, 0 to 100; values outside are limited to that range.</param>
        public static float SongSelectShade(float skinDim, double dimPercent)
        {
            double own = Math.Clamp(skinDim, 0f, 1f);
            double setting = Math.Clamp(dimPercent, 0.0, 100.0);
            return (float)(setting <= SongSelectDimStart
                ? own * setting / SongSelectDimStart
                : own + (1.0 - own) * (setting - SongSelectDimStart) / (100.0 - SongSelectDimStart));
        }
    }
}
