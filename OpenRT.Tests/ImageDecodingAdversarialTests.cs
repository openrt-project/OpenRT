using System.Buffers.Binary;
using System.Collections.Concurrent;
using OpenRT.Graphics;
using OpenRT.UI.Kit;
using static OpenRT.Tests.ImageAdversarialKit;

namespace OpenRT.Tests
{
    /// <summary>
    /// The image decoder against hostile bytes: every prefix of every format, seeded mutations, lying headers, pixel data that
    /// ends early, polyglots, refused formats behind allowed file names, and many threads at once. For any input the answer is a
    /// documented refusal or a picture whose buffer holds exactly width × height pixels within the limits; a cut file never comes
    /// back half decoded; a header over the limits is refused before any pixel memory exists. The one documented exception is a
    /// JPEG scan cut short but closed by an end-of-image marker, which may decode with the decoder's own fill at its declared size.
    /// </summary>
    [TestFixture]
    public class ImageDecodingAdversarialTests
    {
        // Cutting this many bytes off an incompressible file always takes pixel data with it, not only the trailer, checksum or
        // end marker, so such a cut must be refused rather than merely not half decoded.
        private const int PixelTail = 64;

        private static readonly string[] CorpusNames =
        {
            "png noise 7x5", "png translucent gradient 9x6", "png hidden colour 5x4", "jpeg noise 16x16", "jpeg gradient 33x17",
            "webp lossless noise 6x6", "gif noise 9x7", "gif two frames", "bmp noise 11x7", "bmp core header 7x5", "webp animated 5x4",
            "png animated 5x4"
        };

        private static readonly ConcurrentDictionary<string, CorpusFile> CorpusCache = new();

        private static readonly string[] MutationNames = { "flip", "byte", "edge byte", "edge word", "insert", "delete", "repeat", "cut" };

        private static readonly byte[] EdgeBytes = { 0x00, 0x01, 0x7F, 0x80, 0xFE, 0xFF };

        private static readonly uint[] EdgeWords = { 0, 1, 0x7FFF_FFFF, 0x8000_0000, 0xFFFF_FFFF, 0x0001_0000, 0x0000_FFFF, 0x4000 };

        private static readonly (string Name, byte[] Start, ImageReadStatus? Expected)[] Signatures =
        {
            ("png", PngSignature, null),
            ("png header chunk", PngSignature.Concat(new byte[] { 0, 0, 0, 13 }).Concat("IHDR"u8.ToArray()).ToArray(), null),
            ("jpeg", new byte[] { 0xFF, 0xD8, 0xFF }, null),
            ("jpeg frame", new byte[] { 0xFF, 0xD8, 0xFF, 0xC0 }, null),
            ("webp", "RIFF\0\0\0\0WEBP"u8.ToArray(), null),
            ("webp lossless", "RIFF\0\0\0\0WEBPVP8L"u8.ToArray(), null),
            ("webp extended", "RIFF\0\0\0\0WEBPVP8X"u8.ToArray(), null),
            ("gif87a", "GIF87a"u8.ToArray(), null),
            ("gif89a", "GIF89a"u8.ToArray(), null),
            ("bmp", "BM"u8.ToArray(), null),
            ("tiff", "II*\0"u8.ToArray(), ImageReadStatus.FormatNotAllowed),
            ("tiff big-endian", "MM\0*"u8.ToArray(), ImageReadStatus.FormatNotAllowed),
            ("bigtiff", "II+\0"u8.ToArray(), ImageReadStatus.FormatNotAllowed),
            ("bigtiff big-endian", "MM\0+"u8.ToArray(), ImageReadStatus.FormatNotAllowed),
            ("ico", new byte[] { 0, 0, 1, 0 }, ImageReadStatus.FormatNotAllowed),
            ("cur", new byte[] { 0, 0, 2, 0 }, ImageReadStatus.FormatNotAllowed),
            ("jpeg xl codestream", new byte[] { 0xFF, 0x0A }, ImageReadStatus.FormatNotAllowed),
            ("jpeg xl container", new byte[] { 0, 0, 0, 0x0C, 0x4A, 0x58, 0x4C, 0x20, 0x0D, 0x0A, 0x87, 0x0A }, ImageReadStatus.FormatNotAllowed),
            ("avif", Ftyp("avif"), ImageReadStatus.FormatNotAllowed),
            ("heic", Ftyp("heic"), ImageReadStatus.FormatNotAllowed),
            ("heif image", Ftyp("mif1"), ImageReadStatus.FormatNotAllowed)
        };

        private static readonly string[] RefusedNames =
        {
            "tiff", "tiff big-endian", "bigtiff", "ico wrapping a png", "cur wrapping a png", "jpeg xl codestream", "avif", "heic", "wbmp"
        };

        private static readonly string[] PolyglotNames =
        {
            "png signature then a jpeg", "png signature then a gif", "gif signature then a bmp", "bmp tag then a png",
            "jpeg start then a png", "webp header then a gif"
        };

        private sealed record CorpusFile(string Name, byte[] Bytes, RgbaImage? Exact, bool ColourUnderTransparency, bool Incompressible);

        private sealed record Mutation(int Source, Edit[] Edits, int CoverWidth, int CoverHeight, int MaxSide);

        private readonly record struct Edit(int Op, int At, int Value);

        private sealed record SignatureCase(int Signature, byte[] Tail);

        private sealed record LosslessCase(int Format, int Width, int Height, int Seed);

        private sealed record ScanCut(int Source, int Kept, int CoverWidth, int CoverHeight);

