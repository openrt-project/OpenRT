using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// How a drawn roll differs from a long note. Needs a graphics device, so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class RollDrawingTests
    {
        private const uint Width = 640;
        private const uint Height = 360;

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
            folder = Path.Combine(Path.GetTempPath(), "openrt-roll-frame-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            skins = new SkinManager(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }

        private static BeatmapDifficulty Chart(string type, double start, double end) => new()
        {
            Name = "Roll",
            Mode = GameMode.Vsrg,
            KeyCount = 4,
            Notes =
            {
                new HitNote
                {
                    Column = 1,
                    TypeString = type,
                    RawStartTime = TimeSpan.FromMilliseconds(start),
                    EndTime = TimeSpan.FromMilliseconds(end)
                }
            }
        };

        private VsrgPlayfieldDrawable Playfield(string shape, BeatmapDifficulty chart, IVsrgJudgeSession? session = null)
        {
            VsrgSkinData lanes = skins.CurrentVsrgSkin.Value.Vsrg ??= VsrgSkinData.CreateDefault();
            lanes.NoteShape = shape;
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
            playfield.ScrollPixelsPerSecond = 500;
            playfield.LoadDifficulty(chart);
            playfield.AttachSession(session);
            return playfield;
        }

        private RgbaPixel[] Picture(VsrgPlayfieldDrawable playfield, double chartTimeMs)
        {
            renderer!.Begin(target!.Framebuffer);
            playfield.Draw(renderer, chartTimeMs);
            renderer.End(present: false);
            device!.WaitForIdle();
            return target.ReadPixels();
        }

        private static long Light(IEnumerable<RgbaPixel> pixels) => pixels.Sum(pixel => (long)pixel.R + pixel.G + pixel.B);

        // A roll pressed at each of the given times, in a session of its own.
        private static IVsrgJudgeSession Pressed(BeatmapDifficulty chart, params double[] presses)
        {
            var entries = chart.Notes
                .Select((note, i) => new VsrgNoteEntry(i, note.Column, note.Type, note.StartTime.Ticks, note.EffectiveEndTime.Ticks))
                .ToArray();
            IVsrgJudgeSession session = new VsrgRhythmJudgeRuleset().CreateSession(entries, new VsrgJudgeConfig(4));
            foreach (double at in presses)
            {
                session.Press(1, TimeSpan.FromMilliseconds(at).Ticks);
                session.Release(1, TimeSpan.FromMilliseconds(at + 5).Ticks);
            }
            return session;
        }

        [TestCase("bar")]
        [TestCase("circle")]
        [TestCase("diamond")]
        [TestCase("arrow")]
        public void ARollThatComesLooksUnlikeALongNote(string shape)
        {
            var hold = Picture(Playfield(shape, Chart("hold", 200, 500)), 0);
            var roll = Picture(Playfield(shape, Chart("roll", 200, 500)), 0);

            Assert.That(roll, Is.Not.EqualTo(hold));
        }

        [TestCase("bar")]
        [TestCase("arrow")]
        public void ALiveRollFadesWithTheTimeItHasLeft(string shape)
        {
            var chart = Chart("roll", 1000, 2000);
            var full = Picture(Playfield(shape, chart, Pressed(chart, 1000, 1400)), 1450);
            var nearlyOut = Picture(Playfield(shape, chart, Pressed(chart, 1000)), 1450);

            // The upper half holds the body alone: the head rests at the receptor, near the bottom.
            Assert.That(Light(full.Take(full.Length / 2)), Is.GreaterThan(Light(nearlyOut.Take(nearlyOut.Length / 2))));
        }

        // A skin whose lanes and receptors are black, so that what is drawn in a lane is the note's own light and no other.
        private VsrgPlayfieldDrawable OnBlack(string shape, BeatmapDifficulty chart, IVsrgJudgeSession? session = null)
        {
            VsrgSkinData lanes = skins.CurrentVsrgSkin.Value.Vsrg ??= VsrgSkinData.CreateDefault();
            lanes.LaneBackground = "#000000";
            lanes.ReceptorColor = "#000000";
            lanes.LaneDividerWidth = 0f;
            return Playfield(shape, chart, session);
        }

        private static int At(float x, float y) => (int)y * (int)Width + (int)x;

        [TestCase("bar", 1000, 0.25)]
        [TestCase("arrow", 1000, 0.25)]
        [TestCase("bar", 1250, 0.625)]
        [TestCase("arrow", 1250, 0.625)]
        public void ALiveRollKeepsThatShareOfItsColourThatItsLifeGives(string shape, double lastPress, double share)
        {
            var chart = Chart("roll", 1000, 2000);
            // At 1500 ms a press at 1500 leaves the whole life, one at 1000 none of it, and one at 1250 half.
            var full = Picture(OnBlack(shape, chart, Pressed(chart, 1000, 1500)), 1500);
            double[] presses = lastPress > 1000 ? new[] { 1000, lastPress } : new[] { 1000.0 };
            var playfield = OnBlack(shape, chart, Pressed(chart, presses));
            var faded = Picture(playfield, 1500);
            var empty = Picture(OnBlack(shape, Chart("tap", 90_000, 90_000)), 1500);

            VsrgPlayfieldLayout layout = playfield.Layout;
            VsrgColumnRect column = layout.GetColumnByLogicalIndex(1);
            var places = new List<int>();
            // The head at the receptor, above and below the dark mark in its middle.
            foreach (float offset in new[] { -0.2f, 0.2f })
                places.Add(At(column.CenterX, layout.ReceptorY + offset * (shape == "bar" ? layout.NoteHeight * 2f : column.Width)));
            // The body and the tail, clear of the head and of the receptor.
            for (float y = 0; y < layout.ReceptorY - column.Width; y++)
            {
                for (float x = column.X + 2; x < column.X + column.Width - 2; x++)
                {
                    if (Light(new[] { empty[At(x, y)] }) == 0) places.Add(At(x, y));
                }
            }

            Assert.That(places.Count(place => Light(new[] { full[place] }) > 100), Is.GreaterThan(1000));
            var wrong = places.Where(place =>
                    Math.Abs(faded[place].R - share * full[place].R) > 2
                    || Math.Abs(faded[place].G - share * full[place].G) > 2
                    || Math.Abs(faded[place].B - share * full[place].B) > 2)
                .Select(place => $"({place % Width},{place / Width}) {full[place]} -> {faded[place]}")
                .ToList();
            Assert.That(wrong, Is.Empty);

            // The head's white rim or highlight is darkened with the rest. Its pixels are those brighter than any fill.
            var white = new List<int>();
            for (float y = layout.ReceptorY - column.Width * 0.45f; y < layout.ReceptorY + column.Width * 0.45f; y++)
            {
                for (float x = column.X; x < column.X + column.Width; x++)
                {
                    if (full[At(x, y)].R > 150) white.Add(At(x, y));
                }
            }
            Assert.That(white, Has.Count.GreaterThan(20));
            Assert.That(white.Where(place => faded[place].R > share * full[place].R + 12), Is.Empty);
        }

        [Test]
        public void ADroppedRollHasTheColourOfALongNoteLetGo(
            [Values("bar", "arrow")] string shape, [Values(DefaultColours.LetGoHold, "#FF8800")] string letGo)
        {
            skins.ManiaLetGoColour.Value = letGo;
            Colour4 wanted = Colour4.FromHex(letGo);
            var chart = Chart("roll", 1000, 2000);
            IVsrgJudgeSession dropped = Pressed(chart, 1000);
            dropped.AdvanceTo(TimeSpan.FromMilliseconds(1510).Ticks);

            int Rows(IVsrgJudgeSession session)
            {
                var playfield = OnBlack(shape, chart, session);
                var picture = Picture(playfield, 1510);
                VsrgColumnRect column = playfield.Layout.GetColumnByLogicalIndex(1);
                return Enumerable.Range(0, (int)(playfield.Layout.ReceptorY - column.Width)).Count(y =>
                {
                    RgbaPixel pixel = picture[At(column.CenterX, y)];
                    return Math.Abs(pixel.R - wanted.R * 255) <= 2 && Math.Abs(pixel.G - wanted.G * 255) <= 2 && Math.Abs(pixel.B - wanted.B * 255) <= 2;
                });
            }

            Assert.That(Rows(dropped), Is.GreaterThan(20));
            Assert.That(Rows(Pressed(chart, 1000, 1400)), Is.LessThan(5), "a live roll keeps its own colour");
        }

        // At such a speed the tail is billions of pixels away, where a float no longer tells one rung from the next.
        [TestCase("bar")]
        [TestCase("arrow")]
        public void ARollFarLongerThanTheScreenIsStillDrawnInRungs(string shape)
        {
            var chart = Chart("roll", 1000, 2000);
            chart.ScrollVelocities = new List<ScrollVelocityPoint> { new(0, 3_000_000) };
            var playfield = OnBlack(shape, chart, Pressed(chart, 1000));

            var picture = Picture(playfield, 1100);

            VsrgPlayfieldLayout layout = playfield.Layout;
            VsrgColumnRect column = layout.GetColumnByLogicalIndex(1);
            int changes = 0;
            bool lit = false;
            for (float y = 0; y < layout.ReceptorY - column.Width; y++)
            {
                bool now = Light(new[] { picture[At(column.CenterX, y)] }) > 100;
                if (now != lit) changes++;
                lit = now;
            }
            Assert.That(changes, Is.GreaterThan(8));
        }

        [Test]
        public void DrawingARollAllocatesNoMoreThanDrawingALongNote()
        {
            long Least(VsrgPlayfieldDrawable playfield)
            {
                long least = long.MaxValue;
                // The runtime allocates while it is still compiling the calls, so the leanest round counts.
                for (int round = 0; round < 20; round++)
                {
                    renderer!.Begin(target!.Framebuffer);
                    playfield.Draw(renderer, 1100);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    for (int i = 0; i < 50; i++)
                        playfield.Draw(renderer, 1100);
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                    renderer.End(present: false);
                    device!.WaitForIdle();
                }
                return least;
            }

            var holds = Chart("hold", 1000, 2000);
            var rolls = Chart("roll", 1000, 2000);
            long asHold = Least(Playfield("bar", holds, Pressed(holds, 1000)));
            long asRoll = Least(Playfield("bar", rolls, Pressed(rolls, 1000)));

            Assert.That(asRoll, Is.LessThanOrEqualTo(asHold));
        }
    }
}
