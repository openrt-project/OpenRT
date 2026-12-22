using OpenRT.Graphics;

namespace OpenRT.Tests
{
    [TestFixture]
    public class PngFileTests
    {
        private string dir = "";

        [SetUp]
        public void SetUp() => dir = Directory.CreateTempSubdirectory("openrt-png-file-").FullName;

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        private RgbaImage ReadBack(string path)
        {
            Assert.That(ImageDecoding.DecodeFile(path, out RgbaImage? image), Is.EqualTo(ImageReadStatus.Ok));
            return image!;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WritingThenDecodingGivesIdenticalPixels(bool translucent)
        {
            RgbaImage source = TestImages.Gradient(53, 31, translucent);
            string path = Path.Combine(dir, "shot.png");

            PngFile.Write(path, source.Pixels, source.Width, source.Height);

            RgbaImage back = ReadBack(path);
            Assert.That(back.Width, Is.EqualTo(source.Width));
            Assert.That(back.Height, Is.EqualTo(source.Height));
            Assert.That(back.Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void ANoisyPictureRoundTripsToo()
        {
            RgbaImage source = TestImages.Noise(120, 80, seed: 99);
            string path = Path.Combine(dir, "noise.png");

            PngFile.Write(path, source.Pixels, source.Width, source.Height);

            Assert.That(ReadBack(path).Pixels.AsSpan().SequenceEqual(source.Pixels), Is.True);
        }

        [Test]
        public void TheFileCarriesNoColourSpaceOrGammaChunk()
        {
            RgbaImage source = TestImages.Gradient(16, 16, translucent: true);
            string path = Path.Combine(dir, "plain.png");

            PngFile.Write(path, source.Pixels, source.Width, source.Height);

            byte[] bytes = File.ReadAllBytes(path);
            foreach (string chunk in new[] { "sRGB", "gAMA", "iCCP", "cHRM", "cICP" })
                Assert.That(bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(chunk)), Is.EqualTo(-1), chunk);
        }

        [Test]
        public void AnExistingFileIsReplaced()
        {
            string path = Path.Combine(dir, "again.png");
            RgbaImage first = TestImages.Gradient(20, 20);
            RgbaImage second = new(7, 5, new RgbaPixel(1, 2, 3, 255));
            PngFile.Write(path, first.Pixels, first.Width, first.Height);

            PngFile.Write(path, second.Pixels, second.Width, second.Height);

            RgbaImage back = ReadBack(path);
            Assert.That(back.Width, Is.EqualTo(7));
            Assert.That(back.Height, Is.EqualTo(5));
        }

        [Test]
        public void WritingToAMissingFolderSurfacesAnIoException()
        {
            RgbaImage source = TestImages.Gradient(8, 8);
            string path = Path.Combine(dir, "no-such-folder", "shot.png");

            Assert.Catch<IOException>(() => PngFile.Write(path, source.Pixels, source.Width, source.Height));
        }

        [Test]
        public void APixelCountThatDoesNotMatchTheSizeIsRefused()
        {
            RgbaImage source = TestImages.Gradient(8, 8);
            string path = Path.Combine(dir, "short.png");

            Assert.Throws<ArgumentException>(() => PngFile.Write(path, source.Pixels, 8, 9));
            Assert.Throws<ArgumentOutOfRangeException>(() => PngFile.Write(path, source.Pixels, 0, 8));
            Assert.That(File.Exists(path), Is.False, "nothing is written for a refused picture");
        }
    }
}
