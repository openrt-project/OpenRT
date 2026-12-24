using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SkiaSharp;
using OpenRT.Library;

namespace OpenRT.Graphics
{
    /// <summary>An image file format the app reads.</summary>
    public enum ImageFileFormat
    {
        Png,
        Jpeg,
        Webp,
        Gif,
        Bmp
    }

    /// <summary>What reading an image from bytes came to. Only <see cref="Ok"/> comes with a picture or a header.</summary>
    public enum ImageReadStatus
    {
        Ok,

        /// <summary>The bytes start like no image format at all (or are too short to tell).</summary>
        NotAnImage,

        /// <summary>The bytes are an image, but of a format outside <see cref="ImageDecoding.AllowedFormats"/>.</summary>
        FormatNotAllowed,

        /// <summary>
        /// The header or the pixel data is unreadable, or claims an empty picture (a side of 0), or the file ends before its data
        /// is complete. A JPEG whose scan is cut short but closed by an end-of-image marker is not caught: see
        /// <see cref="ImageDecoding.Decode"/>.
        /// </summary>
        Corrupt,

        /// <summary>
        /// The header claims a picture larger than the caller or <see cref="ImageDecoding.MaxSide"/> and
        /// <see cref="ImageDecoding.MaxPixels"/> allow; no pixel memory was allocated for it. A claim over
        /// <see cref="ImageDecoding.MaxSide"/> or <see cref="ImageDecoding.MaxPixels"/> is refused on the claim alone, whatever the
        /// decoder would have made of the file; the caller's limit, and the size of a format whose header is not read here, are
        /// checked on the size the decoder reports, before any pixel buffer exists.
        /// </summary>
        TooLarge
    }

    /// <summary>The format and size an image file declares in its header.</summary>
    public readonly record struct ImageHeader(ImageFileFormat Format, int Width, int Height);

    /// <summary>
    /// How the app decodes images. Chart archives name their background files freely, so a decoded file may come from
    /// anyone: only formats a web browser shows are read, judged by the leading bytes and never by a file name, and the size a
    /// header claims is checked against the limits before any pixel memory is reserved.
    /// </summary>
    public static class ImageDecoding
    {
        /// <summary>The longest side a decoded picture may have, whatever the caller allows.</summary>
        public const int MaxSide = 16_384;

        /// <summary>The most pixels a decoded picture may have, whatever the caller allows (256 MB of pixel memory).</summary>
        public const long MaxPixels = 64_000_000;

        /// <summary>The formats <see cref="Decode"/> reads: the ones a web browser shows, and nothing else.</summary>
        public static IReadOnlyList<ImageFileFormat> AllowedFormats { get; } =
            Array.AsReadOnly(new[] { ImageFileFormat.Png, ImageFileFormat.Jpeg, ImageFileFormat.Webp, ImageFileFormat.Gif, ImageFileFormat.Bmp });

        /// <summary>
        /// Names the allowed format that <paramref name="header"/>, the first bytes of a file, starts like. Only the leading bytes
        /// count, never a file name: 12 bytes are enough for every format, and a shorter span only matches a shorter signature.
        /// BMP is recognised by its two-letter tag alone, so a file that merely starts with "BM" is told apart from a real bitmap
        /// only when it is decoded.
        /// </summary>
        public static bool TryDetectFormat(ReadOnlySpan<byte> header, out ImageFileFormat format)
        {
            if (header.StartsWith(PngSignature))
            {
                format = ImageFileFormat.Png;
                return true;
            }

            if (header.StartsWith(JpegSignature))
            {
                format = ImageFileFormat.Jpeg;
                return true;
            }

            if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            {
                format = ImageFileFormat.Webp;
                return true;
            }

            if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
            {
                format = ImageFileFormat.Gif;
                return true;
            }

            if (header.StartsWith("BM"u8))
            {
                format = ImageFileFormat.Bmp;
                return true;
            }

            format = default;
            return false;
        }

