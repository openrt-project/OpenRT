using System;
using System.IO;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ArtImageLoaderTests
    {
        private static readonly RgbaPixel Orange = new(200, 80, 40, 255);

        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-art-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private string Write(string name, int width, int height, bool jpeg)
        {
            string path = Path.Combine(dir, name);
            var image = new RgbaImage(width, height, Orange);
            File.WriteAllBytes(path, jpeg ? TestImages.Jpeg(image) : TestImages.Png(image));
            return path;
        }

        [Test]
        public void AJpegIsDecodedSmallerThanItsFileButNotBelowTheRequestedSize()
        {
            string path = Write("big.jpg", 1600, 1200, jpeg: true);

            var image = ArtImageLoader.Load(path, 120, 90);

            Assert.That(image, Is.Not.Null);
            Assert.That(image!.Width, Is.GreaterThanOrEqualTo(120));
            Assert.That(image.Height, Is.GreaterThanOrEqualTo(90));
            Assert.That(image.Width, Is.LessThan(1600), "the decoder scaled it down instead of decoding every pixel");
        }

        [Test]
        public void AnImageOfAnotherShapeThanTheBoxStillCoversTheBox()
        {
            // A tall picture asked for as a wide box must come back at least as wide as the box, or the crop that follows
            // would have to enlarge it.
            string path = Write("tall.jpg", 1200, 1600, jpeg: true);

            var image = ArtImageLoader.Load(path, 120, 90);

            Assert.That(image, Is.Not.Null);
            Assert.That(image!.Width, Is.GreaterThanOrEqualTo(120));
            Assert.That(image.Height, Is.GreaterThanOrEqualTo(90));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnImageSmallerThanTheBoxKeepsItsOwnSize(bool jpeg)
        {
            string path = Write(jpeg ? "small.jpg" : "small.png", 80, 60, jpeg);

            var image = ArtImageLoader.Load(path, 2560, 1440);

            Assert.That(image, Is.Not.Null);
            Assert.That(image!.Width, Is.EqualTo(80));
            Assert.That(image.Height, Is.EqualTo(60));
        }

        [Test]
        public void AFormatThatCannotScaleIsDecodedWhole()
        {
            string path = Write("big.png", 400, 300, jpeg: false);

            var image = ArtImageLoader.Load(path, 40, 30);

            Assert.That(image, Is.Not.Null);
            Assert.That(image!.Width, Is.GreaterThanOrEqualTo(40));
            Assert.That(image.Height, Is.GreaterThanOrEqualTo(30));
        }

        [Test]
        public void AMissingFileIsNull()
        {
            Assert.That(ArtImageLoader.Load(Path.Combine(dir, "none.jpg"), 10, 10), Is.Null);
        }

        [Test]
        public void ANonImageFileIsNull()
        {
            string path = Path.Combine(dir, "notes.jpg");
            File.WriteAllText(path, "not an image");

            Assert.That(ArtImageLoader.Load(path, 10, 10), Is.Null);
        }

        // A chart names its background file freely, so the name says nothing about the content.
        [TestCase("background.tif")]
        [TestCase("background.jpg")]
        public void ATiffIsNotDecodedWhateverItsName(string name)
        {
            string path = Path.Combine(dir, name);
            File.WriteAllBytes(path, TestImages.TiffHeader());

            Assert.That(ArtImageLoader.Load(path, 10, 10), Is.Null);
        }

        [TestCase("background.webp", 40, 30)]
        [TestCase("background.gif", TestImages.GifSide, TestImages.GifSide)]
        [TestCase("background.bmp", 40, 30)]
        public void OtherBrowserFormatsStillLoad(string name, int width, int height)
        {
            string path = Path.Combine(dir, name);
            var source = new RgbaImage(width, height, Orange);
            byte[] bytes = Path.GetExtension(name) switch
            {
                ".webp" => TestImages.WebpLossless(source),
                ".gif" => TestImages.TwoFrameGif(),
                _ => TestImages.Bmp(source)
            };
            File.WriteAllBytes(path, bytes);

            var loaded = ArtImageLoader.Load(path, 80, 60);

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Width, Is.EqualTo(width));
            Assert.That(loaded.Height, Is.EqualTo(height));
        }

        // Windows refuses a reader that does not share writing while another program holds the file open to write it.
        [Test]
        public void APictureAnotherProgramHoldsOpenIsStillRead()
        {
            string path = Write("held.png", 40, 30, jpeg: false);
            using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);

            Assert.That(ArtImageLoader.Load(path, 10, 10), Is.Not.Null);
        }

        [Test]
        public void TheDecoderKnowsBrowserFormatsOnly()
        {
            // The detector and the decoder's own sniffing can only name an ImageFileFormat, so that enum bounds what Load reads.
            Assert.That(Enum.GetValues<ImageFileFormat>(), Is.EquivalentTo(ImageDecoding.AllowedFormats));
            Assert.That(
                ImageDecoding.AllowedFormats,
                Is.EquivalentTo(new[] { ImageFileFormat.Png, ImageFileFormat.Jpeg, ImageFileFormat.Webp, ImageFileFormat.Gif, ImageFileFormat.Bmp }));
        }
    }
}
