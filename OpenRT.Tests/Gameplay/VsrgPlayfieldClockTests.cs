using System;
using System.Collections.Generic;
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
    /// A play opens before its clock has given a first time, and the draw thread may draw it in between. Needs a graphics
    /// device, so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class VsrgPlayfieldClockTests
    {
        [TestCase(double.NegativeInfinity)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NaN)]
        [TestCase(-3000.0)]
        public void APlayIsDrawnWhateverTimeItsClockGives(double chartTimeMs)
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice()) Assert.Ignore("No graphics device can be created here.");

            string folder = Path.Combine(Path.GetTempPath(), "openrt-lane-clock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using var device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
                using var target = new OffscreenTarget(device, 640, 360);
                using var renderer = new VeldridRenderer(device, 640, 360, target.Framebuffer.OutputDescription);
                var playfield = new VsrgPlayfieldDrawable(new SkinManager(folder), new ScoreProcessor());
                playfield.LoadDifficulty(new BeatmapDifficulty
                {
                    Mode = GameMode.Vsrg,
                    KeyCount = 4,
                    IsLoaded = true,
                    Notes = new List<HitNote>
                    {
                        new() { Column = 0, StartTime = ChartTime.FromMilliseconds(500), EndTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                        new() { Column = 1, StartTime = ChartTime.FromMilliseconds(600), EndTime = ChartTime.FromMilliseconds(900), Duration = TimeSpan.FromMilliseconds(300), TypeString = "hold" }
                    }
                });

                renderer.Begin(target.Framebuffer);
                Assert.DoesNotThrow(() => playfield.Draw(renderer, chartTimeMs));
                renderer.End(present: false);
                device.WaitForIdle();
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