        /// <summary>
        /// Reads the format and size an image declares, without allocating any pixel memory. The size is the header's claim, so
        /// <see cref="ImageReadStatus.Ok"/> does not promise <see cref="Decode"/> will accept it: the size limits apply there, and
        /// a header over <see cref="MaxSide"/> or <see cref="MaxPixels"/> is reported as it claims, without asking the decoder.
        /// A side of 0 in the header is <see cref="ImageReadStatus.Corrupt"/>. WBMP, whose files have no recognisable start, is
        /// <see cref="ImageReadStatus.NotAnImage"/>.
        /// </summary>
        /// <returns>
        /// <see cref="ImageReadStatus.Ok"/> with <paramref name="header"/> filled in, <see cref="ImageReadStatus.NotAnImage"/>,
        /// <see cref="ImageReadStatus.FormatNotAllowed"/> or <see cref="ImageReadStatus.Corrupt"/>; <paramref name="header"/> is
        /// the default value otherwise.
        /// </returns>
        public static ImageReadStatus Identify(ReadOnlySpan<byte> data, out ImageHeader header)
        {
            if (UseManagedJpegDecoder && TryDetectFormat(data, out ImageFileFormat detected) && detected == ImageFileFormat.Jpeg)
                return IdentifyJpegManaged(data, out header);

            ImageReadStatus status = Open(data, out OpenedImage? opened, out header);
            opened?.Dispose();
            return status;
        }

        /// <summary>
        /// Reads the size a PNG or a JPEG declares in its header, from the bytes alone: nothing is decoded and nothing is
        /// allocated, so it also answers for a file that stops after its header, which <see cref="Identify"/> calls corrupt unless the
        /// size is over <see cref="MaxSide"/> or <see cref="MaxPixels"/>. A PNG
        /// declares it in the header chunk that must directly follow the signature (PNG specification, section 11.2.2); a JPEG in
        /// its first start-of-frame segment (ITU-T T.81, annex B.2.2), found by walking the marker segments by their lengths.
        /// Checksums are not verified. A PNG side above <see cref="int.MaxValue"/> is reported as <see cref="int.MaxValue"/>, which
        /// is still over every limit.
        /// </summary>
        /// <returns>
        /// true with <paramref name="header"/> filled in. false, with <paramref name="header"/> the default value, for any other
        /// format, a header that is missing, damaged or cut off, a JPEG whose scan starts before any frame, and a declared side of 0.
        /// </returns>
        public static bool TryReadDeclaredSize(ReadOnlySpan<byte> data, out ImageHeader header)
        {
            header = default;
            if (!TryDetectFormat(data, out ImageFileFormat format) || format is not (ImageFileFormat.Png or ImageFileFormat.Jpeg))
                return false;

            HeaderClaim claim = ReadClaim(data, format);
            if (claim.Kind is not (ClaimKind.Sized or ClaimKind.CorruptSized)) return false;

            header = claim.Header;
            return true;
        }

        /// <summary>
        /// Decodes the first frame of an image to straight-alpha RGBA. The destination has no colour space, so no colour conversion
        /// is made: the pixels are the file's own values. The format is judged by the leading bytes first and the decoder must
        /// agree, so a file's name or extension plays no part. A file that ends before its data is complete or is damaged is
        /// <see cref="ImageReadStatus.Corrupt"/>, never a picture of what decoded so far. The one exception is a JPEG whose scan is
        /// cut short but closed by an end-of-image marker: the JPEG decoder accepts it and fills the missing part itself, so it
        /// decodes as <see cref="ImageReadStatus.Ok"/>, and nothing here tells it from a complete file. Bad data never throws.
        /// </summary>
        /// <param name="coverWidth">
        /// With <paramref name="coverHeight"/>, the box the picture must cover: when both are above 0 the result is the smallest
        /// picture of the source's own shape that has both sides at least that long, and never larger than the source. A JPEG is
        /// decoded straight to a fraction of its size where that still covers the box (a 4K background to at most an eighth per
        /// side), which costs a fraction of a full decode; every format ends at the same exact size, but the caller still resizes
        /// to the size it needs. 0 or less decodes at full size.
        /// </param>
        /// <param name="coverHeight">See <paramref name="coverWidth"/>.</param>
        /// <param name="maxSide">
        /// The longest side of the file's picture the caller accepts. It is checked from the header, together with
        /// <see cref="MaxSide"/> and <see cref="MaxPixels"/>, before any pixel buffer exists.
        /// </param>
        /// <param name="image">The picture when the result is <see cref="ImageReadStatus.Ok"/>, otherwise null.</param>
        public static ImageReadStatus Decode(
            ReadOnlySpan<byte> data, out RgbaImage? image, int coverWidth = 0, int coverHeight = 0, int maxSide = int.MaxValue)
        {
            if (UseManagedJpegDecoder && TryDetectFormat(data, out ImageFileFormat detected) && detected == ImageFileFormat.Jpeg)
                return DecodeJpegManaged(data, out image, coverWidth, coverHeight, maxSide);

            image = null;
            ImageReadStatus status = Open(data, out OpenedImage? opened, out ImageHeader header);
            using (opened)
            {
                if (status != ImageReadStatus.Ok) return status;

                // Open leaves no decoder when the header is over the hard limits, so the null case is that refusal.
                if (opened == null || header.Width > maxSide || header.Height > maxSide || ExceedsBuiltInLimits(header))
                    return ImageReadStatus.TooLarge;

                (int targetWidth, int targetHeight) = CoverSize(header.Width, header.Height, coverWidth, coverHeight);
                (int decodeWidth, int decodeHeight) = (header.Width, header.Height);
                if (header.Format == ImageFileFormat.Jpeg && (targetWidth != header.Width || targetHeight != header.Height))
                    (decodeWidth, decodeHeight) = SmallestJpegDecode(opened.Codec, targetWidth, targetHeight, decodeWidth, decodeHeight);

                var pixels = new RgbaPixel[decodeWidth * decodeHeight];
                if (!TryReadPixels(opened.Codec, pixels, decodeWidth, decodeHeight)) return ImageReadStatus.Corrupt;

                var decoded = new RgbaImage(pixels, decodeWidth, decodeHeight);
                image = decodeWidth == targetWidth && decodeHeight == targetHeight
                    ? decoded
                    : ImageProcessing.Resize(decoded, targetWidth, targetHeight);
                return ImageReadStatus.Ok;
            }
        }

