using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>What a play of a roll is heard as.</summary>
    [TestFixture]
    public class RollPlayTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-roll-play-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void TheHeadOfARollIsHeardAsAHitAndItsEndIsSilent(ulong ruleset)
        {
            var chart = new BeatmapDifficulty
            {
                DiffId = "roll",
                Name = "4K",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                IsLoaded = true,
                ChartHash = new string('f', 64),
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0 } },
                Notes = new List<HitNote>
                {
                    new()
                    {
                        Column = 0,
                        TypeString = "roll",
                        StartTime = ChartTime.FromMilliseconds(1000),
                        EndTime = ChartTime.FromMilliseconds(2000),
                        Duration = ChartTime.FromMilliseconds(1000)
                    }
                }
            };
            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta { MapsetId = "roll", SongName = "Test Song", ArtistName = "OpenRT" },
                Difficulties = new List<BeatmapDifficulty> { chart }
            };
            chart.ParentSet = set;
            chart.Summarize();

            var samples = new RecordingSamplePlayer();
            var mode = new VsrgGameMode(new SkinManager(Path.Combine(root, "Skins")), samples, new ScoreProcessor());
            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = chart,
                VsrgRulesetId = ruleset,
                PlayedAtUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)
            });

            foreach (double at in new[] { 1000.0, 1400, 1800 })
            {
                mode.HandleColumnPress(0, InputTiming.MillisecondsToTicks(at));
                mode.HandleColumnRelease(0, InputTiming.MillisecondsToTicks(at + 20));
            }
            mode.Update(2600, 16);

            Assert.That(mode.GetCurrentSummary()!.Events.All(e => e.Judgement == HitResult.Marvelous), Is.True);
            Assert.That(mode.JudgeSession!.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Completed));
            Assert.That(samples.Count("hitsound"), Is.EqualTo(1));
        }
    }
}
