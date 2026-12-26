using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// How a long note held again after being let go is drawn under each of the player's choices, compared pixel by pixel.
    /// Needs a graphics device, so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class VsrgHeldAgainLookTests
    {
        private const uint Width = 640;
        private const uint Height = 360;
        private const double Now = 200.0;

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
            folder = Path.Combine(Path.GetTempPath(), "openrt-held-again-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            skins = new SkinManager(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        // 120 BPM in 4K, with a long note in column 1 from a 16th, so that by beat it has a colour its lane does not.
        private VsrgPlayfieldDrawable Playfield(string shape, VsrgHoldVisualState state, bool upscroll = false)
        {
            skins.CurrentVsrgSkin.Value.Vsrg!.NoteShape = shape;
            var chart = new BeatmapDifficulty { KeyCount = 4, Mode = GameMode.Vsrg };
            chart.TimingPoints.Add(new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 });
            chart.Notes.Add(new HitNote
            {
                Column = 1,
                TypeString = "hold",
                RawStartTime = TimeSpan.FromMilliseconds(125),
                EndTime = TimeSpan.FromMilliseconds(400)
            });
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false, Upscroll = upscroll };
            playfield.LoadDifficulty(chart);
            playfield.SetColumnPressed(1, true);
            playfield.SetVisualHoldState(0, state, TimeSpan.FromMilliseconds(Now).Ticks);
            return playfield;
        }

        private RgbaPixel[] Picture(VsrgPlayfieldDrawable playfield)
        {
            renderer!.Begin(target!.Framebuffer);
            playfield.Draw(renderer, Now);
            renderer.End(present: false);
            device!.WaitForIdle();
            return target.ReadPixels();
        }

        [Test]
        public void ByDefaultANoteHeldAgainLooksAsOneHeldFromTheStart(
            [Values("bar", "circle", "diamond", "arrow")] string shape,
            [Values] ManiaNoteColouring colouring,
            [Values] bool upscroll)
        {
            skins.ManiaNoteColours.Value = colouring;

            var held = Picture(Playfield(shape, VsrgHoldVisualState.Active, upscroll));

            Assert.That(Picture(Playfield(shape, VsrgHoldVisualState.Dropped, upscroll)), Is.Not.EqualTo(held), "let go, it is gray");
            Assert.That(Picture(Playfield(shape, VsrgHoldVisualState.DroppedRelit, upscroll)), Is.EqualTo(held));
        }

        [Test]
        public void ByBeatTheNoteHeldAgainTakesTheBeatsColour([Values("bar", "arrow")] string shape)
        {
            // The middle of the body, well above the receptor: the receptors and the lane's light change by beat too.
            RgbaPixel Body()
            {
                var playfield = Playfield(shape, VsrgHoldVisualState.DroppedRelit);
                var picture = Picture(playfield);
                var column = playfield.Layout.GetColumnByLogicalIndex(1);
                return picture[((int)playfield.Layout.ReceptorY - 60) * (int)Width + (int)column.CenterX];
            }

            var byLane = Body();
            skins.ManiaNoteColours.Value = ManiaNoteColouring.ByBeat;

            Assert.That(Body(), Is.Not.EqualTo(byLane));
        }

        [Test]
        public void InAColourOfItsOwnItIsDrawnAsLetGoInThatColour(
            [Values("bar", "circle", "diamond", "arrow")] string shape)
        {
            skins.ManiaLetGoColour.Value = "#FF8800";
            var letGoInOrange = Picture(Playfield(shape, VsrgHoldVisualState.Dropped));
            skins.ManiaLetGoColour.Value = DefaultColours.LetGoHold;
            var letGoInGray = Picture(Playfield(shape, VsrgHoldVisualState.Dropped));

            skins.ManiaHeldAgainColour.Value = "#FF8800";
            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.OwnColour;

            Assert.That(Picture(Playfield(shape, VsrgHoldVisualState.DroppedRelit)), Is.EqualTo(letGoInOrange));
            Assert.That(letGoInOrange, Is.Not.EqualTo(letGoInGray));
            Assert.That(Picture(Playfield(shape, VsrgHoldVisualState.Dropped)), Is.EqualTo(letGoInGray), "a note nobody holds keeps its own");
        }

        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        public void ByKeyANoteLetGoTurnsGrayAndLightsUpWhenPressedAgain(ulong rulesetId)
        {
            var keys = VsrgKeybindMap.CreateDefault(4, 0UL, ScratchSide.Left);
            var key = keys.GetBinding(1).PrimaryKey;
            VsrgGameMode Play()
            {
                var chart = new BeatmapDifficulty { Name = "Keys", KeyCount = 4, Mode = GameMode.Vsrg };
                chart.Notes.Add(new HitNote
                {
                    Column = 1,
                    TypeString = "hold",
                    RawStartTime = TimeSpan.FromMilliseconds(500),
                    EndTime = TimeSpan.FromMilliseconds(2500)
                });
                var set = new BeatmapSet { Difficulties = new List<BeatmapDifficulty> { chart } };
                chart.ParentSet = set;
                var mode = new VsrgGameMode(skins, new RecordingSamplePlayer(), new ScoreProcessor());
                mode.BeginSession(new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = chart,
                    PlaybackRate = 1.0,
                    VsrgRulesetId = rulesetId,
                    KeybindMap = keys
                });
                mode.VsrgPlayfield.ShowHud = false;
                return mode;
            }
            void Down(VsrgGameMode mode, double at) =>
                mode.HandleKeyDown(key, repeat: false, InputTiming.MillisecondsToTicks(at), at);
            // The body well above the receptor, and the middle of the receptor, where a held note has its head.
            (RgbaPixel Body, RgbaPixel Head) Look(VsrgGameMode mode, double at)
            {
                mode.Update(at, 16.0);
                renderer!.Begin(target!.Framebuffer);
                mode.VsrgPlayfield.Draw(renderer, at);
                renderer.End(present: false);
                device!.WaitForIdle();
                var picture = target.ReadPixels();
                var layout = mode.VsrgPlayfield.Layout;
                int x = (int)layout.GetColumnByLogicalIndex(1).CenterX;
                return (picture[((int)layout.ReceptorY - 60) * (int)Width + x], picture[(int)layout.ReceptorY * (int)Width + x]);
            }

            var whole = Play();
            Down(whole, 500);
            var held = Look(whole, 1400);

            var broken = Play();
            Down(broken, 500);
            broken.Update(700, 16.0);
            broken.HandleKeyUp(key, InputTiming.MillisecondsToTicks(800), 800, 800);
            var letGo = Look(broken, 1000);
            Down(broken, 1100);
            var again = Look(broken, 1400);

            Assert.That((letGo.Body.R, letGo.Body.G, letGo.Body.B), Is.EqualTo(((byte)28, (byte)31, (byte)38)), "gray while not held");
            Assert.That(held.Body, Is.Not.EqualTo(letGo.Body));
            Assert.That(again, Is.EqualTo(held), "pressed again, it looks as one never let go");
        }

        // A paused play draws the same time again and again, from a chart prepared before the change.
        [Test]
        public void AChangedChoiceOrColourShowsOnTheNextFrameOfThePreparedChart([Values("bar", "arrow")] string shape)
        {
            var playfield = Playfield(shape, VsrgHoldVisualState.DroppedRelit);
            var lit = Picture(playfield);

            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.AsLetGo;
            var gray = Picture(playfield);
            skins.ManiaLetGoColour.Value = "#336699";
            var blue = Picture(playfield);
            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.OwnColour;
            var own = Picture(playfield);
            skins.ManiaHeldAgainColour.Value = "#AA2222";
            var red = Picture(playfield);
            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.LightsUp;

            Assert.That(new[] { lit, gray, blue, own, red }, Is.Unique);
            Assert.That(Picture(playfield), Is.EqualTo(lit));
        }

        [Test]
        public void AFrameWithANoteHeldAgainAllocatesNoMoreThanOneWithAHeldNote([Values] ManiaHeldAgainLook look)
        {
            long Allocated(VsrgHoldVisualState state)
            {
                var playfield = Playfield("bar", state);
                for (int i = 0; i < 5; i++) Frame(playfield);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 50; i++) Frame(playfield);
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            void Frame(VsrgPlayfieldDrawable playfield)
            {
                renderer!.Begin(target!.Framebuffer);
                playfield.Draw(renderer, Now);
                renderer.End(present: false);
                device!.WaitForIdle();
            }

            skins.ManiaHeldAgain.Value = look;
            Allocated(VsrgHoldVisualState.DroppedRelit);

            Assert.That(Allocated(VsrgHoldVisualState.DroppedRelit), Is.LessThanOrEqualTo(Allocated(VsrgHoldVisualState.Active)));
        }
    }
}
