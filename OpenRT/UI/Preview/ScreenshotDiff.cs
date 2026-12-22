using System;
using OpenRT.Graphics;

namespace OpenRT.UI.Preview
{
    /// <summary>Compares two captures of the same window, leaving out the frame-rate readout in the bottom right corner.</summary>
    public static class ScreenshotDiff
    {
        /// <summary>The readout covers the window from this fraction of its width on, down from this fraction of its height.</summary>
        public const double ReadoutLeft = 0.74, ReadoutTop = 0.84;

        /// <summary>
        /// How many pixels outside the readout differ between <paramref name="first"/> and <paramref name="second"/>, two captures of
        /// <paramref name="width"/>×<paramref name="height"/> pixels in row order. A pixel differs when a colour channel is more than
        /// <paramref name="tolerance"/> levels (of 255) off; alpha is ignored, since a capture is opaque.
        /// </summary>
        /// <exception cref="ArgumentException">A capture does not hold <paramref name="width"/>×<paramref name="height"/> pixels.</exception>
        public static int CountDifferent(ReadOnlySpan<RgbaPixel> first, ReadOnlySpan<RgbaPixel> second, int width, int height, int tolerance = 0)
        {
            long expected = (long)width * height;
            if (first.Length != expected || second.Length != expected)
                throw new ArgumentException($"ERR_SNAPSHOT_DIFF_SIZE: captures hold {first.Length} and {second.Length} pixels, expected {expected} ({width}x{height})");

            int readoutX = (int)(width * ReadoutLeft), readoutY = (int)(height * ReadoutTop);
            int differing = 0;
            for (int y = 0; y < height; y++)
            {
                // Past the readout's top edge the row ends where the readout begins.
                int end = y >= readoutY ? readoutX : width;
                int row = y * width;
                for (int x = 0; x < end; x++)
                {
                    var a = first[row + x];
                    var b = second[row + x];
                    if (Math.Abs(a.R - b.R) > tolerance || Math.Abs(a.G - b.G) > tolerance || Math.Abs(a.B - b.B) > tolerance) differing++;
                }
            }
            return differing;
        }
    }
}
