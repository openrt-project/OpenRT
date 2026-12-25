using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>The frame time of a dense Mania chart colored by beat, held against the same chart by lane.</summary>
    [TestFixture, Explicit(SpeedClaims.Reason), Category(SpeedClaims.Category)]
    public class ManiaNoteColourSpeedTests
    {
        private const uint Width = 1280;
        private const uint Height = 720;
        private const int Frames = 600;

        [Test]
        public void AFrameOfADenseChartByBeatTakesNoLongerThanByLane()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice()) Assert.Ignore("No graphics device can be created here.");

            string folder = Path.Combine(Path.GetTempPath(), "openrt-mania-colour-speed-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                using var device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
                {
                    PreferStandardClipSpaceYDirection = true,
                    PreferDepthRangeZeroToOne = true
                });
                using var target = new OffscreenTarget(device, Width, Height);
                using var renderer = new VeldridRenderer(device, (int)Width, (int)Height, target.Framebuffer.OutputDescription);
                var skins = new SkinManager(folder);
                var chart = Dense();

                TimeSpan Run(ManiaNoteColouring choice)
                {
                    skins.ManiaNoteColours.Value = choice;
                    var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
                    playfield.LoadDifficulty(chart);
                    var watch = Stopwatch.StartNew();
                    for (int frame = 0; frame < Frames; frame++)
                    {
                        renderer.Begin(target.Framebuffer);
                        playfield.Draw(renderer, frame * 16.0);
                        renderer.End(present: false);
                        device.WaitForIdle();
                    }
                    return watch.Elapsed;
                }

                // The two take turns, so that a machine that slows down does so for both; the fastest of each counts.
                var byLane = new List<TimeSpan>();
                var byBeat = new List<TimeSpan>();
                Run(ManiaNoteColouring.ByLane);
                Run(ManiaNoteColouring.ByBeat);
                for (int round = 0; round < 7; round++)
                {
                    byLane.Add(Run(ManiaNoteColouring.ByLane));
                    byBeat.Add(Run(ManiaNoteColouring.ByBeat));
                }

                var load = Stopwatch.StartNew();
                ManiaNoteColours.For(chart, ManiaNoteColouringOptions.Resolve(skins.CurrentVsrgSkin.Value, ManiaNoteColouring.ByBeat));
                load.Stop();

                double lane = byLane.Min().TotalMilliseconds / Frames;
                double beat = byBeat.Min().TotalMilliseconds / Frames;
                TestContext.Progress.WriteLine(
                    $"[INFO] {chart.Notes.Count} notes: by lane {lane:0.000} ms a frame, by beat {beat:0.000} ms; colors worked out in {load.Elapsed.TotalMilliseconds:0.00} ms");
                Assert.That(beat, Is.LessThan(lane * 1.1));
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        // 7K at 200 BPM: a note on every 48th of a beat's quarter, two lanes at once, for long enough that every frame
        // drawn has a full screen of notes.
        private static BeatmapDifficulty Dense()
        {
            var chart = new BeatmapDifficulty { Name = "Dense", KeyCount = 7, Mode = GameMode.Vsrg };
            chart.TimingPoints.Add(new TimingPoint { Time = TimeSpan.Zero, Bpm = 200.0 });
            for (int row = 0; row < 10_000; row++)
            {
                double time = row * 25.0;
                chart.Notes.Add(new HitNote { Column = (byte)(row % 7), TypeString = "tap", Time = ChartTime.FromMilliseconds(time) });
                chart.Notes.Add(new HitNote { Column = (byte)((row + 3) % 7), TypeString = "tap", Time = ChartTime.FromMilliseconds(time) });
            }
            return chart;
        }
    }
}
