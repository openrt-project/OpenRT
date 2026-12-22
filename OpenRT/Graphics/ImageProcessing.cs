using System;
using SkiaSharp;

namespace OpenRT.Graphics
{
    /// <summary>
    /// Resizing, cropping and blurring of <see cref="RgbaImage"/>s. Every call returns a new picture and leaves its source alone, and
    /// none of them keeps a native object alive, so any thread may call them. The sampling filters work on premultiplied alpha:
    /// each call converts in, processes, and converts back, so a half-transparent picture keeps its straight colours.
    /// </summary>
    public static class ImageProcessing
    {
        // A cubic filter samples a fixed 4×4 neighbourhood whatever the scale, so a large shrink would skip most source pixels
        // and alias; shrinks above 2× are done in halving steps of bilinear sampling, which average whole 2×2 blocks, and only
        // the last step of at most 2× uses the cubic filter.
        private const int MaxCubicShrink = 2;

        // The cubic filter reads two source pixels either side of the one it computes, so a part cut out of a picture keeps this
        // many extra pixels in all, two on each of its sides, for the filter to read.
        private const int CubicMargin = 4;

        /// <summary>
        /// The largest standard deviation <see cref="GaussianBlur"/> applies, in pixels. A larger sigma, or an infinite one, is
        /// applied as this one: at this size the blur has long since spread over any picture the app reads (the side limit is
        /// <see cref="ImageDecoding.MaxSide"/>), and the renderer's own arithmetic breaks down for sigmas near the float limit.
        /// </summary>
        public const float MaxBlurSigma = 10_000f;

        private static readonly SKSamplingOptions Cubic = new(SKCubicResampler.Mitchell);
        private static readonly SKSamplingOptions Bilinear = new(SKFilterMode.Linear);
        private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest);

        /// <summary>
        /// <paramref name="source"/> scaled to exactly <paramref name="width"/>×<paramref name="height"/>, without keeping its aspect
        /// ratio. Shrinking averages the source pixels it covers instead of skipping them; enlarging is smooth (Mitchell cubic).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A target side is below 1 or above <see cref="ImageDecoding.MaxSide"/>, or the target has more than
        /// <see cref="ImageDecoding.MaxPixels"/> pixels.
        /// </exception>
        public static RgbaImage Resize(RgbaImage source, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(source);
            RequireTarget(width, height);
            if (width == source.Width && height == source.Height) return source.Clone();

            SKBitmap current = SkiaBridge.ToPremultiplied(source);
            try
            {
                while (current.Width > (long)MaxCubicShrink * width || current.Height > (long)MaxCubicShrink * height)
                {
                    int nextWidth = current.Width > (long)MaxCubicShrink * width ? (current.Width + 1) / 2 : current.Width;
                    int nextHeight = current.Height > (long)MaxCubicShrink * height ? (current.Height + 1) / 2 : current.Height;
                    SKBitmap next = Scale(current, nextWidth, nextHeight, Bilinear);
                    current.Dispose();
                    current = next;
                }

                if (current.Width != width || current.Height != height)
                {
                    SKBitmap last = Scale(current, width, height, Cubic);
                    current.Dispose();
                    current = last;
                }

                return SkiaBridge.ToImage(current);
            }
            finally
            {
                current.Dispose();
            }
        }

        /// <summary>
        /// <paramref name="source"/> scaled, keeping its aspect ratio, to the smallest whole-pixel size that covers
        /// <paramref name="width"/>×<paramref name="height"/>, then cut to exactly that size: the result shows the middle of the
        /// source. The covering size has the box's own length along the limiting axis and the source's other side scaled by the
        /// same factor and rounded up. The cut is whole pixels: (covering side - box side) / 2, rounded down, is taken off the left
        /// and top, so an odd overflow leaves the extra pixel on the right or bottom. Whenever the covering size is a legal
        /// <see cref="Resize"/> target (each side at most <see cref="ImageDecoding.MaxSide"/> and at most
        /// <see cref="ImageDecoding.MaxPixels"/> pixels), the result equals <see cref="Crop"/> of <see cref="Resize"/> to the
        /// covering size at those offsets. A source whose shape is too far from the box's would need a larger covering picture;
        /// no picture beyond the limits is built: the source is first cut to its middle part that shows, and when even that part
        /// would need one, only the part that shows is scaled straight to the box. The cut is on the one side that overflows
        /// the box: the length kept there is the length that shows rounded up to whole source pixels, and up by one more pixel
        /// when the source side minus that length is odd, so the same number of pixels goes off both ends. The kept length can
        /// therefore exceed the exact length that shows, and the aspect ratio is not kept on that axis: the scale there is off
        /// by the kept length over the exact length that shows, which can be several times when only a pixel or less shows.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// A box side is below 1 or above <see cref="ImageDecoding.MaxSide"/>, or the box has more than
        /// <see cref="ImageDecoding.MaxPixels"/> pixels.
        /// </exception>
        public static RgbaImage ResizeToCover(RgbaImage source, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(source);
            RequireTarget(width, height);

            (long coverWidth, long coverHeight) = CoveringSize(source, width, height);
            if (!IsLegalTarget(coverWidth, coverHeight))
            {
                RgbaImage middle = CutToShown(source, width, height, CubicMargin);
                (coverWidth, coverHeight) = CoveringSize(middle, width, height);
                if (!IsLegalTarget(coverWidth, coverHeight)) return Resize(CutToShown(source, width, height, 0), width, height);

                source = middle;
            }

            RgbaImage scaled = Resize(source, (int)coverWidth, (int)coverHeight);
            if (coverWidth == width && coverHeight == height) return scaled;
            return Crop(scaled, (int)((coverWidth - width) / 2), (int)((coverHeight - height) / 2), width, height);
        }

