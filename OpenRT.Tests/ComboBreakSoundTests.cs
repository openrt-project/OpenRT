using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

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
            scores.Listen(GameMode.Typing, evt => played.Add(sound.Judged(evt.Result, scores.Combo)));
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

        // A lane play of one tap every 200 ms, of which the first ones are hit and all others are missed.
        private static List<int> SoundsAfterEachMiss(VsrgGameMode lanes, RecordingSamplePlayer samples, int hits, int misses)
        {
            var chart = new BeatmapDifficulty
            {
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                IsLoaded = true,
                Notes = Enumerable.Range(0, hits + misses)
                    .Select(i => new HitNote { StartTime = ChartTime.FromMilliseconds(1000 + 200 * i), TypeString = "tap" })
                    .ToList()
            };
            lanes.BeginSession(new GameModeSessionConfig { Difficulty = chart, VsrgRulesetId = OrtrReplay.RulesetVsrgContinuous });
            samples.Played.Clear();

            for (int i = 0; i < hits; i++)
            {
                long at = InputTiming.MillisecondsToTicks(1000 + 200 * i);
                lanes.HandleColumnPress(0, at);
                lanes.HandleColumnRelease(0, at + 1);
            }

            var sounds = new List<int>();
            for (int missed = 1; missed <= misses; missed++)
            {
                double t = 1000 + 200 * (hits + missed - 1);
                while (lanes.GetCurrentSummary()!.Miss < missed) lanes.Update(t += 10, 10);
                sounds.Add(samples.Count("combobreak"));
            }
            return sounds;
        }

        [TestCase(1)]
        [TestCase(30)]
        public void ALanePlaySoundsAtTheMissThatEndsTheCombo(int hits)
        {
            var samples = new RecordingSamplePlayer();
            var lanes = new VsrgGameMode(new SkinManager("TestSkins"), samples, new ScoreProcessor());

            Assert.That(SoundsAfterEachMiss(lanes, samples, hits, misses: 3), Is.EqualTo(new[] { 1, 1, 1 }));
        }

        [Test]
        public void EachLanePlayHasAFirstBreak()
        {
            var samples = new RecordingSamplePlayer();
            var lanes = new VsrgGameMode(new SkinManager("TestSkins"), samples, new ScoreProcessor());

            Assert.That(SoundsAfterEachMiss(lanes, samples, hits: 3, misses: 1), Is.EqualTo(new[] { 1 }));
            Assert.That(SoundsAfterEachMiss(lanes, samples, hits: 3, misses: 1), Is.EqualTo(new[] { 1 }));
        }
    }
}
