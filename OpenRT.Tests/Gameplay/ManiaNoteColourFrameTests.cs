using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// The colors Mania's lanes are drawn in, compared pixel by pixel: a frame by beat must equal the frame by lane of a
    /// skin whose lanes have the colors the beat gives. Needs a graphics device, so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class ManiaNoteColourFrameTests
    {
        private const uint Width = 640;
        private const uint Height = 360;

        private const string Gray = "#9A9AA2";
        private const string Scratch = "#FF4040";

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
            folder = Path.Combine(Path.GetTempPath(), "openrt-mania-colour-frame-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            skins = new SkinManager(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static TimeSpan Ms(double milliseconds) => ChartTime.FromMilliseconds(milliseconds);

        // 7K+1 at 120 BPM: a scratch tap on an 8th, a tap on an 8th in lane 1, a long note from a 16th in lane 2.
        private static BeatmapDifficulty Chart(bool notes = true)
        {
            var chart = new BeatmapDifficulty { KeyCount = 8, ScratchMask = 1UL, Mode = GameMode.Vsrg };
            chart.TimingPoints.Add(new TimingPoint { Time = Ms(0), Bpm = 120.0 });
            if (!notes) return chart;
            chart.Notes.Add(new HitNote { Column = 0, TypeString = "tap", Time = Ms(250) });
            chart.Notes.Add(new HitNote { Column = 1, TypeString = "tap", Time = Ms(250) });
            chart.Notes.Add(new HitNote { Column = 2, TypeString = "hold", RawStartTime = Ms(125), EndTime = Ms(250) });
            return chart;
        }

        // The beat colors of the notes above, lane by lane; the other lanes hold no note.
        private static readonly string[] BeatLanes = { Scratch, "#4D7CFF", "#FFDB3B", Gray, Gray, Gray, Gray, Gray };

        private static SkinData Lanes(string shape, IReadOnlyList<string>? colours = null, bool? choice = null)
        {
            var vsrg = VsrgSkinData.CreateDefault();
            vsrg.NoteShape = shape;
            if (colours != null) vsrg.ColumnColors["7K+1"] = colours.ToList();
            return new SkinData { Name = "Frame lanes", Vsrg = vsrg, SnapColoringEnabled = choice };
        }

        private VsrgPlayfieldDrawable Playfield(BeatmapDifficulty chart)
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
            playfield.LoadDifficulty(chart);
            return playfield;
        }

        private RgbaPixel[] Picture(VsrgPlayfieldDrawable playfield)
        {
            renderer!.Begin(target!.Framebuffer);
            playfield.Draw(renderer, 0.0);
            renderer.End(present: false);
            device!.WaitForIdle();
            return target.ReadPixels();
        }

        private RgbaPixel[] Picture(SkinData skin, ManiaNoteColouring player, bool notes = true)
        {
            skins.CurrentVsrgSkin.Value = skin;
            skins.ManiaNoteColours.Value = player;
            return Picture(Playfield(Chart(notes)));
        }

        // The notes stand above the receptors, which lie at 86% of the height.
        private static RgbaPixel[] AboveTheReceptors(RgbaPixel[] picture) => picture.Take((int)(Width * (uint)(Height * 0.75))).ToArray();

        [TestCase("bar")]
        [TestCase("circle")]
        public void ByBeatANoteHasItsBeatsColorAndAScratchNoteItsLanes(string shape)
        {
            var byBeat = Picture(Lanes(shape), ManiaNoteColouring.ByBeat);
            var expected = Picture(Lanes(shape, BeatLanes), ManiaNoteColouring.ByLane);

            Assert.That(AboveTheReceptors(byBeat), Is.EqualTo(AboveTheReceptors(expected)));
            Assert.That(AboveTheReceptors(byBeat), Is.Not.EqualTo(AboveTheReceptors(Picture(Lanes(shape), ManiaNoteColouring.ByLane))));
        }

        [TestCase("bar")]
        [TestCase("circle")]
        public void ByBeatTheReceptorsAreGrayButTheScratchLanes(string shape)
        {
            var byBeat = Picture(Lanes(shape), ManiaNoteColouring.ByBeat, notes: false);
            var gray = new[] { Scratch, Gray, Gray, Gray, Gray, Gray, Gray, Gray };

            Assert.That(byBeat, Is.EqualTo(Picture(Lanes(shape, gray), ManiaNoteColouring.ByLane, notes: false)));
            Assert.That(byBeat, Is.Not.EqualTo(Picture(Lanes(shape), ManiaNoteColouring.ByLane, notes: false)));
        }

        [Test]
        public void ByBeatTheLightAboveAHeldLaneIsWhiteAndAScratchLanesItsOwn()
        {
            // The scratch lane and one other are held.
            RgbaPixel[] Held(SkinData skin, ManiaNoteColouring player)
            {
                skins.CurrentVsrgSkin.Value = skin;
                skins.ManiaNoteColours.Value = player;
                var playfield = Playfield(Chart(notes: false));
                playfield.SetColumnPressed(0, true);
                playfield.SetColumnPressed(2, true);
                return AboveTheReceptors(Picture(playfield));
            }

            var white = new[] { Scratch, "#FFFFFF", "#FFFFFF", "#FFFFFF", "#FFFFFF", "#FFFFFF", "#FFFFFF", "#FFFFFF" };
            var byBeat = Held(Lanes("bar"), ManiaNoteColouring.ByBeat);

            Assert.That(byBeat, Is.EqualTo(Held(Lanes("bar", white), ManiaNoteColouring.ByLane)));
            Assert.That(byBeat, Is.Not.EqualTo(AboveTheReceptors(Picture(Lanes("bar"), ManiaNoteColouring.ByBeat, notes: false))),
                "the held lanes are lit");
        }

        [Test]
        public void TheSkinsChoiceIsDrawnOverThePlayers()
        {
            var byLane = Picture(Lanes("bar"), ManiaNoteColouring.ByLane);
            var byBeat = Picture(Lanes("bar"), ManiaNoteColouring.ByBeat);

            Assert.That(Picture(Lanes("bar", choice: false), ManiaNoteColouring.ByBeat), Is.EqualTo(byLane));
            Assert.That(Picture(Lanes("bar", choice: true), ManiaNoteColouring.ByLane), Is.EqualTo(byBeat));
        }

        [Test]
        public void RhythmTypersSwitchChangesNothingHere()
        {
            var byLane = Picture(Lanes("bar"), ManiaNoteColouring.ByLane);

            skins.SnapColoringEnabled.Value = true;

            Assert.That(Picture(Lanes("bar"), ManiaNoteColouring.ByLane), Is.EqualTo(byLane));
        }

        [Test]
        public void AChangedSettingShowsOnTheNextFrame()
        {
            var expected = Picture(Lanes("bar"), ManiaNoteColouring.ByBeat);
            skins.ManiaNoteColours.Value = ManiaNoteColouring.ByLane;
            var playfield = Playfield(Chart());
            Assert.That(Picture(playfield), Is.Not.EqualTo(expected));

            skins.ManiaNoteColours.Value = ManiaNoteColouring.ByBeat;

            Assert.That(Picture(playfield), Is.EqualTo(expected));
        }

        // The skin editor changes the skin in use in place, also while a play is paused over its lanes.
        [Test]
        public void AnEditOfTheSkinInUseShowsOnTheNextFrame()
        {
            var byBeat = Picture(Lanes("bar", choice: true), ManiaNoteColouring.ByLane);
            var chosen = Lanes("bar", choice: true);
            chosen.SnapColors = new Dictionary<string, object> { ["2"] = "#FFFFFF" };
            var recolored = Picture(chosen, ManiaNoteColouring.ByLane);
            Assert.That(recolored, Is.Not.EqualTo(byBeat));
            var skin = Lanes("bar");
            skins.CurrentVsrgSkin.Value = skin;
            var playfield = Playfield(Chart());
            Assert.That(Picture(playfield), Is.Not.EqualTo(byBeat));
            using var session = new SkinEditSession(skin, null, skins);

            session.SetManiaNoteColouring(ManiaNoteColouring.ByBeat);
            Assert.That(Picture(playfield), Is.EqualTo(byBeat), "after the choice");

            session.SetManiaBeatColour("2", Colour4.White);
            Assert.That(Picture(playfield), Is.EqualTo(recolored), "after a color of the same choice");
        }

        [Test]
        public void AFrameByBeatAllocatesNoMoreThanOneByLane()
        {
            long Allocated(ManiaNoteColouring choice)
            {
                skins.ManiaNoteColours.Value = choice;
                var playfield = Playfield(Chart());
                for (int i = 0; i < 5; i++) Frame(playfield);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 50; i++) Frame(playfield);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            void Frame(VsrgPlayfieldDrawable playfield)
            {
                renderer!.Begin(target!.Framebuffer);
                playfield.Draw(renderer, 0.0);
                renderer.End(present: false);
                device!.WaitForIdle();
            }

            skins.CurrentVsrgSkin.Value = Lanes("bar");
            Allocated(ManiaNoteColouring.ByBeat);

            Assert.That(Allocated(ManiaNoteColouring.ByBeat), Is.LessThanOrEqualTo(Allocated(ManiaNoteColouring.ByLane)));
        }
    }
}
