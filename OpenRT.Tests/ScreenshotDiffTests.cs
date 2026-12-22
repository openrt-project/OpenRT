using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ScreenshotDiffTests
    {
        private const int Width = 100, Height = 50;

        private static RgbaPixel[] Blank() => Enumerable.Repeat(new RgbaPixel(10, 20, 30, 255), Width * Height).ToArray();

        [Test]
        public void EqualCapturesDoNotDiffer()
        {
            Assert.That(ScreenshotDiff.CountDifferent(Blank(), Blank(), Width, Height), Is.Zero);
        }

        [Test]
        public void EveryChangedPixelIsCounted()
        {
            var changed = Blank();
            changed[0] = new RgbaPixel(11, 20, 30, 255);
            changed[Width * 20 + 40] = new RgbaPixel(10, 20, 255, 255);

            Assert.That(ScreenshotDiff.CountDifferent(Blank(), changed, Width, Height), Is.EqualTo(2));
        }

        [Test]
        public void TheFrameRateReadoutIsLeftOut()
        {
            var changed = Blank();
            // x >= 74 and y >= 42 is the readout's corner on a 100x50 capture.
            changed[Width * Height - 1] = new RgbaPixel(255, 255, 255, 255);
            changed[42 * Width + 74] = new RgbaPixel(255, 255, 255, 255);
            changed[41 * Width + 99] = new RgbaPixel(255, 255, 255, 255);
            changed[49 * Width + 73] = new RgbaPixel(255, 255, 255, 255);

            Assert.That(ScreenshotDiff.CountDifferent(Blank(), changed, Width, Height), Is.EqualTo(2), "rows above the readout and columns left of it still count");
        }

        [Test]
        public void ADifferenceWithinTheToleranceIsIgnored()
        {
            var changed = Blank();
            changed[7] = new RgbaPixel(18, 20, 30, 255);
            changed[8] = new RgbaPixel(19, 20, 30, 255);

            Assert.That(ScreenshotDiff.CountDifferent(Blank(), changed, Width, Height, tolerance: 8), Is.EqualTo(1));
        }

        [Test]
        public void AlphaIsIgnored()
        {
            var changed = Blank();
            changed[3] = new RgbaPixel(10, 20, 30, 0);

            Assert.That(ScreenshotDiff.CountDifferent(Blank(), changed, Width, Height), Is.Zero);
        }

        [Test]
        public void CapturesOfAnotherSizeAreRefused()
        {
            var ex = Assert.Throws<ArgumentException>(() => ScreenshotDiff.CountDifferent(Blank(), new RgbaPixel[10], Width, Height));

            Assert.That(ex!.Message, Does.Contain("ERR_SNAPSHOT_DIFF_SIZE"));
        }

        [Test]
        public void ACapturedFrameWrittenAsPngDecodesBackToTheSamePixelsAllOpaque()
        {
            var frame = TestImages.Gradient(Width, Height).Pixels;
            string folder = Directory.CreateTempSubdirectory("openrt-screenshot-png-").FullName;
            try
            {
                string path = Path.Combine(folder, "frame.png");
                PngFile.Write(path, frame, Width, Height);

                Assert.That(ImageDecoding.DecodeFile(path, out var decoded), Is.EqualTo(ImageReadStatus.Ok));
                Assert.That((decoded!.Width, decoded.Height), Is.EqualTo((Width, Height)));
                Assert.That(decoded.Pixels, Is.EqualTo(frame));
                Assert.That(decoded.Pixels.All(p => p.A == 255), Is.True);
                Assert.That(ScreenshotDiff.CountDifferent(frame, decoded.Pixels, Width, Height), Is.Zero);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
