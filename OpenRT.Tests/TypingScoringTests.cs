using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests
{
    /// <summary>Typing judgments are fixed results: they carry no press offset into hit errors or the judge conversion.</summary>
    [TestFixture]
    public class TypingScoringTests
    {
        private static readonly TypingSection Section = new() { Text = "abc" };

        private static ScoreProcessor Play(out ScoreProcessor scores)
        {
            scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Perfect, 40.0, 1000, "A", new HitNote { Key = "A" });
            scores.ApplyJudgment(HitResult.Great, -80.0, 1500, "S", new HitNote { Key = "S" });
            scores.ApplyJudgment(HitResult.Miss, 173.0, 2000, "D", new HitNote { Key = "D" });
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 3000, "", Section);
            scores.ApplyJudgment(HitResult.Good, 0.0, 4000, "", Section);
            scores.ApplyJudgment(HitResult.Bad, 0.0, 5000, "", Section);
            scores.ApplyJudgment(HitResult.Miss, 0.0, 6000, "", Section);
            return scores;
        }

        [Test]
        public void AJudgmentOfASectionIsMarkedTypingAndANotesIsNot()
        {
            Play(out var scores);

            Assert.That(scores.Judgments.Select(j => j.IsTyping), Is.EqualTo(new[] { false, false, false, true, true, true, true }));
        }

        [Test]
        public void OnlyHitsOfNotesHaveAPressOffset()
        {
            Play(out var scores);

            Assert.That(scores.Judgments.Where(j => j.HasPressOffset).Select(j => j.TimeOffset), Is.EqualTo(new[] { 40.0, -80.0 }));
        }

        [Test]
        public void FixedResultsCountTheTypingHitsByTier()
        {
            Play(out var scores);

            Assert.That(FixedResults.Of(scores.Judgments), Is.EqualTo(new FixedResults(1, 1, 1)));
        }

        [Test]
        public void TheJudge4ConversionKeepsTypingResultsInTheirTiers()
        {
            Play(out var scores);
            var offsets = scores.Judgments.Where(j => j.HasPressOffset).Select(j => j.TimeOffset);

            var converted = JudgeConversion.ToJudge4(offsets, scores.CountMiss, FixedResults.Of(scores.Judgments));

            // The two note hits are Perfect (40 ms) and Great (80 ms) at judge 4; the typing hits stay Marvelous, Good and Bad.
            Assert.That(converted.Marvelous, Is.EqualTo(1));
            Assert.That(converted.Perfect, Is.EqualTo(1));
            Assert.That(converted.Great, Is.EqualTo(1));
            Assert.That(converted.Good, Is.EqualTo(1));
            Assert.That(converted.Bad, Is.EqualTo(1));
            Assert.That(converted.Miss, Is.EqualTo(2), "a missed note and a missed section");
        }

        [Test]
        public void ASectionsOffsetOfZeroIsNeverRejudgedAsAMarvelous()
        {
            var scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Bad, 0.0, 1000, "", Section);

            var converted = JudgeConversion.ToJudge4(
                scores.Judgments.Where(j => j.HasPressOffset).Select(j => j.TimeOffset), scores.CountMiss, FixedResults.Of(scores.Judgments));

            Assert.That(converted.Marvelous, Is.EqualTo(0));
            Assert.That(converted.Bad, Is.EqualTo(1));
            Assert.That(converted.Accuracy, Is.EqualTo(0.0).Within(1e-9));
        }

        [Test]
        public void TheConversionWithoutFixedResultsIsUnchanged()
        {
            var converted = JudgeConversion.ToJudge4(new[] { 0.0, 100.0 }, misses: 1);

            Assert.That(converted.Marvelous, Is.EqualTo(1));
            Assert.That(converted.Good, Is.EqualTo(1));
            Assert.That(converted.Miss, Is.EqualTo(1));
            Assert.That(() => JudgeConversion.ToJudge4(Array.Empty<double>(), -1, new FixedResults(1, 0, 0)), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        [Test]
        public void AccuracyCountsASectionLikeAnyOtherJudgment()
        {
            var scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1000, "", Section);
            scores.ApplyJudgment(HitResult.Good, 0.0, 2000, "", Section);

            Assert.That(scores.Accuracy, Is.EqualTo((2.0 + 1.0) / 4.0 * 100.0).Within(1e-9));
        }
    }
}
