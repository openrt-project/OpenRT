using System.Reflection;
using System.Reflection.Emit;
using OpenRT.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenRT.Tests
{
    /// <summary>
    /// The game stays on an ImageSharp version with known faults (Directory.Build.props). They are in reading and writing TIFF, in
    /// color profiles, and in the filter that evens out brightness. The game reads only JPEG with it, skips color profiles, and
    /// saves no picture with it.
    /// </summary>
    [TestFixture]
    public class ImageSharpReachTests
    {
        private static DecoderOptions Options => ImageDecoding.ManagedJpegDecoderOptions;

        [Test]
        public void OnlyTheJpegReaderIsLoaded()
        {
            Assert.That(Options.Configuration.ImageFormats, Is.EqualTo(new IImageFormat[] { JpegFormat.Instance }));

            foreach (byte[] tiff in new[] { TestImages.TiffHeader(), TestImages.BigEndianTiffHeader() })
                Assert.That(() => Image.Load<Rgba32>(Options, tiff), Throws.TypeOf<UnknownImageFormatException>());
            Assert.That(() => Image.Load<Rgba32>(Options, TestImages.Png(Picture())), Throws.TypeOf<UnknownImageFormatException>());
        }

        [Test]
        public void AColorProfileInAPictureIsSkipped()
        {
            byte[] jpeg = WithColorProfile(TestImages.Jpeg(Picture()));

            using Image<Rgba32> skipped = Image.Load<Rgba32>(Options, jpeg);
            using Image<Rgba32> read = Image.Load<Rgba32>(jpeg);

            Assert.That(read.Metadata.IccProfile, Is.Not.Null, "the picture has a profile that an ordinary load finds");
            Assert.That(skipped.Metadata.IccProfile, Is.Null);
        }

        [Test]
        public void TheGameCallsNothingElseThatReadsOrWritesAFile()
        {
            var calls = CallsIntoImageSharp(typeof(ImageDecoding).Module).ToList();

            Assert.That(calls.Select(Name), Has.Some.EqualTo("Image.Load").And.Some.EqualTo("Image.Identify"), "the scan sees the calls");
            Assert.That(calls.Where(IsOutOfBounds).Select(Name), Is.Empty,
                "Read pictures with ImageDecoding. If the game needs one of these, check the advisories in Directory.Build.props first.");
        }

        [Test]
        public void TheGameMakesReadingOptionsInOnePlace()
        {
            // New options read every picture format, and a call does not show which options it was given.
            Assert.That(MakersOfOptions(typeof(ImageDecoding).Module), Is.EqualTo(new[] { "ImageDecoding..cctor" }));
        }

        [Test]
        public void TheScanFindsNewOptions()
        {
            _ = new DecoderOptions();

            Assert.That(MakersOfOptions(typeof(ImageSharpReachTests).Module), Does.Contain($"{nameof(ImageSharpReachTests)}.{nameof(TheScanFindsNewOptions)}"));
        }

        [Test]
        public void TheScanFindsACallThatIsOutOfBounds()
        {
            // AColorProfileInAPictureIsSkipped loads a picture without the game's options.
            Assert.That(CallsIntoImageSharp(typeof(ImageSharpReachTests).Module).Where(IsOutOfBounds).Select(Name), Has.Some.EqualTo("Image.Load"));
        }

        private static bool IsOutOfBounds(MethodBase call)
        {
            Type type = call.DeclaringType!;
            // A reader or writer that is called directly does not need the game's options.
            if (type.Namespace?.StartsWith("SixLabors.ImageSharp.Formats", StringComparison.Ordinal) == true)
                return type != typeof(DecoderOptions) && type != typeof(JpegConfigurationModule);
            if (call.Name.StartsWith("Save", StringComparison.Ordinal) || type.Name.Contains("HistogramEqualization", StringComparison.Ordinal))
                return true;
            bool reads = call.Name.StartsWith("Load", StringComparison.Ordinal) || call.Name.StartsWith("Identify", StringComparison.Ordinal)
                || call.Name.StartsWith("DetectFormat", StringComparison.Ordinal);
            return reads && type == typeof(Image) && call.GetParameters().FirstOrDefault()?.ParameterType != typeof(DecoderOptions);
        }

        private static string Name(MethodBase call) => $"{call.DeclaringType!.Name}.{call.Name}";

        /// <summary>The methods of the module that make picture reading options, one entry for each place.</summary>
        private static List<string> MakersOfOptions(Module module)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            int constructor = ReferencesToImageSharp(module).Single(r => r.Method.IsConstructor && r.Method.DeclaringType == typeof(DecoderOptions)).Token;
            byte[] making = [(byte)OpCodes.Newobj.Value, .. BitConverter.GetBytes(constructor)];
            var found = new List<string>();
            foreach (Type type in module.GetTypes())
            {
                foreach (MethodBase method in type.GetMethods(all).Concat<MethodBase>(type.GetConstructors(all)))
                {
                    byte[] code = method.GetMethodBody()?.GetILAsByteArray() ?? [];
                    found.AddRange(Enumerable.Repeat($"{type.Name}.{method.Name}", code.AsSpan().Count(making)));
                }
            }
            return found;
        }

        private static IEnumerable<MethodBase> CallsIntoImageSharp(Module module) => ReferencesToImageSharp(module).Select(r => r.Method);

        /// <summary>Every method of ImageSharp that the compiled module names, whoever calls it.</summary>
        private static IEnumerable<(int Token, MethodBase Method)> ReferencesToImageSharp(Module module)
        {
            const int memberReferences = 0x0A000000;
            for (int row = 1; ; row++)
            {
                MemberInfo? member;
                try
                {
                    member = module.ResolveMember(memberReferences | row);
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Past the last row.
                    yield break;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is BadImageFormatException)
                {
                    // A member of a generic type cannot be resolved without its context.
                    continue;
                }
                if (member is MethodBase method && method.DeclaringType?.Assembly == typeof(Image).Assembly)
                    yield return (memberReferences | row, method);
            }
        }

        private static RgbaImage Picture() => new(Enumerable.Repeat(new RgbaPixel(200, 80, 20, 255), 16 * 16).ToArray(), 16, 16);

        /// <summary>
        /// Puts an ICC profile, a header without tags, behind the first marker of a JPEG file. ImageSharp drops a profile whose
        /// header has no valid size or color spaces, so those are filled in.
        /// </summary>
        private static byte[] WithColorProfile(byte[] jpeg)
        {
            byte[] profile = new byte[132];
            profile[3] = 132;
            profile[8] = 4;
            "mntrRGB XYZ "u8.CopyTo(profile.AsSpan(12));
            "acsp"u8.CopyTo(profile.AsSpan(36));
            byte[] segment = [0xFF, 0xE2, 0x00, (byte)(2 + 14 + profile.Length), .. "ICC_PROFILE\0"u8, 1, 1, .. profile];
            return [.. jpeg.AsSpan(0, 2), .. segment, .. jpeg.AsSpan(2)];
        }
    }
}
