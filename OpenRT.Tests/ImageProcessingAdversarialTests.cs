using OpenRT.Graphics;
using static OpenRT.Tests.ImageAdversarialKit;

namespace OpenRT.Tests
{
    /// <summary>
    /// Resizing, covering, cropping, blurring and PNG writing against generated pictures and arguments: every call gives exactly
    /// the size it promises, keeps straight alpha (a colour under a fully transparent pixel never shows), gives the same pixels
    /// every time, leaves its source alone, refuses bad arguments only with the documented exceptions, and answers in time.
    /// </summary>
    [TestFixture]
    public class ImageProcessingAdversarialTests
    {
        private static readonly float[] Sigmas =
        {
            0f, -0f, -1f, float.NaN, float.NegativeInfinity, float.Epsilon, 1e-30f, 1e-6f, 1e-3f, 0.3f, 1f, 2.5f, 7f, 50f, 1_000f, 1e6f,
            float.MaxValue, float.PositiveInfinity
        };

        private enum Fill
        {
            OpaqueNoise,
            TranslucentNoise,
            FlatTranslucent,
            HiddenGreen,
            Transparent
        }

        private sealed record ResizeCase(int SourceWidth, int SourceHeight, int Width, int Height, Fill Fill, int Seed);

        private sealed record CropCase(int SourceWidth, int SourceHeight, int X, int Y, int Width, int Height, int Seed);