        /// <summary>The <paramref name="width"/>×<paramref name="height"/> part of <paramref name="source"/> whose top-left pixel is at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        /// <exception cref="ArgumentOutOfRangeException">The rectangle is empty or reaches outside the picture.</exception>
        public static RgbaImage Crop(RgbaImage source, int x, int y, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (x < 0 || y < 0 || width < 1 || height < 1 || width > source.Width - x || height > source.Height - y)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(x), $"ERR_IMAGE_CROP_OUTSIDE: rectangle {width}x{height} at ({x}, {y}) is not inside {source.Width}x{source.Height}.");
            }

            var pixels = new RgbaPixel[width * height];
            for (int row = 0; row < height; row++)
                Array.Copy(source.Pixels, (y + row) * source.Width + x, pixels, row * width, width);
            return new RgbaImage(pixels, width, height);
        }

        /// <summary>
        /// <paramref name="source"/> blurred with a Gaussian of standard deviation <paramref name="sigma"/> pixels. The picture is treated
        /// as if its outermost pixels continued forever, so a flat picture stays flat up to its border instead of fading out there.
        /// A <paramref name="sigma"/> of 0 or less (or NaN) returns an equal copy; one above <see cref="MaxBlurSigma"/>, infinity
        /// included, is applied as <see cref="MaxBlurSigma"/>.
        /// </summary>
        public static RgbaImage GaussianBlur(RgbaImage source, float sigma)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (!(sigma > 0f)) return source.Clone();
            sigma = Math.Min(sigma, MaxBlurSigma);

            using SKBitmap input = SkiaBridge.ToPremultiplied(source);
            using SKImage image = SKImage.FromBitmap(input);
            using var output = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(output))
            using (SKImageFilter blur = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp))
            using (var paint = new SKPaint { ImageFilter = blur, BlendMode = SKBlendMode.Src })
            {
                canvas.Clear(SKColors.Transparent);
                canvas.DrawImage(image, 0, 0, Nearest, paint);
                canvas.Flush();
            }

            return SkiaBridge.ToImage(output);
        }

        private static SKBitmap Scale(SKBitmap source, int width, int height, SKSamplingOptions sampling)
        {
            SKBitmap? scaled = source.Resize(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul), sampling);
            return scaled ?? throw new InvalidOperationException($"ERR_IMAGE_RESIZE_FAILED: {source.Width}x{source.Height} to {width}x{height}.");
        }

        private static void RequireTarget(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(width, ImageDecoding.MaxSide);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(height, ImageDecoding.MaxSide);
            if ((long)width * height > ImageDecoding.MaxPixels)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(height), $"ERR_IMAGE_TARGET_TOO_LARGE: {width}x{height} has more than {ImageDecoding.MaxPixels} pixels.");
            }
        }

        private static bool IsLegalTarget(long width, long height)
            => width <= ImageDecoding.MaxSide && height <= ImageDecoding.MaxSide && width * height <= ImageDecoding.MaxPixels;

        // The factor is the larger of the two side ratios; comparing them by cross-multiplication and rounding the other side up
        // keeps the scaled picture from falling one pixel short of the box.
        private static (long Width, long Height) CoveringSize(RgbaImage source, int width, int height)
            => (long)width * source.Height >= (long)height * source.Width
                ? ((long)width, Math.Max(height, CeilingDivide((long)source.Height * width, source.Width)))
                : (Math.Max(width, CeilingDivide((long)source.Width * height, source.Height)), (long)height);

        // The middle part of the source that shows in the box: the whole of the axis that limits the scale, and on the other axis
        // as many source pixels as the box shows, rounded up, plus the margin. The part keeps the parity of the source side, so
        // the cut is the same number of pixels on both sides and the part stays centred on a source pixel.
        private static RgbaImage CutToShown(RgbaImage source, int width, int height, int margin)
        {
            if ((long)width * source.Height >= (long)height * source.Width)
            {
                int keep = KeptLength(source.Height, CeilingDivide((long)height * source.Width, width), margin);
                return keep < source.Height ? Crop(source, 0, (source.Height - keep) / 2, source.Width, keep) : source;
            }
            else
            {
                int keep = KeptLength(source.Width, CeilingDivide((long)width * source.Height, height), margin);
                return keep < source.Width ? Crop(source, (source.Width - keep) / 2, 0, keep, source.Height) : source;
            }
        }

        private static int KeptLength(int sourceLength, long shown, int margin)
        {
            long keep = Math.Min(sourceLength, shown + margin);
            if ((sourceLength - keep) % 2 != 0) keep++;
            return (int)keep;
        }

        private static long CeilingDivide(long dividend, long divisor) => (dividend + divisor - 1) / divisor;
    }

    /// <summary>
    /// The only place pixels cross between <see cref="RgbaImage"/> and Skia bitmaps. A bitmap made here is premultiplied for the
    /// sampling filters or straight for the encoder, and its pixel rows may be padded, so every copy goes row by row.
    /// </summary>
    internal static unsafe class SkiaBridge
    {
        /// <summary>A premultiplied RGBA bitmap of <paramref name="image"/>; the caller disposes it.</summary>
        public static SKBitmap ToPremultiplied(RgbaImage image)
        {
            SKBitmap bitmap = Create(image.Width, image.Height, SKAlphaType.Premul);
            byte* basePointer = (byte*)bitmap.GetPixels();
            int rowBytes = bitmap.RowBytes;
            for (int y = 0; y < image.Height; y++)
            {
                var row = (RgbaPixel*)(basePointer + (long)y * rowBytes);
                ReadOnlySpan<RgbaPixel> source = image.Pixels.AsSpan(y * image.Width, image.Width);
                for (int x = 0; x < source.Length; x++) row[x] = Premultiply(source[x]);
            }

            return bitmap;
        }

        /// <summary>A straight-alpha RGBA bitmap holding <paramref name="pixels"/> as they are; the caller disposes it.</summary>
        public static SKBitmap ToStraight(ReadOnlySpan<RgbaPixel> pixels, int width, int height)
        {
            SKBitmap bitmap = Create(width, height, SKAlphaType.Unpremul);
            byte* basePointer = (byte*)bitmap.GetPixels();
            int rowBytes = bitmap.RowBytes;
            for (int y = 0; y < height; y++)
            {
                var row = new Span<RgbaPixel>(basePointer + (long)y * rowBytes, width);
                pixels.Slice(y * width, width).CopyTo(row);
            }

            return bitmap;
        }

        /// <summary>A straight-alpha picture of a premultiplied RGBA bitmap.</summary>
        public static RgbaImage ToImage(SKBitmap premultiplied)
        {
            int width = premultiplied.Width;
            int height = premultiplied.Height;
            var pixels = new RgbaPixel[checked(width * height)];
            byte* basePointer = (byte*)premultiplied.GetPixels();
            int rowBytes = premultiplied.RowBytes;
            for (int y = 0; y < height; y++)
            {
                var row = (RgbaPixel*)(basePointer + (long)y * rowBytes);
                for (int x = 0; x < width; x++) pixels[y * width + x] = Straighten(row[x]);
            }

            return new RgbaImage(pixels, width, height);
        }

        private static SKBitmap Create(int width, int height, SKAlphaType alphaType)
        {
            var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, alphaType));
            if (bitmap.GetPixels() == IntPtr.Zero)
            {
                bitmap.Dispose();
                throw new InvalidOperationException($"ERR_IMAGE_BITMAP_ALLOCATION: {width}x{height}.");
            }

            return bitmap;
        }

        private static RgbaPixel Premultiply(RgbaPixel pixel)
        {
            if (pixel.A == 255) return pixel;
            return new RgbaPixel(Scale(pixel.R, pixel.A), Scale(pixel.G, pixel.A), Scale(pixel.B, pixel.A), pixel.A);
        }

        private static RgbaPixel Straighten(RgbaPixel pixel)
        {
            if (pixel.A == 255) return pixel;
            // Transparent black: the colour of a pixel with no alpha is not recoverable.
            if (pixel.A == 0) return default;
            return new RgbaPixel(Unscale(pixel.R, pixel.A), Unscale(pixel.G, pixel.A), Unscale(pixel.B, pixel.A), pixel.A);
        }

        // Rounded division by 255 without a divide instruction.
        private static byte Scale(int colour, int alpha)
        {
            int t = colour * alpha + 128;
            return (byte)((t + (t >> 8)) >> 8);
        }

        // A resampled premultiplied pixel can carry a colour above its alpha (cubic overshoot), which would exceed a byte.
        private static byte Unscale(int colour, int alpha) => (byte)Math.Min(255, (colour * 255 + alpha / 2) / alpha);
    }
}
