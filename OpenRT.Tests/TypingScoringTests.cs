using System;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests
{
    /// <summary>Typing judgments are fixed results: they carry no press offset into hit errors.</summary>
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
        public void AccuracyCountsASectionLikeAnyOtherJudgment()
        {
            var scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 1000, "", Section);
            scores.ApplyJudgment(HitResult.Good, 0.0, 2000, "", Section);

            Assert.That(scores.Accuracy, Is.EqualTo((2.0 + 1.0) / 4.0 * 100.0).Within(1e-9));
        }
    }
}
