using System;
using System.IO;
using SkiaSharp;

namespace OpenRT.Graphics
{
    /// <summary>Writes pictures as PNG files.</summary>
    public static class PngFile
    {
        /// <summary>
        /// Writes <paramref name="pixels"/> (<paramref name="width"/>×<paramref name="height"/>, straight alpha, rows from the top) to
        /// <paramref name="path"/>, replacing a file that is there. The file carries no colour-space or gamma chunk, so a reader that
        /// honours such chunks shows the stored values unchanged, and decoding it gives back exactly these pixels. The pixels are
        /// encoded before the file is opened, so a failed encode leaves no file behind.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">A side is below 1.</exception>
        /// <exception cref="ArgumentException">The span does not hold exactly width × height pixels.</exception>
        /// <exception cref="IOException">
        /// The picture could not be encoded (<c>ERR_IMAGE_PNG_ENCODE_FAILED</c>), or the file could not be written: the folder is
        /// missing, the path is not writable, the disk is full.
        /// </exception>
        public static void Write(string path, ReadOnlySpan<RgbaPixel> pixels, int width, int height)
        {
            ArgumentException.ThrowIfNullOrEmpty(path);
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            if ((long)width * height != pixels.Length)
                throw new ArgumentException($"ERR_IMAGE_PIXEL_COUNT: {width}x{height} needs {(long)width * height} pixels, got {pixels.Length}.", nameof(pixels));

            using SKBitmap bitmap = SkiaBridge.ToStraight(pixels, width, height);
            using SKData? encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            if (encoded == null || encoded.Size == 0)
                throw new IOException($"ERR_IMAGE_PNG_ENCODE_FAILED: {width}x{height} picture for {Path.GetFileName(path)}.");

            using FileStream stream = File.Create(path);
            stream.Write(encoded.AsSpan());
        }
    }
}
