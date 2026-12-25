using System;
using System.IO;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// What a drawn frame of the lanes shows after the frames before it, compared pixel by pixel. Needs a graphics device,
    /// so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class VsrgPlayfieldFrameTests
    {
        private const uint Width = 640;
        private const uint Height = 360;
        private const double ChartTimeMs = 0.0;

        private string folder = "";
        private GraphicsDevice? device;
        private OffscreenTarget? target;
        private VeldridRenderer? renderer;
        private SkinManager skins = null!;

        [OneTimeSetUp]
        public void CreateDevice()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice()) Assert.Ignore("No graphics device can be created here.");

            device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
            {
                PreferStandardClipSpaceYDirection = true,
                PreferDepthRangeZeroToOne = true
            });
            target = new OffscreenTarget(device, Width, Height);
            renderer = new VeldridRenderer(device, (int)Width, (int)Height, target.Framebuffer.OutputDescription);
        }

        [OneTimeTearDown]
        public void DisposeDevice()
        {
            renderer?.Dispose();
            target?.Dispose();
            device?.Dispose();
        }

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-lane-frame-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            skins = new SkinManager(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        // Two holds and two taps that are all on screen at ChartTimeMs.
        private static BeatmapDifficulty Chart()
        {
            var chart = new BeatmapDifficulty { Name = "Frame", KeyCount = 4 };
            for (byte column = 0; column < 4; column++)
            {
                var note = new HitNote
                {
                    Column = column,
                    TypeString = column < 2 ? "hold" : "tap",
                    StartTime = TimeSpan.FromMilliseconds(100 + 20 * column)
                };
                if (column < 2)
                    note.EndTime = TimeSpan.FromMilliseconds(260);
                chart.Notes.Add(note);
            }
            return chart;
        }

        private VsrgPlayfieldDrawable Playfield()
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
            playfield.LoadDifficulty(Chart());
            return playfield;
        }

        private RgbaPixel[] Picture(VsrgPlayfieldDrawable playfield, double chartTimeMs = ChartTimeMs)
        {
            renderer!.Begin(target!.Framebuffer);
            playfield.Draw(renderer, chartTimeMs);
            renderer.End(present: false);
            device!.WaitForIdle();
            return target.ReadPixels();
        }

        [Test]
        public void ANoteHiddenInOneFrameIsShownAgainInTheNext()
        {
            var expectedPlayfield = Playfield();
            expectedPlayfield.SetVisualNoteHidden(3);
            var expected = Picture(expectedPlayfield);

            var playfield = Playfield();
            playfield.SetVisualNoteHidden(2);
            Assert.That(Picture(playfield), Is.Not.EqualTo(expected), "hiding another note gives another picture");

            playfield.SetVisualNoteHidden(2, hidden: false);
            playfield.SetVisualNoteHidden(3);
            Assert.That(Picture(playfield), Is.EqualTo(expected));
        }

        [Test]
        public void AHoldStateForcedInOneFrameIsGoneFromTheNext()
        {
            var expectedPlayfield = Playfield();
            expectedPlayfield.SetVisualHoldState(1, VsrgHoldVisualState.Dropped);
            var expected = Picture(expectedPlayfield);

            var playfield = Playfield();
            playfield.SetVisualHoldState(0, VsrgHoldVisualState.Dropped);
            Assert.That(Picture(playfield), Is.Not.EqualTo(expected), "forcing another hold gives another picture");

            playfield.LoadDifficulty(Chart());
            playfield.SetVisualHoldState(1, VsrgHoldVisualState.Dropped);
            Assert.That(Picture(playfield), Is.EqualTo(expected));
        }

        private VsrgPlayfieldDrawable ShapedPlayfield(string shape, bool upscroll, params double[] tapTimesMs)
        {
            var skin = skins.CurrentVsrgSkin.Value.Vsrg!;
            skin.NoteShape = shape;
            var chart = new BeatmapDifficulty { Name = "Shape", KeyCount = 4 };
            foreach (double time in tapTimesMs)
                chart.Notes.Add(new HitNote { Column = 1, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(time) });
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false, Upscroll = upscroll };
            playfield.LoadDifficulty(chart);
            return playfield;
        }

        // The box of the pixels in which two pictures differ.
        private static (int Left, int Top, int Right, int Bottom) Difference(RgbaPixel[] first, RgbaPixel[] second)
        {
            int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            for (int i = 0; i < first.Length; i++)
            {
                if (first[i].Equals(second[i])) continue;
                int x = i % (int)Width, y = i / (int)Width;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x + 1);
                bottom = Math.Max(bottom, y + 1);
            }
            Assert.That(right, Is.GreaterThan(left), "the pictures differ");
            return (left, top, right, bottom);
        }

        [Test]
        public void ANoteOnTimeCoversItsReceptorCentredOnTheLine(
            [Values("circle", "diamond", "arrow")] string shape,
            [Values] bool upscroll)
        {
            var empty = Picture(ShapedPlayfield(shape, upscroll));
            var playfield = ShapedPlayfield(shape, upscroll, ChartTimeMs);
            var box = Difference(empty, Picture(playfield));

            var layout = playfield.Layout;
            var column = layout.GetColumnByLogicalIndex(1);
            float size = VsrgNoteShapes.Diameter(shape, column.Width, layout.NormalColumnWidth, 28f);
            Assert.That((box.Left + box.Right) * 0.5f, Is.EqualTo(column.CenterX).Within(1.5f));
            Assert.That((box.Top + box.Bottom) * 0.5f, Is.EqualTo(layout.ReceptorY).Within(1.5f));
            Assert.That(box.Right - box.Left, Is.EqualTo(size).Within(2.5f));
        }

        [Test]
        public void OfTwoShapesThatOverlapTheOneDueFirstIsOnTop([Values("circle", "diamond", "arrow")] string shape)
        {
            const double first = 120.0;
            var empty = Picture(ShapedPlayfield(shape, upscroll: false));
            var playfield = ShapedPlayfield(shape, upscroll: false, first);
            var alone = Picture(playfield);
            var box = Difference(empty, alone);
            // Half a note later, so that the second note's lower edge crosses the middle of the first.
            double second = first + (box.Right - box.Left) * 0.5 / playfield.ScrollPixelsPerSecond * 1000.0;
            var both = Picture(ShapedPlayfield(shape, upscroll: false, first, second));
            Assert.That(both, Is.Not.EqualTo(alone), "the second note is on screen");

            // Well inside the first note, where all three shapes are solid and the second note's rim would cross it.
            int quarter = (box.Right - box.Left) / 4;
            int centreX = (box.Left + box.Right) / 2;
            int centreY = (box.Top + box.Bottom) / 2;
            for (int y = centreY - quarter / 2; y <= centreY + quarter / 2; y++)
            {
                for (int x = centreX - quarter / 2; x <= centreX + quarter / 2; x++)
                    Assert.That(both[y * (int)Width + x], Is.EqualTo(alone[y * (int)Width + x]), $"pixel {x}, {y}");
            }
        }

        [Test]
        public void TheReceptorStaysOnTopOfADroppedLongNote([Values("bar", "circle", "diamond", "arrow")] string shape)
        {
            const double now = 200.0;
            skins.CurrentVsrgSkin.Value.Vsrg!.NoteShape = shape;
            VsrgPlayfieldDrawable With(bool hold)
            {
                var chart = new BeatmapDifficulty { Name = "Dropped", KeyCount = 4 };
                if (hold)
                {
                    chart.Notes.Add(new HitNote
                    {
                        Column = 1,
                        TypeString = "hold",
                        StartTime = TimeSpan.FromMilliseconds(100),
                        EndTime = TimeSpan.FromMilliseconds(400)
                    });
                }
                var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
                playfield.LoadDifficulty(chart);
                playfield.SetColumnPressed(1, true);
                return playfield;
            }

            var bare = Picture(With(hold: false), now);
            var playfield = With(hold: true);
            playfield.SetVisualHoldState(0, VsrgHoldVisualState.Dropped);
            var dropped = Picture(playfield, now);
            Assert.That(dropped, Is.Not.EqualTo(bare), "the dropped note is on screen");

            // In the middle of the pressed receptor, which covers the body that crosses it.
            var column = playfield.Layout.GetColumnByLogicalIndex(1);
            int at = (int)playfield.Layout.ReceptorY * (int)Width + (int)column.CenterX;
            Assert.That(dropped[at].R, Is.EqualTo(bare[at].R).Within(30), "red");
            Assert.That(dropped[at].G, Is.EqualTo(bare[at].G).Within(30), "green");
            Assert.That(dropped[at].B, Is.EqualTo(bare[at].B).Within(30), "blue");
        }

        [Test]
        public void TheHudStaysBesideTheLanes()
        {
            // What a 4K playfield leaves free on each side of a 1280x720 window with 14K+2.
            const float side = 180f;
            var scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 0.0, "");
            var hud = new ScoreHUDDrawable(scores, skins)
            {
                SongTitle = "A long artist name - A song title that is longer still",
                DifficultyName = "7K+1 Another",
                IsAutoplay = true,
                SideRoom = side
            };

            renderer!.Begin(target!.Framebuffer);
            renderer.End(present: false);
            device!.WaitForIdle();
            var empty = target.ReadPixels();
            renderer.Begin(target.Framebuffer);
            hud.Draw(renderer);
            renderer.End(present: false);
            device.WaitForIdle();
            var drawn = target.ReadPixels();

            Assert.That(drawn, Is.Not.EqualTo(empty), "the corners are drawn");
            for (int i = 0; i < drawn.Length; i++)
            {
                int x = i % (int)Width;
                if (x >= side && x < Width - side)
                    Assert.That(drawn[i], Is.EqualTo(empty[i]), $"pixel {x}, {i / (int)Width}");
            }
        }

        [TestCase(double.NegativeInfinity)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NaN)]
        public void NoNoteIsDrawnBeforeTheClockGivesATime(double chartTimeMs)
        {
            var playfield = Playfield();
            var longBefore = Picture(playfield, -60_000.0);
            Assert.That(Picture(playfield), Is.Not.EqualTo(longBefore), "the notes are on screen at the chart's start");

            Assert.That(Picture(playfield, chartTimeMs), Is.EqualTo(longBefore));
        }
    }
}
