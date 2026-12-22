using System.Buffers.Binary;
using OpenRT.Graphics;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ImageDecodingTests
    {
        private const int WideSourceWidth = 3840;
        private const int WideSourceHeight = 2160;

        private string dir = "";
        private byte[] bigJpeg = [];

        [OneTimeSetUp]
        public void CreateBigJpeg()
        {
            bigJpeg = TestImages.Jpeg(TestImages.Gradient(WideSourceWidth, WideSourceHeight));
        }

        [SetUp]
        public void SetUp() => dir = Directory.CreateTempSubdirectory("openrt-image-decoding-").FullName;

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private static RgbaImage Decoded(byte[] bytes, int coverWidth = 0, int coverHeight = 0, int maxSide = int.MaxValue)
        {
            ImageReadStatus status = ImageDecoding.Decode(bytes, out RgbaImage? image, coverWidth, coverHeight, maxSide);

            Assert.That(status, Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(image, Is.Not.Null);
            return image!;
        }

        private static ImageReadStatus StatusOf(byte[] bytes, int coverWidth = 0, int coverHeight = 0, int maxSide = int.MaxValue)
        {
            ImageReadStatus status = ImageDecoding.Decode(bytes, out RgbaImage? image, coverWidth, coverHeight, maxSide);

            if (status != ImageReadStatus.Ok) Assert.That(image, Is.Null, "a refused file comes with no picture");
            return status;
        }

        private static IEnumerable<TestCaseData> AllowedFiles()
        {
            RgbaImage opaque = TestImages.Gradient(40, 30);
            yield return new TestCaseData(ImageFileFormat.Png, TestImages.Png(opaque), 40, 30).SetName("Png");
            yield return new TestCaseData(ImageFileFormat.Jpeg, TestImages.Jpeg(opaque), 40, 30).SetName("Jpeg");
            yield return new TestCaseData(ImageFileFormat.Webp, TestImages.WebpLossless(opaque), 40, 30).SetName("Webp");
            yield return new TestCaseData(ImageFileFormat.Bmp, TestImages.Bmp(opaque), 40, 30).SetName("Bmp");
            yield return new TestCaseData(ImageFileFormat.Gif, TestImages.TwoFrameGif(), TestImages.GifSide, TestImages.GifSide).SetName("Gif");
        }

        [TestCaseSource(nameof(AllowedFiles))]
        public void EachAllowedFormatDecodesToItsSize(ImageFileFormat format, byte[] bytes, int width, int height)
        {
            RgbaImage image = Decoded(bytes);

            Assert.That(image.Width, Is.EqualTo(width));
            Assert.That(image.Height, Is.EqualTo(height));
            Assert.That(image.Pixels, Has.Length.EqualTo(width * height));
        }

        [TestCaseSource(nameof(AllowedFiles))]
        public void IdentifyAgreesWithDecodeOnFormatAndSize(ImageFileFormat format, byte[] bytes, int width, int height)
        {
            ImageReadStatus status = ImageDecoding.Identify(bytes, out ImageHeader header);
            RgbaImage image = Decoded(bytes);

            Assert.That(status, Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(header, Is.EqualTo(new ImageHeader(format, width, height)));
            Assert.That(image.Width, Is.EqualTo(header.Width));
            Assert.That(image.Height, Is.EqualTo(header.Height));
        }

        [TestCaseSource(nameof(AllowedFiles))]
        public void TheFormatIsDetectedFromTheLeadingBytes(ImageFileFormat format, byte[] bytes, int width, int height)
        {
            bool detected = ImageDecoding.TryDetectFormat(bytes.AsSpan(0, 12), out ImageFileFormat found);

            Assert.That(detected, Is.True);
            Assert.That(found, Is.EqualTo(format));
        }

        [Test]
        public void TheAllowListIsTheBrowserFormats()
        {
            Assert.That(
                ImageDecoding.AllowedFormats,
                Is.EquivalentTo(new[] { ImageFileFormat.Png, ImageFileFormat.Jpeg, ImageFileFormat.Webp, ImageFileFormat.Gif, ImageFileFormat.Bmp }));
        }

        [Test]
        public void APngDecodesToTheExactSourcePixelsWithTheirAlpha()
        {
            RgbaImage source = TestImages.Gradient(37, 23, translucent: true);

            RgbaImage image = Decoded(TestImages.Png(source));

            Assert.That(image.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void ALosslessWebpDecodesToTheExactSourcePixels()
        {
            RgbaImage source = TestImages.Gradient(37, 23);

            RgbaImage image = Decoded(TestImages.WebpLossless(source));

            Assert.That(image.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void ABmpDecodesToTheExactSourcePixels()
        {
            // 37 pixels of 3 bytes is not a multiple of four, so the row padding is read too.
            RgbaImage source = TestImages.Gradient(37, 23);

            RgbaImage image = Decoded(TestImages.Bmp(source));

            Assert.That(image.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void ATranslucentPngKeepsStraightAlpha()
        {
            var colour = new RgbaPixel(200, 100, 50, 128);

            RgbaImage image = Decoded(TestImages.Png(new RgbaImage(8, 8, colour)));

            Assert.That(image[0, 0], Is.EqualTo(colour), "the colour channels are not darkened by the alpha");
            Assert.That(image[7, 7], Is.EqualTo(colour));
        }

        [Test]
        public void ATwoFrameGifGivesItsFirstFrame()
        {
            RgbaImage image = Decoded(TestImages.TwoFrameGif());

            Assert.That(image.Pixels, Has.All.EqualTo(TestImages.GifFirstFrame));
            Assert.That(image.Pixels, Has.None.EqualTo(TestImages.GifSecondFrame));
        }

        [Test]
        public void ATiffIsRefusedByName()
        {
            Assert.That(StatusOf(TestImages.TiffHeader()), Is.EqualTo(ImageReadStatus.FormatNotAllowed));
            Assert.That(StatusOf(TestImages.BigEndianTiffHeader()), Is.EqualTo(ImageReadStatus.FormatNotAllowed));
        }

        [Test]
        public void AnIcoIsRefusedByName()
        {
            Assert.That(StatusOf(TestImages.IcoHeader()), Is.EqualTo(ImageReadStatus.FormatNotAllowed));
        }

        [Test]
        public void AWbmpIsNeverDecoded()
        {
            // It has no signature, so it cannot be told from arbitrary bytes; what matters is that it is not read.
            Assert.That(StatusOf(TestImages.Wbmp()), Is.AnyOf(ImageReadStatus.NotAnImage, ImageReadStatus.FormatNotAllowed));
        }

        [Test]
        public void BytesThatStartLikeNoImageAreNotAnImage()
        {
            Assert.That(StatusOf(TestImages.RandomBytes()), Is.EqualTo(ImageReadStatus.NotAnImage));
            Assert.That(StatusOf([]), Is.EqualTo(ImageReadStatus.NotAnImage));
            Assert.That(ImageDecoding.Identify(TestImages.RandomBytes(), out ImageHeader header), Is.EqualTo(ImageReadStatus.NotAnImage));
            Assert.That(header, Is.EqualTo(default(ImageHeader)));
        }

        [Test]
        public void ATiffIsRefusedByIdentifyToo()
        {
            Assert.That(ImageDecoding.Identify(TestImages.TiffHeader(), out _), Is.EqualTo(ImageReadStatus.FormatNotAllowed));
        }

        [Test]
        public void TheNameOfAFileIsNotConsulted()
        {
            string jpegNamedPng = Path.Combine(dir, "photo.png");
            string pngNamedJpg = Path.Combine(dir, "photo.jpg");
            File.WriteAllBytes(jpegNamedPng, TestImages.Jpeg(TestImages.Gradient(20, 10)));
            File.WriteAllBytes(pngNamedJpg, TestImages.Png(TestImages.Gradient(20, 10)));

            Assert.That(ImageDecoding.DecodeFile(jpegNamedPng, out RgbaImage? first), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(ImageDecoding.DecodeFile(pngNamedJpg, out RgbaImage? second), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(first!.Width, Is.EqualTo(20));
            Assert.That(second!.Height, Is.EqualTo(10));
            Assert.That(ImageDecoding.Identify(File.ReadAllBytes(jpegNamedPng), out ImageHeader header), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(header.Format, Is.EqualTo(ImageFileFormat.Jpeg), "the bytes are a JPEG whatever the name says");
        }

        [Test]
        public void AMissingFileThrowsAndIsNotAStatus()
        {
            Assert.Throws<FileNotFoundException>(() => ImageDecoding.DecodeFile(Path.Combine(dir, "none.png"), out _));
        }

        [Test]
        public void AFileThatIsNotAnImageIsAStatusNotAnException()
        {
            string path = Path.Combine(dir, "notes.jpg");
            File.WriteAllText(path, "not an image");

            Assert.That(ImageDecoding.DecodeFile(path, out RgbaImage? image), Is.EqualTo(ImageReadStatus.NotAnImage));
            Assert.That(image, Is.Null);
        }

        [Test]
        public void AWideCoverBoxDecodesAJpegSmallerThanItsSourceAndExactlyCoveringTheBox()
        {
            RgbaImage image = Decoded(bigJpeg, coverWidth: 1280, coverHeight: 720);

            Assert.That(image.Width, Is.EqualTo(1280));
            Assert.That(image.Height, Is.EqualTo(720));
        }

        [Test]
        public void ATallCoverBoxDecodesAJpegSmallerThanItsSourceAndStillCoversTheBox()
        {
            RgbaImage image = Decoded(bigJpeg, coverWidth: 300, coverHeight: 800);

            Assert.That(image.Width, Is.GreaterThanOrEqualTo(300));
            Assert.That(image.Height, Is.GreaterThanOrEqualTo(800));
            Assert.That(image.Width, Is.LessThan(WideSourceWidth));
            Assert.That(image.Height, Is.LessThan(WideSourceHeight));
            Assert.That(image.Width, Is.EqualTo(1423), "the height is the box's 800, the width the source's shape rounded up");
            Assert.That(image.Height, Is.EqualTo(800));
            Assert.That(
                Math.Abs((long)image.Width * WideSourceHeight - (long)image.Height * WideSourceWidth),
                Is.LessThanOrEqualTo(WideSourceWidth),
                "the shape is the source's, up to the rounding of one side");
        }

        [Test]
        public void ACoverBoxEqualToTheSourceChangesNothing()
        {
            RgbaImage image = Decoded(TestImages.Png(TestImages.Gradient(64, 48)), coverWidth: 64, coverHeight: 48);

            Assert.That(image.Width, Is.EqualTo(64));
            Assert.That(image.Height, Is.EqualTo(48));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void APictureSmallerThanTheBoxKeepsItsOwnSize(bool jpeg)
        {
            RgbaImage source = TestImages.Gradient(80, 60);

            RgbaImage image = Decoded(jpeg ? TestImages.Jpeg(source) : TestImages.Png(source), coverWidth: 2560, coverHeight: 1440);

            Assert.That(image.Width, Is.EqualTo(80));
            Assert.That(image.Height, Is.EqualTo(60));
        }

        [Test]
        public void EveryFormatComesBackAtTheSameCoverSize()
        {
            RgbaImage source = TestImages.Gradient(800, 600);
            byte[][] files =
            [
                TestImages.Png(source),
                TestImages.Jpeg(source),
                TestImages.WebpLossless(source),
                TestImages.Bmp(source)
            ];

            foreach (byte[] file in files)
            {
                RgbaImage image = Decoded(file, coverWidth: 100, coverHeight: 80);

                Assert.That((image.Width, image.Height), Is.EqualTo((107, 80)));
            }
        }

        [Test]
        public void ABoxOfOneSideOnlyDoesNotCover()
        {
            RgbaImage image = Decoded(TestImages.Png(TestImages.Gradient(64, 48)), coverWidth: 10, coverHeight: 0);

            Assert.That(image.Width, Is.EqualTo(64));
            Assert.That(image.Height, Is.EqualTo(48));
        }

        [Test]
        public void APngCutInTheMiddleOfItsDataIsCorrupt()
        {
            byte[] png = TestImages.Png(TestImages.Noise(64, 64, seed: 7));

            Assert.That(StatusOf(png[..(png.Length / 2)]), Is.EqualTo(ImageReadStatus.Corrupt));
        }

        [Test]
        public void AJpegCutInTheMiddleOfItsDataIsCorrupt()
        {
            byte[] jpeg = TestImages.Jpeg(TestImages.Noise(128, 128, seed: 7));

            Assert.That(StatusOf(jpeg[..(jpeg.Length / 2)]), Is.EqualTo(ImageReadStatus.Corrupt));
        }

        [Test]
        public void APngCutInsideItsHeaderIsCorrupt()
        {
            byte[] png = TestImages.Png(TestImages.Gradient(16, 16));

            Assert.That(StatusOf(png[..20]), Is.EqualTo(ImageReadStatus.Corrupt));
            Assert.That(ImageDecoding.Identify(png[..20], out _), Is.EqualTo(ImageReadStatus.Corrupt));
        }

        [Test]
        public void AnEmptyPictureInTheHeaderIsCorrupt()
        {
            Assert.That(StatusOf(TestImages.PngClaiming(0, 10)), Is.EqualTo(ImageReadStatus.Corrupt));
        }

        [Test]
        public void AHeaderClaimingTwentyThousandSquareIsTooLargeAndAllocatesNoPixels()
        {
            byte[] claim = TestImages.PngClaiming(20_000, 20_000);

            long before = GC.GetAllocatedBytesForCurrentThread();
            ImageReadStatus status = StatusOf(claim);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(status, Is.EqualTo(ImageReadStatus.TooLarge));
            Assert.That(allocated, Is.LessThan(4_000_000), "a 20000x20000 pixel buffer would be 1.6 GB");
        }

        [TestCase(16_385, 1, "one side over the side limit")]
        [TestCase(1, 16_385, "the other side over the side limit")]
        [TestCase(9_000, 9_000, "more pixels than the pixel limit")]
        public void APictureOverTheBuiltInLimitsIsTooLarge(int width, int height, string why)
        {
            Assert.That(StatusOf(TestImages.PngClaiming(width, height)), Is.EqualTo(ImageReadStatus.TooLarge), why);
        }

        [Test]
        public void IdentifyDoesNotApplyTheSizeLimits()
        {
            Assert.That(ImageDecoding.Identify(TestImages.PngClaiming(20_000, 20_000), out ImageHeader header), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Png, 20_000, 20_000)));
        }

        [Test]
        public void TheCallersMaxSideIsHonoured()
        {
            byte[] png = TestImages.Png(TestImages.Gradient(64, 48));

            Assert.That(StatusOf(png, maxSide: 63), Is.EqualTo(ImageReadStatus.TooLarge));
            Assert.That(StatusOf(png, maxSide: 64), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(StatusOf(TestImages.Jpeg(TestImages.Gradient(64, 48)), maxSide: 32), Is.EqualTo(ImageReadStatus.TooLarge));
        }

        [TestCaseSource(nameof(AllowedFiles))]
        public void OnlyAPngAndAJpegDeclareASizeAndItIsTheOneIdentifyReads(ImageFileFormat format, byte[] bytes, int width, int height)
        {
            bool read = ImageDecoding.TryReadDeclaredSize(bytes, out ImageHeader declared);

            Assert.That(read, Is.EqualTo(format is ImageFileFormat.Png or ImageFileFormat.Jpeg));
            if (read)
            {
                Assert.That(declared, Is.EqualTo(new ImageHeader(format, width, height)));
                Assert.That(ImageDecoding.Identify(bytes, out ImageHeader identified), Is.EqualTo(ImageReadStatus.Ok));
                Assert.That(declared, Is.EqualTo(identified));
            }
            else
            {
                Assert.That(declared, Is.EqualTo(default(ImageHeader)));
            }
        }

        [Test]
        public void ARealLargeJpegAndAnOddSizedPngDeclareTheirSize()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(bigJpeg, out ImageHeader jpeg), Is.True);
            Assert.That(jpeg, Is.EqualTo(new ImageHeader(ImageFileFormat.Jpeg, WideSourceWidth, WideSourceHeight)));

            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.Png(TestImages.Gradient(333, 17)), out ImageHeader png), Is.True);
            Assert.That(png, Is.EqualTo(new ImageHeader(ImageFileFormat.Png, 333, 17)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void APngOfOnlyItsHeaderChunkDeclaresItsSize(bool withEndChunk)
        {
            byte[] png = TestImages.PngHeaderOnly(4097, 4097, withEndChunk);

            Assert.That(ImageDecoding.TryReadDeclaredSize(png, out ImageHeader header), Is.True);
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Png, 4097, 4097)));
            Assert.That(StatusOf(png), Is.Not.EqualTo(ImageReadStatus.Ok), "there is no pixel data to decode");
        }

        [Test]
        public void APngSideAboveTheIntRangeIsReportedAsTheLargestInt()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.PngHeaderOnly(uint.MaxValue, 3_000_000_000, withEndChunk: false), out ImageHeader header), Is.True);
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Png, int.MaxValue, int.MaxValue)));
        }

        [Test]
        public void APngWithoutAUsableHeaderChunkDeclaresNothing()
        {
            byte[] png = TestImages.PngHeaderOnly(64, 48, withEndChunk: true);
            byte[] wrongLength = (byte[])png.Clone();
            wrongLength[11] = 12;
            byte[] wrongType = (byte[])png.Clone();
            wrongType[12] = (byte)'X';

            Assert.That(ImageDecoding.TryReadDeclaredSize(png[..23], out _), Is.False, "cut inside the header chunk");
            Assert.That(ImageDecoding.TryReadDeclaredSize(png[..8], out _), Is.False, "the signature alone");
            Assert.That(ImageDecoding.TryReadDeclaredSize(wrongLength, out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize(wrongType, out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.PngHeaderOnly(0, 10, withEndChunk: false), out _), Is.False, "an empty picture");
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.PngHeaderOnly(10, 0, withEndChunk: false), out _), Is.False, "an empty picture");
        }

        [Test]
        public void AJpegCutRightAfterItsFrameSegmentDeclaresItsSize()
        {
            byte[] jpeg = TestImages.JpegHeaderOnly(5000, 3000);

            Assert.That(ImageDecoding.TryReadDeclaredSize(jpeg, out ImageHeader header), Is.True);
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Jpeg, 5000, 3000)));
        }

        [TestCase((byte)0xC0)]
        [TestCase((byte)0xC1)]
        [TestCase((byte)0xC2)]
        [TestCase((byte)0xC3)]
        [TestCase((byte)0xC5)]
        [TestCase((byte)0xC9)]
        [TestCase((byte)0xCF)]
        public void EveryStartOfFrameMarkerDeclaresASize(byte marker)
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.JpegHeaderOnly(640, 480, frameMarker: marker), out ImageHeader header), Is.True);
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Jpeg, 640, 480)));
        }

        [TestCase((byte)0xC4)]
        [TestCase((byte)0xC8)]
        [TestCase((byte)0xCC)]
        public void AMarkerInTheFrameRangeThatIsNotAFrameIsSkipped(byte marker)
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.JpegHeaderOnly(640, 480, frameMarker: marker), out _), Is.False);
        }

        [Test]
        public void AJpegCutBeforeItsFrameSegmentDeclaresNothing()
        {
            byte[] jpeg = TestImages.JpegHeaderOnly(640, 480, withFrame: false);

            Assert.That(ImageDecoding.TryReadDeclaredSize(jpeg, out ImageHeader header), Is.False);
            Assert.That(header, Is.EqualTo(default(ImageHeader)));
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.JpegHeaderOnly(640, 480)[..^11], out _), Is.False, "cut inside the frame segment, before its width is complete");
        }

        [Test]
        public void AJpegWalkSkipsFillBytesAndLengthlessMarkers()
        {
            byte[] plain = TestImages.JpegHeaderOnly(640, 480);
            byte[] padded =
            [
                .. plain[..2],
                0xFF, 0xFF, 0xFF, 0x01,
                0xFF, 0xD0,
                .. plain[2..^19],
                0xFF, 0xFF,
                .. plain[^19..]
            ];

            Assert.That(ImageDecoding.TryReadDeclaredSize(padded, out ImageHeader header), Is.True);
            Assert.That(header, Is.EqualTo(new ImageHeader(ImageFileFormat.Jpeg, 640, 480)));
        }

        [Test]
        public void AJpegWhoseScanOrEndComesBeforeAnyFrameDeclaresNothing()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x08, 0x01, 0x01, 0x00, 0x00, 0x3F, 0x00], out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xD9], out _), Is.False);
        }

        [Test]
        public void AJpegSegmentLengthThatIsTooShortOrPointsPastTheEndDeclaresNothing()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0xFF, 0x00, 0x00], out _), Is.False, "past the end");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x00, 0xFF, 0xC0, 0x00, 0x11], out _), Is.False, "length 0");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x01, 0xFF, 0xC0, 0x00, 0x11], out _), Is.False, "length 1");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xE0, 0x00], out _), Is.False, "length cut in two");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF], out _), Is.False, "marker without a code");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0x00, 0x00, 0x02], out _), Is.False, "a stuffed zero is no marker");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x01, 0xE0], out _), Is.False, "frame cut before its width");
            Assert.That(ImageDecoding.TryReadDeclaredSize([0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x05, 0x08, 0x01, 0xE0, 0x02, 0x80], out _), Is.False, "frame segment too short");
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.JpegHeaderOnly(0, 480), out _), Is.False, "an empty picture");
        }

        [Test]
        public void BytesThatAreNoPngOrJpegDeclareNothing()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.RandomBytes(), out ImageHeader header), Is.False);
            Assert.That(header, Is.EqualTo(default(ImageHeader)));
            Assert.That(ImageDecoding.TryReadDeclaredSize([], out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.TiffHeader(), out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize(TestImages.IcoHeader(), out _), Is.False);
        }

        private static byte[] BmpClaiming(int width, int height)
        {
            byte[] bmp = TestImages.Bmp(TestImages.Noise(4, 4, seed: 3));
            BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18), width);
            BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22), height);
            return bmp;
        }

        private static byte[] GifClaiming(int width, int height)
        {
            byte[] gif = TestImages.TwoFrameGif();
            BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(6), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(gif.AsSpan(8), (ushort)height);
            return gif;
        }

        [TestCase("bmp", 0, 4)]
        [TestCase("bmp", 4, 0)]
        [TestCase("bmp", 0, 0)]
        [TestCase("gif", 0, 4)]
        [TestCase("gif", 4, 0)]
        [TestCase("gif", 0, 0)]
        public void ABmpOrGifDeclaringASideOfZeroIsCorrupt(string format, int width, int height)
        {
            byte[] file = format == "bmp" ? BmpClaiming(width, height) : GifClaiming(width, height);

            Assert.That(StatusOf(file), Is.EqualTo(ImageReadStatus.Corrupt));
            Assert.That(ImageDecoding.Identify(file, out ImageHeader header), Is.EqualTo(ImageReadStatus.Corrupt));
            Assert.That(header, Is.EqualTo(default(ImageHeader)));
        }

        [TestCase("bmp", 16_385, 1)]
        [TestCase("bmp", 1, 16_385)]
        [TestCase("bmp", 9_000, 9_000)]
        [TestCase("bmp", 65_536, 1)]
        [TestCase("bmp", 1, -16_385)]
        [TestCase("bmp", 1, int.MinValue)]
        [TestCase("gif", 16_385, 1)]
        [TestCase("gif", 1, 16_385)]
        [TestCase("gif", 9_000, 9_000)]
        [TestCase("gif", 65_535, 65_535)]
        [TestCase("png", 1_000_001, 1)]
        [TestCase("png", int.MaxValue, 1)]
        public void AHeaderOverTheLimitsIsTooLargeWhateverTheDecoderMakesOfIt(string format, int width, int height)
        {
            byte[] file = format switch
            {
                "bmp" => BmpClaiming(width, height),
                "gif" => GifClaiming(width, height),
                _ => TestImages.PngClaiming(width, height)
            };

            long before = GC.GetAllocatedBytesForCurrentThread();
            ImageReadStatus status = StatusOf(file);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(status, Is.EqualTo(ImageReadStatus.TooLarge));
            Assert.That(allocated, Is.LessThan(4_000_000), "no pixel buffer is reserved for the claimed size");
            Assert.That(ImageDecoding.Identify(file, out ImageHeader header), Is.EqualTo(ImageReadStatus.Ok), "Identify reports the claim and applies no limit");
            Assert.That(header.Format, Is.EqualTo(format == "bmp" ? ImageFileFormat.Bmp : format == "gif" ? ImageFileFormat.Gif : ImageFileFormat.Png));
            Assert.That(header.Width, Is.EqualTo(width));
            Assert.That(header.Height, Is.EqualTo(height == int.MinValue ? int.MaxValue : Math.Abs(height)));
        }

        [Test]
        public void ASizeBeyondTheLimitsInABmpOrGifHeaderIsNotReadByTryReadDeclaredSize()
        {
            Assert.That(ImageDecoding.TryReadDeclaredSize(BmpClaiming(16_385, 1), out _), Is.False);
            Assert.That(ImageDecoding.TryReadDeclaredSize(GifClaiming(16_385, 1), out _), Is.False);
        }

        [Test]
        public void NoPrefixOfAnImageFileThrowsOrDeclaresADifferentSize()
        {
            foreach (byte[] file in new[] { TestImages.Png(TestImages.Noise(40, 30, seed: 3)), TestImages.Jpeg(TestImages.Noise(40, 30, seed: 3)) })
            {
                Assert.That(ImageDecoding.TryReadDeclaredSize(file, out ImageHeader whole), Is.True);
                for (int length = 0; length <= Math.Min(file.Length, 700); length++)
                {
                    bool read = false;
                    ImageHeader prefix = default;
                    Assert.DoesNotThrow(() => read = ImageDecoding.TryReadDeclaredSize(file.AsSpan(0, length), out prefix), $"prefix of {length} bytes");
                    if (read) Assert.That(prefix, Is.EqualTo(whole), $"prefix of {length} bytes");
                }
            }
        }
    }
}
