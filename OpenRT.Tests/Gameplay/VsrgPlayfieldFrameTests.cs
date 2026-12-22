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
