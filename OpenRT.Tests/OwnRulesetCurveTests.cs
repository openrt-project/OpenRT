using System.Collections.Generic;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay.Scoring;
using OpenRT.Timing;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    /// <summary>The accuracy curve of the ruleset editor shows what a note with that error is really counted as.</summary>
    [TestFixture]
    public class OwnRulesetCurveTests
    {
        private static readonly string[] Rules =
        {
            "osu!mania", "osu!mania without its miss tier", "osu!mania, a miss worth 100", "osu!mania, a miss that keeps the combo",
            "Etterna", "Etterna without its miss tier", "Etterna, narrow windows only"
        };

        private static CustomRulesetDefinition Own(string name)
        {
            var points = CustomRulesetPresets.VsrgTimedOd(8.0).Clone("Own");
            var curve = CustomRulesetPresets.VsrgContinuous(4).Clone("Own");
            switch (name)
            {
                case "osu!mania": return points;
                case "osu!mania without its miss tier": return points.WithoutJudgement(5);
                case "osu!mania, a miss worth 100":
                    points.Accuracy.PointsPerJudgement[5] = 100.0;
                    return points;
                case "osu!mania, a miss that keeps the combo":
                    points.Judgements[5].BreaksCombo = false;
                    return points;
                case "Etterna": return curve;
                case "Etterna without its miss tier": return curve.WithoutJudgement(5);
                default:
                    curve = curve.WithoutJudgement(5);
                    for (int i = 0; i < 5; i++) curve.Judgements[i].TimingWindow = TimingWindowBounds.Symmetric(8.0 * (i + 1));
                    return curve;
            }
        }

        [Test]
        public void TheCurveIsWhatALateNoteIsWorth([ValueSource(nameof(Rules))] string name)
        {
            var rules = Own(name);
            var samples = RulesetVisualMath.SampleAccuracyCurve(rules, 200.0, 200);

            Assert.That(samples, Has.Count.EqualTo(201));
            Assert.Multiple(() =>
            {
                foreach (var sample in samples)
                {
                    var note = new List<VsrgNoteEntry> { new(0, 0, NoteType.Tap, Ticks(1000), Ticks(1000)) };
                    var session = new CustomRulesetSession(note, rules, new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000));
                    session.Press(0, Ticks(1000 + sample.Ms));
                    Assert.That(sample.AccuracyPercent, Is.EqualTo(session.FinishCustom().BaseSummary.AccuracyPercent).Within(1e-6), $"{sample.Ms} ms");
                }
            });
        }

        private static long Ticks(double ms) => InputTiming.MillisecondsToTicks(ms);
    }
}