        /// <summary>
        /// Reads the file at <paramref name="path"/> and decodes it as <see cref="Decode"/> does, while other programs may write
        /// or delete it. A file that cannot be read throws what <see cref="File.ReadAllBytes"/> throws
        /// (<see cref="FileNotFoundException"/> and other <see cref="IOException"/>s,
        /// <see cref="UnauthorizedAccessException"/>): only the file's content is reported as a status.
        /// </summary>
        public static ImageReadStatus DecodeFile(
            string path, out RgbaImage? image, int coverWidth = 0, int coverHeight = 0, int maxSide = int.MaxValue)
            => Decode(ReadShared(path), out image, coverWidth, coverHeight, maxSide);

        // File.ReadAllBytes would keep other programs from writing the file, and a picture can be another game's.
        private static byte[] ReadShared(string path)
        {
            using FileStream stream = SongFiles.OpenShared(path);
            if (stream.Length > Array.MaxLength)
                throw new IOException($"ERR_IMAGE_FILE_TOO_LARGE: {path} holds {stream.Length} bytes.");
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }

        private static ReadOnlySpan<byte> PngSignature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        private static ReadOnlySpan<byte> JpegSignature => new byte[] { 0xFF, 0xD8, 0xFF };

        private static ReadOnlySpan<byte> IcoSignature => new byte[] { 0x00, 0x00, 0x01, 0x00 };

        private static ReadOnlySpan<byte> CurSignature => new byte[] { 0x00, 0x00, 0x02, 0x00 };

        private static ReadOnlySpan<byte> JpegXlCodestream => new byte[] { 0xFF, 0x0A };

        private static ReadOnlySpan<byte> JpegXlContainer => new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A };

        /// <summary>
        /// The decoder behind an <see cref="Open"/>: the codec reads from the data lazily, so both live and die together.
        /// </summary>
        private sealed class OpenedImage(SKData data, SKCodec codec) : IDisposable
        {
            public SKCodec Codec { get; } = codec;

            public void Dispose()
            {
                Codec.Dispose();
                data.Dispose();
            }
        }

        /// <summary>What a file's own header says about its size, read from the bytes without the decoder.</summary>
        private enum ClaimKind
        {
            /// <summary>The header is missing, damaged, cut off or of a layout this reader does not know.</summary>
            Unreadable,

            /// <summary>The header declares a side of 0.</summary>
            Empty,

            /// <summary>The header declares a size with both sides above 0.</summary>
            Sized,

            /// <summary>The header is structurally corrupt before any valid frame (for example EOF inside JPEG fill bytes).</summary>
            Corrupt,

            /// <summary>The header is structurally corrupt (for example a duplicate JPEG frame header) after declaring a valid first frame size.</summary>
            CorruptSized
        }