        private sealed record PictureCase(int Width, int Height, int Seed);

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void ResizeGivesTheExactSizeKeepsStraightAlphaAndIsDeterministic()
        {
            Guarded(nameof(ResizeGivesTheExactSizeKeepsStraightAlphaAndIsDeterministic), running => ForAll<ResizeCase>(
                "resize", 701,
                rng =>
                {
                    (int sourceWidth, int sourceHeight) = SourceSize(rng, 40);
                    int width = rng.Next(10) == 0 ? 1 : 1 + rng.Next(80);
                    int height = rng.Next(10) == 0 ? 1 : 1 + rng.Next(80);
                    return new ResizeCase(sourceWidth, sourceHeight, width, height, (Fill)rng.Next(5), rng.Next());
                },
                c =>
                {
                    RgbaImage source = MakeFill(c.SourceWidth, c.SourceHeight, c.Fill, c.Seed);
                    RgbaImage before = Copy(source);
                    RgbaImage result = ImageProcessing.Resize(source, c.Width, c.Height);
                    if (FirstDifference(before, source) is { } changed) return new PropertyFailure("the source changed", changed);
                    if (result.Width != c.Width || result.Height != c.Height || result.Pixels.Length != c.Width * c.Height)
                        return new PropertyFailure("size", $"{result.Width}x{result.Height} with {result.Pixels.Length} pixels");
                    if (FirstDifference(result, ImageProcessing.Resize(source, c.Width, c.Height)) is { } unstable)
                        return new PropertyFailure("not deterministic", unstable);
                    return CheckFillKept(source, result, c.Fill);
                },
                ShrinkResize,
                c => $"Resize of a {c.SourceWidth}x{c.SourceHeight} {c.Fill} picture (seed {c.Seed}) to {c.Width}x{c.Height}",
                running));
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void ResizeToCoverIsTheRoundedUpCoverCutAtTheRoundedDownOffsets()
        {
            Guarded(nameof(ResizeToCoverIsTheRoundedUpCoverCutAtTheRoundedDownOffsets), running => ForAll<ResizeCase>(
                "resize to cover", 702,
                rng =>
                {
                    (int sourceWidth, int sourceHeight) = SourceSize(rng, 32);
                    Fill fill = rng.Next(2) == 0 ? Fill.OpaqueNoise : Fill.TranslucentNoise;
                    return new ResizeCase(sourceWidth, sourceHeight, 1 + rng.Next(32), 1 + rng.Next(32), fill, rng.Next());
                },
                c => CheckCover(MakeFill(c.SourceWidth, c.SourceHeight, c.Fill, c.Seed), c.Width, c.Height),
                ShrinkResize,
                c => $"ResizeToCover of a {c.SourceWidth}x{c.SourceHeight} {c.Fill} picture (seed {c.Seed}) to {c.Width}x{c.Height}",
                running));
        }

        [TestCase(1, 200, 1, 1)]
        [TestCase(200, 1, 1, 1)]
        [TestCase(1, 1, 64, 1)]
        [TestCase(1, 1, 1, 64)]
        [TestCase(1, 256, 64, 1)]
        [TestCase(256, 1, 1, 64)]
        [TestCase(2, 3, 48, 1)]
        [TestCase(1_000, 1, 3, 7)]
        [TestCase(3, 3, 1, 1)]
        [TestCase(7, 5, 7, 5)]
        [CancelAfter(TimeLimitMs)]
        public void ResizeToCoverOfExtremeAspectRatiosGivesTheExactBox(int sourceWidth, int sourceHeight, int width, int height)
        {
            RgbaImage source = TestImages.Noise(sourceWidth, sourceHeight, 81);
            Guarded($"cover {sourceWidth}x{sourceHeight} to {width}x{height}", running =>
            {
                running($"ResizeToCover of a {sourceWidth}x{sourceHeight} picture to {width}x{height}");
                PropertyFailure? failure = CheckCover(source, width, height);
                return failure == null ? null : $"[{failure.Kind}] {failure.Detail}";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void CropReturnsTheRegionOrThrowsTheDocumentedException()
        {
            Guarded(nameof(CropReturnsTheRegionOrThrowsTheDocumentedException), running => ForAll<CropCase>(
                "crop", 703,
                rng => new CropCase(1 + rng.Next(12), 1 + rng.Next(12), Coordinate(rng, -3, 15), Coordinate(rng, -3, 15),
                    Coordinate(rng, -2, 15), Coordinate(rng, -2, 15), rng.Next()),
                c =>
                {
                    RgbaImage source = RandomPixels(c.SourceWidth, c.SourceHeight, c.Seed, 0);
                    bool inside = c.X >= 0 && c.Y >= 0 && c.Width >= 1 && c.Height >= 1
                        && (long)c.X + c.Width <= c.SourceWidth && (long)c.Y + c.Height <= c.SourceHeight;
                    RgbaImage result;
                    try
                    {
                        result = ImageProcessing.Crop(source, c.X, c.Y, c.Width, c.Height);
                    }
                    catch (ArgumentOutOfRangeException) when (!inside)
                    {
                        return null;
                    }

                    if (!inside) return new PropertyFailure("no exception", $"returned {result.Width}x{result.Height} for a rectangle outside the picture");
                    if (result.Width != c.Width || result.Height != c.Height) return new PropertyFailure("size", $"{result.Width}x{result.Height}");
                    for (int y = 0; y < c.Height; y++)
                        for (int x = 0; x < c.Width; x++)
                            if (result[x, y] != source[c.X + x, c.Y + y])
                                return new PropertyFailure("pixels", $"({x}, {y}) is {result[x, y]}, the source has {source[c.X + x, c.Y + y]}");
                    return null;
                },
                c => new[]
                {
                    c with { SourceWidth = Math.Max(1, c.SourceWidth - 1) }, c with { SourceHeight = Math.Max(1, c.SourceHeight - 1) },
                    c with { X = c.X / 2 }, c with { Y = c.Y / 2 }, c with { Width = c.Width / 2 }, c with { Height = c.Height / 2 }
                }.Where(n => n != c),
                c => $"Crop of a {c.SourceWidth}x{c.SourceHeight} picture at ({c.X}, {c.Y}) size {c.Width}x{c.Height}",
                running));
        }

        [TestCaseSource(nameof(Sigmas))]
        [CancelAfter(TimeLimitMs)]
        public void GaussianBlurOfEverySigmaKeepsItsContract(float sigma)
        {
            var pictures = new (string Name, RgbaImage Picture, Fill Fill)[]
            {
                ("1x1 opaque", TestImages.Noise(1, 1, 1), Fill.OpaqueNoise),
                ("1x7 opaque noise", TestImages.Noise(1, 7, 2), Fill.OpaqueNoise),
                ("7x1 opaque noise", TestImages.Noise(7, 1, 3), Fill.OpaqueNoise),
                ("8x8 checkerboard", Checkerboard(8), Fill.OpaqueNoise),
                ("6x6 flat translucent", new RgbaImage(6, 6, new RgbaPixel(200, 100, 50, 128)), Fill.FlatTranslucent),
                ("9x9 red over hidden green", MakeFill(9, 9, Fill.HiddenGreen, 4), Fill.HiddenGreen),
                ("5x5 transparent", MakeFill(5, 5, Fill.Transparent, 5), Fill.Transparent)
            };
            Guarded($"blur sigma {sigma:R}", running =>
            {
                foreach ((string name, RgbaImage picture, Fill fill) in pictures)
                {
                    string what = $"GaussianBlur of the {name} picture with sigma {sigma:R}";
                    running(what);
                    RgbaImage before = Copy(picture);
                    RgbaImage blurred = ImageProcessing.GaussianBlur(picture, sigma);
                    if (FirstDifference(before, picture) is { } changed) return $"{what} changed its source: {changed}";
                    if (blurred.Width != picture.Width || blurred.Height != picture.Height || blurred.Pixels.Length != picture.Pixels.Length)
                        return $"{what} is {blurred.Width}x{blurred.Height} with {blurred.Pixels.Length} pixels";
                    if (FirstDifference(blurred, ImageProcessing.GaussianBlur(picture, sigma)) is { } unstable)
                        return $"{what} is not deterministic: {unstable}";
                    if (!(sigma > 0f) && FirstDifference(picture, blurred) is { } notCopy) return $"{what} is not an equal copy: {notCopy}";
                    if (CheckFillKept(picture, blurred, fill) is { } broken) return $"{what}: [{broken.Kind}] {broken.Detail}";
                    if (sigma > 0f && sigma <= 1e-3f && fill == Fill.OpaqueNoise && LargestChange(picture, blurred) > 1)
                        return $"{what} changes a channel by {LargestChange(picture, blurred)} although the sigma is tiny";
                    if (name == "8x8 checkerboard" && sigma >= 1f && Contrast(blurred) >= 128)
                        return $"{what} leaves a one-pixel checkerboard unblurred: its red channel still spans {Contrast(blurred)} of 255";
                }

                return null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AHugeFiniteSigmaKeepsAnOpaquePixelOpaque()
        {
            // The smallest picture: one opaque pixel, which any blur with clamped edges leaves as it is. On failure the report names
            // the smallest sigma that loses the pixel, found by bisection on the float's bits (positive floats order like them).
            var pixel = new RgbaImage(1, 1, new RgbaPixel(10, 20, 30, 255));
            Guarded(nameof(AHugeFiniteSigmaKeepsAnOpaquePixelOpaque), running =>
            {
                running("GaussianBlur of one opaque pixel with sigma float.MaxValue");
                RgbaPixel result = ImageProcessing.GaussianBlur(pixel, float.MaxValue).Pixels[0];
                if (result.A == 255) return null;

                int kept = BitConverter.SingleToInt32Bits(1e6f);
                int lost = BitConverter.SingleToInt32Bits(float.MaxValue);
                while (lost - kept > 1)
                {
                    int middle = kept + (lost - kept) / 2;
                    float sigma = BitConverter.Int32BitsToSingle(middle);
                    running($"GaussianBlur of one opaque pixel with sigma {sigma:R}");
                    if (ImageProcessing.GaussianBlur(pixel, sigma).Pixels[0].A == 255) kept = middle;
                    else lost = middle;
                }

                return $"one opaque pixel (10, 20, 30, 255) blurred with sigma float.MaxValue comes back {result}; the smallest sigma " +
                    $"that loses it is {BitConverter.Int32BitsToSingle(lost):R}, and {BitConverter.Int32BitsToSingle(kept):R} keeps it";
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void ArgumentsBelowOneAndMissingPicturesThrowTheDocumentedExceptions()
        {
            RgbaImage source = TestImages.Noise(3, 2, 9);
            Guarded(nameof(ArgumentsBelowOneAndMissingPicturesThrowTheDocumentedExceptions), running =>
            {
                foreach ((int width, int height) in new[] { (0, 1), (1, 0), (-1, 1), (1, -1), (int.MinValue, 1), (1, int.MinValue), (0, 0) })
                {
                    running($"Resize to {width}x{height}");
                    if (Throws<ArgumentOutOfRangeException>(() => ImageProcessing.Resize(source, width, height)) is { } resize)
                        return $"Resize to {width}x{height} {resize}";
                    running($"ResizeToCover to {width}x{height}");
                    if (Throws<ArgumentOutOfRangeException>(() => ImageProcessing.ResizeToCover(source, width, height)) is { } cover)
                        return $"ResizeToCover to {width}x{height} {cover}";
                }

                running("calls without a picture");
                return Throws<ArgumentNullException>(() => ImageProcessing.Resize(null!, 1, 1)) is { } a ? $"Resize of null {a}"
                    : Throws<ArgumentNullException>(() => ImageProcessing.ResizeToCover(null!, 1, 1)) is { } b ? $"ResizeToCover of null {b}"
                    : Throws<ArgumentNullException>(() => ImageProcessing.Crop(null!, 0, 0, 1, 1)) is { } c ? $"Crop of null {c}"
                    : Throws<ArgumentNullException>(() => ImageProcessing.GaussianBlur(null!, 1f)) is { } d ? $"GaussianBlur of null {d}"
                    : null;
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void AResizeToASideOfTwoToTheThirtiethAnswersInTime()
        {
            // The smallest picture and the smallest side whose double no longer fits an int: the answer may be a documented
            // refusal, but it must come. A call that never returns keeps its thread spinning until the test process ends.
            RgbaImage source = new(1, 1, new RgbaPixel(1, 2, 3, 255));
            Guarded("Resize of 1x1 to 1x1073741824", running =>
            {
                running("ImageProcessing.Resize(1x1 picture, width 1, height 1 << 30)");
                try
                {
                    RgbaImage result = ImageProcessing.Resize(source, 1, 1 << 30);
                    return result.Width == 1 && result.Height == 1 << 30 ? null : $"returned {result.Width}x{result.Height}";
                }
                catch (Exception ex) when (IsDocumentedRefusal(ex))
                {
                    return null;
                }
                catch (Exception ex)
                {
                    return $"threw the undocumented {ex.GetType().FullName}: {ex.Message}";
                }
            });
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void PngFileRoundTripsEveryStraightPixelAndWritesNoColourChunk()
        {
            string folder = Directory.CreateTempSubdirectory("openrt-image-adversarial-").FullName;
            string path = Path.Combine(folder, "picture.png");
            try
            {
                Guarded(nameof(PngFileRoundTripsEveryStraightPixelAndWritesNoColourChunk), running => ForAll<PictureCase>(
                    "png write", 704,
                    rng =>
                    {
                        (int width, int height) = rng.Next(5) == 0 ? (1, 1 + rng.Next(40))
                            : rng.Next(4) == 0 ? (1 + rng.Next(40), 1)
                            : (1 + rng.Next(12), 1 + rng.Next(12));
                        return new PictureCase(width, height, rng.Next());
                    },
                    c =>
                    {
                        RgbaImage picture = RandomPixels(c.Width, c.Height, c.Seed, 0);
                        PngFile.Write(path, picture.Pixels, c.Width, c.Height);
                        byte[] file = File.ReadAllBytes(path);
                        string? colourChunk = PngChunks(file).Select(chunk => chunk.Type).FirstOrDefault(type => type is "iCCP" or "sRGB" or "gAMA" or "cHRM" or "cICP");
                        if (colourChunk != null) return new PropertyFailure("colour chunk", $"the file carries {colourChunk}");
                        ImageReadStatus status = ImageDecoding.Decode(file, out RgbaImage? back);
                        if (status != ImageReadStatus.Ok || back == null) return new PropertyFailure("unreadable", status.ToString());
                        return FirstDifference(picture, back) is { } difference ? new PropertyFailure("pixels changed", difference) : null;
                    },
                    c => new[] { c with { Width = Math.Max(1, c.Width / 2) }, c with { Height = Math.Max(1, c.Height / 2) } }.Where(n => n != c),
                    c => $"PngFile.Write of a {c.Width}x{c.Height} picture with alpha 0 to 255 (seed {c.Seed}), then Decode",
                    running));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        [CancelAfter(TimeLimitMs)]
        public void PngFileRefusesBadArgumentsWithTheDocumentedExceptions()
        {
            string folder = Directory.CreateTempSubdirectory("openrt-image-adversarial-").FullName;
            string path = Path.Combine(folder, "picture.png");
            string missing = Path.Combine(folder, "missing", "picture.png");
            var pixels = new RgbaPixel[6];
            try
            {
                Guarded(nameof(PngFileRefusesBadArgumentsWithTheDocumentedExceptions), running =>
                {
                    foreach ((int width, int height) in new[] { (0, 1), (1, 0), (-1, 6), (6, -1) })
                    {
                        running($"PngFile.Write of {width}x{height}");
                        if (Throws<ArgumentOutOfRangeException>(() => Write(path, pixels, width, height)) is { } sides) return $"{width}x{height} {sides}";
                    }

                    foreach ((int width, int height) in new[] { (2, 2), (4, 2), (65_536, 65_536), (int.MaxValue, 3) })
                    {
                        running($"PngFile.Write of {width}x{height} with 6 pixels");
                        if (Throws<ArgumentException>(() => Write(path, pixels, width, height)) is { } count) return $"{width}x{height} with 6 pixels {count}";
                    }

                    running("PngFile.Write to an empty path");
                    if (Throws<ArgumentException>(() => Write("", pixels, 3, 2)) is { } empty) return $"an empty path {empty}";
                    running("PngFile.Write into a missing folder");
                    if (Throws<IOException>(() => Write(missing, pixels, 3, 2)) is { } folderMissing) return $"a missing folder {folderMissing}";
                    return File.Exists(path) || File.Exists(missing) ? "a refused write left a file behind" : null;
                });
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private static PropertyFailure? CheckCover(RgbaImage source, int width, int height)
        {
            // The covering size: the box's length on the axis whose box-to-source ratio is larger (compared exactly as
            // fractions), the source's other side scaled by the same ratio and rounded up; the cut is rounded down from the left
            // and top.
            int coverWidth = width;
            int coverHeight = height;
            if ((long)width * source.Height >= (long)height * source.Width)
                coverHeight = (int)(((long)source.Height * width + source.Width - 1) / source.Width);
            else
                coverWidth = (int)(((long)source.Width * height + source.Height - 1) / source.Height);
            if (coverWidth < width || coverHeight < height)
                return new PropertyFailure("reference", $"the covering size {coverWidth}x{coverHeight} misses the box");

            RgbaImage before = Copy(source);
            RgbaImage covered = ImageProcessing.ResizeToCover(source, width, height);
            if (FirstDifference(before, source) is { } changed) return new PropertyFailure("the source changed", changed);
            if (covered.Width != width || covered.Height != height || covered.Pixels.Length != width * height)
                return new PropertyFailure("size", $"{covered.Width}x{covered.Height} with {covered.Pixels.Length} pixels");

            RgbaImage expected = ImageProcessing.Crop(
                ImageProcessing.Resize(source, coverWidth, coverHeight), (coverWidth - width) / 2, (coverHeight - height) / 2, width, height);
            return FirstDifference(expected, covered) is { } difference
                ? new PropertyFailure("not the covering resize cut in whole pixels", $"covering size {coverWidth}x{coverHeight}: {difference}")
                : null;
        }

        /// <summary>
        /// What a fill keeps through any resampling: an opaque picture stays opaque, a flat picture stays flat within the precision
        /// premultiplied bytes leave at its alpha, red over transparent green never turns green, and a transparent picture stays
        /// transparent.
        /// </summary>
        private static PropertyFailure? CheckFillKept(RgbaImage source, RgbaImage result, Fill fill)
        {
            RgbaPixel flat = source.Pixels[0];
            int colourTolerance = 3 * 255 / Math.Max(1, (int)flat.A) + 2;
            for (int i = 0; i < result.Pixels.Length; i++)
            {
                RgbaPixel p = result.Pixels[i];
                string at = $"pixel ({i % result.Width}, {i / result.Width}) is {p}";
                switch (fill)
                {
                    case Fill.OpaqueNoise when p.A < 254:
                        return new PropertyFailure("an opaque picture turned transparent", at);
                    case Fill.FlatTranslucent when Math.Abs(p.A - flat.A) > 1 || Math.Abs(p.R - flat.R) > colourTolerance
                        || Math.Abs(p.G - flat.G) > colourTolerance || Math.Abs(p.B - flat.B) > colourTolerance:
                        return new PropertyFailure("a flat picture is not flat", $"{at}, the source is {flat} everywhere (colour tolerance {colourTolerance})");
                    case Fill.HiddenGreen when p.A >= 32 && (p.R < 240 || p.G > 8 || p.B > 8):
                        return new PropertyFailure("the colour under transparent pixels shows", $"{at}; the source is opaque red and transparent green");
                    case Fill.Transparent when p.A != 0:
                        return new PropertyFailure("a transparent picture gained alpha", at);
                }
            }

            return null;
        }

        private static RgbaImage MakeFill(int width, int height, Fill fill, int seed)
        {
            var rng = new Random(seed);
            var image = new RgbaImage(width, height);
            var flat = new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(1, 256));
            for (int i = 0; i < image.Pixels.Length; i++)
            {
                image.Pixels[i] = fill switch
                {
                    Fill.OpaqueNoise => new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 255),
                    Fill.TranslucentNoise => new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256)),
                    Fill.FlatTranslucent => flat,
                    Fill.HiddenGreen => rng.Next(2) == 0 ? new RgbaPixel(255, 0, 0, 255) : new RgbaPixel(0, 255, 0, 0),
                    _ => new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 0)
                };
            }

            return image;
        }

        private static RgbaImage Checkerboard(int side)
        {
            var image = new RgbaImage(side, side);
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    image[x, y] = (x + y) % 2 == 0 ? new RgbaPixel(255, 255, 255, 255) : new RgbaPixel(0, 0, 0, 255);
            return image;
        }

        private static (int Width, int Height) SourceSize(Random rng, int side) => rng.Next(7) switch
        {
            0 => (1, 1 + rng.Next(200)),
            1 => (1 + rng.Next(200), 1),
            _ => (1 + rng.Next(side), 1 + rng.Next(side))
        };

        private static int Coordinate(Random rng, int low, int high) => rng.Next(20) switch
        {
            0 => int.MinValue,
            1 => int.MaxValue,
            _ => rng.Next(low, high + 1)
        };

        private static IEnumerable<ResizeCase> ShrinkResize(ResizeCase c)
        {
            if (c.SourceWidth > 1)
            {
                yield return c with { SourceWidth = c.SourceWidth / 2 };
                yield return c with { SourceWidth = c.SourceWidth - 1 };
            }

            if (c.SourceHeight > 1)
            {
                yield return c with { SourceHeight = c.SourceHeight / 2 };
                yield return c with { SourceHeight = c.SourceHeight - 1 };
            }

            if (c.Width > 1)
            {
                yield return c with { Width = c.Width / 2 };
                yield return c with { Width = c.Width - 1 };
            }

            if (c.Height > 1)
            {
                yield return c with { Height = c.Height / 2 };
                yield return c with { Height = c.Height - 1 };
            }
        }

        private static int Contrast(RgbaImage image) => image.Pixels.Max(p => p.R) - image.Pixels.Min(p => p.R);

        private static int LargestChange(RgbaImage a, RgbaImage b)
        {
            int largest = 0;
            for (int i = 0; i < a.Pixels.Length; i++)
            {
                RgbaPixel p = a.Pixels[i];
                RgbaPixel q = b.Pixels[i];
                largest = Math.Max(largest, Math.Max(Math.Max(Math.Abs(p.R - q.R), Math.Abs(p.G - q.G)), Math.Max(Math.Abs(p.B - q.B), Math.Abs(p.A - q.A))));
            }

            return largest;
        }

        // A refusal the processing calls document (argument checks), or the allocation failures they name with an ERR_IMAGE_ code.
        private static bool IsDocumentedRefusal(Exception ex) =>
            ex is ArgumentException or OutOfMemoryException || (ex is InvalidOperationException && ex.Message.StartsWith("ERR_IMAGE_", StringComparison.Ordinal));

        private static string Write(string path, RgbaPixel[] pixels, int width, int height)
        {
            PngFile.Write(path, pixels, width, height);
            return "written";
        }

        private static string? Throws<TException>(Func<object> call) where TException : Exception
        {
            try
            {
                object result = call();
                return result is RgbaImage image
                    ? $"returned a {image.Width}x{image.Height} picture instead of throwing {typeof(TException).Name}"
                    : $"returned {result} instead of throwing {typeof(TException).Name}";
            }
            catch (TException)
            {
                return null;
            }
            catch (Exception ex)
            {
                return $"threw {ex.GetType().FullName} ({ex.Message}) instead of {typeof(TException).Name}";
            }
        }
    }
}