        [TestCaseSource(nameof(CorpusNames))]
        [CancelAfter(TimeLimitMs)]
        public void EachFileDecodesToItsExactPictureAndAnAnimationToItsFirstFrame(string name)
        {
            CorpusFile file = Corpus(name);
            Guarded(name, running =>
            {
                running($"Decode of {name}");
                PropertyFailure? failure = CheckDecodeContract(file.Bytes, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                if (status != ImageReadStatus.Ok || image == null) return $"{name} is {status}; bytes {Hex(file.Bytes, 96)}";
                if (file.Exact == null) return null;
                string? difference = FirstDifference(file.Exact, image, file.ColourUnderTransparency);
                return difference == null ? null : $"{name}: {difference}";
            });
        }

        [TestCaseSource(nameof(CorpusNames))]
        [CancelAfter(TimeLimitMs)]
        public void EveryPrefixIsRefusedOrIsTheWholePicture(string name)
        {
            CorpusFile file = Corpus(name);
            Guarded(name, running =>
            {
                running($"Decode of the whole {name}");
                if (ImageDecoding.Decode(file.Bytes, out RgbaImage? whole) != ImageReadStatus.Ok || whole == null)
                    return $"the whole {name} does not decode";

                for (int length = 0; length < file.Bytes.Length; length++)
                {
                    byte[] prefix = file.Bytes[..length];
                    string cut = $"{name} cut to its first {length} of {file.Bytes.Length} bytes";
                    running($"Decode of {cut}");
                    PropertyFailure? failure = CheckDecodeContract(prefix, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                    if (failure != null) return $"{cut}: [{failure.Kind}] {failure.Detail}";
                    if (status == ImageReadStatus.Ok && FirstDifference(whole, image!) is { } difference)
                        return $"{cut} decodes as a picture that is not the whole one: {difference}. Last bytes kept: {Hex(prefix.AsSpan(Math.Max(0, length - 24)))}";

                    if (file.Incompressible && length <= file.Bytes.Length - PixelTail)
                    {
                        bool refused = length >= 12 ? status == ImageReadStatus.Corrupt : status is ImageReadStatus.NotAnImage or ImageReadStatus.Corrupt;
                        if (!refused) return $"{cut}, which lacks pixel data, is {status}, expected Corrupt";
                    }
                }

                return null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void SeededMutationsOfEveryFormatKeepTheContract()
        {
            CorpusFile[] corpus = CorpusNames.Select(Corpus).ToArray();
            Guarded(nameof(SeededMutationsOfEveryFormatKeepTheContract), running => ForAll<Mutation>(
                "mutated files", 601,
                rng =>
                {
                    int source = rng.Next(corpus.Length);
                    Edit[] edits = Enumerable.Range(0, 1 + rng.Next(4)).Select(_ => new Edit(rng.Next(8), rng.Next(), rng.Next())).ToArray();
                    bool cover = rng.Next(2) == 0;
                    int coverWidth = cover ? 1 + rng.Next(64) : 0;
                    int coverHeight = cover ? 1 + rng.Next(64) : 0;
                    int maxSide = rng.Next(4) == 0 ? 1 + rng.Next(64) : int.MaxValue;
                    return new Mutation(source, edits, coverWidth, coverHeight, maxSide);
                },
                m => CheckDecodeContract(Apply(corpus[m.Source].Bytes, m.Edits, null), m.CoverWidth, m.CoverHeight, m.MaxSide, out _, out _),
                ShrinkMutation,
                m => DescribeMutation(corpus, m),
                running));
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void RandomBytesBehindEverySignatureKeepTheContract()
        {
            Guarded(nameof(RandomBytesBehindEverySignatureKeepTheContract), running => ForAll<SignatureCase>(
                "bytes behind a signature", 602,
                rng =>
                {
                    var tail = new byte[rng.Next(97)];
                    rng.NextBytes(tail);
                    return new SignatureCase(rng.Next(Signatures.Length), tail);
                },
                c =>
                {
                    var (_, start, expected) = Signatures[c.Signature];
                    byte[] data = start.Concat(c.Tail).ToArray();
                    PropertyFailure? failure = CheckDecodeContract(data, 0, 0, int.MaxValue, out ImageReadStatus status, out _)
                        ?? CheckDecodeContract(data, 7, 5, int.MaxValue, out _, out _);
                    if (failure != null) return failure;
                    return expected == null || status == expected ? null : new PropertyFailure("status", $"{status}, expected {expected}");
                },
                c => c.Tail.Length == 0
                    ? Array.Empty<SignatureCase>()
                    : new[] { c with { Tail = c.Tail[..(c.Tail.Length / 2)] }, c with { Tail = c.Tail[..^1] }, c with { Tail = new byte[c.Tail.Length] } },
                c => $"{Signatures[c.Signature].Name} then {Hex(c.Tail, 96)}",
                running));
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void LosslessFilesOfAnySizeDecodeToTheirExactPixels()
        {
            string[] formats = { "png", "webp lossless", "bmp", "gif" };
            Guarded(nameof(LosslessFilesOfAnySizeDecodeToTheirExactPixels), running => ForAll<LosslessCase>(
                "lossless round trip", 603,
                rng =>
                {
                    int shape = rng.Next(5);
                    int width = shape == 0 ? 1 : 1 + rng.Next(shape == 1 ? 64 : 24);
                    int height = shape == 1 ? 1 : 1 + rng.Next(shape == 0 ? 64 : 24);
                    return new LosslessCase(rng.Next(formats.Length), width, height, rng.Next());
                },
                c =>
                {
                    (byte[] file, RgbaImage expected, bool colourUnderTransparency) = LosslessFile(c);
                    PropertyFailure? failure = CheckDecodeContract(file, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                    if (failure != null) return failure;
                    if (status != ImageReadStatus.Ok || image == null) return new PropertyFailure("refused", $"{status}; bytes {Hex(file, 64)}");
                    return FirstDifference(expected, image, colourUnderTransparency) is { } difference ? new PropertyFailure("pixels", difference) : null;
                },
                c => new[] { c with { Width = Math.Max(1, c.Width / 2) }, c with { Height = Math.Max(1, c.Height / 2) } }.Where(n => n != c),
                c => $"{formats[c.Format]} {c.Width}x{c.Height}, seed {c.Seed}",
                running));
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void EmptyAndOneByteInputsAreNotAnImage()
        {
            Guarded(nameof(EmptyAndOneByteInputsAreNotAnImage), running =>
            {
                for (int value = -1; value < 256; value++)
                {
                    byte[] data = value < 0 ? Array.Empty<byte>() : new[] { (byte)value };
                    running($"the input {Hex(data)}");
                    ImageReadStatus decoded = ImageDecoding.Decode(data, out RgbaImage? image);
                    ImageReadStatus identified = ImageDecoding.Identify(data, out ImageHeader header);
                    if (decoded != ImageReadStatus.NotAnImage || image != null || identified != ImageReadStatus.NotAnImage || header != default)
                        return $"the input [{Hex(data)}] is {decoded} to Decode and {identified} {header} to Identify";
                    if (ImageDecoding.TryDetectFormat(data, out _) || ImageDecoding.TryReadDeclaredSize(data, out _))
                        return $"the input [{Hex(data)}] is detected as an image";
                }

                return null;
            });
        }

        private static IEnumerable<TestCaseData> OversizedHeaders()
        {
            foreach ((int w, int h) in new[] { (16_385, 1), (1, 16_385), (8_001, 8_000), (65_535, 65_535), (1_000_001, 1), (int.MaxValue, 1) })
                yield return Header("png", w, h);
            foreach ((int w, int h) in new[] { (16_385, 1), (1, 16_385), (8_001, 8_000), (65_500, 65_500), (65_501, 1), (65_535, 65_535) })
                yield return Header("jpeg", w, h);
            foreach ((int w, int h) in new[] { (16_385, 1), (1, 16_385), (8_001, 8_000), (65_535, 65_535), (65_536, 1), (1, -16_385) })
                yield return Header("bmp", w, h);
            foreach ((int w, int h) in new[] { (16_385, 1), (1, 16_385), (8_001, 8_000), (65_535, 65_535) })
                yield return Header("gif", w, h);
            foreach ((int w, int h) in new[] { (16_384, 16_384), (16_384, 3_907) })
                yield return Header("webp", w, h);
        }

        private static IEnumerable<TestCaseData> EmptyHeaders()
        {
            foreach ((string format, int w, int h) in new[] { ("png", 0, 1), ("png", 1, 0), ("jpeg", 0, 8), ("jpeg", 8, 0), ("bmp", 0, 4), ("bmp", 4, 0), ("gif", 0, 4), ("gif", 4, 0) })
                yield return Header(format, w, h);
        }

        [TestCaseSource(nameof(OversizedHeaders))]
        [CancelAfter(TimeLimitMs)]
        public void AHeaderOverTheLimitsIsTooLargeBeforeAnyPixelMemory(string format, int width, int height)
        {
            byte[] file = Claiming(format, width, height);
            Guarded($"{format} claiming {width}x{height}", running =>
            {
                running($"Decode of a {format} claiming {width}x{height}: {Hex(file, 96)}");
                long before = GC.GetAllocatedBytesForCurrentThread();
                ImageReadStatus status = ImageDecoding.Decode(file, out RgbaImage? image);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                ImageReadStatus identified = ImageDecoding.Identify(file, out ImageHeader header);
                if (status != ImageReadStatus.TooLarge || image != null)
                    return $"a {file.Length}-byte {format} whose header claims {width}x{height} is {status}, expected TooLarge (Identify: {identified} {header}). Bytes: {Hex(file, 96)}";
                return allocated > 1_000_000 ? $"refusing it allocated {allocated} managed bytes" : null;
            });
        }

        [TestCaseSource(nameof(EmptyHeaders))]
        [CancelAfter(TimeLimitMs)]
        public void AHeaderClaimingAnEmptyPictureIsCorrupt(string format, int width, int height)
        {
            byte[] file = Claiming(format, width, height);
            Guarded($"{format} claiming {width}x{height}", running =>
            {
                running($"Decode of a {format} claiming {width}x{height}");
                PropertyFailure? failure = CheckDecodeContract(file, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Corrupt
                    ? null
                    : $"a {format} whose header claims {width}x{height} is {status}{(image == null ? "" : $" as {image.Width}x{image.Height}")}, expected Corrupt. Bytes: {Hex(file, 96)}";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AJpegWhoseScanIsOnlyItsEndMarkerIsCorruptOrItsDeclaredSize()
        {
            // The minimal short scan: every header segment of a 16x16 JPEG, then the end-of-image marker where the scan data
            // belongs. The decoder may fill the missing scan itself, as Decode documents, but never answers with another size, a
            // short buffer or an exception. The same bytes without the marker are a cut file, which is refused.
            byte[] jpeg = TestImages.Jpeg(TestImages.Noise(16, 16, 61));
            byte[] open = jpeg[..JpegScanData(jpeg)];
            byte[] closed = open.Concat(new byte[] { 0xFF, 0xD9 }).ToArray();
            Guarded(nameof(AJpegWhoseScanIsOnlyItsEndMarkerIsCorruptOrItsDeclaredSize), running =>
            {
                running($"Decode of the {open.Length} header bytes of a 16x16 JPEG, then FF D9");
                PropertyFailure? failure = CheckShortScan(closed, true, 0, 0) ?? CheckShortScan(closed, true, 7, 5);
                running($"Decode of the same {open.Length} header bytes with no end marker");
                failure ??= CheckShortScan(open, false, 0, 0);
                return failure == null ? null : $"[{failure.Kind}] {failure.Detail}";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AJpegScanCutAnywhereAndClosedByAnEndMarkerIsCorruptOrItsDeclaredSize()
        {
            byte[][] sources = ShortScanSources();
            Guarded(nameof(AJpegScanCutAnywhereAndClosedByAnEndMarkerIsCorruptOrItsDeclaredSize), running => ForAll<ScanCut>(
                "jpeg scan cut and closed", 604,
                rng => GenerateScanCut(rng, sources),
                c => CheckShortScan(CutScan(sources, c, closed: true), true, c.CoverWidth, c.CoverHeight),
                ShrinkScanCut,
                c => DescribeScanCut(sources, c, "then FF D9"),
                running));
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AJpegScanCutAnywhereWithoutAnEndMarkerIsCorrupt()
        {
            byte[][] sources = ShortScanSources();
            Guarded(nameof(AJpegScanCutAnywhereWithoutAnEndMarkerIsCorrupt), running => ForAll<ScanCut>(
                "jpeg scan cut", 606,
                rng => GenerateScanCut(rng, sources),
                c => CheckShortScan(CutScan(sources, c, closed: false), false, c.CoverWidth, c.CoverHeight),
                ShrinkScanCut,
                c => DescribeScanCut(sources, c, "and nothing after"),
                running));
        }

        private static readonly string[] HeaderVariantNames =
        {
            "bmp core header 0x5", "bmp core header 7x0", "bmp core header 16385x1", "bmp core header 65535x65535",
            "bmp info header cut after its size fields", "bmp info header declaring 124 bytes with 40 present",
            "bmp info header with a negative width", "bmp info header with height int.MinValue", "bmp info header with a negative height",
            "bmp header size 16", "gif frame 20000 wide on a 4x4 screen"
        };

        [TestCaseSource(nameof(HeaderVariantNames))]
        [CancelAfter(TimeLimitMs)]
        public void ABmpOrGifHeaderVariantKeepsTheContract(string name)
        {
            (byte[] bytes, ImageReadStatus[] allowed, RgbaImage? exact) = HeaderVariant(name);
            Guarded(name, running =>
            {
                running($"Decode of a {name}: {Hex(bytes, 64)}");
                PropertyFailure? failure = CheckDecodeContract(bytes, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image)
                    ?? CheckDecodeContract(bytes, 3, 2, int.MaxValue, out _, out _);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                if (allowed.Length > 0 && !allowed.Contains(status))
                    return $"a {name} is {status}, expected {string.Join(" or ", allowed)}. Bytes: {Hex(bytes, 64)}";
                return exact != null && FirstDifference(exact, image!) is { } difference ? $"a {name}: {difference}" : null;
            });
        }

        /// <summary>
        /// The narrowed contract for a JPEG whose scan is cut short: closed by an end-of-image marker it is Corrupt, or Ok at exactly
        /// the size its frame header declares (or the cover size that size calls for) with a full buffer; with no marker after the
        /// cut it is Corrupt. The general decoding contract holds either way.
        /// </summary>
        private static PropertyFailure? CheckShortScan(byte[] data, bool closed, int coverWidth, int coverHeight)
        {
            PropertyFailure? failure = CheckDecodeContract(data, coverWidth, coverHeight, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
            if (failure != null) return failure;
            if (!ImageDecoding.TryReadDeclaredSize(data, out ImageHeader declared))
                return new PropertyFailure("no declared size", "the frame header of the cut file declares no size");
            if (!closed)
                return status == ImageReadStatus.Corrupt ? null : new PropertyFailure("a cut scan is not refused", $"{status}, expected Corrupt");
            if (status == ImageReadStatus.Corrupt) return null;
            if (status != ImageReadStatus.Ok || image == null) return new PropertyFailure("status", $"{status}, expected Corrupt or Ok");

            (int width, int height) = ExpectedCover(declared.Width, declared.Height, coverWidth, coverHeight);
            return image.Width == width && image.Height == height && image.Pixels.Length == width * height
                ? null
                : new PropertyFailure("size", $"{image.Width}x{image.Height} with {image.Pixels.Length} pixels; the declared " +
                    $"{declared.Width}x{declared.Height} and box {coverWidth}x{coverHeight} call for {width}x{height}");
        }

        private static byte[][] ShortScanSources() =>
        [
            TestImages.Jpeg(TestImages.Noise(16, 16, 62)), TestImages.Jpeg(TestImages.Noise(48, 32, 63)), TestImages.Jpeg(TestImages.Noise(8, 40, 64), 60)
        ];

        // A cut keeps at least 16 bytes fewer than the whole scan, so pixel data is missing even before the end marker.
        private static ScanCut GenerateScanCut(Random rng, byte[][] sources)
        {
            int source = rng.Next(sources.Length);
            int scan = sources[source].Length - 2 - JpegScanData(sources[source]);
            int kept = rng.Next(Math.Max(1, scan - 16));
            bool cover = rng.Next(2) == 0;
            return new ScanCut(source, kept, cover ? 1 + rng.Next(48) : 0, cover ? 1 + rng.Next(40) : 0);
        }

        private static byte[] CutScan(byte[][] sources, ScanCut c, bool closed)
        {
            byte[] jpeg = sources[c.Source];
            byte[] cut = jpeg[..(JpegScanData(jpeg) + c.Kept)];
            return closed ? cut.Concat(new byte[] { 0xFF, 0xD9 }).ToArray() : cut;
        }

        private static IEnumerable<ScanCut> ShrinkScanCut(ScanCut c)
        {
            if (c.CoverWidth != 0) yield return c with { CoverWidth = 0, CoverHeight = 0 };
            if (c.Kept == 0) yield break;
            yield return c with { Kept = 0 };
            yield return c with { Kept = c.Kept / 2 };
            yield return c with { Kept = c.Kept - 1 };
        }

        private static string DescribeScanCut(byte[][] sources, ScanCut c, string ending) =>
            $"JPEG {c.Source} ({sources[c.Source].Length} bytes) keeping {c.Kept} of its scan bytes {ending}, cover box {c.CoverWidth}x{c.CoverHeight}";

        /// <summary>
        /// Header layouts the size readers branch on: the 12-byte OS/2 core header with its 16-bit sides, an info header cut short or
        /// claiming more bytes than the file holds, signed sides (a negative height means rows from the top), a header size between
        /// the two known forms, and a GIF frame wider than its screen. An empty allowed list means only the contract applies.
        /// </summary>
        private static (byte[] Bytes, ImageReadStatus[] Allowed, RgbaImage? Exact) HeaderVariant(string name)
        {
            RgbaImage picture = TestImages.Noise(4, 4, 71);
            byte[] info = TestImages.Bmp(picture);
            byte[] core = CoreHeaderBmp(TestImages.Noise(7, 5, 72));
            ImageReadStatus[] corrupt = { ImageReadStatus.Corrupt };
            ImageReadStatus[] tooLarge = { ImageReadStatus.TooLarge };
            switch (name)
            {
                case "bmp core header 0x5": return (WithUInt16(core, 18, 0), corrupt, null);
                case "bmp core header 7x0": return (WithUInt16(core, 20, 0), corrupt, null);
                case "bmp core header 16385x1": return (WithUInt16(WithUInt16(core, 18, 16_385), 20, 1), tooLarge, null);
                case "bmp core header 65535x65535": return (WithUInt16(WithUInt16(core, 18, 65_535), 20, 65_535), tooLarge, null);
                case "bmp info header cut after its size fields": return (info[..26], corrupt, null);
                case "bmp info header declaring 124 bytes with 40 present": return (WithInt32(info, 14, 124), corrupt, null);
                case "bmp info header with a negative width": return (WithInt32(info, 18, -4), corrupt, null);
                case "bmp info header with height int.MinValue": return (WithInt32(info, 22, int.MinValue), tooLarge, null);
                case "bmp info header with a negative height": return (WithInt32(info, 22, -4), new[] { ImageReadStatus.Ok }, Flipped(picture));
                case "bmp header size 16": return (WithInt32(info, 14, 16), Array.Empty<ImageReadStatus>(), null);
                case "gif frame 20000 wide on a 4x4 screen":
                    // The first frame descriptor's width sits at byte 38: header 13, palette 12, graphic control 8, then 0x2C, left, top.
                    return (WithUInt16(TestImages.TwoFrameGif(), 38, 20_000), new[] { ImageReadStatus.TooLarge, ImageReadStatus.Corrupt }, null);
                default:
                    throw new ArgumentException($"ERR_TEST_HEADER_VARIANT_UNKNOWN: {name}", nameof(name));
            }
        }

        /// <summary>A 24-bit bitmap with the 12-byte OS/2 core header: 16-bit width and height, bottom-up rows padded to four bytes.</summary>
        private static byte[] CoreHeaderBmp(RgbaImage image)
        {
            const int headerSize = 26;
            int rowBytes = (image.Width * 3 + 3) & ~3;
            var file = new byte[headerSize + rowBytes * image.Height];
            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), headerSize);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), (ushort)image.Width);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(20), (ushort)image.Height);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(22), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 24);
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

        private static byte[] WithInt32(byte[] file, int offset, int value)
        {
            byte[] copy = (byte[])file.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(offset), value);
            return copy;
        }

        private static byte[] WithUInt16(byte[] file, int offset, int value)
        {
            byte[] copy = (byte[])file.Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(offset), (ushort)value);
            return copy;
        }

        private static RgbaImage Flipped(RgbaImage image)
        {
            var flipped = new RgbaImage(image.Width, image.Height);
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                    flipped[x, y] = image[x, image.Height - 1 - y];
            return flipped;
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(31)]
        [TestCase(62)]
        [CancelAfter(TimeLimitMs)]
        public void AGifWhosePixelDataEndsEarlyIsCorrupt(int kept)
        {
            var rng = new Random(31);
            RgbaPixel[] palette = RandomPalette(rng);
            byte[] indices = RandomIndices(rng, 63);
            byte[] gif = Gif(9, 7, palette, new[] { indices[..kept] });
            Guarded($"gif with {kept} of 63 pixels", running =>
            {
                running($"Decode of a 9x7 GIF whose LZW data holds {kept} pixels");
                PropertyFailure? failure = CheckDecodeContract(gif, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Corrupt
                    ? null
                    : $"a complete 9x7 GIF whose frame data ends after {kept} of 63 pixels is {status}" +
                      (image == null ? "" : $"; its last pixel is {image.Pixels[^1]}") + $", expected Corrupt. Bytes: {Hex(gif.AsSpan(781), 96)} (after the palette)";
            });
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(6)]
        [CancelAfter(TimeLimitMs)]
        public void APngWhoseDataHoldsFewerRowsThanItsHeaderIsCorrupt(int rows)
        {
            byte[] png = PngDeclaringHeight(TestImages.Noise(7, rows, 41), 7);
            Guarded($"png with {rows} of 7 rows", running =>
            {
                running($"Decode of a 7x7 PNG whose data holds {rows} rows");
                PropertyFailure? failure = CheckDecodeContract(png, 0, 0, int.MaxValue, out ImageReadStatus status, out _);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Corrupt ? null : $"a 7x7 PNG whose data holds {rows} rows is {status}, expected Corrupt";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AWebpWhoseBitstreamChunkEndsEarlyIsCorrupt()
        {
            byte[] chunk = Vp8lChunk(TestImages.WebpLossless(TestImages.Noise(6, 6, 51)));
            int payload = (int)BinaryPrimitives.ReadUInt32LittleEndian(chunk.AsSpan(4));
            var body = new List<byte>("WEBP"u8.ToArray());
            AddRiffChunk(body, "VP8L", chunk.AsSpan(8, payload / 2).ToArray());
            byte[] webp = Riff(body);
            Guarded(nameof(AWebpWhoseBitstreamChunkEndsEarlyIsCorrupt), running =>
            {
                running("Decode of a WebP whose lossless chunk holds half its bitstream");
                PropertyFailure? failure = CheckDecodeContract(webp, 0, 0, int.MaxValue, out ImageReadStatus status, out _);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Corrupt ? null : $"a WebP whose lossless bitstream stops halfway is {status}, expected Corrupt";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void APngWithAWrongHeaderChecksumIsCorrupt()
        {
            byte[] png = TestImages.Png(TestImages.Noise(4, 4, 42));
            png[29] ^= 0xFF;
            Guarded(nameof(APngWithAWrongHeaderChecksumIsCorrupt), running =>
            {
                running("Decode of a PNG with a wrong header checksum");
                ImageReadStatus decoded = ImageDecoding.Decode(png, out _);
                ImageReadStatus identified = ImageDecoding.Identify(png, out _);
                return decoded == ImageReadStatus.Corrupt && identified == ImageReadStatus.Corrupt
                    ? null
                    : $"a PNG whose header checksum is wrong is {decoded} to Decode and {identified} to Identify, expected Corrupt";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void EmptyPixelChunksAreCorruptAloneAndChangeNothingBeforeTheData()
        {
            byte[] real = TestImages.Png(TestImages.Noise(4, 4, 43));
            List<PngChunk> chunks = PngChunks(real);
            byte[] header = chunks.Single(c => c.Type == "IHDR").Data;
            byte[] alone = PngOf(("IHDR", header), ("IDAT", Array.Empty<byte>()), ("IEND", Array.Empty<byte>()));
            byte[] before = PngOf(new[] { ("IHDR", header), ("IDAT", Array.Empty<byte>()) }
                .Concat(chunks.Where(c => c.Type != "IHDR").Select(c => (c.Type, c.Data))).ToArray());
            Guarded(nameof(EmptyPixelChunksAreCorruptAloneAndChangeNothingBeforeTheData), running =>
            {
                running("Decode of a PNG whose only pixel chunk is empty");
                ImageReadStatus status = ImageDecoding.Decode(alone, out _);
                if (status != ImageReadStatus.Corrupt) return $"a PNG whose only pixel chunk is empty is {status}, expected Corrupt";

                running("Decode of a PNG with an empty pixel chunk before its data");
                ImageDecoding.Decode(real, out RgbaImage? whole);
                PropertyFailure? failure = CheckDecodeContract(before, 0, 0, int.MaxValue, out status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Ok && FirstDifference(whole!, image!) is { } difference
                    ? $"an empty pixel chunk before the data changes the picture: {difference}"
                    : null;
            });
        }

        [TestCase("IHDR", 0x7FFF_FFFFu)]
        [TestCase("tEXt", 0x7FFF_FFFFu)]
        [TestCase("tEXt", 0xFFFF_FFFFu)]
        [TestCase("IDAT", 0xFFFF_FFFFu)]
        [CancelAfter(TimeLimitMs)]
        public void AHugePngChunkLengthIsCorruptWithoutAnAllocation(string chunk, uint length)
        {
            byte[] png = WithChunkLength(chunk, length);
            Guarded($"{chunk} length {length:X8}", running =>
            {
                running($"Decode of a PNG whose {chunk} chunk claims {length} bytes");
                long before = GC.GetAllocatedBytesForCurrentThread();
                ImageReadStatus status = ImageDecoding.Decode(png, out _);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                if (status != ImageReadStatus.Corrupt) return $"a PNG whose {chunk} chunk claims {length} bytes is {status}, expected Corrupt";
                if (chunk == "IHDR" && ImageDecoding.TryReadDeclaredSize(png, out ImageHeader declared)) return $"a broken header chunk declares {declared}";
                return allocated > 1_000_000 ? $"refusing it allocated {allocated} managed bytes" : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void APixelChunkLengthPastTheEndIsRefusedOrTheWholePicture()
        {
            byte[] real = TestImages.Png(TestImages.Noise(4, 4, 44));
            byte[] png = WithChunkLength("IDAT", 0x7FFF_FFFFu);
            Guarded(nameof(APixelChunkLengthPastTheEndIsRefusedOrTheWholePicture), running =>
            {
                running("Decode of a PNG whose pixel chunk claims 2 GiB");
                ImageDecoding.Decode(real, out RgbaImage? whole);
                PropertyFailure? failure = CheckDecodeContract(png, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Ok && FirstDifference(whole!, image!) is { } difference ? $"half decoded: {difference}" : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AJpegWithTwoFrameHeadersIsCorruptAndDeclaresTheFirst()
        {
            byte[] jpeg = TestImages.Jpeg(TestImages.Gradient(8, 8));
            int frame = JpegFrame(jpeg);
            int end = frame + 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(frame + 2));
            byte[] second = jpeg[frame..end];
            BinaryPrimitives.WriteUInt16BigEndian(second.AsSpan(5), 4096);
            BinaryPrimitives.WriteUInt16BigEndian(second.AsSpan(7), 4096);
            byte[] doubled = jpeg[..end].Concat(second).Concat(jpeg[end..]).ToArray();
            Guarded(nameof(AJpegWithTwoFrameHeadersIsCorruptAndDeclaresTheFirst), running =>
            {
                running("Decode of a JPEG with a second frame header claiming 4096x4096");
                ImageReadStatus status = ImageDecoding.Decode(doubled, out _);
                if (status != ImageReadStatus.Corrupt) return $"a JPEG with two frame headers is {status}, expected Corrupt";
                return ImageDecoding.TryReadDeclaredSize(doubled, out ImageHeader declared) && declared == new ImageHeader(ImageFileFormat.Jpeg, 8, 8)
                    ? null
                    : $"the declared size is {declared}, expected the first frame's 8x8";
            });
        }

        [TestCase(0)]
        [TestCase(1)]
        [CancelAfter(TimeLimitMs)]
        public void AJpegSegmentLengthUnderTwoIsRefusedOrTheWholePicture(int length)
        {
            byte[] original = TestImages.Jpeg(TestImages.Gradient(8, 8));
            byte[] jpeg = (byte[])original.Clone();
            BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(4), (ushort)length);
            Guarded($"segment length {length}", running =>
            {
                // The decoder may step over the broken segment to the next marker; only a changed or half-decoded picture is wrong.
                running($"Decode of a JPEG whose first segment has length {length}");
                ImageDecoding.Decode(original, out RgbaImage? whole);
                PropertyFailure? failure = CheckDecodeContract(jpeg, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                if (status == ImageReadStatus.Ok && FirstDifference(whole!, image!) is { } difference)
                    return $"a JPEG whose first segment length is {length} decodes as another picture: {difference}";
                return ImageDecoding.TryReadDeclaredSize(jpeg, out ImageHeader declared) ? $"it declares {declared}" : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AnEndlessRunOfJpegFillBytesIsCorruptAndEnds()
        {
            var data = new byte[1_000_002];
            data.AsSpan().Fill(0xFF);
            data[1] = 0xD8;
            Guarded(nameof(AnEndlessRunOfJpegFillBytesIsCorruptAndEnds), running =>
            {
                running("Decode of a start-of-image marker followed by a million fill bytes");
                ImageReadStatus status = ImageDecoding.Decode(data, out _);
                if (status != ImageReadStatus.Corrupt) return $"a million fill bytes after the start marker are {status}, expected Corrupt";
                running("TryReadDeclaredSize of the same");
                return ImageDecoding.TryReadDeclaredSize(data, out ImageHeader declared) ? $"they declare {declared}" : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void FillBytesBeforeEveryJpegMarkerChangeNoPixel()
        {
            byte[] jpeg = TestImages.Jpeg(TestImages.Gradient(16, 16));
            var padded = new List<byte> { 0xFF, 0xD8 };
            int at = 2;
            while (true)
            {
                byte marker = jpeg[at + 1];
                int end = at + 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
                padded.AddRange(Enumerable.Repeat((byte)0xFF, 100));
                padded.AddRange(jpeg[at..end]);
                at = end;
                if (marker == 0xDA) break;
            }

            padded.AddRange(jpeg[at..]);
            byte[] file = padded.ToArray();
            Guarded(nameof(FillBytesBeforeEveryJpegMarkerChangeNoPixel), running =>
            {
                running("Decode of a JPEG with 100 fill bytes before every header marker");
                ImageDecoding.Decode(jpeg, out RgbaImage? plain);
                PropertyFailure? failure = CheckDecodeContract(file, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                if (status == ImageReadStatus.Ok && FirstDifference(plain!, image!) is { } difference) return $"fill bytes change the picture: {difference}";
                return ImageDecoding.TryReadDeclaredSize(file, out ImageHeader declared) && declared != new ImageHeader(ImageFileFormat.Jpeg, 16, 16)
                    ? $"fill bytes change the declared size to {declared}"
                    : null;
            });
        }

        [TestCaseSource(nameof(PolyglotNames))]
        [CancelAfter(TimeLimitMs)]
        public void APolyglotIsRefused(string name)
        {
            byte[] file = Polyglot(name);
            Guarded(name, running =>
            {
                running($"Decode of the {name} polyglot");
                PropertyFailure? failure = CheckDecodeContract(file, 0, 0, int.MaxValue, out ImageReadStatus status, out _);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Ok ? $"the {name} polyglot decodes. Bytes: {Hex(file, 64)}" : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void APngWithAJpegAppendedIsThePngOrRefused()
        {
            byte[] png = TestImages.Png(TestImages.Noise(5, 5, 45));
            byte[] file = png.Concat(TestImages.Jpeg(TestImages.Gradient(8, 8))).ToArray();
            Guarded(nameof(APngWithAJpegAppendedIsThePngOrRefused), running =>
            {
                running("Decode of a PNG with a JPEG after its end chunk");
                ImageDecoding.Decode(png, out RgbaImage? alone);
                PropertyFailure? failure = CheckDecodeContract(file, 0, 0, int.MaxValue, out ImageReadStatus status, out RgbaImage? image);
                if (failure != null) return $"[{failure.Kind}] {failure.Detail}";
                return status == ImageReadStatus.Ok && FirstDifference(alone!, image!) is { } difference ? $"the appended JPEG shows: {difference}" : null;
            });
        }

        [TestCaseSource(nameof(RefusedNames))]
        [CancelAfter(TimeLimitMs)]
        public void ARefusedFormatStaysRefusedBehindEveryAllowedFileName(string name)
        {
            (byte[] bytes, ImageReadStatus expected) = RefusedFile(name);
            string folder = Directory.CreateTempSubdirectory("openrt-image-adversarial-").FullName;
            try
            {
                Guarded(name, running =>
                {
                    running($"Decode of {name}");
                    if (ImageDecoding.Decode(bytes, out _) is var direct && direct != expected) return $"{name} is {direct}, expected {expected}";
                    foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".PNG" })
                    {
                        string path = Path.Combine(folder, "art" + extension);
                        File.WriteAllBytes(path, bytes);
                        running($"DecodeFile of {name} named art{extension}");
                        ImageReadStatus status = ImageDecoding.DecodeFile(path, out RgbaImage? image);
                        if (status != expected || image != null) return $"{name} named art{extension} is {status}, expected {expected}";
                        running($"ArtImageLoader.Load of {name} named art{extension}");
                        if (ArtImageLoader.Load(path, 1, 1) != null) return $"the art loader shows {name} named art{extension}";
                    }

                    return null;
                });
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void ManyThreadsDecodingAndProcessingAtOnceGiveTheOneThreadAnswers()
        {
            string folder = Directory.CreateTempSubdirectory("openrt-image-adversarial-").FullName;
            try
            {
                List<(string Name, Func<string> Run)> jobs = ConcurrencyJobs(folder);
                string[] expected = jobs.Select(job => job.Run()).ToArray();
                Guarded(nameof(ManyThreadsDecodingAndProcessingAtOnceGiveTheOneThreadAnswers), running =>
                {
                    const int threads = 8;
                    const int perThread = 60;
                    var mismatches = new ConcurrentQueue<string>();
                    using var start = new Barrier(threads);
                    var workers = Enumerable.Range(0, threads).Select(t => new Thread(() =>
                    {
                        Random rng = Rng(t, 605);
                        start.SignalAndWait();
                        for (int i = 0; i < perThread; i++)
                        {
                            int j = rng.Next(jobs.Count);
                            string got;
                            try
                            {
                                got = jobs[j].Run();
                            }
                            catch (Exception ex)
                            {
                                got = $"threw {ex.GetType().FullName}: {ex.Message}";
                            }

                            if (got != expected[j]) mismatches.Enqueue($"thread {t}, call {i}, {jobs[j].Name}: {got}, alone {expected[j]}");
                        }
                    })
                    {
                        IsBackground = true
                    }).ToList();
                    running($"{threads} threads running {perThread} calls each");
                    workers.ForEach(worker => worker.Start());
                    foreach (Thread worker in workers)
                        if (!worker.Join(HangGuard.Limit)) return HangGuard.Message("a decoding thread to finish");
                    return mismatches.IsEmpty ? null : $"{mismatches.Count} answers differ from one thread's; the first: {mismatches.First()}";
                });
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>
        /// The decoding contract for one input: a documented status; a picture exactly when the status is Ok; Decode, Identify,
        /// TryDetectFormat and TryReadDeclaredSize agree with each other; an Ok picture has exactly width × height pixels, lies
        /// within the limits and has the cover size its header calls for; and a cover box never changes whether a file is refused.
        /// </summary>
        private static PropertyFailure? CheckDecodeContract(
            byte[] data, int coverWidth, int coverHeight, int maxSide, out ImageReadStatus status, out RgbaImage? image)
        {
            status = ImageDecoding.Decode(data, out image, coverWidth, coverHeight, maxSide);
            if (!Enum.IsDefined(status)) return new PropertyFailure("undocumented status", ((int)status).ToString());

            ImageReadStatus identified = ImageDecoding.Identify(data, out ImageHeader header);
            if (!Enum.IsDefined(identified)) return new PropertyFailure("undocumented identify status", ((int)identified).ToString());
            bool detected = ImageDecoding.TryDetectFormat(data, out ImageFileFormat format);
            bool declared = ImageDecoding.TryReadDeclaredSize(data, out ImageHeader declaredHeader);

            if (identified == ImageReadStatus.Ok)
            {
                if (!detected || format != header.Format) return new PropertyFailure("identify disagrees with the leading bytes", $"{header}, detected {detected} {format}");
                if (header.Width < 1 || header.Height < 1) return new PropertyFailure("identify reports an empty picture", header.ToString());
                if (declared && declaredHeader != header) return new PropertyFailure("the declared size disagrees with identify", $"declared {declaredHeader}, identified {header}");
            }
            else if (header != default)
            {
                return new PropertyFailure("identify fills a header with a refusal", $"{identified} {header}");
            }

            if (coverWidth > 0 && coverHeight > 0)
            {
                ImageReadStatus plain = ImageDecoding.Decode(data, out _, 0, 0, maxSide);
                if (plain != status) return new PropertyFailure("the cover box changes the answer", $"{status} with the box, {plain} without");
            }

            if (status != ImageReadStatus.Ok)
            {
                if (image != null) return new PropertyFailure("a picture with a refusal", status.ToString());
                bool consistent = status switch
                {
                    ImageReadStatus.NotAnImage or ImageReadStatus.FormatNotAllowed => identified == status,
                    ImageReadStatus.Corrupt => identified is ImageReadStatus.Ok or ImageReadStatus.Corrupt && !(identified == ImageReadStatus.Ok && OverLimits(header, maxSide)),
                    ImageReadStatus.TooLarge => identified == ImageReadStatus.Ok && OverLimits(header, maxSide),
                    _ => false
                };
                return consistent ? null : new PropertyFailure("decode and identify disagree", $"decode {status}, identify {identified} {header}, max side {maxSide}");
            }

            if (image == null) return new PropertyFailure("Ok without a picture", "");
            if (identified != ImageReadStatus.Ok) return new PropertyFailure("decoded what identify refuses", identified.ToString());
            if (OverLimits(header, maxSide)) return new PropertyFailure("decoded a picture over the limits", $"{header}, max side {maxSide}");
            if (image.Width < 1 || image.Height < 1 || image.Pixels.Length != image.Width * image.Height)
                return new PropertyFailure("buffer size", $"{image.Width}x{image.Height} with {image.Pixels.Length} pixels");

            (int width, int height) = ExpectedCover(header.Width, header.Height, coverWidth, coverHeight);
            return image.Width == width && image.Height == height
                ? null
                : new PropertyFailure("cover size", $"{image.Width}x{image.Height} for {header} and box {coverWidth}x{coverHeight}, expected {width}x{height}");
        }

        private static bool OverLimits(ImageHeader header, int maxSide) =>
            header.Width > maxSide || header.Height > maxSide || header.Width > ImageDecoding.MaxSide || header.Height > ImageDecoding.MaxSide
            || (long)header.Width * header.Height > ImageDecoding.MaxPixels;

        /// <summary>
        /// The documented cover size: the source's own size without a box or when the box would enlarge it, otherwise the box's
        /// length on the axis whose box-to-source ratio is larger (compared exactly) and the other side rounded up.
        /// </summary>
        private static (int Width, int Height) ExpectedCover(int width, int height, int boxWidth, int boxHeight)
        {
            if (boxWidth <= 0 || boxHeight <= 0) return (width, height);
            if ((long)boxWidth * height >= (long)boxHeight * width)
                return boxWidth >= width ? (width, height) : (boxWidth, (int)(((long)height * boxWidth + width - 1) / width));
            return boxHeight >= height ? (width, height) : ((int)(((long)width * boxHeight + height - 1) / height), boxHeight);
        }

        private static CorpusFile Corpus(string name) => CorpusCache.GetOrAdd(name, BuildCorpusFile);

        private static CorpusFile BuildCorpusFile(string name)
        {
            RgbaImage first = TestImages.Noise(5, 4, 15);
            RgbaImage second = TestImages.Noise(5, 4, 16);
            switch (name)
            {
                case "png noise 7x5":
                {
                    RgbaImage picture = TestImages.Noise(7, 5, 11);
                    return new CorpusFile(name, TestImages.Png(picture), picture, true, true);
                }
                case "png translucent gradient 9x6":
                {
                    RgbaImage picture = TestImages.Gradient(9, 6, translucent: true);
                    return new CorpusFile(name, TestImages.Png(picture), picture, true, false);
                }
                case "png hidden colour 5x4":
                {
                    RgbaImage picture = HiddenColour(5, 4);
                    return new CorpusFile(name, TestImages.Png(picture), picture, true, false);
                }
                case "jpeg noise 16x16":
                    return new CorpusFile(name, TestImages.Jpeg(TestImages.Noise(16, 16, 17)), null, true, true);
                case "jpeg gradient 33x17":
                    return new CorpusFile(name, TestImages.Jpeg(TestImages.Gradient(33, 17), 75), null, true, false);
                case "webp lossless noise 6x6":
                {
                    RgbaImage picture = TestImages.Noise(6, 6, 12);
                    return new CorpusFile(name, TestImages.WebpLossless(picture), picture, true, true);
                }
                case "gif noise 9x7":
                {
                    var rng = new Random(14);
                    RgbaPixel[] palette = RandomPalette(rng);
                    byte[] indices = RandomIndices(rng, 63);
                    return new CorpusFile(name, Gif(9, 7, palette, new[] { indices }), GifPicture(9, 7, palette, indices), false, true);
                }
                case "gif two frames":
                    return new CorpusFile(name, TestImages.TwoFrameGif(), new RgbaImage(TestImages.GifSide, TestImages.GifSide, TestImages.GifFirstFrame), false, false);
                case "bmp noise 11x7":
                {
                    RgbaImage picture = TestImages.Noise(11, 7, 13);
                    return new CorpusFile(name, TestImages.Bmp(picture), picture, true, true);
                }
                case "bmp core header 7x5":
                {
                    RgbaImage picture = TestImages.Noise(7, 5, 18);
                    return new CorpusFile(name, CoreHeaderBmp(picture), picture, true, true);
                }
                case "webp animated 5x4":
                    return new CorpusFile(name, AnimatedWebp(first, second), first, true, false);
                case "png animated 5x4":
                    return new CorpusFile(name, AnimatedPng(first, second), first, true, false);
                default:
                    throw new ArgumentException($"ERR_TEST_CORPUS_UNKNOWN: {name}", nameof(name));
            }
        }

        /// <summary>Opaque red, transparent pixels whose colour is green, and translucent pixels: straight alpha must keep all three.</summary>
        private static RgbaImage HiddenColour(int width, int height)
        {
            var image = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    image[x, y] = ((x + y) % 3) switch
                    {
                        0 => new RgbaPixel(255, 0, 0, 255),
                        1 => new RgbaPixel(0, 255, 0, 0),
                        _ => new RgbaPixel((byte)(x * 40), (byte)(y * 60), 200, (byte)(1 + x * 50))
                    };
                }
            }

            return image;
        }

        private static (byte[] File, RgbaImage Expected, bool ColourUnderTransparency) LosslessFile(LosslessCase c)
        {
            switch (c.Format)
            {
                case 0:
                {
                    RgbaImage picture = RandomPixels(c.Width, c.Height, c.Seed, 0);
                    return (TestImages.Png(picture), picture, true);
                }
                case 1:
                {
                    // The lossless WebP encoder may change the colour of fully transparent pixels, so alpha starts at 1 here.
                    RgbaImage picture = RandomPixels(c.Width, c.Height, c.Seed, 1);
                    return (TestImages.WebpLossless(picture), picture, true);
                }
                case 2:
                {
                    RgbaImage picture = TestImages.Noise(c.Width, c.Height, c.Seed);
                    return (TestImages.Bmp(picture), picture, true);
                }
                default:
                {
                    var rng = new Random(c.Seed);
                    RgbaPixel[] palette = RandomPalette(rng);
                    byte[] indices = RandomIndices(rng, c.Width * c.Height);
                    int transparent = rng.Next(3) == 0 ? indices[rng.Next(indices.Length)] : -1;
                    return (Gif(c.Width, c.Height, palette, new[] { indices }, transparent), GifPicture(c.Width, c.Height, palette, indices, transparent), false);
                }
            }
        }

        private static byte[] Apply(byte[] original, Edit[] edits, List<string>? log)
        {
            var bytes = new List<byte>(original);
            foreach (Edit edit in edits)
            {
                if (bytes.Count == 0) break;

                // Most edits spare the first 8 bytes, so the decoder behind the signature is reached instead of the format check.
                int floor = bytes.Count > 16 && (edit.Value & 0x700) != 0 ? 8 : 0;
                int at = floor + (int)((uint)edit.At % (uint)(bytes.Count - floor));
                switch (edit.Op)
                {
                    case 0:
                        bytes[at] ^= (byte)(1 << (edit.Value & 7));
                        log?.Add($"flip bit {edit.Value & 7} of byte {at}");
                        break;
                    case 1:
                        bytes[at] = (byte)(edit.Value >> 16);
                        log?.Add($"byte {at} = {bytes[at]:X2}");
                        break;
                    case 2:
                        bytes[at] = EdgeBytes[(int)((uint)edit.Value % (uint)EdgeBytes.Length)];
                        log?.Add($"byte {at} = {bytes[at]:X2}");
                        break;
                    case 3:
                        if (bytes.Count >= 4)
                        {
                            int start = Math.Min(at, bytes.Count - 4);
                            uint word = EdgeWords[(int)((uint)edit.Value % (uint)EdgeWords.Length)];
                            for (int i = 0; i < 4; i++) bytes[start + i] = (byte)(word >> (24 - 8 * i));
                            log?.Add($"bytes {start}..{start + 3} = {word:X8}");
                        }

                        break;
                    case 4:
                        bytes.Insert(at, (byte)(edit.Value >> 16));
                        log?.Add($"insert {(byte)(edit.Value >> 16):X2} at {at}");
                        break;
                    case 5:
                        bytes.RemoveAt(at);
                        log?.Add($"delete byte {at}");
                        break;
                    case 6:
                    {
                        int length = Math.Min(1 + (int)((uint)edit.Value % 32), bytes.Count - at);
                        bytes.InsertRange(at, bytes.GetRange(at, length));
                        log?.Add($"repeat bytes {at}..{at + length - 1}");
                        break;
                    }
                    default:
                        if (at >= 1)
                        {
                            bytes.RemoveRange(at, bytes.Count - at);
                            log?.Add($"cut to {at} bytes");
                        }

                        break;
                }
            }

            return bytes.ToArray();
        }

        private static IEnumerable<Mutation> ShrinkMutation(Mutation m)
        {
            for (int i = 0; i < m.Edits.Length && m.Edits.Length > 1; i++)
            {
                int skipped = i;
                yield return m with { Edits = m.Edits.Where((_, j) => j != skipped).ToArray() };
            }

            if (m.CoverWidth != 0) yield return m with { CoverWidth = 0, CoverHeight = 0 };
            if (m.MaxSide != int.MaxValue) yield return m with { MaxSide = int.MaxValue };
        }

        private static string DescribeMutation(CorpusFile[] corpus, Mutation m)
        {
            var log = new List<string>();
            byte[] bytes = Apply(corpus[m.Source].Bytes, m.Edits, log);
            string edits = string.Join("; ", m.Edits.Select(e => $"{MutationNames[e.Op]}({e.At}, {e.Value})"));
            return $"{corpus[m.Source].Name} with [{string.Join("; ", log)}] from edits [{edits}], cover {m.CoverWidth}x{m.CoverHeight}, " +
                $"max side {m.MaxSide}; {bytes.Length} bytes: {Hex(bytes, 400)}";
        }

        private static TestCaseData Header(string format, int width, int height) =>
            new TestCaseData(format, width, height).SetArgDisplayNames($"{format} {width}x{height}");

        /// <summary>A real small file of <paramref name="format"/> whose header alone claims <paramref name="width"/>×<paramref name="height"/>.</summary>
        private static byte[] Claiming(string format, int width, int height)
        {
            switch (format)
            {
                case "png":
                    return TestImages.PngClaiming(width, height);
                case "jpeg":
                {
                    byte[] jpeg = TestImages.Jpeg(TestImages.Gradient(8, 8));
                    int frame = JpegFrame(jpeg);
                    BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(frame + 5), (ushort)height);
                    BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(frame + 7), (ushort)width);
                    return jpeg;
                }
                case "bmp":
                {
                    byte[] bmp = TestImages.Bmp(TestImages.Noise(4, 4, 3));
                    BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
                    BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
                    return bmp;
                }
                case "gif":
                {
                    byte[] gif = TestImages.TwoFrameGif();
                    BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(6), (ushort)width);
                    BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(8), (ushort)height);
                    return gif;
                }
                case "webp":
                {
                    // A simple lossless file: the bitstream starts at byte 20 with 0x2F, then 14 bits of width - 1 and of height - 1.
                    byte[] webp = TestImages.WebpLossless(TestImages.Noise(4, 4, 4));
                    if (!webp.AsSpan(12, 4).SequenceEqual("VP8L"u8) || webp[20] != 0x2F)
                        throw new InvalidOperationException("ERR_TEST_WEBP_LAYOUT: the encoder did not write a simple lossless file.");
                    uint bits = BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(21));
                    bits = (bits & 0xF000_0000u) | ((uint)(height - 1) << 14) | (uint)(width - 1);
                    BinaryPrimitives.WriteUInt32LittleEndian(webp.AsSpan(21), bits);
                    return webp;
                }
                default:
                    throw new ArgumentException($"ERR_TEST_FORMAT_UNKNOWN: {format}", nameof(format));
            }
        }

        private static byte[] WithChunkLength(string chunk, uint length)
        {
            byte[] png = TestImages.Png(TestImages.Noise(4, 4, 44));
            if (chunk == "tEXt")
            {
                // A text chunk right after the header chunk, its length field lying and its body only a few bytes long.
                var text = new byte[8 + 11];
                BinaryPrimitives.WriteUInt32BigEndian(text, length);
                "tEXtComment\0abc"u8.CopyTo(text.AsSpan(4));
                return png[..33].Concat(text).Concat(png[33..]).ToArray();
            }

            int offset = PngChunks(png).First(c => c.Type == chunk).Offset;
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(offset), length);
            return png;
        }

        private static byte[] Polyglot(string name)
        {
            byte[] png = TestImages.Png(TestImages.Noise(4, 4, 46));
            byte[] jpeg = TestImages.Jpeg(TestImages.Gradient(8, 8));
            byte[] gif = TestImages.TwoFrameGif();
            byte[] bmp = TestImages.Bmp(TestImages.Noise(4, 4, 47));
            return name switch
            {
                "png signature then a jpeg" => PngSignature.Concat(jpeg).ToArray(),
                "png signature then a gif" => PngSignature.Concat(gif).ToArray(),
                "gif signature then a bmp" => "GIF89a"u8.ToArray().Concat(bmp).ToArray(),
                "bmp tag then a png" => "BM"u8.ToArray().Concat(png).ToArray(),
                "jpeg start then a png" => new byte[] { 0xFF, 0xD8, 0xFF }.Concat(png).ToArray(),
                "webp header then a gif" => Riff(new List<byte>("WEBP"u8.ToArray().Concat(gif))),
                _ => throw new ArgumentException($"ERR_TEST_POLYGLOT_UNKNOWN: {name}", nameof(name))
            };
        }

        private static (byte[] Bytes, ImageReadStatus Expected) RefusedFile(string name)
        {
            byte[] inner = TestImages.Png(TestImages.Noise(8, 8, 21));
            return name switch
            {
                "tiff" => (TestImages.TiffHeader(), ImageReadStatus.FormatNotAllowed),
                "tiff big-endian" => (TestImages.BigEndianTiffHeader(), ImageReadStatus.FormatNotAllowed),
                "bigtiff" => (new byte[] { 0x49, 0x49, 0x2B, 0x00, 0x08, 0x00, 0x00, 0x00, 0x10, 0, 0, 0, 0, 0, 0, 0 }, ImageReadStatus.FormatNotAllowed),
                "ico wrapping a png" => (IconWrapping(inner, 8, cursor: false), ImageReadStatus.FormatNotAllowed),
                "cur wrapping a png" => (IconWrapping(inner, 8, cursor: true), ImageReadStatus.FormatNotAllowed),
                "jpeg xl codestream" => (new byte[] { 0xFF, 0x0A, 0xFA, 0x7F, 0x01, 0x90, 0x08, 0x06, 0x01, 0x00, 0x00, 0x00 }, ImageReadStatus.FormatNotAllowed),
                "avif" => (Ftyp("avif"), ImageReadStatus.FormatNotAllowed),
                "heic" => (Ftyp("heic"), ImageReadStatus.FormatNotAllowed),
                "wbmp" => (TestImages.Wbmp(), ImageReadStatus.NotAnImage),
                _ => throw new ArgumentException($"ERR_TEST_REFUSED_UNKNOWN: {name}", nameof(name))
            };
        }

        private static byte[] Ftyp(string brand)
        {
            var box = new byte[24];
            BinaryPrimitives.WriteInt32BigEndian(box, 24);
            "ftyp"u8.CopyTo(box.AsSpan(4));
            System.Text.Encoding.ASCII.GetBytes(brand).CopyTo(box, 8);
            "mif1"u8.CopyTo(box.AsSpan(16));
            System.Text.Encoding.ASCII.GetBytes(brand).CopyTo(box, 20);
            return box;
        }

        private static List<(string Name, Func<string> Run)> ConcurrencyJobs(string folder)
        {
            var jobs = new List<(string Name, Func<string> Run)>();
            foreach (string name in CorpusNames)
            {
                byte[] bytes = Corpus(name).Bytes;
                byte[] cut = bytes[..(bytes.Length * 2 / 3)];
                jobs.Add(($"decode {name}", () => Digest(ImageDecoding.Decode(bytes, out RgbaImage? image), image)));
                jobs.Add(($"decode {name} to cover 3x2", () => Digest(ImageDecoding.Decode(bytes, out RgbaImage? image, 3, 2), image)));
                jobs.Add(($"decode two thirds of {name}", () => Digest(ImageDecoding.Decode(cut, out RgbaImage? image), image)));
                jobs.Add(($"identify {name}", () =>
                {
                    ImageReadStatus status = ImageDecoding.Identify(bytes, out ImageHeader header);
                    return $"{status} {header}";
                }));
            }

            byte[] wideJpeg = TestImages.Jpeg(TestImages.Gradient(160, 90));
            RgbaImage noise = TestImages.Noise(37, 23, 5);
            jobs.Add(("scaled jpeg decode", () => Digest(ImageDecoding.Decode(wideJpeg, out RgbaImage? image, 40, 20), image)));
            jobs.Add(("resize", () => Digest(ImageReadStatus.Ok, ImageProcessing.Resize(noise, 9, 4))));
            jobs.Add(("resize to cover", () => Digest(ImageReadStatus.Ok, ImageProcessing.ResizeToCover(noise, 16, 16))));
            jobs.Add(("blur", () => Digest(ImageReadStatus.Ok, ImageProcessing.GaussianBlur(noise, 2.5f))));
            int written = 0;
            jobs.Add(("png write and read", () =>
            {
                string path = Path.Combine(folder, $"written-{Interlocked.Increment(ref written)}.png");
                PngFile.Write(path, noise.Pixels, noise.Width, noise.Height);
                return Digest(ImageDecoding.DecodeFile(path, out RgbaImage? image), image);
            }));
            return jobs;
        }
    }
}