        private readonly record struct HeaderClaim(ClaimKind Kind, ImageHeader Header)
        {
            public static HeaderClaim None => new(ClaimKind.Unreadable, default);

            public static HeaderClaim EmptyPicture => new(ClaimKind.Empty, default);

            public static HeaderClaim Corrupt => new(ClaimKind.Corrupt, default);

            /// <summary>A declared size; a side above <see cref="int.MaxValue"/> is reported as <see cref="int.MaxValue"/>, still over every limit.</summary>
            public static HeaderClaim Of(ImageFileFormat format, long width, long height)
                => width <= 0 || height <= 0
                    ? EmptyPicture
                    : new HeaderClaim(ClaimKind.Sized, new ImageHeader(format, (int)Math.Min(width, int.MaxValue), (int)Math.Min(height, int.MaxValue)));
        }

        /// <summary>
        /// The size <paramref name="data"/> declares in its own header: PNG, JPEG, BMP and GIF are read, WebP is left to the
        /// decoder (<see cref="ClaimKind.Unreadable"/>). The decoder refuses sizes of its own (a PNG side beyond a million, a JPEG
        /// beyond 65,500, a BMP beyond 65,535) by failing to open the file, and it takes a GIF canvas from the first frame when the
        /// screen declares no size, so the header is the only place the claim is the same for every file.
        /// </summary>
        private static HeaderClaim ReadClaim(ReadOnlySpan<byte> data, ImageFileFormat format) => format switch
        {
            ImageFileFormat.Png => ReadPngClaim(data),
            ImageFileFormat.Jpeg => ReadJpegClaim(data),
            ImageFileFormat.Bmp => ReadBmpClaim(data),
            ImageFileFormat.Gif => ReadGifClaim(data),
            _ => HeaderClaim.None
        };

        private static bool ExceedsBuiltInLimits(ImageHeader header)
            => header.Width > MaxSide || header.Height > MaxSide || (long)header.Width * header.Height > MaxPixels;

        private static HeaderClaim ReadPngClaim(ReadOnlySpan<byte> data)
        {
            if (data.Length < 24 || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != 13 || !data.Slice(12, 4).SequenceEqual("IHDR"u8))
                return HeaderClaim.None;

            return HeaderClaim.Of(ImageFileFormat.Png, BinaryPrimitives.ReadUInt32BigEndian(data[16..]), BinaryPrimitives.ReadUInt32BigEndian(data[20..]));
        }

