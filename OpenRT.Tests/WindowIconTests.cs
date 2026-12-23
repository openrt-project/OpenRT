using System.Buffers.Binary;
using System.Runtime.InteropServices;
using OpenRT.Graphics;
using OpenRT.Snapshots;

namespace OpenRT.Tests
{
    [TestFixture]
    public class WindowIconTests
    {
        private static readonly int[] ThemeSizes = { 16, 22, 24, 32, 48, 64, 128, 256 };
        private static readonly int[] ProgramSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        private static string Source(params string[] parts)
        {
            string? root = SourceCheckout.FindRoot(AppContext.BaseDirectory);
            Assert.That(root, Is.Not.Null, "the tests read the icons from the source checkout");
            return Path.Combine(parts.Prepend("OpenRT").Prepend(root!).ToArray());
        }

        private static void AssertIcon(RgbaImage image, int size)
        {
            Assert.That((image.Width, image.Height), Is.EqualTo((size, size)));
            int last = size - 1;
            Assert.That(new[] { image.Pixels[0].A, image.Pixels[last].A, image.Pixels[last * size].A, image.Pixels[^1].A },
                Is.All.EqualTo((byte)0), "the corners are transparent");
            Assert.That(image.Pixels.Count(p => p.A == byte.MaxValue), Is.GreaterThan(image.Pixels.Length / 4), "the logo is drawn");
        }

        private static RgbaImage Decode(ReadOnlySpan<byte> data)
        {
            Assert.That(ImageDecoding.Decode(data, out RgbaImage? image), Is.EqualTo(ImageReadStatus.Ok));
            return image!;
        }

        [TestCaseSource(nameof(ThemeSizes))]
        public void ThemeIconsHaveTheirSizeAndATransparentBackground(int size)
        {
            string path = Source("Resources", "Icons", "hicolor", $"{size}x{size}", "apps", "openrt.png");

            AssertIcon(Decode(File.ReadAllBytes(path)), size);
        }

        [Test]
        public void TheProgramIconHoldsEverySizeWithATransparentBackground()
        {
            byte[] ico = File.ReadAllBytes(Source("Resources", "Icons", "openrt.ico"));
            var sizes = new List<int>();
            for (int i = 0; i < BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4)); i++)
            {
                // Each 16-byte directory entry names a side (0 for 256), then the length and place of its PNG.
                var entry = ico.AsSpan(6 + 16 * i, 16);
                int size = entry[0] == 0 ? 256 : entry[0];
                int length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
                int offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
                AssertIcon(Decode(ico.AsSpan(offset, length)), size);
                sizes.Add(size);
            }

            Assert.That(sizes, Is.EquivalentTo(ProgramSizes));
        }

        [Test]
        public void TheGameShipsTheWindowPicture()
        {
            var warnings = new List<string>();
            RgbaImage? given = null;

            Assert.That(WindowIcon.TrySet(WindowIcon.DefaultPath, image => given = image, warnings.Add), Is.True);

            AssertIcon(given!, 256);
            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void TheMenuEntryIsNamedAfterTheWindow()
        {
            string path = Source("Packaging", "linux", $"{WindowIcon.AppId}.desktop");

            Assert.That(File.ReadAllLines(path), Does.Contain($"Icon={WindowIcon.AppId}").And.Contain($"StartupWMClass={WindowIcon.AppId}"));
        }

        [TestCase(null, "ERR_WINDOW_ICON_NOT_SET", TestName = "AMissingPictureIsLoggedAndSkipped")]
        [TestCase("not a picture", "ERR_WINDOW_ICON_UNREADABLE", TestName = "ADamagedPictureIsLoggedAndSkipped")]
        public void APictureThatCannotBeReadDoesNotStopTheStart(string? content, string code)
        {
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"window-icon-{Guid.NewGuid():N}.png");
            if (content != null) File.WriteAllText(path, content);
            var warnings = new List<string>();
            try
            {
                bool set = true;
                Assert.That(() => set = WindowIcon.TrySet(path, _ => Assert.Fail("nothing to hand over"), warnings.Add), Throws.Nothing);

                Assert.That(set, Is.False);
                Assert.That(warnings, Has.Count.EqualTo(1));
                Assert.That(warnings[0], Does.Contain(code));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void AnSdlThatRefusesThePictureDoesNotStopTheStart()
        {
            var warnings = new List<string>();

            bool set = WindowIcon.TrySet(WindowIcon.DefaultPath, _ => throw new InvalidOperationException("no such function"), warnings.Add);

            Assert.That(set, Is.False);
            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("ERR_WINDOW_ICON_NOT_SET"));
        }

        [TestCase("/games/OpenRT/OpenRT.exe", true, true)]
        [TestCase("/games/OpenRT/openrt.exe", true, true)]
        [TestCase("/dotnet/dotnet.exe", true, false)]
        [TestCase("/games/OpenRT/OpenRT", false, false)]
        [TestCase(null, true, false)]
        public void OnlyTheGamesOwnProgramOnWindowsCarriesItsIcon(string? process, bool windows, bool expected)
        {
            Assert.That(WindowIcon.ProgramFileHasIcon(process, windows), Is.EqualTo(expected));
        }

        private static readonly string[] ClassVariables = { "SDL_VIDEO_WAYLAND_WMCLASS", "SDL_VIDEO_X11_WMCLASS" };

        // Reads the C environment, which is what SDL reads.
        [DllImport("libc", EntryPoint = "getenv")]
        private static extern IntPtr NativeVariable(string name);

        [DllImport("libc", EntryPoint = "setenv")]
        private static extern int SetNativeVariable(string name, string value, int overwrite);

        [DllImport("libc", EntryPoint = "unsetenv")]
        private static extern int RemoveNativeVariable(string name);

        private static string? Native(string name) => Marshal.PtrToStringUTF8(NativeVariable(name));

        // Each test starts without the variables and leaves the process with the ones it had.
        private static void WithoutClassVariables(Action test)
        {
            if (!OperatingSystem.IsLinux()) Assert.Ignore("The window's app id is set on Linux only.");
            var before = ClassVariables.Select(name => (name, value: Native(name))).ToArray();
            try
            {
                foreach (var name in ClassVariables) RemoveNativeVariable(name);
                test();
            }
            finally
            {
                foreach (var (name, value) in before)
                {
                    if (value == null) RemoveNativeVariable(name);
                    else SetNativeVariable(name, value, 1);
                }
            }
        }

        [Test]
        public void TheAppIdIsSetBeforeTheWindowIsMadeAndThePictureBeforeItIsShown()
        {
            WithoutClassVariables(() =>
            {
                var steps = new List<string>();

                WindowIcon.Open(
                    () => steps.Add($"create {string.Join(' ', ClassVariables.Select(Native))}"),
                    () => steps.Add("picture"),
                    () => steps.Add("show"));

                Assert.That(steps, Is.EqualTo(new[] { "create openrt openrt", "picture", "show" }));
            });
        }

        [Test]
        public void AnAppIdThePlayerSetStays()
        {
            WithoutClassVariables(() =>
            {
                SetNativeVariable(ClassVariables[0], "chosen", 1);

                WindowIcon.Open(() => { }, () => { }, () => { });

                Assert.That(ClassVariables.Select(Native), Is.EqualTo(new[] { "chosen", "openrt" }));
            });
        }
    }
}
