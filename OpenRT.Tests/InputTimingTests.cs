using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class InputTimingTests
    {
        [Test]
        public void AnInputIsTimedWhenItHappenedNotWhenItWasProcessed()
        {
            // Stamped 3 ms before the frame: 3 ms of chart time at 1x, 4.5 ms at 1.5x.
            Assert.That(InputTiming.EventChartTime(1000.0, 1.0, 500.0, 497.0), Is.EqualTo(997.0).Within(1e-9));
            Assert.That(InputTiming.EventChartTime(1000.0, 1.5, 500.0, 497.0), Is.EqualTo(995.5).Within(1e-9));
        }

        [Test]
        public void AnInputStampedAfterTheFrameCountsAsTheFrame()
        {
            Assert.That(InputTiming.EventChartTime(1000.0, 1.0, 500.0, 502.0), Is.EqualTo(1000.0));
        }

        [Test]
        public void OffsetsScaleWithThePlaybackRate()
        {
            Assert.That(InputTiming.JudgementOffset(10.0, 1.5), Is.EqualTo(15.0).Within(1e-9));
            Assert.That(InputTiming.RenderOffset(10.0, -4.0, 1.5), Is.EqualTo(9.0).Within(1e-9));
            Assert.That(InputTiming.ReleaseJudgementOffset(10.0, 20.0, 1.5), Is.EqualTo(45.0).Within(1e-9));
        }

        private static (PlayfieldDrawable Playfield, ScoreProcessor Scores, BeatmapDifficulty Difficulty) Playfield(params int[] noteTimes)
        {
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new AudioManager(), scores);
            var diff = new BeatmapDifficulty();
            foreach (var t in noteTimes) diff.Notes.Add(new HitNote { Key = "a", StartTime = ChartTime.FromMilliseconds(t), TypeString = "tap" });
            playfield.LoadDifficulty(diff);
            return (playfield, scores, diff);
        }

        [Test]
        public void APressIsJudgedAtTheTimeItIsGiven()
        {
            var (playfield, scores, _) = Playfield(1000);

            playfield.HandleKeyDown("a", 1003.0);

            Assert.That(scores.Judgments.Single().TimeOffset, Is.EqualTo(3.0).Within(1e-9));
        }

        [Test]
        public void AKeyHeldDownDoesNotHitTheNextNote()
        {
            var (playfield, _, diff) = Playfield(1000, 1100);

            playfield.HandleKeyDown("a", 1000.0);
            playfield.HandleKeyDown("a", 1100.0); // auto-repeat while held
            Assert.That(diff.Notes[1].Hit, Is.False);

            playfield.HandleKeyUp("a", 1050.0);
            playfield.HandleKeyDown("a", 1100.0);
            Assert.That(diff.Notes[1].Hit, Is.True);
        }

        [Test]
        public void AHitLightsItsKeyInTheNoteRingColourAndAMissDoesNot()
        {
            var skins = new SkinManager("TestSkins");
            skins.HitGlowIntensity.Value = 80f;
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, new AudioManager(), scores);
            var diff = new BeatmapDifficulty();
            foreach (int t in new[] { 1000, 2000 }) diff.Notes.Add(new HitNote { Key = "a", StartTime = ChartTime.FromMilliseconds(t), TypeString = "tap" });
            playfield.LoadDifficulty(diff);

            playfield.HandleKeyDown("a", 1000.0);
            var glow = playfield.Keyboard.Keys["A"].HitGlow;
            Assert.That(glow, Is.Not.Null, "a hit starts a glow on the note's key");
            Assert.That(glow!.Colour, Is.EqualTo(NoteColours.TapRing(skins.CurrentSkin.Value.Colors, "a", null, null)));

            playfield.Keyboard.ClearHitGlows();
            playfield.Update(2000.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 1.0);
            Assert.That(diff.Notes[1].Missed, Is.True);
            Assert.That(playfield.Keyboard.Keys["A"].HitGlow, Is.Null, "a miss starts no glow");
        }

        [Test]
        public void ReleasingAllKeysLetsTheNextPressCount()
        {
            var (playfield, _, diff) = Playfield(1000, 1100);

            playfield.HandleKeyDown("a", 1000.0);
            playfield.ReleaseAllKeys(1050.0);
            playfield.HandleKeyDown("a", 1100.0);

            Assert.That(diff.Notes[1].Hit, Is.True);
        }

        [Test]
        public void TheMissCheckUsesTheAudioOffset()
        {
            var (playfield, scores, diff) = Playfield(1000);
            // A play settles what is overdue this far behind its clock.
            double deadline = 1000.0 + scores.WindowMiss + InputTiming.LateInputMs;
            playfield.JudgementOffsetMs = 50.0;

            playfield.Update(deadline + 40.0, 1.0);
            Assert.That(diff.Notes[0].Missed, Is.False, "40 ms past the deadline on the clock is 10 ms before it after the offset");

            playfield.Update(deadline + 60.0, 1.0);
            Assert.That(diff.Notes[0].Missed, Is.True);
        }
    }
}