        private static HeaderClaim ReadJpegClaim(ReadOnlySpan<byte> data)
        {
            int position = 2;
            HeaderClaim? firstFrame = null;

            // Every pass moves past at least the marker's own byte, so the walk ends at the end of the data at the latest.
            while (true)
            {
                // A marker is 0xFF and its code; any number of further 0xFF fill bytes may sit between them.
                if (position >= data.Length || data[position] != 0xFF)
                    return firstFrame ?? HeaderClaim.None;
                while (position < data.Length && data[position] == 0xFF) position++;
                if (position >= data.Length)
                    return firstFrame ?? HeaderClaim.Corrupt;

                byte marker = data[position++];
                if (marker == 0x00)
                    return firstFrame ?? HeaderClaim.None;

                // Markers with no length: TEM, RSTn and SOI.
                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD8) continue;

                // The scan or the end ends the pre-scan header walk.
                if (marker == 0xD9 || marker == 0xDA)
                    return firstFrame ?? HeaderClaim.None;

                if (position + 2 > data.Length)
                    return firstFrame ?? HeaderClaim.None;
                int length = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
                if (length < 2)
                    return firstFrame ?? HeaderClaim.None;

                // Start of frame: SOF0 to SOF15 without DHT (C4), JPG (C8) and DAC (CC). The segment is length, precision, height, width.
                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                {
                    if (firstFrame is HeaderClaim existing)
                    {
                        return existing.Kind == ClaimKind.Sized
                            ? new HeaderClaim(ClaimKind.CorruptSized, existing.Header)
                            : HeaderClaim.Corrupt;
                    }

                    if (length < 8 || position + 7 > data.Length) return HeaderClaim.None;

                    int height = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 3)..]);
                    int width = BinaryPrimitives.ReadUInt16BigEndian(data[(position + 5)..]);
                    HeaderClaim claim = HeaderClaim.Of(ImageFileFormat.Jpeg, width, height);
                    if (claim.Kind == ClaimKind.Empty || ExceedsBuiltInLimits(claim.Header))
                        return claim;
                    firstFrame = claim;
                }

                // The length counts its own two bytes; a length that runs past the data ends the walk on the next pass.
                position += length;
            }
        }

        // The 14-byte file header is followed by the bitmap header, whose first field is its own size. The 12-byte OS/2 form
        // keeps width and height in 16 bits; every later form keeps them in 32-bit signed fields at the same place, and a negative
        // height means the rows run top to bottom, so only its magnitude is the picture's height.
        private static HeaderClaim ReadBmpClaim(ReadOnlySpan<byte> data)
        {
            if (data.Length < 18) return HeaderClaim.None;

            uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(data[14..]);
            if (headerSize == 12)
            {
                if (data.Length < 22) return HeaderClaim.None;

                return HeaderClaim.Of(ImageFileFormat.Bmp, BinaryPrimitives.ReadUInt16LittleEndian(data[18..]), BinaryPrimitives.ReadUInt16LittleEndian(data[20..]));
            }

            if (headerSize < 40 || data.Length < 26) return HeaderClaim.None;

            int width = BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
            long height = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);

            // A negative width has no meaning; the decoder judges such a file.
            return width < 0 ? HeaderClaim.None : HeaderClaim.Of(ImageFileFormat.Bmp, width, Math.Abs(height));
        }

        // The logical screen descriptor follows the 6-byte signature: width and height, 16 bits each.
        private static HeaderClaim ReadGifClaim(ReadOnlySpan<byte> data)
        {
            if (data.Length < 10) return HeaderClaim.None;

            return HeaderClaim.Of(ImageFileFormat.Gif, BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[8..]));
        }

        /// <summary>
        /// Judges the leading bytes and the size the header claims, then lets the decoder read the header and confirm the format.
        /// Nothing is decoded. <paramref name="header"/> is set exactly when the result is <see cref="ImageReadStatus.Ok"/>.
        /// A header over <see cref="MaxSide"/> or <see cref="MaxPixels"/> is Ok with no decoder: <paramref name="opened"/> is
        /// null then, and set otherwise whenever the result is Ok.
        /// </summary>
        private static ImageReadStatus Open(ReadOnlySpan<byte> data, out OpenedImage? opened, out ImageHeader header)
        {
            opened = null;
            header = default;
            if (!TryDetectFormat(data, out ImageFileFormat detected))
                return IsOtherImageFormat(data) ? ImageReadStatus.FormatNotAllowed : ImageReadStatus.NotAnImage;

            HeaderClaim claim = ReadClaim(data, detected);
            if (claim.Kind is ClaimKind.Empty or ClaimKind.Corrupt or ClaimKind.CorruptSized)
                return ImageReadStatus.Corrupt;
            if (claim.Kind == ClaimKind.Sized && ExceedsBuiltInLimits(claim.Header))
            {
                header = claim.Header;
                return ImageReadStatus.Ok;
            }

            SKData copy = SKData.CreateCopy(data);
            SKCodec? codec = SKCodec.Create(copy);
            if (codec == null)
            {
                copy.Dispose();
                return ImageReadStatus.Corrupt;
            }

            // The decoder sniffs the bytes on its own; if it reads them as another format than the signature promised, the file
            // is not what its start claims, and it is not decoded.
            if (ToAllowedFormat(codec.EncodedFormat) != detected)
            {
                codec.Dispose();
                copy.Dispose();
                return ImageReadStatus.FormatNotAllowed;
            }

            SKImageInfo info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0)
            {
                codec.Dispose();
                copy.Dispose();
                return ImageReadStatus.Corrupt;
            }

            header = new ImageHeader(detected, info.Width, info.Height);
            opened = new OpenedImage(copy, codec);
            return ImageReadStatus.Ok;
        }

        private static ImageFileFormat? ToAllowedFormat(SKEncodedImageFormat format) => format switch
        {
            SKEncodedImageFormat.Png => ImageFileFormat.Png,
            SKEncodedImageFormat.Jpeg => ImageFileFormat.Jpeg,
            SKEncodedImageFormat.Webp => ImageFileFormat.Webp,
            SKEncodedImageFormat.Gif => ImageFileFormat.Gif,
            SKEncodedImageFormat.Bmp => ImageFileFormat.Bmp,
            _ => null
        };

        /// <summary>
        /// Whether the bytes start like an image format the decoder knows but the app does not read: TIFF (also BigTIFF), ICO and
        /// CUR, the ISO base media family (AVIF, HEIC), and JPEG XL. These are refused by name instead of reported as not an image.
        /// </summary>
        private static bool IsOtherImageFormat(ReadOnlySpan<byte> data)
        {
            if (data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8) || data.StartsWith("II+\0"u8) || data.StartsWith("MM\0+"u8)) return true;
            if (data.StartsWith(IcoSignature) || data.StartsWith(CurSignature)) return true;
            if (data.StartsWith(JpegXlCodestream) || data.StartsWith(JpegXlContainer)) return true;
            if (data.Length < 12 || !data.Slice(4, 4).SequenceEqual("ftyp"u8)) return false;

            ReadOnlySpan<byte> brand = data.Slice(8, 4);
            return brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8) || brand.SequenceEqual("heic"u8)
                || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("hevx"u8)
                || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8);
        }

        /// <summary>
        /// The size to hand back for a cover box: the smallest size of the picture's own shape with both sides at least the box's,
        /// or the picture's own size when that would enlarge it or no box is given. The two side ratios are compared by
        /// cross-multiplication and the other side rounded up in integers, so the result never misses the box by a float error.
        /// </summary>
        private static (int Width, int Height) CoverSize(int width, int height, int boxWidth, int boxHeight)
        {
            if (boxWidth <= 0 || boxHeight <= 0) return (width, height);

            if ((long)boxWidth * height >= (long)boxHeight * width)
            {
                if (boxWidth >= width) return (width, height);
                return (boxWidth, (int)(((long)height * boxWidth + width - 1) / width));
            }

            if (boxHeight >= height) return (width, height);
            return ((int)(((long)width * boxHeight + height - 1) / height), boxHeight);
        }

        /// <summary>
        /// The size of the smallest JPEG decode that still covers <paramref name="targetWidth"/>×<paramref name="targetHeight"/>. The
        /// codec decodes at eighths of the full size and rounds an arbitrary scale to the nearest one, which may fall short of the
        /// box, so each eighth is asked for in turn and its answer checked.
        /// </summary>
        private static (int Width, int Height) SmallestJpegDecode(SKCodec codec, int targetWidth, int targetHeight, int fullWidth, int fullHeight)
        {
            for (int eighths = 1; eighths < 8; eighths++)
            {
                SKSizeI size = codec.GetScaledDimensions(eighths / 8f);
                if (size.Width >= targetWidth && size.Height >= targetHeight && size.Width <= fullWidth && size.Height <= fullHeight)
                    return (size.Width, size.Height);
            }

            return (fullWidth, fullHeight);
        }

        /// <summary>
        /// Decodes the first frame into <paramref name="pixels"/> at <paramref name="width"/>×<paramref name="height"/>. Straight alpha and
        /// no colour space: the bytes are the file's own values, not converted to any working space. Anything the decoder does not
        /// report as a complete decode, including input that ends early, is a failure.
        /// </summary>
        private static unsafe bool TryReadPixels(SKCodec codec, RgbaPixel[] pixels, int width, int height)
        {
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            fixed (RgbaPixel* destination = pixels)
                return codec.GetPixels(info, (IntPtr)destination) == SKCodecResult.Success;
        }

        // SkiaSharp.NativeAssets.Win32 4.158.0 emits a 1-byte nop between call _setjmp and the
        // CFG GuardLongJumpTargetTable entry in SkJpegCodec, so any libjpeg longjmp error fast-fails
        // the process on Windows. Route JPEG identify/decode through managed ImageSharp on Windows.
        private static readonly bool UseManagedJpegDecoder = OperatingSystem.IsWindows();

        // Only the JPEG reader, and no color profile or other extra data: known faults of this ImageSharp version are in the parts
        // that are left out (Directory.Build.props). ImageSharpReachTests holds the game to it.
        internal static readonly DecoderOptions ManagedJpegDecoderOptions = new()
        {
            Configuration = new SixLabors.ImageSharp.Configuration(new JpegConfigurationModule()),
            SkipMetadata = true
        };

        private static ImageReadStatus IdentifyJpegManaged(ReadOnlySpan<byte> data, out ImageHeader header)
        {
            header = default;
            HeaderClaim claim = ReadJpegClaim(data);
            if (claim.Kind != ClaimKind.Sized)
                return ImageReadStatus.Corrupt;
            if (ExceedsBuiltInLimits(claim.Header))
            {
                header = claim.Header;
                return ImageReadStatus.Ok;
            }

            try
            {
                ImageInfo info = Image.Identify(ManagedJpegDecoderOptions, data);
                if (info.Width <= 0 || info.Height <= 0)
                    return ImageReadStatus.Corrupt;
                if (info.Width != claim.Header.Width || info.Height != claim.Header.Height)
                    return ImageReadStatus.Corrupt;
                header = new ImageHeader(ImageFileFormat.Jpeg, info.Width, info.Height);
                return ImageReadStatus.Ok;
            }
            catch (Exception ex) when (IsImageSharpDecodeException(ex))
            {
                return ImageReadStatus.Corrupt;
            }
        }

        private static ImageReadStatus DecodeJpegManaged(
            ReadOnlySpan<byte> data, out RgbaImage? image, int coverWidth = 0, int coverHeight = 0, int maxSide = int.MaxValue)
        {
            image = null;
            ImageReadStatus status = IdentifyJpegManaged(data, out ImageHeader header);
            if (status != ImageReadStatus.Ok) return status;

            if (header.Width > maxSide || header.Height > maxSide || ExceedsBuiltInLimits(header))
                return ImageReadStatus.TooLarge;

            if (!HasJpegEndOfImage(data))
                return ImageReadStatus.Corrupt;

            try
            {
                using Image<Rgba32> decodedImage = Image.Load<Rgba32>(ManagedJpegDecoderOptions, data);
                if (decodedImage.Width != header.Width || decodedImage.Height != header.Height)
                    return ImageReadStatus.Corrupt;

                var pixels = new RgbaPixel[decodedImage.Width * decodedImage.Height];
                decodedImage.CopyPixelDataTo(MemoryMarshal.AsBytes(pixels.AsSpan()));
                var decoded = new RgbaImage(pixels, decodedImage.Width, decodedImage.Height);
                (int targetWidth, int targetHeight) = CoverSize(header.Width, header.Height, coverWidth, coverHeight);
                image = decoded.Width == targetWidth && decoded.Height == targetHeight
                    ? decoded
                    : ImageProcessing.Resize(decoded, targetWidth, targetHeight);
                return ImageReadStatus.Ok;
            }
            catch (Exception ex) when (IsImageSharpDecodeException(ex))
            {
                return ImageReadStatus.Corrupt;
            }
        }

        private static bool HasJpegEndOfImage(ReadOnlySpan<byte> data)
        {
            int pos = 2;
            bool seenScan = false;
            while (pos < data.Length)
            {
                if (data[pos] != 0xFF) return false;
                while (pos < data.Length && data[pos] == 0xFF) pos++;
                if (pos >= data.Length) return false;

                byte marker = data[pos++];
                if (marker == 0x00) return false;
                if (marker == 0xD9) return seenScan;
                if (marker == 0x01 || marker is >= 0xD0 and <= 0xD8) continue;

                if (pos + 2 > data.Length) return false;
                int length = BinaryPrimitives.ReadUInt16BigEndian(data[pos..]);
                if (length < 2 || pos + length > data.Length) return false;
                pos += length;

                if (marker != 0xDA) continue;
                seenScan = true;
                while (pos < data.Length)
                {
                    int nextFf = data[pos..].IndexOf((byte)0xFF);
                    if (nextFf < 0) return false;
                    pos += nextFf;
                    int markerStart = pos;
                    while (pos < data.Length && data[pos] == 0xFF) pos++;
                    if (pos >= data.Length) return false;

                    byte next = data[pos];
                    if (next == 0x00 || next is >= 0xD0 and <= 0xD7)
                    {
                        pos++;
                        continue;
                    }

                    pos = markerStart;
                    break;
                }
            }
            return false;
        }

        // ImageSharp 3.1.11's JpegDecoderCore can throw NullReferenceException or IndexOutOfRangeException
        // on truncated/malformed marker streams when frame metadata is incomplete.
        private static bool IsImageSharpDecodeException(Exception ex) =>
            ex is ImageFormatException or NotSupportedException or InvalidOperationException
                or ArgumentException or IOException or NullReferenceException or IndexOutOfRangeException;
    }
}
