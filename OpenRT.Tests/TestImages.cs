using System.Buffers.Binary;
using System.Runtime.InteropServices;
using OpenRT.Graphics;
using SkiaSharp;

namespace OpenRT.Tests
{
    /// <summary>
    /// Image files and pictures for tests, all deterministic. Encoders are Skia's; BMP, the GIF and the refused-format
    /// headers are written by hand because the refusal and the decode under test happen on the bytes themselves.
    /// </summary>
    internal static class TestImages
    {
        /// <summary>The red frame of <see cref="TwoFrameGif"/>.</summary>
        public static readonly RgbaPixel GifFirstFrame = new(255, 0, 0, 255);

        /// <summary>The blue frame of <see cref="TwoFrameGif"/>.</summary>
        public static readonly RgbaPixel GifSecondFrame = new(0, 0, 255, 255);

        /// <summary>Both sides of the pictures in <see cref="TwoFrameGif"/>.</summary>
        public const int GifSide = 4;

        /// <summary>
        /// A smooth picture whose channels all change with position, so a resampling or an off-by-one row shows. With
        /// <paramref name="translucent"/> the alpha runs from 16 to 255 and never reaches 0, so the colours stay meaningful.
        /// </summary>
        public static RgbaImage Gradient(int width, int height, bool translucent = false)
        {
            var image = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    byte r = (byte)(x * 255 / Math.Max(1, width - 1));
                    byte g = (byte)(y * 255 / Math.Max(1, height - 1));
                    byte b = (byte)((x * 7 + y * 13) % 256);
                    byte a = translucent ? (byte)(16 + (x + y) * 239 / Math.Max(1, width + height - 2)) : (byte)255;
                    image[x, y] = new RgbaPixel(r, g, b, a);
                }
            }

