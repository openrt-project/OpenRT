using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>An autoplay types each typing section from its start at a steady pace, so it always completes.</summary>
    [TestFixture]
    public class AutoplayTypingTests
    {
        private ScoreProcessor scores = null!;
        private PlayfieldDrawable playfield = null!;
        private AudioManager audio = null!;
        private AutoplayEngine autoplay = null!;

        [SetUp]
        public void SetUp()
        {
            scores = new ScoreProcessor();
            audio = new AudioManager();
            playfield = new PlayfieldDrawable(new SkinManager("TestSkins"), new RecordingSamplePlayer(), scores);
            autoplay = new AutoplayEngine(playfield, audio, scores);
        }

        [TearDown]
        public void TearDown()
        {
            playfield.Dispose();
            audio.Dispose();
        }

        private void Load(string text, double start, double end)
        {
            var chart = new BeatmapDifficulty { Name = "Autoplay" };
            chart.TypingSections.Add(new TypingSection { Text = text, StartTime = ChartTime.FromMilliseconds(start), EndTime = ChartTime.FromMilliseconds(end) });
            playfield.LoadDifficulty(chart);
            autoplay.SetDifficulty(chart);
        }

        [Test]
        public void ASlowSectionIsTypedAtEightCharactersPerSecondFromItsStart()
        {
            Load("hello world", 2000, 6000);

            autoplay.UpdateTyping(1999);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo(""));

            autoplay.UpdateTyping(2000);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("h"));

            autoplay.UpdateTyping(2500);
            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("hello"), "the fifth character is due at 2000 + 4 / 8 s");
        }

        [Test]
        public void ASectionIsCompleteAtItsLastCharactersScheduledMoment()
        {
            Load("hello world", 2000, 6000);

            autoplay.UpdateTyping(3249);
            Assert.That(scores.Judgments, Is.Empty);

            autoplay.UpdateTyping(3250);
            var judgment = scores.Judgments.Single();
            Assert.That(judgment.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(judgment.Time, Is.EqualTo(3250), "10 characters at 8 per second after the first");
        }

        [Test]
        public void ADenseSectionIsTypedFastEnoughToFinishBeforeItsEnd()
        {
            Load(new string('a', 100), 2000, 4000);

            autoplay.UpdateTyping(3979);
            Assert.That(scores.Judgments, Is.Empty);

            autoplay.UpdateTyping(3980);
            Assert.That(scores.Judgments.Single().Time, Is.EqualTo(3980), "100 characters in 2 s are 50 per second");
        }

        [Test]
        public void AFrameThatSpansTheWholeSectionAndItsEndStillCompletesIt()
        {
            Load("hello world", 2000, 3000);

            autoplay.UpdateTyping(10_000);
            playfield.Update(10_000, 16);

            Assert.That(scores.Judgments.Single().Result, Is.EqualTo(HitResult.Marvelous));
        }

        [Test]
        public void ASectionCutShortByTheNextOneIsPacedToFinishBeforeThen()
        {
            var chart = new BeatmapDifficulty { Name = "Cut" };
            chart.TypingSections.Add(new TypingSection { Text = new string('a', 20), StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(9000) });
            chart.TypingSections.Add(new TypingSection { Text = "next", StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(9000) });
            playfield.LoadDifficulty(chart);
            autoplay.SetDifficulty(chart);

            autoplay.UpdateTyping(1999);

            var first = scores.Judgments.Single();
            Assert.That(first.Result, Is.EqualTo(HitResult.Marvelous));
            Assert.That(first.Time, Is.EqualTo(1950).Within(1e-6), "20 characters in the 1 s before the next section are 20 per second");
        }

        [Test]
        public void ADisabledAutoplayTypesNothing()
        {
            Load("hello", 2000, 6000);
            autoplay.IsEnabled = false;

            autoplay.UpdateTyping(5000);

            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo(""));
        }

        [Test]
        public void AFlushedPlayIsTypedAgainFromTheStart()
        {
            Load("hello", 2000, 6000);
            autoplay.UpdateTyping(5000);
            playfield.Flush();

            autoplay.UpdateTyping(2000);

            Assert.That(playfield.Typing.Sections[0].Progress.Typed, Is.EqualTo("h"));
        }
    }
}
