using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    /// <summary>How the playfield treats keys and judgments while a typing section is open.</summary>
    [TestFixture]
    public class TypingPlayfieldTests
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
            chart = new BeatmapDifficulty { Name = "Typing" };
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(3000), TypeString = "tap" });
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(8000), TypeString = "tap" });
            chart.TypingSections.Add(new TypingSection { Text = "hi", StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(4000) });
            playfield.LoadDifficulty(chart);
        }

        [TearDown]
        public void TearDown() => playfield.Dispose();

        [Test]
        public void AKeyPressedInsideASectionJudgesNoNoteAndMakesNoStrayKeystrokeSound()
        {
            playfield.HandleKeyDown("A", 3000);

            Assert.That(chart.Notes[0].Hit, Is.False);
            Assert.That(scores.Judgments, Is.Empty);
            Assert.That(samples.Played, Is.Empty);
        }

        [Test]
        public void ATypedCharacterPlaysTheKeystrokeSoundOnlyOnce()
        {
            playfield.HandleKeyDown("H", 2500);
            playfield.HandleText('h', 2500);

            Assert.That(samples.Count("typesound"), Is.EqualTo(1));
        }

        [Test]
        public void AKeyPressedOutsideASectionStillJudgesNotesAndMakesTheStrayKeystrokeSound()
        {
            playfield.HandleKeyDown("A", 8000);
            playfield.HandleKeyDown("Z", 8100);

            Assert.That(chart.Notes[1].Hit, Is.True);
            Assert.That(samples.Played.Where(p => p.Key == "typesound").Select(p => p.Volume), Is.EqualTo(new[] { 0.6f }));
        }

        [Test]
        public void AKeyPressedAfterTheSectionIsCompleteJudgesNotesAgain()
        {
            playfield.HandleText('h', 2500);
            playfield.HandleText('i', 2600);
            playfield.HandleKeyUp("A", 2700);

            playfield.HandleKeyDown("A", 3000);

            Assert.That(chart.Notes[0].Hit, Is.True);
        }

        [Test]
        public void ACharacterBeforeTheSectionStartsIsNotTyped()
        {
            playfield.HandleText('h', 1999);

            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo(""));
        }

        [Test]
        public void BackspaceRemovesTheLastTypedCharacter()
        {
            playfield.HandleText('h', 2500);
            playfield.HandleText('x', 2600);

            playfield.HandleBackspace(2700);

            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("h"));
        }

        [Test]
        public void TheClockPassingTheEndTimesTheSectionOut()
        {
            playfield.Update(4000 + InputTiming.LateInputMs, 16);

            Assert.That(scores.Judgments.Single(j => j.IsTyping).Result, Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void SectionsAreJudgedOnTheAudioOffsetClockAndTheVisualOffsetDoesNotMoveTheTimeout()
        {
            playfield.JudgementOffsetMs = 100;
            playfield.RenderOffsetMs = 130;

            playfield.Update(4099 + InputTiming.LateInputMs, 16);
            Assert.That(scores.Judgments.Where(j => j.IsTyping), Is.Empty);

            playfield.Update(4100 + InputTiming.LateInputMs, 16);
            Assert.That(scores.Judgments.Count(j => j.IsTyping), Is.EqualTo(1));
        }

        [Test]
        public void AnInputTimeMeetsASectionAsItIsWithoutTheVisualOffset()
        {
            playfield.JudgementOffsetMs = 100;
            playfield.RenderOffsetMs = 130;

            playfield.HandleText('h', 1999.9);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo(""));

            playfield.HandleText('h', 2000);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("h"));
        }

        [TestCase(50.0, 4000.0)]
        [TestCase(-50.0, 1999.0)]
        public void AnOnTimePressOfANoteAtTheEdgeOfASectionJudgesTheNoteWhateverTheVisualOffset(double visualOffset, double noteTime)
        {
            var edge = new BeatmapDifficulty { Name = "Edge" };
            edge.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(noteTime), TypeString = "tap" });
            edge.TypingSections.Add(new TypingSection { Text = "hi", StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(4000) });
            playfield.LoadDifficulty(edge);
            playfield.RenderOffsetMs = visualOffset;

            playfield.HandleKeyDown("A", noteTime);

            Assert.That(edge.Notes[0].Hit, Is.True);
        }

        [Test]
        public void EndingThePlayJudgesAnOpenSection()
        {
            playfield.HandleText('h', 2500);

            playfield.MissUnjudged(3500);

            var typing = scores.Judgments.Single(j => j.IsTyping);
            Assert.That(typing.Result, Is.EqualTo(HitResult.Bad));
            Assert.That(typing.Time, Is.EqualTo(3500));
        }

        [Test]
        public void ATypingJudgmentMakesNoHitsoundAndNoComboBreakSoundButTheRuleSeesIt()
        {
            var comboChart = new BeatmapDifficulty { Name = "ComboBreak" };
            comboChart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(8000), TypeString = "tap" });
            comboChart.TypingSections.Add(new TypingSection { Text = "hi", StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(4000) });
            playfield.LoadDifficulty(comboChart);

            for (int i = 0; i < 25; i++) scores.ApplyJudgment(HitResult.Perfect, 5.0, 100 + i, "A");
            samples.Played.Clear();

            playfield.Update(4000 + InputTiming.LateInputMs, 16);
            Assert.That(scores.Combo, Is.EqualTo(0));
            Assert.That(samples.Played, Is.Empty, "the typing miss broke a combo of 25 silently");

            // The rule saw the typing miss end the combo, so this miss ends nothing and stays silent too. Had the typing
            // judgment been hidden from it, this miss would end the combo of 25 and play the sound.
            playfield.Update(9000, 16);
            Assert.That(comboChart.Notes.All(n => n.Missed), Is.True);
            Assert.That(samples.Count("combobreak"), Is.EqualTo(0));
        }

        [Test]
        public void ATypingJudgmentIsNotATickOnTheUrBarNorAPopup()
        {
            playfield.HandleText('h', 2500);
            playfield.HandleText('i', 2600);

            Assert.That(scores.Judgments.Single().IsTyping, Is.True);
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(0));
            Assert.That(playfield.PopupCount, Is.EqualTo(0));
            Assert.That(playfield.TopJudgmentResult, Is.Null);
            Assert.That(samples.Count("hitsound"), Is.EqualTo(0));
        }

        [Test]
        public void FlushClearsWhatWasTypedAndJudged()
        {
            playfield.HandleText('h', 2500);
            playfield.HandleText('i', 2600);
            Assert.That(playfield.Typing.Sections[0].Progress.IsJudged, Is.True);

            playfield.Flush();

            Assert.That(playfield.Typing.Sections[0].Progress, Is.EqualTo(OpenRT.Gameplay.Typing.TypingProgress.Empty));
            Assert.That(scores.Judgments, Is.Empty);
            playfield.HandleText('h', 2500);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("h"), "the section plays again");
        }

        [Test]
        public void LoadingAnotherChartReplacesTheSections()
        {
            playfield.LoadDifficulty(new BeatmapDifficulty { Name = "Plain" });

            Assert.That(playfield.Typing.Sections, Is.Empty);
        }
    }
}
