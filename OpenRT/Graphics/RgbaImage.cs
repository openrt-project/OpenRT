using System;
using System.Runtime.InteropServices;

namespace OpenRT.Graphics
{
    /// <summary>
    /// One pixel of an <see cref="RgbaImage"/>: straight (not premultiplied) alpha, the four bytes in the memory order a texture
    /// upload and an RGBA readback use, so an array of pixels can be handed to either without conversion.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RgbaPixel : IEquatable<RgbaPixel>
    {
        public byte R, G, B, A;

        public RgbaPixel(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        public readonly bool Equals(RgbaPixel other) => R == other.R && G == other.G && B == other.B && A == other.A;

        public override readonly bool Equals(object? obj) => obj is RgbaPixel other && Equals(other);

        public override readonly int GetHashCode() => R | G << 8 | B << 16 | A << 24;

        public override readonly string ToString() => $"({R}, {G}, {B}, {A})";

        public static bool operator ==(RgbaPixel left, RgbaPixel right) => left.Equals(right);

        public static bool operator !=(RgbaPixel left, RgbaPixel right) => !left.Equals(right);
    }

    /// <summary>
    /// A picture held in managed memory: <see cref="Width"/>×<see cref="Height"/> pixels of straight alpha, rows from the top, left
    /// to right. It owns no native resource, so it needs no disposal and any thread may read it once nobody writes to it.
    /// </summary>
    public sealed class RgbaImage
    {
        /// <summary>A picture of fully transparent black.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A side is below 1, or the pixel count does not fit an array.</exception>
        public RgbaImage(int width, int height) : this(new RgbaPixel[PixelCount(width, height)], width, height)
        {
        }

        /// <summary>A picture in which every pixel is <paramref name="fill"/>.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A side is below 1, or the pixel count does not fit an array.</exception>
        public RgbaImage(int width, int height, RgbaPixel fill) : this(width, height)
        {
            Array.Fill(Pixels, fill);
        }

        /// <summary>A picture over <paramref name="pixels"/>, which it keeps without copying: the caller hands the array over.</summary>
        /// <exception cref="ArgumentOutOfRangeException">A side is below 1, or the pixel count does not fit an array.</exception>
        /// <exception cref="ArgumentException">The array does not hold exactly width × height pixels.</exception>
        public RgbaImage(RgbaPixel[] pixels, int width, int height)
        {
            ArgumentNullException.ThrowIfNull(pixels);
            int count = PixelCount(width, height);
            if (pixels.Length != count)
                throw new ArgumentException($"ERR_IMAGE_PIXEL_COUNT: {width}x{height} needs {count} pixels, got {pixels.Length}.", nameof(pixels));
            Pixels = pixels;
            Width = width;
            Height = height;
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>The pixels, row after row from the top. Writing to them changes the picture.</summary>
        public RgbaPixel[] Pixels { get; }

        /// <summary>The pixel at column <paramref name="x"/> of row <paramref name="y"/> (0 is the top row), by reference so it can be written.</summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="x"/> or <paramref name="y"/> lies outside the picture.</exception>
        public ref RgbaPixel this[int x, int y]
        {
            get
            {
                // The array bound alone would let an x past the row end read the start of the next row.
                if ((uint)x >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(x), x, $"ERR_IMAGE_PIXEL_OUTSIDE: column {x} of {Width}.");
                if ((uint)y >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(y), y, $"ERR_IMAGE_PIXEL_OUTSIDE: row {y} of {Height}.");
                return ref Pixels[y * Width + x];
            }
        }

        /// <summary>A picture with its own copy of the pixels.</summary>
        internal RgbaImage Clone() => new((RgbaPixel[])Pixels.Clone(), Width, Height);

        private static int PixelCount(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
            long count = (long)width * height;
            if (count > Array.MaxLength)
                throw new ArgumentOutOfRangeException(nameof(width), width, $"ERR_IMAGE_TOO_LARGE: {width}x{height} pixels do not fit one array.");
            return (int)count;
        }
    }
}
