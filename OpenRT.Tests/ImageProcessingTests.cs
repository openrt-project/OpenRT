using OpenRT.Graphics;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ImageProcessingTests
    {
        private static readonly RgbaPixel Orange = new(200, 80, 40, 255);

        private static void AssertWithin(RgbaPixel actual, RgbaPixel expected, int colourTolerance, int alphaTolerance)
        {
            Assert.That(Math.Abs(actual.R - expected.R), Is.LessThanOrEqualTo(colourTolerance), $"red of {actual} against {expected}");
            Assert.That(Math.Abs(actual.G - expected.G), Is.LessThanOrEqualTo(colourTolerance), $"green of {actual} against {expected}");
            Assert.That(Math.Abs(actual.B - expected.B), Is.LessThanOrEqualTo(colourTolerance), $"blue of {actual} against {expected}");
            Assert.That(Math.Abs(actual.A - expected.A), Is.LessThanOrEqualTo(alphaTolerance), $"alpha of {actual} against {expected}");
        }

        /// <summary>Vertical stripes three pixels wide (period six), which no power of two divides: red alternates 255 and 0, green is flat.</summary>
        private static RgbaImage Stripes(int width, int height)
        {
            var image = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    image[x, y] = new RgbaPixel((byte)(x / 3 % 2 == 0 ? 255 : 0), 100, 0, 255);
            return image;
        }

        private static RgbaImage Checkerboard(int width, int height)
        {
            var image = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    byte v = (byte)((x + y) % 2 == 0 ? 255 : 0);
                    image[x, y] = new RgbaPixel(v, v, v, 255);
                }
            }

            return image;
        }

        [Test]
        public void AShrinkByEightOfFineStripesStaysCloseToTheAverageOfEachBox()
        {
            const int factor = 8;
            RgbaImage source = Stripes(192, 96);

            RgbaImage shrunk = ImageProcessing.Resize(source, source.Width / factor, source.Height / factor);

            Assert.That(shrunk.Width, Is.EqualTo(24));
            Assert.That(shrunk.Height, Is.EqualTo(12));
            double redDifference = 0;
            for (int y = 0; y < shrunk.Height; y++)
            {
                for (int x = 0; x < shrunk.Width; x++)
                {
                    double sum = 0;
                    for (int by = 0; by < factor; by++)
                        for (int bx = 0; bx < factor; bx++)
                            sum += source[x * factor + bx, y * factor + by].R;
                    redDifference += Math.Abs(shrunk[x, y].R - sum / (factor * factor));
                    Assert.That(Math.Abs(shrunk[x, y].G - 100), Is.LessThanOrEqualTo(2), "a flat channel stays flat");
                }
            }

            Assert.That(redDifference / (shrunk.Width * shrunk.Height), Is.LessThanOrEqualTo(6), "mean difference from the box average, of 255");
        }

        [TestCase(7, 3, 50, 50)]
        [TestCase(1000, 10, 10, 10)]
        [TestCase(10, 1000, 40, 5)]
        [TestCase(64, 48, 64, 48)]
        [TestCase(2, 2, 9, 9)]
        public void AFlatPictureResizedToAnySizeIsFlatToItsBorder(int width, int height, int targetWidth, int targetHeight)
        {
            RgbaImage resized = ImageProcessing.Resize(new RgbaImage(width, height, Orange), targetWidth, targetHeight);

            Assert.That(resized.Width, Is.EqualTo(targetWidth));
            Assert.That(resized.Height, Is.EqualTo(targetHeight));
            foreach (RgbaPixel pixel in resized.Pixels) AssertWithin(pixel, Orange, 1, 0);
        }

        [Test]
        public void ResizeLeavesItsSourceAlone()
        {
            RgbaImage source = TestImages.Gradient(30, 20);
            RgbaPixel[] before = (RgbaPixel[])source.Pixels.Clone();

            ImageProcessing.Resize(source, 10, 10);
            RgbaImage same = ImageProcessing.Resize(source, 30, 20);

            Assert.That(source.Pixels.AsSpan().SequenceEqual(before), Is.True);
            Assert.That(same, Is.Not.SameAs(source));
            Assert.That(same.Pixels.AsSpan().SequenceEqual(before), Is.True, "the same size gives an equal copy");
        }

        [Test]
        public void ResizeToCoverGivesTheExactSizeAndKeepsTheMiddle()
        {
            var source = new RgbaImage(400, 200, new RgbaPixel(0, 0, 0, 255));
            for (int y = 90; y < 110; y++)
                for (int x = 190; x < 210; x++)
                    source[x, y] = new RgbaPixel(255, 255, 255, 255);

            RgbaImage cover = ImageProcessing.ResizeToCover(source, 100, 100);

            Assert.That(cover.Width, Is.EqualTo(100));
            Assert.That(cover.Height, Is.EqualTo(100));
            Assert.That(cover[50, 50].R, Is.GreaterThanOrEqualTo(240), "the middle of the source is the middle of the result");
            Assert.That(cover[0, 0].R, Is.LessThanOrEqualTo(5));
            Assert.That(cover[99, 99].R, Is.LessThanOrEqualTo(5));
        }

        [Test]
        public void ResizeToCoverCutsTheOverflowEvenlyOnBothSides()
        {
            // Wide source into a square box: the left and right quarters go, so a left-to-right ramp keeps only its middle half.
            var source = new RgbaImage(400, 100);
            for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                    source[x, y] = new RgbaPixel((byte)(x * 255 / (source.Width - 1)), 0, 0, 255);

            RgbaImage cover = ImageProcessing.ResizeToCover(source, 100, 100);

            Assert.That(cover[0, 50].R, Is.EqualTo(source.Pixels[50 * 400 + 150].R).Within(4), "the left edge is a quarter of the way in");
            Assert.That(cover[99, 50].R, Is.EqualTo(source.Pixels[50 * 400 + 249].R).Within(4), "the right edge is three quarters of the way in");
        }

        [TestCase(200, 100, 60, 60)]
        [TestCase(100, 200, 60, 60)]
        [TestCase(1000, 10, 7, 33)]
        [TestCase(7, 1000, 33, 7)]
        [TestCase(50, 50, 80, 20)]
        [TestCase(64, 48, 64, 48)]
        public void ResizeToCoverAlwaysGivesTheExactBoxOfAFlatPicture(int width, int height, int boxWidth, int boxHeight)
        {
            RgbaImage cover = ImageProcessing.ResizeToCover(new RgbaImage(width, height, Orange), boxWidth, boxHeight);

            Assert.That(cover.Width, Is.EqualTo(boxWidth));
            Assert.That(cover.Height, Is.EqualTo(boxHeight));
            foreach (RgbaPixel pixel in cover.Pixels) AssertWithin(pixel, Orange, 1, 0);
        }

        /// <summary>A black picture with one white bar across the whole other axis: columns [start, start + thickness) when <paramref name="alongX"/>, otherwise rows.</summary>
        private static RgbaImage WithBar(int width, int height, bool alongX, int start, int thickness)
        {
            var image = new RgbaImage(width, height, new RgbaPixel(0, 0, 0, 255));
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int along = alongX ? x : y;
                    if (along >= start && along < start + thickness) image[x, y] = new RgbaPixel(255, 255, 255, 255);
                }
            }

            return image;
        }

        /// <summary>The brightness-weighted mean position of the picture along one axis, in continuous coordinates: pixel i covers [i, i + 1), so its centre is i + 0.5.</summary>
        private static double Centroid(RgbaImage image, bool alongX)
        {
            var weights = new double[alongX ? image.Width : image.Height];
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                    weights[alongX ? x : y] += image[x, y].R;

            double total = weights.Sum();
            Assert.That(total, Is.GreaterThan(0), "the bar is still in the picture");
            double moment = 0;
            for (int i = 0; i < weights.Length; i++) moment += (i + 0.5) * weights[i];
            return moment / total;
        }

        /// <summary>The covering size of the contract: the box's side along the limiting axis, the other side scaled by the same factor and rounded up, never below the box.</summary>
        private static (int Width, int Height) CoveringSize(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
        {
            if ((long)boxWidth * sourceHeight >= (long)boxHeight * sourceWidth)
                return (boxWidth, Math.Max(boxHeight, (int)(((long)sourceHeight * boxWidth + sourceWidth - 1) / sourceWidth)));
            return (Math.Max(boxWidth, (int)(((long)sourceWidth * boxHeight + sourceHeight - 1) / sourceHeight)), boxHeight);
        }

        [TestCase(640, 360, 100, 100)]
        [TestCase(360, 640, 100, 100)]
        [TestCase(1280, 720, 96, 96)]
        [TestCase(1280, 720, 640, 96)]
        [TestCase(1280, 720, 480, 270)]
        [TestCase(1280, 720, 160, 90)]
        [TestCase(1001, 563, 97, 61)]
        [TestCase(101, 100, 100, 100)]
        [TestCase(200, 300, 400, 200)]
        [TestCase(1000, 10, 7, 33)]
        [TestCase(7, 1000, 33, 7)]
        public void ResizeToCoverIsTheCoveringSizeResizeCutInWholePixels(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
        {
            RgbaImage source = TestImages.Gradient(sourceWidth, sourceHeight, translucent: true);
            (int coverWidth, int coverHeight) = CoveringSize(sourceWidth, sourceHeight, boxWidth, boxHeight);
            RgbaImage expected = ImageProcessing.Crop(
                ImageProcessing.Resize(source, coverWidth, coverHeight), (coverWidth - boxWidth) / 2, (coverHeight - boxHeight) / 2, boxWidth, boxHeight);

            RgbaImage result = ImageProcessing.ResizeToCover(source, boxWidth, boxHeight);

            Assert.That(result.Width, Is.EqualTo(boxWidth));
            Assert.That(result.Height, Is.EqualTo(boxHeight));
            Assert.That(result.Pixels.AsSpan().SequenceEqual(expected.Pixels), Is.True, "identical pixels to the resize and the whole-pixel cut");
        }

        [TestCase(640, 360, 100, 100)]
        [TestCase(360, 640, 100, 100)]
        [TestCase(1280, 720, 96, 96)]
        [TestCase(1280, 720, 640, 96)]
        [TestCase(1280, 720, 480, 270)]
        [TestCase(1001, 563, 97, 61)]
        [TestCase(101, 100, 100, 100)]
        public void ABarAtTheMiddleOfTheSourceStaysAtTheMiddleAndAnOffCentreBarKeepsItsSide(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
        {
            double scale = Math.Max((double)boxWidth / sourceWidth, (double)boxHeight / sourceHeight);
            int thickness = Math.Max(1, (int)Math.Ceiling(3 / scale));

            foreach (bool alongX in new[] { true, false })
            {
                int sourceLength = alongX ? sourceWidth : sourceHeight;
                double boxLength = alongX ? boxWidth : boxHeight;
                // The part of the source that stays in the box along this axis.
                double shown = boxLength / scale;
                string where = $"{sourceWidth}x{sourceHeight} into {boxWidth}x{boxHeight}, bar across {(alongX ? "x" : "y")}";

                int middle = (int)Math.Round(sourceLength / 2.0 - thickness / 2.0);
                Assert.That(
                    Centroid(ImageProcessing.ResizeToCover(WithBar(sourceWidth, sourceHeight, alongX, middle, thickness), boxWidth, boxHeight), alongX),
                    Is.EqualTo(boxLength / 2).Within(1), where + ", at the middle");

                int right = (int)Math.Round(sourceLength / 2.0 + 0.25 * shown - thickness / 2.0);
                Assert.That(
                    Centroid(ImageProcessing.ResizeToCover(WithBar(sourceWidth, sourceHeight, alongX, right, thickness), boxWidth, boxHeight), alongX),
                    Is.GreaterThan(boxLength / 2 + 1), where + ", right of or below the middle");

                int left = (int)Math.Round(sourceLength / 2.0 - 0.3 * shown - thickness / 2.0);
                Assert.That(
                    Centroid(ImageProcessing.ResizeToCover(WithBar(sourceWidth, sourceHeight, alongX, left, thickness), boxWidth, boxHeight), alongX),
                    Is.LessThan(boxLength / 2 - 1), where + ", left of or above the middle");
            }
        }

        [TestCase(1280, 720, 480, 270)]
        [TestCase(200, 100, 100, 50)]
        [TestCase(50, 25, 100, 50)]
        [TestCase(3, 2, 300, 200)]
        [TestCase(7, 3, 14, 6)]
        [TestCase(64, 48, 64, 48)]
        public void ASourceOfTheBoxsShapeIsResizedWithNothingCut(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
        {
            RgbaImage source = TestImages.Gradient(sourceWidth, sourceHeight);

            RgbaImage result = ImageProcessing.ResizeToCover(source, boxWidth, boxHeight);

            Assert.That(CoveringSize(sourceWidth, sourceHeight, boxWidth, boxHeight), Is.EqualTo((boxWidth, boxHeight)), "the covering size is the box itself");
            Assert.That(result.Pixels.AsSpan().SequenceEqual(ImageProcessing.Resize(source, boxWidth, boxHeight).Pixels), Is.True);
        }

        [Test]
        public void ABlurOfAFlatPictureStaysFlatUpToTheBorder()
        {
            RgbaImage blurred = ImageProcessing.GaussianBlur(new RgbaImage(40, 30, Orange), 3f);

            RgbaPixel centre = blurred[20, 15];
            AssertWithin(centre, Orange, 1, 0);
            for (int x = 0; x < blurred.Width; x++)
            {
                Assert.That(blurred[x, 0], Is.EqualTo(centre), $"top row, column {x}");
                Assert.That(blurred[x, blurred.Height - 1], Is.EqualTo(centre), $"bottom row, column {x}");
            }

            for (int y = 0; y < blurred.Height; y++)
            {
                Assert.That(blurred[0, y], Is.EqualTo(centre), $"left column, row {y}");
                Assert.That(blurred[blurred.Width - 1, y], Is.EqualTo(centre), $"right column, row {y}");
            }
        }

        [Test]
        public void ABlurLowersTheContrastOfACheckerboard()
        {
            RgbaImage source = Checkerboard(32, 32);

            RgbaImage blurred = ImageProcessing.GaussianBlur(source, 2f);

            int low = 255, high = 0;
            for (int y = 8; y < 24; y++)
            {
                for (int x = 8; x < 24; x++)
                {
                    low = Math.Min(low, blurred[x, y].R);
                    high = Math.Max(high, blurred[x, y].R);
                }
            }

            Assert.That(blurred.Width, Is.EqualTo(32));
            Assert.That(blurred.Height, Is.EqualTo(32));
            Assert.That(high - low, Is.LessThanOrEqualTo(20), "the source swings between 0 and 255");
        }

        [TestCase(0f)]
        [TestCase(-3f)]
        [TestCase(float.NaN)]
        public void ABlurWithoutASigmaIsAnEqualCopy(float sigma)
        {
            RgbaImage source = TestImages.Gradient(20, 20, translucent: true);

            RgbaImage blurred = ImageProcessing.GaussianBlur(source, sigma);

            Assert.That(blurred, Is.Not.SameAs(source));
            Assert.That(blurred.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void StraightAlphaSurvivesResizeAndBlur()
        {
            var colour = new RgbaPixel(200, 100, 50, 128);
            var source = new RgbaImage(64, 64, colour);

            foreach (RgbaImage result in new[]
            {
                ImageProcessing.Resize(source, 16, 16),
                ImageProcessing.Resize(source, 128, 128),
                ImageProcessing.GaussianBlur(source, 2f),
                ImageProcessing.ResizeToCover(source, 30, 10)
            })
            {
                foreach (RgbaPixel pixel in result.Pixels) AssertWithin(pixel, colour, 2, 1);
            }
        }

        [Test]
        public void ABlurSpreadsOpaqueColourIntoTransparencyWithoutDarkeningIt()
        {
            var source = new RgbaImage(15, 15, new RgbaPixel(0, 0, 0, 0));
            for (int y = 6; y < 9; y++)
                for (int x = 6; x < 9; x++)
                    source[x, y] = new RgbaPixel(255, 0, 0, 255);

            RgbaImage blurred = ImageProcessing.GaussianBlur(source, 1f);

            Assert.That(blurred[7, 7].A, Is.LessThan(255), "the opaque block spreads into the transparent surround");
            Assert.That(blurred[5, 7].A, Is.GreaterThan(0), "and the surround takes some of it");
            Assert.That(blurred[7, 7].R, Is.GreaterThanOrEqualTo(250), "the colour of the spread pixels stays the colour of the source");
            Assert.That(blurred[5, 7].R, Is.GreaterThanOrEqualTo(240));
            Assert.That(blurred[0, 0], Is.EqualTo(default(RgbaPixel)), "far from the block the picture stays transparent black");
        }

        [Test]
        public void CropReturnsTheRequestedRegion()
        {
            RgbaImage source = TestImages.Gradient(10, 8, translucent: true);

            RgbaImage crop = ImageProcessing.Crop(source, 2, 3, 4, 2);

            Assert.That(crop.Width, Is.EqualTo(4));
            Assert.That(crop.Height, Is.EqualTo(2));
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 4; x++)
                    Assert.That(crop[x, y], Is.EqualTo(source[2 + x, 3 + y]));
        }

        [Test]
        public void CropOfTheWholePictureIsAnEqualCopy()
        {
            RgbaImage source = TestImages.Gradient(10, 8);

            RgbaImage crop = ImageProcessing.Crop(source, 0, 0, 10, 8);

            Assert.That(crop, Is.Not.SameAs(source));
            Assert.That(crop.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [TestCase(-1, 0, 2, 2)]
        [TestCase(0, -1, 2, 2)]
        [TestCase(0, 0, 11, 1)]
        [TestCase(0, 0, 1, 9)]
        [TestCase(9, 0, 2, 1)]
        [TestCase(0, 7, 1, 2)]
        [TestCase(0, 0, 0, 1)]
        [TestCase(0, 0, 1, 0)]
        [TestCase(int.MaxValue, 0, 1, 1)]
        public void CropOutsideThePictureThrows(int x, int y, int width, int height)
        {
            RgbaImage source = TestImages.Gradient(10, 8);

            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.Crop(source, x, y, width, height));
        }

        // A picture whose every pixel differs from its neighbours: red counts columns, green counts rows.
        private static RgbaImage Labelled(int width, int height)
        {
            var image = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    image[x, y] = new RgbaPixel((byte)(x * 40), (byte)(y * 40), 9, 255);
            return image;
        }

        private static void AssertFlat(RgbaImage image, RgbaPixel expected, int colourTolerance, int alphaTolerance)
        {
            int colour = 0, alpha = 0;
            foreach (RgbaPixel p in image.Pixels)
            {
                colour = Math.Max(colour, Math.Max(Math.Abs(p.R - expected.R), Math.Max(Math.Abs(p.G - expected.G), Math.Abs(p.B - expected.B))));
                alpha = Math.Max(alpha, Math.Abs(p.A - expected.A));
            }

            Assert.That(colour, Is.LessThanOrEqualTo(colourTolerance), $"largest colour difference from {expected} in a {image.Width}x{image.Height} picture");
            Assert.That(alpha, Is.LessThanOrEqualTo(alphaTolerance), $"largest alpha difference from {expected} in a {image.Width}x{image.Height} picture");
        }

        // Each case is worked out by hand: the covering size is the source's own size, so nothing is resampled and the cut is the
        // only thing that moves pixels. The cut takes (overflow / 2) rounded down off the left or top.
        [TestCase(5, 3, 4, 3, 0, 0, TestName = "5x3 in 4x3: one column over, none off the left")]
        [TestCase(3, 5, 3, 4, 0, 0, TestName = "3x5 in 3x4: one row over, none off the top")]
        [TestCase(7, 3, 4, 3, 1, 0, TestName = "7x3 in 4x3: three columns over, one off the left and two off the right")]
        [TestCase(3, 7, 3, 4, 0, 1, TestName = "3x7 in 3x4: three rows over, one off the top and two off the bottom")]
        [TestCase(6, 3, 3, 3, 1, 0, TestName = "6x3 in 3x3: three columns over, one off the left and two off the right")]
        public void AnOddOverflowIsCutWithTheExtraPixelOnTheRightOrBottom(
            int sourceWidth, int sourceHeight, int boxWidth, int boxHeight, int offsetX, int offsetY)
        {
            RgbaImage source = Labelled(sourceWidth, sourceHeight);

            RgbaImage cover = ImageProcessing.ResizeToCover(source, boxWidth, boxHeight);

            Assert.That(cover.Width, Is.EqualTo(boxWidth));
            Assert.That(cover.Height, Is.EqualTo(boxHeight));
            for (int y = 0; y < boxHeight; y++)
                for (int x = 0; x < boxWidth; x++)
                    Assert.That(cover[x, y], Is.EqualTo(source[x + offsetX, y + offsetY]), $"pixel ({x}, {y})");
        }

        // The covering picture of each case below is larger than a picture may be: a side above MaxSide, or more pixels than
        // MaxPixels. The 1x16,384 strip in a 3,840x2,160 box still needs a covering side of 23,040 after the cut to its middle
        // part, so that part is scaled straight to the box.
        [TestCase(16_384, 1, 1920, 1080)]
        [TestCase(1, 16_384, 1920, 1080)]
        [TestCase(2_000, 4, 1920, 1080)]
        [TestCase(16_384, 400, 1920, 1080)]
        [TestCase(16_384, 1, 3_840, 2_160)]
        [TestCase(1, 16_384, 3_840, 2_160)]
        public void ACoverOfAStripFarFromTheBoxsShapeNeverBuildsAnOversizedPicture(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
        {
            var source = new RgbaImage(sourceWidth, sourceHeight, Orange);

            RgbaImage cover = ImageProcessing.ResizeToCover(source, boxWidth, boxHeight);

            Assert.That(cover.Width, Is.EqualTo(boxWidth));
            Assert.That(cover.Height, Is.EqualTo(boxHeight));
            AssertFlat(cover, Orange, 1, 0);
        }

        [Test]
        public void ACutStripKeepsTheMiddleOfTheSource()
        {
            // 16,383 columns, the middle one white and the rest black, covering a 3x3 box: the covering picture would be 49,149
            // columns wide, so only the middle few source columns are scaled, and the white column must stay at the middle.
            var source = new RgbaImage(16_383, 1, new RgbaPixel(0, 0, 0, 255));
            source[8_191, 0] = new RgbaPixel(255, 255, 255, 255);

            RgbaImage cover = ImageProcessing.ResizeToCover(source, 3, 3);

            Assert.That(cover.Width, Is.EqualTo(3));
            Assert.That(cover.Height, Is.EqualTo(3));
            Assert.That(cover[1, 1].R, Is.GreaterThanOrEqualTo(100), "the white source column is at the middle of the result");
            Assert.That(cover[1, 1].R, Is.GreaterThan(cover[0, 1].R));
            Assert.That(cover[1, 1].R, Is.GreaterThan(cover[2, 1].R));
        }

        [Test]
        public void AStripCutDownToItsMiddleLineStillShowsThatLine()
        {
            // 16,383 black lines, the middle one white. Even the five middle lines would need a covering picture 16,500 lines
            // long for a 3,300-wide box, so only the middle line is scaled, straight to the box: the result is all white.
            var white = new RgbaPixel(255, 255, 255, 255);
            var tall = new RgbaImage(1, 16_383, new RgbaPixel(0, 0, 0, 255));
            tall[0, 8_191] = white;
            var wide = new RgbaImage(16_383, 1, new RgbaPixel(0, 0, 0, 255));
            wide[8_191, 0] = white;

            RgbaImage fromTall = ImageProcessing.ResizeToCover(tall, 3_300, 1);
            RgbaImage fromWide = ImageProcessing.ResizeToCover(wide, 1, 3_300);

            Assert.That(fromTall.Width, Is.EqualTo(3_300));
            Assert.That(fromTall.Height, Is.EqualTo(1));
            AssertFlat(fromTall, white, 1, 0);
            Assert.That(fromWide.Width, Is.EqualTo(1));
            Assert.That(fromWide.Height, Is.EqualTo(3_300));
            AssertFlat(fromWide, white, 1, 0);
        }

        [TestCase(1, ImageDecoding.MaxSide + 1)]
        [TestCase(ImageDecoding.MaxSide + 1, 1)]
        [TestCase(1, 1 << 30)]
        [TestCase(1 << 30, 1)]
        [TestCase(int.MaxValue, int.MaxValue)]
        [TestCase(8_001, 8_000)]
        [TestCase(ImageDecoding.MaxSide, ImageDecoding.MaxSide)]
        public void ATargetBeyondTheSizeLimitsIsRefused(int width, int height)
        {
            RgbaImage source = TestImages.Gradient(10, 8);

            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.Resize(source, width, height));
            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.ResizeToCover(source, width, height));
        }

        [Test]
        public void ATargetAtTheSideLimitIsAccepted()
        {
            var source = new RgbaImage(2, 2, Orange);

            RgbaImage wide = ImageProcessing.Resize(source, ImageDecoding.MaxSide, 1);
            RgbaImage tall = ImageProcessing.ResizeToCover(source, 1, ImageDecoding.MaxSide);

            Assert.That(wide.Width, Is.EqualTo(ImageDecoding.MaxSide));
            Assert.That(wide.Height, Is.EqualTo(1));
            Assert.That(tall.Width, Is.EqualTo(1));
            Assert.That(tall.Height, Is.EqualTo(ImageDecoding.MaxSide));
        }

        [TestCase(ImageProcessing.MaxBlurSigma * 10f)]
        [TestCase(float.MaxValue)]
        [TestCase(float.PositiveInfinity)]
        public void ASigmaAboveTheMaximumIsAppliedAsTheMaximum(float sigma)
        {
            RgbaImage source = TestImages.Noise(12, 9, seed: 5);

            RgbaImage expected = ImageProcessing.GaussianBlur(source, ImageProcessing.MaxBlurSigma);
            RgbaImage actual = ImageProcessing.GaussianBlur(source, sigma);

            Assert.That(actual.Pixels.AsSpan().SequenceEqual(expected.Pixels), Is.True);
        }

        [Test]
        public void TheMaximumSigmaKeepsAnOpaquePictureOpaqueAndFlattensACheckerboard()
        {
            RgbaImage one = ImageProcessing.GaussianBlur(new RgbaImage(1, 1, new RgbaPixel(10, 20, 30, 255)), ImageProcessing.MaxBlurSigma);
            Assert.That(one.Pixels[0].A, Is.EqualTo(255));
            AssertWithin(one.Pixels[0], new RgbaPixel(10, 20, 30, 255), 1, 0);

            RgbaImage blurred = ImageProcessing.GaussianBlur(Checkerboard(8, 8), ImageProcessing.MaxBlurSigma);
            int low = 255, high = 0;
            foreach (RgbaPixel p in blurred.Pixels)
            {
                Assert.That(p.A, Is.GreaterThanOrEqualTo(254));
                low = Math.Min(low, p.R);
                high = Math.Max(high, p.R);
            }

            Assert.That(high - low, Is.LessThanOrEqualTo(8), "the source swings between 0 and 255");
        }

        [Test]
        public void ASideBelowOneIsRefused()
        {
            RgbaImage source = TestImages.Gradient(10, 8);

            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.Resize(source, 0, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.Resize(source, 5, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => ImageProcessing.ResizeToCover(source, 0, 5));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new RgbaImage(0, 5));
        }
    }
}
