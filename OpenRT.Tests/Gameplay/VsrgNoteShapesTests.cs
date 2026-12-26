using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Kit;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>The sizes of round, diamond and arrow notes against their lanes, on the playfield and in the preview.</summary>
    [TestFixture]
    public class VsrgNoteShapesTests
    {
        private const float DefaultHeight = 28f;

        private static readonly string[] Shapes = { "circle", "diamond", "arrow" };

        // Every key count without scratch lanes, and the usual keymodes with them.
        private static IEnumerable<KeymodeKey> Keymodes() =>
            Enumerable.Range(1, 18).Select(count => KeymodeKey.Vsrg(count))
                .Concat(new[] { "5K+1", "7K+1", "10K+2", "14K+2" }.Select(VsrgSkinData.ParseKeymodeLabel));

        private static VsrgPlayfieldLayout LayoutOf(
            KeymodeKey keymode, int width, int height, string shape, float noteHeight = DefaultHeight, float columnWidth = 96f) =>
            VsrgPlayfieldLayout.Compute(
                width, height, keymode.KeyCount, keymode.ScratchMask,
                baseNoteHeight: noteHeight, baseColumnWidth: columnWidth, noteShape: shape);

        private static float SizeIn(VsrgPlayfieldLayout layout, VsrgColumnRect column, string shape, float noteHeight = DefaultHeight) =>
            VsrgNoteShapes.Diameter(shape, column.Width, layout.NormalColumnWidth, noteHeight);

        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(1024, 768)]
        [TestCase(3840, 2160)]
        public void AtTheDefaultNoteHeightAShapeFillsItsLane(int width, int height)
        {
            foreach (var keymode in Keymodes())
            {
                foreach (string shape in Shapes)
                {
                    var layout = LayoutOf(keymode, width, height, shape);
                    foreach (var column in layout.VisualColumns)
                    {
                        float size = SizeIn(layout, column, shape);
                        string what = $"{keymode.Label} {shape} lane {column.VisualIndex}";
                        if (column.IsScratch)
                        {
                            float normal = SizeIn(layout, layout.VisualColumns.First(c => !c.IsScratch), shape);
                            Assert.That(size, Is.InRange(normal, normal * 1.151f), what);
                            Assert.That(size, Is.LessThan(column.Width), what);
                        }
                        else
                        {
                            Assert.That(size / column.Width, Is.InRange(0.92f, 0.951f), what);
                        }
                    }
                }
            }
        }

        [TestCaseSource(nameof(Shapes))]
        public void OtherNoteHeightsScaleAShapeInProportionAndNeverPastItsLane(string shape)
        {
            float atDefault = VsrgNoteShapes.Diameter(shape, 96f, 96f, DefaultHeight);
            Assert.That(VsrgNoteShapes.Diameter(shape, 96f, 96f, DefaultHeight / 2f), Is.EqualTo(atDefault / 2f).Within(0.001f));

            float previous = 0f;
            for (float noteHeight = VsrgSkinData.MinNoteHeight; noteHeight <= VsrgSkinData.MaxNoteHeight; noteHeight += 1f)
            {
                float size = VsrgNoteShapes.Diameter(shape, 96f, 96f, noteHeight);
                Assert.That(size, Is.InRange(previous, 96f), $"note height {noteHeight}");
                previous = size;
            }
            Assert.That(previous, Is.EqualTo(96f), "the largest note height fills the lane");
        }

        [Test]
        public void AShapeInALaneNarrowerThanTheSmallestSizeIsAsWideAsTheLane()
        {
            Assert.That(VsrgNoteShapes.Diameter("circle", 6f, 6f, DefaultHeight / 4f), Is.EqualTo(6f));
            Assert.That(VsrgNoteShapes.Diameter("circle", 20f, 20f, VsrgSkinData.MinNoteHeight), Is.EqualTo(8f));
        }

        [TestCase(1, "M")]
        [TestCase(2, "LR")]
        [TestCase(3, "LMR")]
        [TestCase(4, "LDUR")]
        [TestCase(5, "LDMUR")]
        [TestCase(6, "LDRLUR")]
        [TestCase(7, "LDRMLUR")]
        [TestCase(8, "LDURLDUR")]
        [TestCase(9, "LDURMLDUR")]
        [TestCase(10, "LDMURLDMUR")]
        [TestCase(11, "LDMURMLDMUR")]
        [TestCase(12, "LDRLURLDRLUR")]
        [TestCase(14, "LDRMLURLDRMLUR")]
        [TestCase(16, "LDURLDURLDURLDUR")]
        [TestCase(18, "LDURMLDURLDURMLDUR")]
        public void TheArrowOfALaneGoesByItsPlace(int lanes, string expected)
        {
            string drawn = string.Concat(Enumerable.Range(0, lanes).Select(position => VsrgNoteShapes.ArrowAt(position, lanes) switch
            {
                VsrgNoteForm.ArrowLeft => "L",
                VsrgNoteForm.ArrowDown => "D",
                VsrgNoteForm.ArrowUp => "U",
                VsrgNoteForm.ArrowRight => "R",
                VsrgNoteForm.ArrowMiddle => "M",
                _ => "?"
            }));

            Assert.That(drawn, Is.EqualTo(expected));
        }

        [Test]
        public void ArrowsStayWithTheirLanesAndAScratchLaneHasADisc(
            [Values] bool upscroll,
            [Values(ScratchSide.Left, ScratchSide.Right)] ScratchSide side)
        {
            var keymode = VsrgSkinData.ParseKeymodeLabel("7K+1");
            var layout = VsrgPlayfieldLayout.Compute(
                1920, 1080, keymode.KeyCount, keymode.ScratchMask, side, upscroll, noteShape: "arrow");

            var normal = layout.VisualColumns.Where(c => !c.IsScratch).Select(c => layout.FormOf(c)).ToArray();
            Assert.That(normal, Is.EqualTo(Enumerable.Range(0, 7).Select(p => VsrgNoteShapes.ArrowAt(p, 7)).ToArray()));
            Assert.That(layout.FormOf(layout.VisualColumns.Single(c => c.IsScratch)), Is.EqualTo(VsrgNoteForm.ArrowDisc));
        }

        [Test]
        public void TheLayoutKnowsHowTallItsNoteHeadsAre()
        {
            var keymode = VsrgSkinData.ParseKeymodeLabel("7K+1");
            var bars = LayoutOf(keymode, 1920, 1080, "bar");
            Assert.That(bars.NoteExtent, Is.EqualTo(bars.NoteHeight));

            var circles = LayoutOf(keymode, 1920, 1080, "circle");
            Assert.That(circles.NoteExtent, Is.EqualTo(circles.VisualColumns.Max(c => SizeIn(circles, c, "circle"))));
            Assert.That(circles.NoteHeight, Is.EqualTo(bars.NoteHeight));
            Assert.That(circles.ReceptorY, Is.EqualTo(bars.ReceptorY), "the judged line does not move");
        }

        [Test]
        public void SizesLeftToTheKeymodeCountTheLanesThatAreNotScratchLanes()
        {
            var keymode = VsrgSkinData.ParseKeymodeLabel("7K+1");

            var layout = VsrgPlayfieldLayout.Compute(
                1920, 1080, keymode.KeyCount, keymode.ScratchMask, baseNoteHeight: null, baseColumnWidth: null);

            Assert.That(layout.NormalColumnWidth, Is.EqualTo(112f), "seven lanes, not eight");
            Assert.That(layout.NoteHeight, Is.EqualTo(MathF.Round(28f * 112f / 96f)));
        }

        [TestCase(18)]
        [TestCase(14)]
        public void ManyLanesStayWithinTheirShareOfTheWindow(int keys)
        {
            var layout = VsrgPlayfieldLayout.Compute(1920, 1080, keys, baseNoteHeight: null, baseColumnWidth: null);

            Assert.That(layout.PlayfieldWidth, Is.LessThanOrEqualTo(1920 * 0.72f));
            Assert.That(layout.NormalColumnWidth, Is.LessThan(VsrgSkinData.BuiltInColumnWidth(keys)));
        }

        [Test]
        public void ATallShapeIsDrawnWhileAnyOfItIsOnScreen()
        {
            var layout = LayoutOf(KeymodeKey.Vsrg(4), 1920, 1080, "circle", columnWidth: VsrgSkinData.MaxColumnWidth);
            float size = SizeIn(layout, layout.VisualColumns[0], "circle");
            var chart = new BeatmapDifficulty { KeyCount = 4 };
            chart.Notes.Add(new HitNote { Column = 0, TypeString = "tap", StartTime = TimeSpan.FromSeconds(10) });
            var prepared = VsrgPreparedNotes.From(chart.Notes, VsrgScrollCurve.FromDifficulty(chart));

            // The note's centre is above the screen by less than half the note.
            float centre = size * -0.45f;
            double secondsAhead = (layout.ReceptorY - centre) / layout.ScrollPixelsPerSecond;
            long now = TimeSpan.FromSeconds(10 - secondsAhead).Ticks;

            bool placed = prepared.TryPlace(
                in prepared.Notes[0], layout, prepared.VisualSecondsAt(now), now, 1.0, null, new long[1], null, null,
                lightTakenAgain: false, out VsrgNotePlacement placement);

            Assert.That(placed, Is.True);
            Assert.That(placement.NoteY, Is.EqualTo(centre).Within(1f));
        }

        [Test]
        public void ThePreviewDrawsAShapeAndItsReceptorTheSameSizeInsideTheLane(
            [ValueSource(nameof(Shapes))] string shape,
            [Values("down", "up")] string scroll,
            [Values(VsrgSkinData.MinNoteHeight, DefaultHeight, VsrgSkinData.MaxNoteHeight)] float noteHeight)
        {
            var skin = VsrgSkinData.CreateDefault();
            skin.NoteShape = shape;
            skin.ScrollDirection = scroll;
            skin.NoteHeight = noteHeight;

            foreach (var keymode in Keymodes())
            {
                foreach (var area in new[] { new RectangleF(0f, 0f, 340f, 234f), new RectangleF(100f, 50f, 1400f, 232f) })
                {
                    var lanes = VsrgSkinDiagram.ComputeInteractiveLanes(skin, keymode, area);
                    float normalWidth = lanes.First(lane => !lane.IsScratch).LaneRect.Width;
                    foreach (var lane in lanes)
                    {
                        string what = $"{keymode.Label} lane {lane.VisualIndex} in {area.Width}";
                        float size = VsrgNoteShapes.Diameter(shape, lane.LaneRect.Width, normalWidth, noteHeight);
                        foreach (var box in new[] { lane.NoteRect, lane.ReceptorRect })
                        {
                            Assert.That(box.Width, Is.EqualTo(size).Within(0.001f), what);
                            Assert.That(box.Height, Is.EqualTo(size).Within(0.001f), what);
                            Assert.That(box.X, Is.GreaterThanOrEqualTo(lane.LaneRect.X - 0.001f), what);
                            Assert.That(box.Right, Is.LessThanOrEqualTo(lane.LaneRect.Right + 0.001f), what);
                            Assert.That(box.Y, Is.GreaterThanOrEqualTo(lane.LaneRect.Y), what);
                            Assert.That(box.Bottom, Is.LessThanOrEqualTo(lane.LaneRect.Bottom), what);
                        }
                        Assert.That(
                            lane.ReceptorRect.Y + lane.ReceptorRect.Height * 0.5f,
                            Is.EqualTo(lanes[0].ReceptorRect.Y + lanes[0].ReceptorRect.Height * 0.5f).Within(0.001f),
                            $"{what}: the receptors share a line");
                    }
                }
            }
        }
    }
}