            return image;
        }

        /// <summary>Opaque pseudo-random pixels from a fixed seed: they compress badly, so an encoded file is large.</summary>
        public static RgbaImage Noise(int width, int height, int seed)
        {
            var image = new RgbaImage(width, height);
            new Random(seed).NextBytes(MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
            for (int i = 0; i < image.Pixels.Length; i++) image.Pixels[i].A = 255;
            return image;
        }

        public static byte[] Png(RgbaImage image) => Encode(image, SKEncodedImageFormat.Png, 100);

        public static byte[] Jpeg(RgbaImage image, int quality = 90) => Encode(image, SKEncodedImageFormat.Jpeg, quality);

        /// <summary>A lossless WebP (Skia selects the lossless codec at quality 100).</summary>
        public static byte[] WebpLossless(RgbaImage image) => Encode(image, SKEncodedImageFormat.Webp, 100);

        /// <summary>A 24-bit bitmap file: bottom-up rows of blue, green, red, each padded to a multiple of four bytes. Alpha is dropped.</summary>
        public static byte[] Bmp(RgbaImage image)
        {
            const int headerSize = 54;
            int rowBytes = (image.Width * 3 + 3) & ~3;
            int pixelBytes = rowBytes * image.Height;
            var file = new byte[headerSize + pixelBytes];

            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), headerSize);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 40);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), image.Width);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(22), image.Height);
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(26), 1);
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(28), 24);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(34), pixelBytes);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(38), 2835);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(42), 2835);

            for (int y = 0; y < image.Height; y++)
            {
                int offset = headerSize + (image.Height - 1 - y) * rowBytes;
                for (int x = 0; x < image.Width; x++)
                {
                    RgbaPixel pixel = image[x, y];
                    file[offset + x * 3] = pixel.B;
                    file[offset + x * 3 + 1] = pixel.G;
                    file[offset + x * 3 + 2] = pixel.R;
                }
            }

            return file;
        }

        /// <summary>
        /// A GIF89a of two 4×4 frames with a global palette: frame 0 is entirely <see cref="GifFirstFrame"/>, frame 1 entirely
        /// <see cref="GifSecondFrame"/>. Each frame's LZW data is one clear code and two copies of the colour index, repeated eight
        /// times, then the end code, at three bits per code, so the table never grows past the first code size.
        /// </summary>
        public static byte[] TwoFrameGif() =>
        [
            // Header, logical screen 4x4, global colour table of four entries.
            0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x04, 0x00, 0x04, 0x00, 0xF1, 0x00, 0x00,
            0x00, 0x00, 0x00,
            0xFF, 0x00, 0x00,
            0x00, 0x00, 0xFF,
            0xFF, 0xFF, 0xFF,

            // Frame 0: graphic control (no disposal, no transparency, 10 cs), descriptor, colour index 1.
            0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00,
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00, 0x04, 0x00, 0x00,
            0x02, 0x0A, 0x4C, 0x98, 0x30, 0x61, 0xC2, 0x84, 0x09, 0x13, 0x26, 0x05, 0x00,

            // Frame 1: the same with colour index 2.
            0x21, 0xF9, 0x04, 0x00, 0x0A, 0x00, 0x00, 0x00,
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00, 0x04, 0x00, 0x00,
            0x02, 0x0A, 0x94, 0x28, 0x51, 0xA2, 0x44, 0x89, 0x12, 0x25, 0x4A, 0x05, 0x00,

            // Trailer.
            0x3B
        ];

        /// <summary>The start of a little-endian TIFF: enough for the format check, not a readable file.</summary>
        public static byte[] TiffHeader() => [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];

        /// <summary>The start of a big-endian TIFF.</summary>
        public static byte[] BigEndianTiffHeader() => [0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08, 0x00, 0x00, 0x00, 0x00];

        /// <summary>An ICO directory of one 16×16 entry: the format check only, not a readable file.</summary>
        public static byte[] IcoHeader() =>
            [0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x10, 0x10, 0x00, 0x00, 0x01, 0x00, 0x20, 0x00, 0x00, 0x00, 0x00, 0x00, 0x16, 0x00, 0x00, 0x00];

        /// <summary>An 8×8 WBMP (type 0, no extension header): a format with no signature that can be told from other bytes.</summary>
        public static byte[] Wbmp() => [0x00, 0x00, 0x08, 0x08, 0xFF, 0x81, 0xBD, 0xA5, 0xA5, 0xBD, 0x81, 0xFF];

        /// <summary>Bytes that start like no image format; the first byte is one no signature begins with.</summary>
        public static byte[] RandomBytes(int length = 256)
        {
            var bytes = new byte[length];
            new Random(1234).NextBytes(bytes);
            bytes[0] = 0x01;
            return bytes;
        }

        /// <summary>
        /// A real 1×1 PNG whose header claims <paramref name="claimedWidth"/>×<paramref name="claimedHeight"/>, with the header's
        /// checksum recomputed so the decoder accepts the header. Its pixel data is far too short for that size, which is the
        /// point: a decoder that allocates before checking the header would reserve the claimed size.
        /// </summary>
        public static byte[] PngClaiming(int claimedWidth, int claimedHeight)
        {
            byte[] png = Png(new RgbaImage(1, 1, new RgbaPixel(10, 20, 30, 255)));
            // After the 8-byte signature: length (4), "IHDR" (4), width (4), height (4), five more header bytes, then the checksum.
            BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), claimedWidth);
            BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), claimedHeight);
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), Crc32(png.AsSpan(12, 17)));
            return png;
        }

        /// <summary>
        /// A PNG that is only the signature, a header chunk declaring <paramref name="declaredWidth"/>×<paramref name="declaredHeight"/>
        /// with its checksum and, when asked, the end chunk: a declared size and no pixel data at all.
        /// </summary>
        public static byte[] PngHeaderOnly(uint declaredWidth, uint declaredHeight, bool withEndChunk)
        {
            var file = new byte[withEndChunk ? 45 : 33];
            new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(file, 0);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), 13);
            "IHDR"u8.CopyTo(file.AsSpan(12));
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(16), declaredWidth);
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(20), declaredHeight);
            file[24] = 8;
            file[25] = 6;
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(29), Crc32(file.AsSpan(12, 17)));

            if (withEndChunk)
            {
                "IEND"u8.CopyTo(file.AsSpan(37));
                BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(41), Crc32(file.AsSpan(37, 4)));
            }

            return file;
        }

        /// <summary>
        /// The start of a JPEG: the start-of-image marker, a JFIF application segment and a comment, then, when asked, the
        /// frame segment with <paramref name="frameMarker"/> declaring <paramref name="width"/>×<paramref name="height"/> and three
        /// components. Nothing follows the frame segment, so the file is cut right after it.
        /// </summary>
        public static byte[] JpegHeaderOnly(int width, int height, bool withFrame = true, byte frameMarker = 0xC0)
        {
            var file = new List<byte> { 0xFF, 0xD8 };
            file.AddRange([0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]);
            file.AddRange([0xFF, 0xFE, 0x00, 0x05, 0x61, 0x62, 0x63]);
            if (withFrame)
            {
                file.AddRange([0xFF, frameMarker, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width]);
                file.AddRange([0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01]);
            }

            return file.ToArray();
        }

        private static byte[] Encode(RgbaImage image, SKEncodedImageFormat format, int quality)
        {
            using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            if (bitmap.RowBytes != image.Width * 4) throw new InvalidOperationException("ERR_TEST_IMAGE_ROW_PADDING: the fixture bitmap has padded rows.");
            byte[] raw = MemoryMarshal.AsBytes(image.Pixels.AsSpan()).ToArray();
            Marshal.Copy(raw, 0, bitmap.GetPixels(), raw.Length);
            using SKData encoded = bitmap.Encode(format, quality) ?? throw new InvalidOperationException($"ERR_TEST_IMAGE_ENCODE: {format}.");
            return encoded.ToArray();
        }

        /// <summary>The checksum PNG chunks carry (ISO 3309, as in the PNG specification, annex D).</summary>
        internal static uint Crc32(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }

            return ~crc;
        }
    }
}
