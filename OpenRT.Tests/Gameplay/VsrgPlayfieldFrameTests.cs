using System;
using System.IO;
using System.Numerics;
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
    /// What a drawn frame of the lanes shows after the frames before it, compared pixel by pixel. Needs a graphics device,
    /// so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public partial class VsrgPlayfieldFrameTests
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

        // A 4K chart with one long note in column 1 where given, and taps and mines there.
        private VsrgPlayfieldDrawable ColumnOne(string shape, (double Start, double End)? hold, double? tap = null, double? mine = null)
        {
            skins.CurrentVsrgSkin.Value.Vsrg!.NoteShape = shape;
            var chart = new BeatmapDifficulty { Name = "Column", KeyCount = 4 };
            void Add(string type, double start, double? end = null) => chart.Notes.Add(new HitNote
            {
                Column = 1,
                TypeString = type,
                StartTime = TimeSpan.FromMilliseconds(start),
                EndTime = end is double until ? TimeSpan.FromMilliseconds(until) : null
            });
            if (hold is var (from, to)) Add("hold", from, to);
            if (tap is double tapAt) Add("tap", tapAt);
            if (mine is double mineAt) Add("mine", mineAt);
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false };
            playfield.LoadDifficulty(chart);
            return playfield;
        }

        [Test]
        public void AMineInsideALongNoteIsSeen([Values("circle", "diamond", "arrow")] string shape)
        {
            const double mineAt = 200.0;
            var playfield = ColumnOne(shape, (100.0, 600.0), mine: mineAt);
            var picture = Picture(playfield);

            // The middle of the mine is where the strokes of its white cross meet.
            var layout = playfield.Layout;
            var column = layout.GetColumnByLogicalIndex(1);
            float y = layout.ReceptorY - (float)(mineAt / 1000.0 * playfield.ScrollPixelsPerSecond);
            RgbaPixel middle = picture[(int)y * (int)Width + (int)column.CenterX];
            Assert.That(Math.Min(middle.R, Math.Min(middle.G, middle.B)), Is.GreaterThan(200), $"{middle.R} {middle.G} {middle.B}");
        }

        [Test]
        public void ATapSoonAfterALongNoteLooksAsItDoesAlone([Values("circle", "diamond", "arrow")] string shape)
        {
            var empty = Picture(ColumnOne(shape, null));
            var measured = ColumnOne(shape, null, tap: 120.0);
            var box = Difference(empty, Picture(measured));
            int size = box.Right - box.Left;

            // The long note ends a sixth of a note before the tap, so its far end reaches under the tap's middle.
            double end = 120.0;
            double tapAt = end + size * 0.15 / measured.ScrollPixelsPerSecond * 1000.0;
            var alonePlayfield = ColumnOne(shape, null, tap: tapAt);
            var alone = Picture(alonePlayfield);
            var after = Picture(ColumnOne(shape, (40.0, end), tap: tapAt));
            var tapBox = Difference(empty, alone);
            Assert.That(after, Is.Not.EqualTo(alone), "the long note is on screen");

            // Well inside the tap, where all three shapes are solid.
            int reach = size / 10;
            int centreX = (tapBox.Left + tapBox.Right) / 2;
            int centreY = (tapBox.Top + tapBox.Bottom) / 2;
            for (int y = centreY - reach; y <= centreY + reach; y++)
            {
                for (int x = centreX - reach; x <= centreX + reach; x++)
                    Assert.That(after[y * (int)Width + x], Is.EqualTo(alone[y * (int)Width + x]), $"pixel {x}, {y}");
            }
        }

        [Test]
        public void KeptAsLetGoALongNoteHeldAgainIsDrawnAsTheDroppedOne(
            [Values("bar", "circle", "diamond", "arrow")] string shape,
            [Values] bool upscroll)
        {
            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.AsLetGo;
            const double now = 200.0;
            // Consumed up to now, so that the lower end of the dropped note is at the receptor, where a held one is.
            RgbaPixel[] InState((double, double)? hold, VsrgHoldVisualState state = VsrgHoldVisualState.Pending)
            {
                var playfield = ColumnOne(shape, hold);
                playfield.Upscroll = upscroll;
                playfield.SetColumnPressed(1, true);
                if (hold != null)
                    playfield.SetVisualHoldState(0, state, TimeSpan.FromMilliseconds(now).Ticks);
                return Picture(playfield, now);
            }

            var dropped = InState((100.0, 400.0), VsrgHoldVisualState.Dropped);
            Assert.That(dropped, Is.Not.EqualTo(InState(null)), "the dropped note is on screen");
            Assert.That(InState((100.0, 400.0), VsrgHoldVisualState.Active), Is.Not.EqualTo(dropped), "a held note is not gray");
            Assert.That(
                InState((100.0, 400.0), VsrgHoldVisualState.DroppedRelit), Is.EqualTo(dropped),
                "the note taken again is drawn as the dropped one, under the receptor");
        }

        [Test]
        public void ALetGoLongNoteIsOneGrayInEveryLaneColourAndUnderALitKey(
            [Values("bar", "circle", "diamond", "arrow")] string shape)
        {
            skins.ManiaHeldAgain.Value = ManiaHeldAgainLook.AsLetGo;
            const double now = 200.0;
            // The colour of the middle of the body, well above the receptor.
            RgbaPixel Body(string laneColour, VsrgHoldVisualState state, bool pressed)
            {
                skins.CurrentVsrgSkin.Value.Vsrg!.HoldBodyColor = laneColour;
                var playfield = ColumnOne(shape, (100.0, 400.0));
                playfield.SetColumnPressed(1, pressed);
                playfield.SetVisualHoldState(0, state, TimeSpan.FromMilliseconds(now).Ticks);
                var picture = Picture(playfield, now);
                var column = playfield.Layout.GetColumnByLogicalIndex(1);
                return picture[((int)playfield.Layout.ReceptorY - 60) * (int)Width + (int)column.CenterX];
            }

            var gray = Body("#EBF2FF", VsrgHoldVisualState.Dropped, pressed: false);
            Assert.That(Body("#47C7FF", VsrgHoldVisualState.Active, pressed: false), Is.Not.EqualTo(gray), "the pixel lies on the body");
            Assert.That(Body("#47C7FF", VsrgHoldVisualState.Dropped, pressed: false), Is.EqualTo(gray), "in a lane of another colour");
            Assert.That(Body("#47C7FF", VsrgHoldVisualState.DroppedRelit, pressed: true), Is.EqualTo(gray), "taken again, the key lit");
            Assert.That((gray.R, gray.G, gray.B), Is.EqualTo(((byte)28, (byte)31, (byte)38)), "the default gray");
        }

        [Test]
        public void AHeldDiamondNearItsEndDrawsNothingPastItsHead()
        {
            const double now = 200.0;
            var empty = Picture(ColumnOne("diamond", null), now);
            var playfield = ColumnOne("diamond", (0.0, now + 2.0));
            playfield.SetVisualHoldState(0, VsrgHoldVisualState.Active);
            var held = Picture(playfield, now);
            Assert.That(held, Is.Not.EqualTo(empty), "the held note is on screen");

            // Below the receptor, which is past the head where notes travel down, only the head itself may differ.
            var layout = playfield.Layout;
            var column = layout.GetColumnByLogicalIndex(1);
            float half = VsrgNoteShapes.Diameter("diamond", column.Width, layout.NormalColumnWidth, 28f) * 0.5f + 2f;
            for (int y = (int)layout.ReceptorY + 1; y < (int)Height; y++)
            {
                for (int x = (int)column.X; x < (int)column.Right; x++)
                {
                    if (MathF.Abs(x + 0.5f - column.CenterX) + MathF.Abs(y + 0.5f - layout.ReceptorY) <= half) continue;
                    Assert.That(held[y * (int)Width + x], Is.EqualTo(empty[y * (int)Width + x]), $"pixel {x}, {y}");
                }
            }
        }

        // What a colour gives over another at an opacity, on the scale of 255.
        private static Vector3 Over(Vector3 under, Colour4 colour, float alpha) =>
            under * (1f - alpha) + new Vector3(colour.R, colour.G, colour.B) * 255f * alpha;

        private static readonly Colour4 Under = new(0.2f, 0.4f, 0.2f);

        // One frame of a plain background with what is drawn over it at an opacity.
        private RgbaPixel[] Drawn(float opacity, Action<VeldridRenderer> draw)
        {
            renderer!.Begin(target!.Framebuffer);
            renderer.DrawQuad(Quad.FromRectangle(0f, 0f, Width, Height), Under);
            renderer.Opacity = opacity;
            draw(renderer);
            renderer.Opacity = 1f;
            renderer.End(present: false);
            device!.WaitForIdle();
            return target.ReadPixels();
        }

        private static void AssertPixel(RgbaPixel[] picture, int x, int y, Vector3 expected, string what)
        {
            RgbaPixel pixel = picture[y * (int)Width + x];
            Assert.That(pixel.R, Is.EqualTo(expected.X).Within(2f), $"{what}: red");
            Assert.That(pixel.G, Is.EqualTo(expected.Y).Within(2f), $"{what}: green");
            Assert.That(pixel.B, Is.EqualTo(expected.Z).Within(2f), $"{what}: blue");
        }

        // A circle 200 across, whose layers are drawn from one quad. Faded, every layer fades before it lies on the ones
        // under it, as if each were drawn on its own.
        [Test]
        public void EveryLayerOfANoteFadesOnItsOwn([Values(1f, 0.5f)] float opacity)
        {
            var colour = new Colour4(0.8f, 0.2f, 0.4f);
            var picture = Drawn(opacity, r => VsrgNoteShapes.Note(r, VsrgNoteForm.Circle, new Vector2(320.5f, 180.5f), 200f, colour, 1f));

            var under = new Vector3(Under.R, Under.G, Under.B) * 255f;
            Vector3 fill = Over(under, colour, opacity);
            Vector3 rim = Over(fill, Colour4.White, 0.55f * opacity);
            AssertPixel(picture, 320, 180, fill, "the middle");
            // The rim is 8 wide inside the outline and the edge 4.4.
            AssertPixel(picture, 414, 180, rim, "the rim");
            AssertPixel(picture, 418, 180, Over(rim, Colour4.Black, 0.45f * opacity), "the edge");
            AssertPixel(picture, 424, 180, under, "outside");
        }

        // The middle and scratch notes of an arrow skin have a hole, 0.3 of the note, with a rim of its own around it and
        // a dark tint of the note's colour in it.
        [Test]
        public void AHoledNoteHasADarkMiddleWithARimAroundIt()
        {
            var colour = new Colour4(0.8f, 0.2f, 0.4f);
            var picture = Drawn(1f, r => VsrgNoteShapes.Note(r, VsrgNoteForm.ArrowDisc, new Vector2(320.5f, 180.5f), 200f, colour, 1f));

            var under = new Vector3(Under.R, Under.G, Under.B) * 255f;
            Vector3 fill = Over(under, colour, 1f);
            AssertPixel(picture, 320, 180, fill * 0.14f, "the hole");
            // The hole ends 30 from the middle and its rim is 8 wide.
            AssertPixel(picture, 354, 180, Over(fill, Colour4.White, 0.55f), "the rim around the hole");
        }

        [Test]
        public void AMineHasADarkMiddleOnItsStar()
        {
            var colour = new Colour4(0.8f, 0.6f, 0.4f);
            var picture = Drawn(1f, r => VsrgNoteShapes.Mine(r, new Vector2(320.5f, 180.5f), 200f, colour, 1f));

            var under = new Vector3(Under.R, Under.G, Under.B) * 255f;
            // The middle reaches 62 from the centre, the square 73 and the diamond's points 100.
            AssertPixel(picture, 370, 180, new Vector3(colour.R * 0.20f, colour.G * 0.16f, colour.B * 0.18f) * 255f, "the middle");
            AssertPixel(picture, 400, 180, Over(under, colour, 0.98f), "a point of the star");
        }

        [Test]
        public void AFadedReceptorKeepsItsOutlineOverItsFill([Values(1f, 0.5f)] float opacity)
        {
            var fill = new Colour4(0.9f, 0.9f, 1f, 0.25f);
            var outline = new Colour4(0.2f, 0.8f, 1f, 0.75f);
            var picture = Drawn(opacity, r => VsrgNoteShapes.Outlined(
                r, VsrgNoteForm.Circle, new Vector2(320.5f, 180.5f), 200f, fill, outline, 12f));

            var under = new Vector3(Under.R, Under.G, Under.B) * 255f;
            Vector3 inside = Over(under, fill, fill.A * opacity);
            AssertPixel(picture, 320, 180, inside, "the middle");
            AssertPixel(picture, 414, 180, Over(inside, outline, outline.A * opacity), "the outline");
        }

        [Test]
        public void ATranslucentFillOfABorderedRectangleShowsTheBorderThroughIt([Values(1f, 0.5f)] float opacity)
        {
            var fill = new Colour4(0.9f, 0.1f, 0.1f, 0.5f);
            var edge = new Colour4(0.1f, 0.2f, 0.9f, 0.8f);
            var picture = Drawn(opacity, r => r.DrawBorderedRectangle(new RectangleF(100f, 50f, 100f, 100f), fill, edge, 10f));

            var under = new Vector3(Under.R, Under.G, Under.B) * 255f;
            Vector3 border = Over(under, edge, edge.A * opacity);
            Vector3 inside = Over(border, fill, fill.A * opacity);
            AssertPixel(picture, 100, 100, border, "the left border");
            AssertPixel(picture, 109, 100, border, "the left border's last column");
            AssertPixel(picture, 110, 100, inside, "the first column inside");
            AssertPixel(picture, 189, 100, inside, "the last column inside");
            AssertPixel(picture, 190, 100, border, "the right border");
            AssertPixel(picture, 99, 100, under, "beside the rectangle");
            AssertPixel(picture, 200, 100, under, "past the rectangle");
        }

        // The rasterizer is the judge: the same two rectangles drawn as quads of their own, with edges on and beside the
        // middle of a pixel, which it rounds to 1/256 of a pixel.
        [Test]
        public void ABordersHardEdgeFallsOnTheSamePixelsAsAQuads([Values(0f, 0.25f, 0.499f, 0.5f, 0.501f, 0.75f)] float past)
        {
            var fill = new Colour4(0.8f, 0.2f, 0.4f);
            var edge = new Colour4(0.2f, 0.4f, 0.8f);
            float left = 100f + past, top = 50f + past;
            var quads = Drawn(1f, r =>
            {
                r.DrawQuad(Quad.FromRectangle(left, top, 100f, 80f), edge);
                r.DrawQuad(Quad.FromRectangle(left + 10f, top, 80f, 80f), fill);
            });

            var one = Drawn(1f, r => r.DrawBorderedRectangle(new RectangleF(left, top, 100f, 80f), fill, edge, 10f));

            Assert.That(one, Is.EqualTo(quads));
        }

        [Test]
        public void ATitleIsSplitAtItsDashOnlyWhereBothHalvesFit()
        {
            var hud = new ScoreHUDDrawable(new ScoreProcessor(), skins)
            {
                SongTitle = "Camellia - Ghost Of The Machine Extended Mix",
                SideRoom = 180f
            };

            renderer!.Begin(target!.Framebuffer);
            hud.Draw(renderer);
            renderer.End(present: false);
            device!.WaitForIdle();

            // The song alone is wider than the room, so the line holds more than the artist.
            Assert.That(hud.TitleShown, Does.StartWith("Camellia - "));
        }

        [Test]
        public void NoLineOfATitleEndsInTheDashBetweenArtistAndSong()
        {
            // Some of these rooms hold the artist and the dash, but not the first word of the song as well.
            bool artistAlone = false;
            for (float room = 100f; room <= 240f; room += 4f)
            {
                var hud = new ScoreHUDDrawable(new ScoreProcessor(), skins)
                {
                    SongTitle = "A long artist name - Extraordinarily long song title",
                    SideRoom = room
                };

                renderer!.Begin(target!.Framebuffer);
                hud.Draw(renderer);
                renderer.End(present: false);
                device!.WaitForIdle();

                Assert.That(hud.TitleShown, Does.Not.Match("[- ]$"), $"room {room}");
                artistAlone |= hud.TitleShown == "A long artist name";
            }

            Assert.That(artistAlone, "one of the rooms holds the artist and not the first word of the song");
        }

        [Test]
        public void TheHudStaysBesideTheLanes()
        {
            // What a 14K+2 playfield leaves free on each side of a 1280x720 window.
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
