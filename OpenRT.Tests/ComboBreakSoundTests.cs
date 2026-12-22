using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests
{
    /// <summary>When a miss plays the combo break sound, fed by a score processor the way the playfield feeds it.</summary>
    [TestFixture]
    public class ComboBreakSoundTests
    {
        private ScoreProcessor scores = null!;
        private ComboBreakSound sound = null!;
        private List<bool> played = null!;

        [SetUp]
        public void SetUp()
        {
            scores = new ScoreProcessor();
            sound = new ComboBreakSound();
            played = new List<bool>();
            scores.OnJudged += evt => played.Add(sound.Judged(evt.Result, scores.Combo));
        }

        private void Hits(int count)
        {
            for (int i = 0; i < count; i++) scores.ApplyJudgment(HitResult.Perfect, 0.0, i, "A");
        }

        private bool Miss()
        {
            scores.ApplyJudgment(HitResult.Miss, 0.0, 0.0, "A");
            return played[^1];
        }

        [Test]
        public void TestFirstBreakOfPlaySoundsEvenForSmallCombo()
        {
            Hits(3);
            Assert.That(Miss(), Is.True);
        }

        [Test]
        public void TestMissesAfterAMissStaySilent()
        {
            Hits(30);
            Assert.That(Miss(), Is.True);
            Assert.That(Miss(), Is.False);
            Assert.That(Miss(), Is.False);
        }

        [Test]
        public void TestLaterBreaksSoundOnlyAboveThreshold()
        {
            Hits(3);
            Miss();

            Hits(ComboBreakSound.Threshold);
            Assert.That(Miss(), Is.False, "a combo of exactly the threshold ends silently");

            Hits(ComboBreakSound.Threshold + 1);
            Assert.That(Miss(), Is.True);
        }

        [Test]
        public void TestMissBeforeAnyComboIsNotTheFirstBreak()
        {
            Assert.That(Miss(), Is.False, "missing the first note ends no combo");

            Hits(5);
            Assert.That(Miss(), Is.True, "the first combo that ends is still the first break");
        }

        [Test]
        public void TestHitsNeverSound()
        {
            Hits(25);
            scores.ApplyJudgment(HitResult.Bad, 150.0, 0.0, "A");
            Assert.That(played, Has.None.True);
        }

        [Test]
        public void TestResetStartsANewPlay()
        {
            Hits(3);
            Miss();
            Hits(3);
            Assert.That(Miss(), Is.False);

            scores.Reset();
            sound.Reset();
            Hits(3);
            Assert.That(Miss(), Is.True);
        }
    }
}
