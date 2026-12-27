using System;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;

namespace OpenRT.Tests.Gameplay
{
    // The judgment settings in Mania: where the word that rates a hit stands, how large it is and which words are left out.
    public partial class VsrgPlayfieldFrameTests
    {
        // Long after the receptor's light has gone out, while the judgment still shows.
        private const double JudgmentShownMs = 200.0;

        private VsrgPlayfieldDrawable Lanes(int keys = 4, bool upscroll = false)
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor()) { ShowHud = false, Upscroll = upscroll };
            playfield.LoadDifficulty(new BeatmapDifficulty { Name = "Judged", KeyCount = keys });
            return playfield;
        }

        private RgbaPixel[] Judged(HitResult result, int column = 0, int keys = 4, bool upscroll = false)
        {
            var playfield = Lanes(keys, upscroll);
            playfield.TriggerPreviewFeedback((byte)column, result, 0.0);
            return Picture(playfield, JudgmentShownMs);
        }

        private RgbaPixel[] Unjudged(int keys = 4, bool upscroll = false) => Picture(Lanes(keys, upscroll), JudgmentShownMs);

        private (int Left, int Top, int Right, int Bottom) Word(HitResult result = HitResult.Great, int column = 0) =>
            Difference(Unjudged(), Judged(result, column));

        [Test]
        public void ALargerJudgmentIsDrawnLargerAndStaysOffTheCombo()
        {
            var usual = Word();
            skins.JudgmentSize.Value = 200f;

            var large = Word();

            Assert.Multiple(() =>
            {
                Assert.That(large.Right - large.Left, Is.EqualTo((usual.Right - usual.Left) * 2).Within(6));
                Assert.That(large.Bottom - large.Top, Is.EqualTo((usual.Bottom - usual.Top) * 2).Within(4));
                Assert.That(large.Bottom, Is.LessThanOrEqualTo(usual.Bottom + 1), "no closer to the combo");
            });
        }

        [Test]
        public void TheJudgmentOffsetsMoveTheWordByPixelsOfThe1080pCanvas()
        {
            var usual = Word();
            skins.JudgmentOffsetX.Value = 300f;
            skins.JudgmentOffsetY.Value = 90f;

            var moved = Word();

            // The frame is a third of the canvas.
            Assert.Multiple(() =>
            {
                Assert.That(moved.Left - usual.Left, Is.EqualTo(100).Within(1));
                Assert.That(moved.Top - usual.Top, Is.EqualTo(30).Within(1));
            });
        }

        [TestCase(HitResult.Marvelous, false, false, false)]
        [TestCase(HitResult.Marvelous, true, false, true)]
        [TestCase(HitResult.Marvelous, true, true, false)]
        [TestCase(HitResult.Perfect, false, false, true)]
        [TestCase(HitResult.Perfect, false, true, false)]
        [TestCase(HitResult.Great, false, true, true)]
        [TestCase(HitResult.Miss, false, true, true)]
        public void TheSettingsChooseWhichJudgmentsAreSaid(HitResult result, bool showMarvelous, bool hidePerfect, bool said)
        {
            skins.ShowMarvelousJudgments.Value = showMarvelous;
            skins.HidePerfectJudgments.Value = hidePerfect;

            foreach (JudgmentPosition position in Enum.GetValues<JudgmentPosition>())
            {
                skins.JudgmentPosition.Value = position;

                Assert.That(Judged(result), said ? Is.Not.EqualTo(Unjudged()) : Is.EqualTo(Unjudged()), $"{position}");
            }
        }

        [Test]
        public void MarvelousIsSaidByDefault() =>
            Assert.That(Judged(HitResult.Marvelous), Is.Not.EqualTo(Unjudged()));

        [Test]
        public void OnEachNoteThePopupStandsInItsLaneOnTheSideTheNotesComeFrom(
            [Values(1, 4, 7, 10, 18)] int keys,
            [Values] bool upscroll,
            [Values(100f, 200f)] float size)
        {
            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            skins.JudgmentSize.Value = size;
            int judged = keys - 1;
            var playfield = Lanes(keys, upscroll);
            var bare = Picture(playfield, JudgmentShownMs);
            playfield.TriggerPreviewFeedback((byte)judged, HitResult.Perfect, 0.0);

            var box = Difference(bare, Picture(playfield, JudgmentShownMs));

            var layout = playfield.Layout;
            var column = layout.GetColumnByLogicalIndex(judged);
            Assert.Multiple(() =>
            {
                Assert.That((box.Left + box.Right) * 0.5f, Is.EqualTo(column.CenterX).Within(2f));
                Assert.That(box.Right - box.Left, Is.LessThanOrEqualTo(column.Width * MathF.Max(1f, size / 100f) + 1f));
                if (upscroll) Assert.That(box.Top, Is.GreaterThan(layout.ReceptorY));
                else Assert.That(box.Bottom, Is.LessThan(layout.ReceptorY));
            });
        }

        [Test]
        public void JudgmentSizeEnlargesAPopupThatFillsItsLane([Values(7, 10, 18)] int keys)
        {
            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            int WidthAt(float size)
            {
                skins.JudgmentSize.Value = size;
                var box = Difference(Unjudged(keys), Judged(HitResult.Marvelous, keys / 2, keys));
                return box.Right - box.Left;
            }

            int usual = WidthAt(100f);

            Assert.That(WidthAt(200f), Is.EqualTo(usual * 2).Within(6));
        }

        [Test]
        public void APopupGrowsWithJudgmentSizeAndIsNotMovedByTheOffsets()
        {
            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            skins.JudgmentSize.Value = 50f;
            var small = Word(HitResult.Bad);
            skins.JudgmentSize.Value = 100f;
            var usual = Judged(HitResult.Bad);
            var box = Difference(Unjudged(), usual);
            skins.JudgmentOffsetX.Value = 300f;
            skins.JudgmentOffsetY.Value = 90f;

            Assert.Multiple(() =>
            {
                Assert.That(box.Bottom - box.Top, Is.GreaterThan(small.Bottom - small.Top));
                Assert.That(Judged(HitResult.Bad), Is.EqualTo(usual));
            });
        }

        [Test]
        public void AChangedSettingShowsInTheJudgmentOnScreen([Values] JudgmentPosition position)
        {
            skins.JudgmentPosition.Value = position;
            var playfield = Lanes();
            playfield.TriggerPreviewFeedback(0, HitResult.Perfect, 0.0);
            var before = Picture(playfield, JudgmentShownMs);

            skins.HidePerfectJudgments.Value = true;

            Assert.That((Picture(playfield, JudgmentShownMs), before), Is.Not.EqualTo((before, before)));
            Assert.That(Picture(playfield, JudgmentShownMs), Is.EqualTo(Unjudged()));
        }

        [Test]
        public void TheRoomTheLanesTakeHoldsAMovedAndEnlargedJudgment()
        {
            var playfield = Lanes();
            var usual = playfield.ExtentFor(1920, 1080);
            skins.JudgmentOffsetX.Value = 500f;
            skins.JudgmentSize.Value = 200f;

            var moved = playfield.ExtentFor(1920, 1080);

            Assert.That((moved.Left, moved.Right), Is.EqualTo((usual.Left, usual.Middle + 500f + 260f)));
        }

        [Test]
        public void TheRoomTheLanesTakeHoldsAnEnlargedPopupOfAnOuterLane()
        {
            var playfield = Lanes(18);
            skins.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            skins.JudgmentSize.Value = 200f;

            var room = playfield.ExtentFor(1920, 1080);

            // At 200 % a popup may be twice as wide as its lane, half a lane past it on each side.
            var columns = playfield.Layout.VisualColumns;
            Assert.That(room.Left, Is.LessThanOrEqualTo(columns[0].CenterX - columns[0].Width));
            Assert.That(room.Right, Is.GreaterThanOrEqualTo(columns[^1].CenterX + columns[^1].Width));
        }

        [Test]
        public void AShownJudgmentIsDrawnWithoutAllocating([Values] JudgmentPosition position)
        {
            skins.JudgmentPosition.Value = position;
            skins.JudgmentSize.Value = 150f;
            var playfield = Lanes(7);
            var judged = Lanes(7);
            HitResult[] results = { HitResult.Perfect, HitResult.Great, HitResult.Good, HitResult.Bad, HitResult.Miss };
            for (int column = 0; column < 7; column++)
                judged.TriggerPreviewFeedback((byte)column, results[column % results.Length], 0.0);

            long Leanest(VsrgPlayfieldDrawable drawn)
            {
                long least = long.MaxValue;
                // The runtime allocates once or twice while it is still compiling the calls, so the leanest frame counts.
                for (int frame = 0; frame < 60; frame++)
                {
                    if (frame % 10 == 9) Thread.Sleep(50);
                    renderer!.Begin(target!.Framebuffer);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    drawn.Draw(renderer, JudgmentShownMs);
                    least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
                    renderer.End(present: false);
                    device!.WaitForIdle();
                }
                return least;
            }

            Assert.That(Leanest(judged), Is.EqualTo(Leanest(playfield)));
        }
    }
}
