using System.Globalization;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// What a frame paints. A layer over the whole window, or under the face of a card, that something opaque covers again
    /// costs every pixel twice and shows nothing, so the frames are held to the layers that can be seen: in the game's own
    /// frames by the area their quads cover within their clips, and in pictures by the layers left out changing no pixel.
    /// </summary>
    [TestFixture]
    public class PaintedAreaTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string root = "";
        private AudioManager audio = null!;
        private RetryTests.Rig? rig;
        // The runs of the frame drawn last, as the renderer told of them.
        private static readonly List<(uint First, uint Count, RectangleF Clip, float Scale, Vector2 Shift)> Runs = new();

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate(fullPicture: true);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            root = Path.Combine(Path.GetTempPath(), "openrt-painted-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            audio = new AudioManager(AudioManager.NoSoundDevice);
            Runs.Clear();
            canvas.Renderer.RunDrawn = (first, count, clip, scale, shift) => Runs.Add((first, count, clip, scale, shift));
        }

        [TearDown]
        public void TearDown()
        {
            if (canvas != null) canvas.Renderer.RunDrawn = null;
            rig?.Dispose();
            rig = null;
            audio?.Dispose();
            HangGuard.Until(() =>
            {
                try
                {
                    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            }, "the game to let go of its files");
        }

        // ---------------------------------------------------------------- what a frame painted

        // The area of the last frame's quads within their clips, in windows' worth, and how often one of them covers the whole
        // window. A quad that is not upright counts as the rectangle around it.
        private static (double Screens, int WholeWindow) Painted()
        {
            float width = canvas!.Target.Width, height = canvas.Target.Height;
            var vertices = canvas.Renderer.FrameVertices;
            double total = 0;
            int whole = 0;
            foreach (var run in Runs)
            {
                for (uint quad = run.First; quad < run.First + run.Count; quad++)
                {
                    int at = (int)quad * 4;
                    Vector2 low = vertices[at].Position, high = low;
                    for (int k = 1; k < 4; k++)
                    {
                        low = Vector2.Min(low, vertices[at + k].Position);
                        high = Vector2.Max(high, vertices[at + k].Position);
                    }
                    low = (low + run.Shift) * run.Scale;
                    high = (high + run.Shift) * run.Scale;
                    double across = Math.Max(0f, Math.Min(high.X, run.Clip.Right) - Math.Max(low.X, run.Clip.X));
                    double down = Math.Max(0f, Math.Min(high.Y, run.Clip.Bottom) - Math.Max(low.Y, run.Clip.Y));
                    double area = across * down / ((double)width * height);
                    total += area;
                    if (area > 0.99) whole++;
                }
            }
            return (total, whole);
        }

        // ---------------------------------------------------------------- the game's frames

        // A song's picture, written to a file of its own.
        private string Art()
        {
            const int width = 640, height = 360;
            var pixels = new RgbaPixel[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new RgbaPixel((byte)(x * 255 / width), (byte)(y * 255 / height), 180, 255);
            }
            string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".png");
            PngFile.Write(path, pixels, width, height);
            return path;
        }

        private BeatmapSet FourKeys(string name, string picture)
        {
            string songs = Path.Combine(root, name + Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(songs, name);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "song.wav"),
                KeySoundTestKit.Wave(Enumerable.Range(0, KeySoundTestKit.Rate * 4).Select(i => (short)(i % 200 - 100)).ToArray()));
            File.Copy(picture, Path.Combine(folder, "bg.png"));
            var chart = new StringBuilder("osu file format v14\n\n[General]\nAudioFilename: song.wav\nMode: 3\n\n"
                + $"[Metadata]\nTitle:{name}\nArtist:Test\nCreator:Test\nVersion:4K\n\n"
                + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[Events]\n0,0,\"bg.png\",0,0\n\n"
                + "[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n");
            for (int i = 0; i < 16; i++) chart.Append($"{64 + i % 4 * 128},192,{1000 + i * 100},1,0,0:0:0:0:\n");
            File.WriteAllText(Path.Combine(folder, "a.osu"), chart.ToString());
            var set = new ExternalFolderChartSource(songs).ScanSets().Single();
            foreach (var difficulty in set.Difficulties)
                Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            return set;
        }

        private RetryTests.Rig NewRig()
        {
            rig = new RetryTests.Rig(Path.Combine(root, "data"), audio, canvas!);
            // Pictures and text are made inside the frame, so that the first frame is the whole one.
            rig.Get<SongSelectScreen>("songSelectScreen").SynchronousArt = true;
            return rig;
        }

        private (double Screens, int WholeWindow) Frame()
        {
            Runs.Clear();
            rig!.Call("DrawFrame", canvas!.Target.Framebuffer);
            var painted = Painted();
            TestContext.Out.WriteLine($"painted {painted.Screens:0.00} screens, {painted.WholeWindow} over the whole window");
            return painted;
        }

        private List<BeatmapSet> Library(int songs, string picture)
        {
            var sets = Enumerable.Range(0, songs).Select(i => FourKeys("song" + i, picture)).ToList();
            rig!.Call("ApplyLibrary", sets, true);
            return sets;
        }

        private void Show(BeatmapSet set)
        {
            rig!.Set("currentBeatmapSet", set);
            rig.Set("currentDifficulty", set.Difficulties[0]);
            rig.Set("wallpaperPath", set.Difficulties[0].BackgroundFilePath);
            HangGuard.Until(() =>
            {
                var input = (SongSelectInput)rig.Call("SongSelectInputNow")!;
                return input.ScoreState != ScoreListState.Loading && !input.ScoresStale;
            }, "Song Select scores to settle");
        }

        [Test]
        public void TheEmptySongSelectPaintsNoLayerOverTheWholeWindow()
        {
            NewRig();

            var (screens, whole) = Frame();

            Assert.That(whole, Is.Zero, "its background colour is what the window is cleared to");
            Assert.That(screens, Is.LessThan(EmptySongSelectScreens));
        }

        [Test]
        public void TheFilledSongSelectPaintsTheSongsPictureAndItsDimOnly()
        {
            NewRig();
            Show(Library(12, Art())[0]);

            var (screens, whole) = Frame();

            Assert.That(whole, Is.EqualTo(2), "the picture and the layer that dims it, over a cleared window");
            Assert.That(screens, Is.LessThan(FilledSongSelectScreens));
        }

        [Test]
        public void TheSongSelectDimIsThePercentItSaysAndTheSkinsOwnUntilSet()
        {
            NewRig();
            Show(Library(2, Art())[0]);
            HangGuard.Until(() =>
            {
                var input = (SongSelectInput)rig!.Call("SongSelectInputNow")!;
                return input.ScoreState != ScoreListState.Loading && !input.ScoresStale;
            }, "initial song select scores to settle");

            RgbaPixel[] Drawn(double? percent)
            {
                rig!.Skins.SongSelectDim.Value = percent;
                Frame();
                return canvas!.Target.ReadPixels();
            }

            static long Light(RgbaPixel[] pixels) => pixels.Sum(pixel => (long)(pixel.R + pixel.G + pixel.B));

            var unset = Drawn(null);
            // The shipped skin dims a picture by 55 percent.
            var said = Drawn(55);
            var bright = Drawn(0);
            var dark = Drawn(100);

            Assert.That(Difference(unset, said), Is.EqualTo((0, 0)));
            Assert.That(Light(unset), Is.LessThan(Light(bright)));
            Assert.That(Light(dark), Is.LessThan(Light(unset)));
        }

        [Test]
        public void TheSettingsPagePaintsTheSongsPictureAndNothingUnderIt()
        {
            NewRig();
            Show(Library(2, Art())[0]);
            rig!.Set("settingsOpen", true);

            var (screens, whole) = Frame();

            Assert.That(whole, Is.EqualTo(2));
            Assert.That(screens, Is.LessThan(SettingsScreens));
        }

        [Test]
        public void APlayPaintsTheWallpaperAndNothingUnderIt()
        {
            NewRig();
            rig!.Start(FourKeys("play", Art()));
            rig.Tick();

            var (screens, whole) = Frame();

            Assert.That(whole, Is.EqualTo(1), "the wallpaper, over a window cleared to the background colour");
            Assert.That(screens, Is.LessThan(PlayScreens));
        }

        // The screens' worth each frame may paint: less than one layer over the whole window above what it paints.
        private const double EmptySongSelectScreens = 1.8;
        private const double FilledSongSelectScreens = 4.6;
        private const double SettingsScreens = 3.4;
        private const double PlayScreens = 2.4;

        // ---------------------------------------------------------------- the pictures stay what they were

        private static RgbaPixel[] Picture(Action<VeldridRenderer> draw)
        {
            Runs.Clear();
            var renderer = canvas!.Renderer;
            renderer.Begin(canvas.Target.Framebuffer, new RgbaFloat(0f, 0f, 0f, 1f));
            draw(renderer);
            renderer.End(present: false);
            canvas.Device.WaitForIdle();
            return canvas.Target.ReadPixels();
        }

        private static (int Pixels, int Largest) Difference(RgbaPixel[] a, RgbaPixel[] b)
        {
            int count = 0, largest = 0;
            for (int i = 0; i < a.Length; i++)
            {
                int most = Math.Max(Math.Abs(a[i].R - b[i].R), Math.Max(Math.Abs(a[i].G - b[i].G), Math.Abs(a[i].B - b[i].B)));
                if (most > 0) count++;
                largest = Math.Max(largest, most);
            }
            return (count, largest);
        }

        private static UiSkin Skin(SurfaceStyle style, bool accentFill)
        {
            var skin = UiSkin.CreateDefault();
            skin.Shape.Style = style;
            skin.Shape.Radius = 14f;
            skin.AccentFill = accentFill;
            return skin;
        }

        // Cards of every kind at places and sizes that do not lie on whole pixels, on a canvas of its own size.
        private static void Cards(VeldridRenderer renderer, UiSkin skin, float canvasWidth, float canvasHeight)
        {
            renderer.SetVirtualViewport(canvasWidth, canvasHeight);
            var p = new UiPainter(renderer, skin);
            p.FillScreen(skin.Colours.Background);
            p.Panel(new RectangleF(40.3f, 40.7f, 400.5f, 180.25f));
            p.Panel(new RectangleF(470.6f, 40.2f, 300f, 90f), raised: true);
            p.Panel(new RectangleF(800.1f, 40.9f, 260.4f, 120f), highlighted: true);
            p.Button(new RectangleF(40.5f, 260.5f, 240f, 56f), "Play", primary: true);
            p.Outline(new RectangleF(320.25f, 260.75f, 300f, 140f), 16f, 2.5f, skin.Colours.Accent);
            p.Outline(new RectangleF(640.9f, 260.1f, 120f, 120f), 60f, 6f, skin.Colours.Text.MultiplyAlpha(0.5f));
            // A card that a list's edge cuts through.
            renderer.PushScissor(new RectangleF(800.4f, 260.3f, 300f, 130.6f));
            p.Panel(new RectangleF(780.2f, 300.8f, 360f, 160f), raised: true);
            renderer.PopScissor();
            renderer.ResetViewport();
        }

        [Test]
        public void ACardWithoutItsHiddenLayersLooksAsTheWholeOne(
            [Values(SurfaceStyle.Solid, SurfaceStyle.Keycap, SurfaceStyle.Hairline)] SurfaceStyle style,
            [Values(false, true)] bool accentFill,
            // The window itself, a small window on a larger canvas, large windows on smaller ones (one at a scale of 1.25),
            // and a canvas of another shape than the window, which stands between margins.
            [Values("1920x1080", "2560x1440", "1280x720", "1536x864", "1440x1080")] string canvasSize)
        {
            var skin = Skin(style, accentFill);
            float[] size = canvasSize.Split('x').Select(part => float.Parse(part, CultureInfo.InvariantCulture)).ToArray();

            var parts = Picture(r => Cards(r, skin, size[0], size[1]));
            double painted = Painted().Screens;
            // Under a transform nothing is left out, and one that moves nothing changes no pixel.
            var whole = Picture(r =>
            {
                r.PushTransform(Matrix3x2.Identity);
                Cards(r, skin, size[0], size[1]);
                r.PopTransform();
            });
            double everything = Painted().Screens;

            Assert.That(Difference(parts, whole), Is.EqualTo((0, 0)), "differing pixels and the largest difference");
            Assert.That(painted, Is.LessThan(everything / 2));
        }

        [Test]
        public void AFadedCardKeepsEveryLayer()
        {
            var skin = Skin(SurfaceStyle.Keycap, accentFill: true);
            var card = new RectangleF(100f, 100f, 600f, 400f);
            double Area(float opacity)
            {
                Picture(r =>
                {
                    r.Opacity = opacity;
                    new UiPainter(r, skin).Panel(card);
                    r.Opacity = 1f;
                });
                return Painted().Screens;
            }

            double faded = Area(0.5f);
            double opaque = Area(1f);

            double cardArea = card.Width * card.Height / (double)(canvas!.Target.Width * canvas.Target.Height);
            Assert.That(faded, Is.GreaterThan(cardArea * 8), "shadow, lip, edge and face, each in full");
            Assert.That(opaque, Is.LessThan(cardArea * 3));
        }

        [Test]
        public void ACardWithASeeThroughFaceKeepsEveryLayer()
        {
            var skin = Skin(SurfaceStyle.Keycap, accentFill: false);
            skin.Colours.Surface = skin.Colours.Surface.MultiplyAlpha(0.5f);
            var card = new RectangleF(100f, 100f, 600f, 400f);

            var parts = Picture(r => new UiPainter(r, skin).Panel(card));
            double painted = Painted().Screens;
            var whole = Picture(r =>
            {
                r.PushTransform(Matrix3x2.Identity);
                new UiPainter(r, skin).Panel(card);
                r.PopTransform();
            });

            double cardArea = card.Width * card.Height / (double)(canvas!.Target.Width * canvas.Target.Height);
            Assert.That(painted, Is.GreaterThan(cardArea * 8), "shadow, lip, edge and face, each in full: all of them show");
            Assert.That(Difference(parts, whole), Is.EqualTo((0, 0)));
        }

        [Test]
        public void AnOpaqueFillEmptiesWhatItHidesAndAFadingOneDoesNot()
        {
            void Under(VeldridRenderer r) => r.DrawQuad(Quad.FromRectangle(0f, 0f, 1920f, 1080f), Colour4.White);

            var covered = Picture(r =>
            {
                Under(r);
                r.FillWindow(Colour4.FromHex("#203040"));
            });
            Assert.That(Painted().Screens, Is.Zero);
            Assert.That(covered, Has.All.EqualTo(new RgbaPixel(0x20, 0x30, 0x40, 0xff)));

            var shaded = Picture(r =>
            {
                Under(r);
                r.FillWindow(Colour4.Black.MultiplyAlpha(0.5f));
            });
            Assert.That(Painted().WholeWindow, Is.EqualTo(2));
            Assert.That(shaded[0].R, Is.InRange(127, 128));
        }

        [Test]
        public void AnOpaqueFillThatNothingFollowsStillColoursTheWindow()
        {
            var pixels = Picture(r =>
            {
                r.DrawQuad(Quad.FromRectangle(0f, 0f, 1920f, 1080f), Colour4.White);
                // Another canvas sends the quad to the device first, so the fill comes after a run that is drawn.
                r.SetVirtualViewport(1920f, 1080f);
                r.FillWindow(Colour4.FromHex("#203040"));
                r.ResetViewport();
            });

            Assert.That(pixels, Has.All.EqualTo(new RgbaPixel(0x20, 0x30, 0x40, 0xff)));
        }
    }
}
