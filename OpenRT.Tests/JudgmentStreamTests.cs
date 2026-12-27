using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// The one stream of judgments at the top of the playfield: the newest one, a note's or a typing section's, replaces the other
    /// at once, on the render clock, whatever the settings show of its text.
    /// </summary>
    [TestFixture]
    public class JudgmentStreamTests
    {
        private const double Fade = 200.0;

        private PlayfieldDrawable playfield = null!;
        private ScoreProcessor scores = null!;
        private SkinManager skins = null!;
        private BeatmapDifficulty chart = null!;

        // The pure tests of the rule never start a playfield.
        [TearDown]
        public void TearDown() => playfield?.Dispose();

        private void Start(JudgmentPosition position = JudgmentPosition.TopOfPlayfield)
        {
            skins = new SkinManager("TestSkins");
            skins.JudgmentPosition.Value = position;
            scores = new ScoreProcessor();
            playfield = new PlayfieldDrawable(skins, new RecordingSamplePlayer(), scores);
            chart = new BeatmapDifficulty { Name = "Stream" };
            // The notes lie far past every clock these tests use, so the playfield's automatic miss check never judges them.
            chart.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(100_000), TypeString = "tap" });
            playfield.LoadDifficulty(chart);
            playfield.Typing.Load(new[]
            {
                new TypingSection { Text = "go", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(9000) }
            });
        }

        private void TypeSectionAt(double timeMs)
        {
            playfield.Typing.Type('g', timeMs);
            playfield.Typing.Type('o', timeMs);
        }

        private void JudgeNoteAt(double timeMs, HitResult result = HitResult.Good) =>
            scores.ApplyJudgment(result, 40.0, timeMs, "A", chart.Notes[0]);

        // What shows at one render moment: the typing popup, and the note indicator.
        private (bool TypingPopup, bool NoteIndicator) ShownAt(double renderMs)
        {
            double latestNote = playfield.LatestNoteJudgmentAtOrBefore(renderMs);
            var typing = TypingFade.Visibility(playfield.Typing.Sections, 0, renderMs, Fade, 1.0, latestNote);
            return (typing.JudgmentShows, playfield.TopJudgmentShowsAt(renderMs));
        }

        // ---------------------------------------------------------------- the rule

        [Test]
        public void ANoteJudgmentNewerThanTheTypingOneReplacesIt()
        {
            Assert.That(JudgmentStream.NoteReplacesTyping(1600, 1500), Is.True);
            Assert.That(JudgmentStream.TypingReplacesNote(1500, 1600), Is.False);
        }

        [Test]
        public void ATypingJudgmentNewerThanTheNoteOneReplacesIt()
        {
            Assert.That(JudgmentStream.TypingReplacesNote(1600, 1500), Is.True);
            Assert.That(JudgmentStream.NoteReplacesTyping(1500, 1600), Is.False);
        }

        [Test]
        public void JudgmentsMadeAtTheSameMomentLeaveTheTypingPopupAndReplaceTheNoteIndicator()
        {
            Assert.That(JudgmentStream.NoteReplacesTyping(1500, 1500), Is.False);
            Assert.That(JudgmentStream.TypingReplacesNote(1500, 1500), Is.True);
        }

        [Test]
        public void NoJudgmentReplacesAnythingAndIsReplacedByEverything()
        {
            Assert.That(JudgmentStream.NoteReplacesTyping(JudgmentStream.None, 0), Is.False);
            Assert.That(JudgmentStream.TypingReplacesNote(JudgmentStream.None, 0), Is.False);
            Assert.That(JudgmentStream.NoteReplacesTyping(0, JudgmentStream.None), Is.True);
        }

        // ---------------------------------------------------------------- the log of note judgments

        [Test]
        public void TheLogGivesTheNewestJudgmentThatHasReachedTheRenderClock()
        {
            var log = new NoteJudgmentLog();
            Assert.That(log.LatestAtOrBefore(5000), Is.EqualTo(JudgmentStream.None));

            log.Record(1000);
            log.Record(1100);
            log.Record(1200);

            Assert.That(log.LatestAtOrBefore(1150), Is.EqualTo(1100), "1200 is still ahead of the render clock");
            Assert.That(log.LatestAtOrBefore(1200), Is.EqualTo(1200));
            Assert.That(log.LatestAtOrBefore(999), Is.EqualTo(JudgmentStream.None));
        }

        [Test]
        public void TheLogKeepsTheNewestJudgmentsWhenItWrapsAround()
        {
            var log = new NoteJudgmentLog();
            for (int i = 0; i < 100; i++) log.Record(1000 + i * 10);

            Assert.That(log.LatestAtOrBefore(10_000), Is.EqualTo(1990));
            Assert.That(log.LatestAtOrBefore(1985), Is.EqualTo(1980));
        }

        [Test]
        public void ClearingTheLogForgetsEveryJudgment()
        {
            var log = new NoteJudgmentLog();
            log.Record(1000);

            log.Clear();

            Assert.That(log.LatestAtOrBefore(5000), Is.EqualTo(JudgmentStream.None));
        }

        [Test]
        public void TheNewestTypingJudgmentIsTheOneThatHasReachedTheRenderClock()
        {
            Start();
            TypeSectionAt(1500);

            Assert.That(playfield.Typing.LatestJudgmentAtOrBefore(1499), Is.EqualTo(JudgmentStream.None));
            Assert.That(playfield.Typing.LatestJudgmentAtOrBefore(1500), Is.EqualTo(1500));
        }

        // ---------------------------------------------------------------- on the playfield

        [Test]
        public void ANoteJudgedAfterTheTypingSectionReplacesItsPopupAndLeavesTheIndicator()
        {
            Start();
            TypeSectionAt(1500);

            Assert.That(ShownAt(1550), Is.EqualTo((true, false)), "only the typing judgment so far");
            JudgeNoteAt(1600);
            Assert.That(ShownAt(1650), Is.EqualTo((false, true)));
        }

        [Test]
        public void ATypingSectionJudgedAfterANoteReplacesTheIndicatorAndKeepsItsPopup()
        {
            Start();
            JudgeNoteAt(1400);
            Assert.That(ShownAt(1450), Is.EqualTo((false, true)), "only the note judgment so far");

            TypeSectionAt(1500);

            Assert.That(ShownAt(1550), Is.EqualTo((true, false)));
        }

        [Test]
        public void ANoteAndATypingSectionJudgedAtTheSameMomentShowOnlyTheTypingPopup()
        {
            Start();
            JudgeNoteAt(1500);
            TypeSectionAt(1500);

            Assert.That(ShownAt(1550), Is.EqualTo((true, false)));
        }

        [Test]
        public void ANoteJudgmentStillAheadOfTheRenderClockReplacesNothingYet()
        {
            Start();
            TypeSectionAt(1500);
            JudgeNoteAt(1600);

            Assert.That(ShownAt(1599), Is.EqualTo((true, false)), "the render clock has not reached the note judgment");
            Assert.That(ShownAt(1600), Is.EqualTo((false, true)));
        }

        [Test]
        public void ANoteJudgmentWhoseTextIsHiddenStillReplacesTheTypingPopup()
        {
            Start();
            skins.ShowMarvelousJudgments.Value = true;
            skins.HidePerfectJudgments.Value = true;
            TypeSectionAt(1500);

            JudgeNoteAt(1600, HitResult.Marvelous);

            Assert.That(playfield.TopJudgmentResult, Is.Null, "the indicator shows nothing");
            Assert.That(ShownAt(1650), Is.EqualTo((false, false)), "yet the typing popup is gone");
        }

        [Test]
        public void ATypingJudgmentWhoseWordIsHiddenStillReplacesTheNoteIndicator()
        {
            Start();
            JudgeNoteAt(1400);

            TypeSectionAt(1500);

            var parts = TypingFade.PopupParts(playfield.Typing.Sections.Single().Progress, showMarvelous: false, hidePerfect: false);
            Assert.That(parts.Word, Is.False, "a Marvelous word is hidden with Show marvelous off");
            Assert.That(playfield.TopJudgmentShowsAt(1550), Is.False);
        }

        [Test]
        public void AnIndicatorIsReplacedOnlyByATypingJudgmentThatHasReachedTheRenderClock()
        {
            Start();
            JudgeNoteAt(1400);
            TypeSectionAt(1500);

            Assert.That(playfield.TopJudgmentShowsAt(1499), Is.True);
            Assert.That(playfield.TopJudgmentShowsAt(1500), Is.False);
        }

        [Test]
        public void ANoteJudgmentAfterTheTypingPopupLeavesWhenItsOwnTimeEndsAndTheIndicatorLasts()
        {
            Start();
            TypeSectionAt(1500);
            JudgeNoteAt(1600);

            Assert.That(playfield.TopJudgmentShowsAt(2400), Is.True, "800 ms from 1600");
            Assert.That(playfield.TopJudgmentShowsAt(2401), Is.False);
        }

        [Test]
        public void OnEachNoteTheTypingPopupAndTheNotePopupsAreIndependent()
        {
            Start(JudgmentPosition.OnEachNote);
            TypeSectionAt(1500);

            JudgeNoteAt(1600);

            Assert.That(playfield.LatestNoteJudgmentAtOrBefore(2000), Is.EqualTo(JudgmentStream.None), "note popups sit over their keys, not at the top");
            Assert.That(ShownAt(1650).TypingPopup, Is.True);
            Assert.That(playfield.PopupCount, Is.EqualTo(1));
        }

        [Test]
        public void FlushingThePlayfieldForgetsTheNoteJudgments()
        {
            Start();
            JudgeNoteAt(1600);

            playfield.Flush();

            Assert.That(playfield.LatestNoteJudgmentAtOrBefore(5000), Is.EqualTo(JudgmentStream.None));
        }
    }
}
