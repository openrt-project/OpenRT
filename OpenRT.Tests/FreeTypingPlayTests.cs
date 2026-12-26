using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    /// <summary>The free typing box: when it may open, what it takes while open, and what clears it.</summary>
    [TestFixture]
    public class FreeTypingPlayTests
    {
        private ScoreProcessor scores = null!;
        private RecordingSamplePlayer samples = null!;
        private PlayfieldDrawable playfield = null!;
        private BeatmapDifficulty chart = null!;

        [SetUp]
        public void SetUp()
        {
            scores = new ScoreProcessor();
            samples = new RecordingSamplePlayer();
            playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), samples, scores);
            chart = new BeatmapDifficulty { Name = "Free typing" };
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(8000), TypeString = "tap" });
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(9000), TypeString = "tap" });
            chart.TypingSections.Add(new TypingSection { Text = "hi", StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(4000) });
            playfield.LoadDifficulty(chart);
        }

        [TearDown]
        public void TearDown() => playfield.Dispose();

        private FreeTypingPlay Box => playfield.Typing.Free;

        private void Type(string characters, double time)
        {
            foreach (char c in characters) playfield.HandleText(c, time);
        }

        // ---------------------------------------------------------------- opening and closing

        [Test]
        public void TheBoxStartsClosedAndEmpty()
        {
            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));
        }

        [Test]
        public void TheKeyOpensTheBoxAndASecondPressClosesItAndClearsTheText()
        {
            Assert.That(playfield.ToggleFreeTyping(500), Is.True);
            Type("hey", 600);
            Assert.That(Box.State, Is.EqualTo(new FreeTypingState(true, "hey")));

            Assert.That(playfield.ToggleFreeTyping(700), Is.True);
            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));

            playfield.ToggleFreeTyping(800);
            Assert.That(Box.State, Is.EqualTo(new FreeTypingState(true, "")));
        }

        [Test]
        public void TheBoxDoesNotOpenInsideATypingSection()
        {
            Assert.That(playfield.ToggleFreeTyping(2000), Is.False);
            Assert.That(playfield.ToggleFreeTyping(3999), Is.False);
            Assert.That(Box.IsOpen, Is.False);
        }

        [Test]
        public void TheBoxDoesNotOpenInTheHalfSecondAfterASectionTimesOut()
        {
            Assert.That(playfield.ToggleFreeTyping(4000), Is.False);
            Assert.That(playfield.ToggleFreeTyping(4499.9), Is.False);

            Assert.That(playfield.ToggleFreeTyping(4500), Is.True);
        }

        [TestCase(1.5, 4749.9, 4750.0)]
        [TestCase(2.0, 4999.9, 5000.0)]
        [TestCase(0.5, 4249.9, 4250.0)]
        public void TheQuietTimeAfterASectionIsRealMillisecondsWhateverThePlaybackRate(double rate, double stillShut, double open)
        {
            playfield.PlaybackRate = rate;

            Assert.That(playfield.ToggleFreeTyping(stillShut), Is.False, "500 real ms of chart time at this rate has not passed");
            Assert.That(playfield.ToggleFreeTyping(open), Is.True);
        }

        [Test]
        public void TheHalfSecondCountsFromTheMomentASectionIsTypedInFull()
        {
            playfield.HandleText('h', 2500);
            playfield.HandleText('i', 2600);

            Assert.That(playfield.ToggleFreeTyping(3000), Is.False);
            Assert.That(playfield.ToggleFreeTyping(3099.9), Is.False);
            Assert.That(playfield.ToggleFreeTyping(3100), Is.True);
        }

        [Test]
        public void TheBoxOpensBeforeASectionAndInAChartWithNone()
        {
            Assert.That(playfield.ToggleFreeTyping(1999), Is.True);

            chart.TypingSections.Clear();
            playfield.LoadDifficulty(chart);

            Assert.That(playfield.ToggleFreeTyping(3000), Is.True);
        }

        [Test]
        public void ASectionThatStartsClosesAnOpenBoxAndLosesItsText()
        {
            playfield.ToggleFreeTyping(1000);
            Type("draft", 1500);

            playfield.Typing.Advance(2000);

            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));
        }

        [Test]
        public void ACharacterTypedAsASectionStartsGoesToTheSectionAndTheBoxIsGone()
        {
            playfield.ToggleFreeTyping(1000);
            Type("draft", 1500);

            playfield.HandleText('h', 2000);

            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));
            Assert.That(playfield.Typing.Sections.Single().Progress.Typed, Is.EqualTo("h"));
        }

        [Test]
        public void ARetryOrANewPlayClearsAnOpenBox()
        {
            playfield.ToggleFreeTyping(1000);
            Type("draft", 1500);

            playfield.Flush();

            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));
        }

        [Test]
        public void TheBoxIsNotScored()
        {
            playfield.ToggleFreeTyping(1000);
            Type("anything at all", 1500);
            playfield.HandleBackspace(1600);
            playfield.ToggleFreeTyping(1700);

            Assert.That(scores.Judgments, Is.Empty);
        }

        // ---------------------------------------------------------------- what the box takes

        [Test]
        public void ACharacterIsTypedOnlyWhileTheBoxIsOpen()
        {
            Type("lost", 500);
            Assert.That(Box.State.Text, Is.Empty);
            Assert.That(samples.Played, Is.Empty);

            playfield.ToggleFreeTyping(600);
            Type("kept", 700);

            Assert.That(Box.State.Text, Is.EqualTo("kept"));
        }

        [Test]
        public void EveryCharacterPlaysTheTypingSoundOnce()
        {
            playfield.ToggleFreeTyping(600);
            Type("abc", 700);

            Assert.That(samples.Played, Is.EqualTo(Enumerable.Repeat((TypingPlay.TypeSample, 1.0f), 3)));
        }

        [Test]
        public void BackspaceRemovesTheLastCharacterSilentlyAndStopsAtEmpty()
        {
            playfield.ToggleFreeTyping(600);
            Type("ab", 700);
            samples.Played.Clear();

            playfield.HandleBackspace(800);
            Assert.That(Box.State.Text, Is.EqualTo("a"));
            playfield.HandleBackspace(900);
            playfield.HandleBackspace(1000);

            Assert.That(Box.State, Is.EqualTo(new FreeTypingState(true, "")));
            Assert.That(samples.Played, Is.Empty);
        }

        [Test]
        public void BackspaceWhileClosedDoesNothing()
        {
            playfield.HandleBackspace(800);

            Assert.That(Box.State, Is.EqualTo(FreeTypingState.Closed));
        }

        [Test]
        public void ControlCharactersAndHalvesOfASurrogatePairAreDroppedButSpacesAndAccentsAreKept()
        {
            playfield.ToggleFreeTyping(600);
            Type("a\tb\n é\uD83D", 700);

            Assert.That(Box.State.Text, Is.EqualTo("ab é"));
        }

        [Test]
        public void TheTextHasNoLengthLimit()
        {
            playfield.ToggleFreeTyping(600);
            Type(new string('x', 5000), 700);

            Assert.That(Box.State.Text, Has.Length.EqualTo(5000));
        }

        // ---------------------------------------------------------------- keys while open

        [Test]
        public void KeysPressedWhileOpenHitNoNotesAndMakeNoStrayKeystrokeSound()
        {
            playfield.ToggleFreeTyping(7900);

            playfield.HandleKeyDown("A", 8000);

            Assert.That(chart.Notes[0].Hit, Is.False);
            // The typing section timed out on the way; no note was judged.
            Assert.That(scores.Judgments.Where(j => !j.IsTyping), Is.Empty);
            Assert.That(samples.Played, Is.Empty);
        }

        [Test]
        public void KeysPressedWhileClosedHitNotesAsUsual()
        {
            playfield.ToggleFreeTyping(7900);
            playfield.ToggleFreeTyping(7950);

            playfield.HandleKeyDown("A", 8000);

            Assert.That(chart.Notes[0].Hit, Is.True);
        }

        [Test]
        public void ACharacterTypedWhileOpenHitsNoNote()
        {
            playfield.ToggleFreeTyping(7900);
            playfield.HandleKeyDown("A", 8000);
            playfield.HandleText('a', 8000);

            Assert.That(chart.Notes[0].Hit, Is.False);
            Assert.That(Box.State.Text, Is.EqualTo("a"));
        }

        private (PlayfieldDrawable Playfield, BeatmapDifficulty Chart) PlayfieldWithAHoldLetGoDuringAPause()
        {
            var holds = new PlayfieldDrawable(new SkinManager("TestSkins"), samples, scores);
            var holdChart = new BeatmapDifficulty { Name = "Hold" };
            holdChart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(3000), TypeString = "hold" });
            holds.LoadDifficulty(holdChart);
            holds.HandleKeyDown("A", 1000.0);
            holds.PauseHolds(1500.0);
            holds.HandleKeyUp("A", 1500.0);
            holds.ResumeHolds();
            return (holds, holdChart);
        }

        [Test]
        public void AKeyPressedAgainWhileTheBoxIsOpenDoesNotResumeAHoldLetGoDuringAPause()
        {
            var (holds, holdChart) = PlayfieldWithAHoldLetGoDuringAPause();
            holds.ToggleFreeTyping(1550.0);

            holds.HandleKeyDown("A", 1600.0);
            holds.Update(1500.0 + scores.WindowMiss + 1.0 + InputTiming.LateInputMs, 16.0);

            Assert.That(holdChart.Notes[0].Holding, Is.False);
            Assert.That(scores.CountMiss, Is.EqualTo(1), "settled as a hold not pressed again: a miss, as without the box");
            holds.Dispose();
        }

        [Test]
        public void AKeyPressedAgainWhileTheBoxIsClosedStillResumesTheHold()
        {
            var (holds, holdChart) = PlayfieldWithAHoldLetGoDuringAPause();

            holds.HandleKeyDown("A", 1600.0);
            holds.Update(1500.0 + scores.WindowMiss + 1.0, 16.0);

            Assert.That(holdChart.Notes[0].Holding, Is.True);
            Assert.That(scores.CountMiss, Is.EqualTo(0));
            holds.Dispose();
        }

        [Test]
        public void KeysStillLightWhileTheBoxIsOpen()
        {
            playfield.ToggleFreeTyping(7900);

            playfield.HandleKeyDown("A", 8000);

            Assert.That(playfield.Keyboard.Keys["A"].IsPressed, Is.True);
        }
    }
}
