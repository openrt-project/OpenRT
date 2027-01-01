using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Judge.Judging;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Versions
{
    /// <summary>
    /// Verifies every version folder under <c>OpenRT.Tests/Fixtures/Versions/</c> for judging rules, lane randomization,
    /// R7 evaluation and chart/play ratings, plus unknown rule version isolation and stored rating input invalidation.
    /// </summary>
    [TestFixture]
    public class RuleAndRatingVersionsTests
    {
        private string root = null!;

        [SetUp]
        public void SetUp() => root = Directory.CreateTempSubdirectory("openrt-rule-rating-versions-").FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private static string[] VersionFolders(string thing)
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "OpenRT.Tests", "Fixtures", "Versions", thing);
                if (Directory.Exists(candidate))
                    return Directory.GetDirectories(candidate).Order(StringComparer.Ordinal).ToArray();
            }
            throw new DirectoryNotFoundException($"ERR_VERSION_EXAMPLES_MISSING: no examples for '{thing}' were found above the test directory.");
        }

        private static JObject ReadFixture(string folder, string expectedVersion)
        {
            string folderVersion = Path.GetFileName(folder);
            var doc = JObject.Parse(File.ReadAllText(Path.Combine(folder, "examples.json")));
            string version = doc["version"]!.Value<string>()!;
            Assert.That(version, Is.EqualTo(folderVersion));
            Assert.That(version, Is.EqualTo(expectedVersion));
            return doc;
        }

        /// <summary>
        /// The examples of the version that the program computes. The folders of earlier versions stay as they are: they
        /// record what those versions gave, and a rating stored under one is computed again instead of being read.
        /// </summary>
        private static JObject ReadCurrentFixture(string thing, string currentVersion)
        {
            JObject? current = null;
            foreach (string folder in VersionFolders(thing))
            {
                var doc = JObject.Parse(File.ReadAllText(Path.Combine(folder, "examples.json")));
                string version = doc["version"]!.Value<string>()!;
                Assert.That(version, Is.EqualTo(Path.GetFileName(folder)));
                if (version == currentVersion) current = doc;
            }
            Assert.That(current, Is.Not.Null, $"{thing} has no examples of its version {currentVersion}");
            return current!;
        }

        [Test]
        public void LaneRandomizationFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("lane-randomization"))
            {
                var doc = ReadFixture(folder, VsrgChartTransforms.RandomVersion);
                Assert.Multiple(() =>
                {
                    foreach (JObject ex in doc["examples"]!.Children<JObject>())
                    {
                        var options = new VsrgTransformOptions
                        {
                            Mirror = ex["mirror"]!.Value<bool>(),
                            Random = ex["random"]!.Value<bool>(),
                            RandomSeed = ex["seed"]!.Value<int>(),
                            ShuffleScratch = ex["shuffleScratch"]!.Value<bool>()
                        };
                        byte[] actual = VsrgChartTransforms.BuildColumnMap(
                            ex["keyCount"]!.Value<int>(),
                            ex["scratchMask"]!.Value<ulong>(),
                            options);
                        byte[] expected = ex["expected"]!.Values<byte>().ToArray();
                        Assert.That(actual, Is.EqualTo(expected), ex["name"]!.Value<string>() + " actual=[" + string.Join(",", actual) + "]");
                    }
                });
            }
        }

        [Test]
        public void RhythmJudgeRhythmTyperFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("rhythm-judge-rhythmtyper"))
            {
                var doc = ReadFixture(folder, RhythmJudgeRules.RhythmTyperVersion);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    int level = ex["level"]!.Value<int>();
                    int rate = ex["ratePermille"]!.Value<int>();
                    var (chart, replay) = BuildTypingFixture(ex, OrtrReplay.RulesetRhythmJudgeTyping, RhythmJudgeRules.RhythmTyperVersion,
                        RhythmJudgeRules.PressWindows(level, rate), RhythmJudgeRules.ReleaseWindows(level, rate), level);
                    var summary = OrtrPackage.Rejudge(replay, chart).Summary;
                    string grade = RhythmJudgeRules.GradeOf(summary.AccuracyE5 / 100_000.0, summary.Great + summary.Good + summary.Bad + summary.Miss);
                    AssertSummary(ex["expected"]!, summary, grade, ex["name"]!.Value<string>()!);
                }
            }
        }

        [Test]
        public void RhythmJudgeManiaFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("rhythm-judge-mania"))
            {
                var doc = ReadFixture(folder, VsrgRhythmJudgeRuleset.Version);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    int level = ex["level"]!.Value<int>();
                    int rate = ex["ratePermille"]!.Value<int>();
                    var (chart, replay) = BuildManiaFixture(ex, OrtrReplay.RulesetRhythmJudgeLanes, VsrgRhythmJudgeRuleset.Version,
                        RhythmJudgeRules.PressWindows(level, rate), RhythmJudgeRules.ReleaseWindows(level, rate), level);
                    var (summary, _) = OrtrPackage.RejudgeVsrg(replay, chart);
                    string grade = RhythmJudgeRules.GradeOf(summary.AccuracyE5 / 100_000.0,
                        (long)summary.Great + summary.Good + summary.Bad + summary.Miss + summary.MineHits);
                    AssertSummary(ex["expected"]!, summary.ToTickJudgeSummary(), grade, ex["name"]!.Value<string>()!, summary.MineHits);
                }
            }
        }

        [Test]
        public void OdJudgingRhythmTyperFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("od-judging-rhythmtyper"))
            {
                var doc = ReadFixture(folder, TickJudge.OpenRtRulesVersion);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    int rate = ex["ratePermille"]!.Value<int>();
                    var sp = new ScoreProcessor { OverallDifficulty = ex["overallDifficulty"]!.Value<double>(), SpeedMultiplier = rate / 1000.0 };
                    var (chart, replay) = BuildTypingFixture(ex, OrtrReplay.RulesetOpenRt, TickJudge.OpenRtRulesVersion,
                        sp.TickWindows, sp.TickWindows, level: null);
                    var summary = OrtrPackage.Rejudge(replay, chart).Summary;
                    string grade = PlayResult.GradeOf(summary.AccuracyE5 / 100_000.0, (int)summary.Miss);
                    AssertSummary(ex["expected"]!, summary, grade, ex["name"]!.Value<string>()!);
                }
            }
        }

        [Test]
        public void OdJudgingManiaFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("od-judging-mania"))
            {
                var doc = ReadFixture(folder, VsrgTimedOdRuleset.Version);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    int rate = ex["ratePermille"]!.Value<int>();
                    var cfg = new VsrgJudgeConfig(ex["keyCount"]!.Value<int>(), ex["scratchMask"]!.Value<ulong>(), rate, ex["overallDifficulty"]!.Value<double>());
                    var (chart, replay) = BuildManiaFixture(ex, OrtrReplay.RulesetVsrgTimedOd, VsrgTimedOdRuleset.Version,
                        VsrgTimedOdRuleset.ComputeWindows(cfg), VsrgTimedOdRuleset.ComputeReleaseWindows(cfg), level: null);
                    var (summary, _) = OrtrPackage.RejudgeVsrg(replay, chart);
                    string grade = PlayResult.GradeOf(summary.AccuracyE5 / 100_000.0, summary.Miss);
                    AssertSummary(ex["expected"]!, summary.ToTickJudgeSummary(), grade, ex["name"]!.Value<string>()!);
                }
            }
        }

        [Test]
        public void EtternaJudgingFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("etterna-judging"))
            {
                var doc = ReadFixture(folder, VsrgContinuousRuleset.Version);
                foreach (JObject jw in doc["judgeWindowsMs"]!.Children<JObject>())
                {
                    var w = JudgeLevels.WindowsOf(jw["level"]!.Value<int>());
                    double[] expected = jw["windows"]!.Values<double>().ToArray();
                    Assert.That(new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad }, Is.EqualTo(expected).Within(1e-12));
                }

                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    int rate = ex["ratePermille"]!.Value<int>();
                    var cfg = new VsrgJudgeConfig(ex["keyCount"]!.Value<int>(), ex["scratchMask"]!.Value<ulong>(), rate, judgeLevel: ex["judgeLevel"]!.Value<int>());
                    var w = VsrgContinuousRuleset.ComputeWindows(cfg);
                    var (chart, replay) = BuildManiaFixture(ex, OrtrReplay.RulesetVsrgContinuous, VsrgContinuousRuleset.Version, w, w, level: null);
                    var (summary, _) = OrtrPackage.RejudgeVsrg(replay, chart);
                    string grade = PlayResult.GradeOf(summary.AccuracyE5 / 100_000.0, summary.Miss);
                    AssertSummary(ex["expected"]!, summary.ToTickJudgeSummary(), grade, ex["name"]!.Value<string>()!);
                }
            }
        }

        [Test]
        public void R7EvaluationFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("r7-evaluation"))
            {
                var doc = ReadFixture(folder, R7Evaluator.Version);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    string mode = ex["mode"]!.Value<string>()!;
                    BeatmapDifficulty diff;
                    OrtrReplay replay;
                    if (mode == "rhythmtyper")
                    {
                        var sp = new ScoreProcessor { OverallDifficulty = 8.0, SpeedMultiplier = ex["ratePermille"]!.Value<int>() / 1000.0 };
                        (diff, replay) = BuildTypingDifficultyFixture(ex, OrtrReplay.RulesetOpenRt, TickJudge.OpenRtRulesVersion, sp.TickWindows, sp.TickWindows, null);
                    }
                    else
                    {
                        var cfg = new VsrgJudgeConfig(ex["keyCount"]!.Value<int>(), ex["scratchMask"]!.Value<ulong>(), ex["ratePermille"]!.Value<int>(), judgeLevel: 4);
                        var w = VsrgContinuousRuleset.ComputeWindows(cfg);
                        (diff, replay) = BuildManiaDifficultyFixture(ex, OrtrReplay.RulesetVsrgContinuous, VsrgContinuousRuleset.Version, w, w, null);
                    }

                    R7Result? r7 = R7Evaluator.Judge(replay, diff);
                    Assert.That(r7, Is.Not.Null, ex["name"]!.Value<string>());
                    JToken exp = ex["expected"]!;
                    Assert.Multiple(() =>
                    {
                        int[] actualCounts = { r7!.Marvelous, r7.Perfect, r7.Great, r7.Good, r7.Bad, r7.Miss };
                        Assert.That(actualCounts, Is.EqualTo(exp["counts"]!.Values<int>().ToArray()),
                            ex["name"]!.Value<string>() + " counts=[" + string.Join(",", actualCounts) + "]");
                        Assert.That(r7.Score, Is.EqualTo(exp["score"]!.Value<long>()), ex["name"]!.Value<string>());
                        Assert.That(r7.AccuracyE5, Is.EqualTo(exp["accuracyE5"]!.Value<long>()), ex["name"]!.Value<string>());
                        Assert.That(r7.Grade, Is.EqualTo(exp["grade"]!.Value<string>()), ex["name"]!.Value<string>());
                    });
                }
            }
        }

        [Test]
        public void RhythmRatingFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("rhythm-rating"))
            {
                var doc = ReadFixture(folder, RhythmRating.Version);
                var model = RhythmRatingModel.Parse(doc["model"]!.ToString());
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    var (set, diff) = BuildRatingTypingChart(ex);
                    var result = RhythmRating.Rate(set, diff, ex["rate"]!.Value<double>(), model);
                    Assert.That(result.Status, Is.EqualTo(RatingStatus.Rated), ex["name"]!.Value<string>());
                    Assert.That(result.Rr!.Value, Is.EqualTo(ex["expectedRr"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>());
                }
            }
        }

        [Test]
        public void RhythmScoreFixturesMatchExactly()
        {
            var doc = ReadCurrentFixture("rhythm-score", RhythmScore.Version);
            foreach (JObject ex in doc["examples"]!.Children<JObject>())
            {
                double actual = RhythmScore.Calculate(ex["rr"]!.Value<double>(), ex["accuracy"]!.Value<double>());
                Assert.That(actual, Is.EqualTo(ex["expected"]!.Value<double>()).Within(1e-12), ex["name"]!.Value<string>());
            }
        }

        [Test]
        public void RhythmTyperOfficialRatingFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("rhythmtyper-official-rating"))
            {
                var doc = ReadFixture(folder, OfficialFormulas.Version);
                Assert.That(doc["upstreamFormulaVersion"]!.Value<string>(), Is.EqualTo(OfficialFormulas.FormulaVersion));
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    var (_, diff) = BuildRatingTypingChart(ex);
                    double srNm = OfficialStarRating.Calculate(diff, OfficialMods.None);
                    double srDt = OfficialStarRating.Calculate(diff, OfficialMods.DoubleTime);
                    int[] c = ex["counts"]!.Values<int>().ToArray();
                    double ppNm = OfficialPerformance.Calculate(diff, ex["accuracy"]!.Value<double>(),
                        PlayRating.ToOfficial(new JudgmentCounts(c[0], c[1], c[2], c[3], c[4], c[5])), OfficialMods.None);
                    Assert.Multiple(() =>
                    {
                        Assert.That(srNm, Is.EqualTo(ex["expectedSrNm"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " srNm=" + srNm.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(srDt, Is.EqualTo(ex["expectedSrDt"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " srDt=" + srDt.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(ppNm, Is.EqualTo(ex["expectedPpNm"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " ppNm=" + ppNm.ToString("R", CultureInfo.InvariantCulture));
                    });
                }
            }
        }

        [Test]
        public void ManiaDifficultyFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("mania-difficulty"))
            {
                var doc = ReadFixture(folder, MultiKeyRatingCalculator.DefaultCalcVersion);
                Assert.Multiple(() =>
                {
                    foreach (JObject ex in doc["examples"]!.Children<JObject>())
                    {
                        var diff = BuildRatingManiaChart(ex);
                        var breakdown = MultiKeyRatingCalculator.Instance.CalculateBreakdown(diff, ex["rate"]!.Value<double>());
                        Assert.That(breakdown.Overall, Is.EqualTo(ex["expectedOverall"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " overall=" + breakdown.Overall.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(breakdown.Skillsets.Stream, Is.EqualTo(ex["expectedStream"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " stream=" + breakdown.Skillsets.Stream.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(breakdown.Skillsets.Jumpstream, Is.EqualTo(ex["expectedJumpstream"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " jumpstream=" + breakdown.Skillsets.Jumpstream.ToString("R", CultureInfo.InvariantCulture));
                    }
                });
            }
        }

        [Test]
        public void ManiaBaselineDifficultyFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("mania-baseline-difficulty"))
            {
                var doc = ReadFixture(folder, VsrgBaselineRatingCalculator.DefaultCalcVersion);
                foreach (JObject ex in doc["examples"]!.Children<JObject>())
                {
                    var diff = BuildRatingManiaChart(ex);
                    var result = VsrgBaselineRatingCalculator.Instance.Calculate(diff, ex["rate"]!.Value<double>());
                    Assert.Multiple(() =>
                    {
                        Assert.That(result.Overall, Is.EqualTo(ex["expectedOverall"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " overall=" + result.Overall.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(result.AverageNps, Is.EqualTo(ex["expectedAverageNps"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " averageNps=" + result.AverageNps.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(result.PeakNps, Is.EqualTo(ex["expectedPeakNps"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " peakNps=" + result.PeakNps.ToString("R", CultureInfo.InvariantCulture));
                    });
                }
            }
        }

        [Test]
        public void ManiaPlayRatingFixturesMatchExactly()
        {
            foreach (string folder in VersionFolders("mania-play-rating"))
            {
                var doc = ReadFixture(folder, VsrgPerformanceCalculator.Version);
                Assert.Multiple(() =>
                {
                    foreach (JObject ex in doc["examples"]!.Children<JObject>())
                    {
                        double overall = ex["overall"]!.Value<double>();
                        double accuracy = ex["accuracy"]!.Value<double>();
                        var breakdown = new VsrgDifficultyBreakdown(
                            overall,
                            1.0,
                            KeymodeKey.Vsrg(4),
                            new SkillsetRatings(overall, overall * 0.8, 0, 0, 0, 0, 0, 0),
                            AverageNps: 8.0,
                            PeakNps: 12.0,
                            HoldRatio: 0.1,
                            MineRatio: 0.0,
                            ChordRatio: 0.2,
                            ScratchRatio: 0.0,
                            PlayableNoteCount: 100,
                            EffectiveDurationSeconds: 12.5);
                        var perf = VsrgPerformanceCalculator.Calculate(breakdown, accuracy);
                        Assert.That(perf.Overall, Is.EqualTo(ex["expectedOverall"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " overall=" + perf.Overall.ToString("R", CultureInfo.InvariantCulture));
                        Assert.That(perf.AccuracyMultiplier, Is.EqualTo(ex["expectedMultiplier"]!.Value<double>()).Within(1e-9), ex["name"]!.Value<string>() + " mult=" + perf.AccuracyMultiplier.ToString("R", CultureInfo.InvariantCulture));
                    }
                });
            }
        }

        [TestCase(OrtrReplay.RulesetOpenRt)]
        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeTyping)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void UnknownRuleVersionKeepsStoredResultsAndRefusesRejudgeR7AndLiveRescore(ulong ruleset)
        {
            bool isVsrg = ruleset is OrtrReplay.RulesetVsrgContinuous or OrtrReplay.RulesetVsrgTimedOd or OrtrReplay.RulesetRhythmJudgeLanes;
            var diff = new BeatmapDifficulty
            {
                Name = "Test",
                Mode = isVsrg ? GameMode.Vsrg : GameMode.Typing,
                KeyCount = isVsrg ? 4 : FormatKeys.KeyCount,
                OverallDifficulty = 8.0,
                Notes = isVsrg
                    ? new List<HitNote> { new() { Column = 0, TypeString = "tap", Time = TimeSpan.FromSeconds(1) } }
                    : new List<HitNote> { new() { Key = "d", TypeString = "tap", Time = TimeSpan.FromSeconds(1) } },
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            var set = new BeatmapSet { SetKey = "test-set", Meta = new BeatmapMeta { SongName = "Test", Bpm = 120.0 } };
            diff.ParentSet = set;
            set.Difficulties.Add(diff);
            diff.Summarize();
            NotesIdentity.Give(diff);

            long[] w = { 155_000, 375_000, 705_000, 1_005_000, 1_245_000, 1_245_000 };
            long[] rw = { 292_500, 742_500, 1_237_500, 1_687_500, 2_047_500, 2_047_500 };
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                GameVersion = "9.9.9",
                Ruleset = ruleset,
                RulesVersion = "2099-01-01",
                RhythmJudgeLevel = ruleset is OrtrReplay.RulesetRhythmJudgeTyping or OrtrReplay.RulesetRhythmJudgeLanes ? 7 : null,
                KeyCount = isVsrg ? 4 : null,
                RatePermille = 1000,
                WindowsTicks = w,
                ReleaseWindowsTicks = rw,
                // Deliberately empty events so any re-judging would produce a Miss instead of the stored Marvelous!
                Events = new List<OrtrEvent>(),
                Results = new OrtrResults
                {
                    Counts = new ulong[] { 1, 0, 0, 0, 0, 0 },
                    Score = 777_777,
                    Accuracy = 9_876_500,
                    MaxCombo = 1
                }
            };

            string replayPath = Path.Combine(root, $"unknown-{ruleset}.ortr");
            OrtrPackage.Write(replayPath, replay);
            var read = OrtrPackage.Read(replayPath);
            Assert.That(read.Replay.RulesVersion, Is.EqualTo("2099-01-01"));
            Assert.That(R7Evaluator.CanJudge(read.Replay, diff), Is.False);
            Assert.That(R7Evaluator.Judge(read.Replay, diff), Is.Null);
            Assert.That(() => new ReplayPlayer(read.Replay), Throws.TypeOf<NotSupportedException>());

            var eval = PlayEvaluator.EvaluateDetailed(
                read.Replay, $"Replays/unknown-{ruleset}.ortr", read.ReplaySha256, 256, 1000, set, diff);
            Assert.That(eval.Rejudged, Is.False);
            Assert.That(eval.Record.RulesVersion, Is.EqualTo("2099-01-01"));
            Assert.That(eval.Record.Score, Is.EqualTo(777_777));
            Assert.That(eval.Record.AccuracyE5, Is.EqualTo(9_876_500));
            Assert.That(eval.Record.Marvelous, Is.EqualTo(1));
            Assert.That(eval.Record.Miss, Is.EqualTo(0));
            Assert.That(eval.Record.R7Version, Is.Empty);
            Assert.That(eval.Record.R7Grade, Is.Empty);
            Assert.That(eval.Record.RhythmScore, Is.Null);
            Assert.That(eval.Record.ChartRatingVersion, Is.Empty);
            Assert.That(eval.Record.PlayRatingVersion, Is.Empty);
            Assert.That(eval.Record.OfficialRatingVersion, Is.Empty);

            var rulesets = new RulesetLibrary(root).ListAll().Where(r => r.Definition.TargetMode == diff.Mode).ToList();
            var notes = ResultsLiveRescoreSession.BuildNoteEntries(diff);
            var liveSession = new ResultsLiveRescoreSession();
            liveSession.Configure(read.Replay, notes, rulesets, rulesets[0].Id, "Stored", diff);
            Assert.That(liveSession.IsAvailable, Is.False);
            Assert.That(() => ResultsLiveRescoreSession.RescoreToView(read.Replay, notes, rulesets[0], diff),
                Throws.TypeOf<InvalidDataException>());

            // Live rescoring also refuses unknown rule versions even when chart is null.
            var liveNoChart = new ResultsLiveRescoreSession();
            liveNoChart.Configure(read.Replay, notes, rulesets, rulesets[0].Id, "Stored", null);
            Assert.That(liveNoChart.IsAvailable, Is.False);

            var writtenForPlayback = ReplayPath.WriteAtomic(root, replay, $"unknown-{ruleset}");
            var playback = Game.TryLoadReplayForPlayback(root, writtenForPlayback.RelativePath, diff.ChartHash, diff.FirstTicks);
            Assert.That(playback.Succeeded, Is.False);
            Assert.That(playback.ErrorCode, Is.EqualTo("ERR_ORTR_RULESET_UNSUPPORTED"));
            Assert.That(playback.UserMessage, Is.EqualTo(Texts.Results.ReplayUnknownRules()));
        }

        [Test]
        public void StoredChartRatingRecordsInputsAndRecalculatesWhenOdTempoTimingRateOrVersionDiffers()
        {
            string modelPath = Path.Combine(root, "model.json");
            File.WriteAllText(modelPath, "{\"intercept\":0,\"weights\":{\"stream\":1}}");
            string archivePath = Path.Combine(root, "song.rtm");
            File.WriteAllText(archivePath, "constant-archive-bytes");

            BeatmapSet MakeSet(double od, double bpm, double secondTimingBpm)
            {
                var set = new BeatmapSet
                {
                    SetKey = "invalidation-song",
                    ArchivePath = archivePath,
                    Meta = new BeatmapMeta
                    {
                        SongName = "Invalidation Song",
                        Bpm = bpm,
                        TimingPoints = new List<TimingPoint>
                        {
                            new() { Time = TimeSpan.Zero, Bpm = bpm, TimeSignature = new[] { 4, 4 } },
                            new() { Time = TimeSpan.FromSeconds(10), Bpm = secondTimingBpm, TimeSignature = new[] { 4, 4 } }
                        }
                    }
                };
                var diff = new BeatmapDifficulty
                {
                    Name = "Hard",
                    EntryName = "hard.rtm.json",
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    OverallDifficulty = od,
                    ParentSet = set
                };
                set.Difficulties.Add(diff);
                return set;
            }

            int raterCalls = 0;
            ChartRatings FakeRater(BeatmapDifficulty d)
            {
                raterCalls++;
                return new ChartRatings
                {
                    Length = new FileInfo(archivePath).Length,
                    WriteTicks = new FileInfo(archivePath).LastWriteTimeUtc.Ticks,
                    At = RatingCache.Rates.Select(r => new RateRating
                    {
                        Rate = r,
                        RrStatus = RatingStatus.Rated,
                        Rr = d.OverallDifficulty + r,
                        Sr = d.OverallDifficulty * 0.5
                    }).ToList()
                };
            }

            using (var db = OpenRtDatabase.Open(root))
            {
                var store = new RatingStore(db);
                var set1 = MakeSet(od: 7.0, bpm: 150.0, secondTimingBpm: 150.0);
                using (var cache = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    cache.Start(new[] { set1 });
                    SpinWait.SpinUntil(() => !cache.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(1));
                }

                // Verify SQLite stores packed rows under rating_calculators and rejects mismatched inputs.
                var loaded = store.LoadValid(RhythmRating.FormulaOf(File.ReadAllBytes(modelPath)), OfficialFormulas.CacheVersion, RatingCache.Rates);
                Assert.That(loaded, Has.Count.EqualTo(1));
                Assert.That(loaded, Contains.Key(RatingKey.FromDifficulty(set1.Difficulties[0])));

                // Same inputs -> cache hit, zero recalculation.
                using (var cacheSame = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    cacheSame.Start(new[] { MakeSet(od: 7.0, bpm: 150.0, secondTimingBpm: 150.0) });
                    SpinWait.SpinUntil(() => !cacheSame.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(1));
                }

                // Different OD -> recalculates!
                using (var cacheOd = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    var changedOd = MakeSet(od: 9.0, bpm: 150.0, secondTimingBpm: 150.0);
                    Assert.That(cacheOd.TryGet(changedOd.Difficulties[0], out _), Is.False);
                    cacheOd.Start(new[] { changedOd });
                    SpinWait.SpinUntil(() => !cacheOd.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(2));
                }

                // Different primary BPM -> recalculates!
                using (var cacheBpm = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    var changedBpm = MakeSet(od: 9.0, bpm: 180.0, secondTimingBpm: 180.0);
                    Assert.That(cacheBpm.TryGet(changedBpm.Difficulties[0], out _), Is.False);
                    cacheBpm.Start(new[] { changedBpm });
                    SpinWait.SpinUntil(() => !cacheBpm.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(3));
                }

                // Same primary BPM, different mid-song timing point -> timing digest differs -> recalculates!
                using (var cacheTiming = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    cacheTiming.Start(new[] { MakeSet(od: 9.0, bpm: 180.0, secondTimingBpm: 200.0) });
                    SpinWait.SpinUntil(() => !cacheTiming.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(4));
                }

                // Different playback rate list (including an off-grid rate) -> store returns no match.
                var otherRates = store.LoadValid(RhythmRating.FormulaOf(File.ReadAllBytes(modelPath)), OfficialFormulas.CacheVersion, new[] { 0.5, 1.0, 2.05 });
                Assert.That(otherRates, Is.Empty);

                // Different calculator dated version -> recalculates!
                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE rating_calculators SET calc_version = '2026-01-01' WHERE calc_id = 'rhythm-typer';";
                    cmd.ExecuteNonQuery();
                });
                using (var cacheVer = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
                {
                    cacheVer.Start(new[] { MakeSet(od: 9.0, bpm: 180.0, secondTimingBpm: 200.0) });
                    SpinWait.SpinUntil(() => !cacheVer.Busy, TimeSpan.FromSeconds(5));
                    Assert.That(raterCalls, Is.EqualTo(5));
                }
            }
        }

        [Test]
        public void PlayStorePersistsDatedRuleR7AndRatingVersionsAndReratesStalePlayRatingVersion()
        {
            var set = new BeatmapSet { SetKey = "ver-play", Meta = new BeatmapMeta { SongName = "Versioned", Bpm = 150.0 } };
            var diff = new BeatmapDifficulty
            {
                Name = "Normal",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                Notes = Enumerable.Range(0, 12).Select(i => new HitNote
                {
                    Column = (byte)(i % 4),
                    TypeString = "tap",
                    Time = TimeSpan.FromMilliseconds(1000 + i * 200)
                }).ToList(),
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0 } },
                IsLoaded = true,
                ParentSet = set
            };
            set.Difficulties.Add(diff);
            diff.Summarize();
            NotesIdentity.Give(diff);

            var w = RhythmJudgeRules.PressWindows(7, 1000);
            var rw = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                GameVersion = "0.9.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                RhythmJudgeLevel = 7,
                KeyCount = 4,
                RatePermille = 1000,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { rw.Marvelous, rw.Perfect, rw.Great, rw.Good, rw.Bad, rw.Miss },
                Events = diff.Notes.SelectMany(n => new[]
                {
                    new OrtrEvent(n.StartTime.Ticks, n.Column, OrtrEventKind.Press),
                    new OrtrEvent(n.StartTime.Ticks + 500_000, n.Column, OrtrEventKind.Release)
                }).ToList()
            };

            var written = ReplayPath.WriteAtomic(root, replay, "Versioned");
            var evaluated = PlayEvaluator.Evaluate(replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
            Assert.That(evaluated.RulesVersion, Is.EqualTo(VsrgRhythmJudgeRuleset.Version));
            Assert.That(evaluated.R7Version, Is.EqualTo(R7Evaluator.Version));
            Assert.That(evaluated.ChartRatingVersion, Is.EqualTo(MultiKeyRatingCalculator.DefaultCalcVersion));
            Assert.That(evaluated.PlayRatingVersion, Is.EqualTo(VsrgPerformanceCalculator.Version));

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            playStore.UpsertAsync(evaluated).GetAwaiter().GetResult();

            var fetched = playStore.GetByReplayPath(written.RelativePath)!;
            Assert.That(fetched.RulesVersion, Is.EqualTo(VsrgRhythmJudgeRuleset.Version));
            Assert.That(fetched.R7Version, Is.EqualTo(R7Evaluator.Version));
            Assert.That(fetched.ChartRatingVersion, Is.EqualTo(MultiKeyRatingCalculator.DefaultCalcVersion));
            Assert.That(fetched.PlayRatingVersion, Is.EqualTo(VsrgPerformanceCalculator.Version));

            // Mark chart_rating_version as an older date -> scanner picks up and refreshes it.
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE plays SET chart_rating_version = '2026-01-01', rhythm_score = 1.23;";
                cmd.ExecuteNonQuery();
            });
            using var scanner = new ReplayRepairScanner(root, playStore, (hash, _) => hash == diff.ChartHash ? new ResolvedReplayChart(set, diff) : default, report: _ => { });
            var report = scanner.ScanOnce();
            Assert.That(report.ScoredAtR7, Is.EqualTo(1));
            var refreshed = playStore.GetByReplayPath(written.RelativePath)!;
            Assert.That(refreshed.ChartRatingVersion, Is.EqualTo(MultiKeyRatingCalculator.DefaultCalcVersion));
            Assert.That(refreshed.RhythmScore, Is.EqualTo(evaluated.RhythmScore));
        }

        [Test]
        public void UnknownRuleVersionRowsAreNeverSelectedClobberedOrCountedByScanner()
        {
            var (set, diff) = BuildTypingChartForRepair(noteCount: 24);
            var w = new ScoreProcessor { OverallDifficulty = diff.OverallDifficulty }.TickWindows;
            OrtrReplay MakeUnknown(long score) => new()
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                GameVersion = "9.9.9",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = "2099-01-01",
                RatePermille = 1000,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                Events = new List<OrtrEvent>(),
                Results = new OrtrResults { Counts = new ulong[] { 24, 0, 0, 0, 0, 0 }, Score = (ulong)score, Accuracy = 9_950_000, MaxCombo = 24 }
            };

            var existingWritten = ReplayPath.WriteAtomic(root, MakeUnknown(888_888), "UnknownExisting");
            var freshWritten = ReplayPath.WriteAtomic(root, MakeUnknown(777_777), "UnknownFresh");

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var seeded = PlayEvaluator.Evaluate(
                MakeUnknown(888_888), existingWritten.RelativePath, existingWritten.ReplaySha256,
                existingWritten.FileLength, existingWritten.WriteTicks, set, diff) with
            {
                R7Version = "2099-01-01",
                R7Score = 912_345,
                R7Accuracy = 99.5,
                R7AccuracyE5 = 9_950_000,
                R7Grade = "S",
                RhythmScore = 18.5,
                MeanErrorMs = 2.5,
                UnstableRate = 44.0
            };
            playStore.UpsertAsync(seeded).GetAwaiter().GetResult();

            // Touch the existing file so ScanCore re-reads it from disk alongside the brand-new unknown replay.
            File.SetLastWriteTimeUtc(ReplayPath.ResolveFullPath(root, existingWritten.RelativePath), DateTime.UtcNow.AddMinutes(-5));

            using var scanner = new ReplayRepairScanner(root, playStore, (hash, _) => hash == diff.ChartHash ? new ResolvedReplayChart(set, diff) : default, report: _ => { });
            Assert.That(playStore.LoadPlaysWithoutR7(), Is.Empty);

            var firstPass = scanner.ScanOnce();
            Assert.That((firstPass.ScoredAtR7, firstPass.WaitingForR7), Is.EqualTo((0, 0)));
            Assert.That(playStore.LoadPlaysWithoutR7(), Is.Empty);

            var keptExisting = playStore.GetByReplayPath(existingWritten.RelativePath)!;
            Assert.That((keptExisting.R7Version, keptExisting.R7Score, keptExisting.R7Grade, keptExisting.RhythmScore, keptExisting.MeanErrorMs, keptExisting.UnstableRate),
                Is.EqualTo(("2099-01-01", 912_345L, "S", (double?)18.5, (double?)2.5, (double?)44.0)));

            var keptFresh = playStore.GetByReplayPath(freshWritten.RelativePath)!;
            Assert.That((keptFresh.R7Version, keptFresh.R7Grade, keptFresh.Score, keptFresh.RulesVersion),
                Is.EqualTo(("", "", 777_777L, "2099-01-01")));

            // Even if a database row carries a supported rules_version while the .ortr on disk has an unknown version,
            // ScoreAtR7 guards on the replay read from disk and never overwrites, stamps, or counts it.
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE plays SET rules_version = $ver WHERE replay_path = $path;";
                cmd.Parameters.AddWithValue("$ver", TickJudge.OpenRtRulesVersion);
                cmd.Parameters.AddWithValue("$path", existingWritten.RelativePath);
                cmd.ExecuteNonQuery();
            });
            var secondPass = scanner.ScanOnce();
            Assert.That((secondPass.ScoredAtR7, secondPass.WaitingForR7), Is.EqualTo((0, 0)));
            var afterMismatchedDb = playStore.GetByReplayPath(existingWritten.RelativePath)!;
            Assert.That((afterMismatchedDb.R7Version, afterMismatchedDb.R7Score, afterMismatchedDb.R7Grade, afterMismatchedDb.MeanErrorMs, afterMismatchedDb.UnstableRate),
                Is.EqualTo(("2099-01-01", 912_345L, "S", (double?)2.5, (double?)44.0)));
        }

        [Test]
        public void OutdatedOfficialRatingVersionIsReratedByScanner()
        {
            var (set, diff) = BuildTypingChartForRepair(noteCount: 120);
            var replay = BuildTypingReplayForRepair(diff);
            var written = ReplayPath.WriteAtomic(root, replay, "OfficialRefresh");

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var evaluated = PlayEvaluator.Evaluate(
                replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
            Assert.That(evaluated.Pp, Is.GreaterThan(0.0));
            Assert.That(evaluated.OfficialRatingVersion, Is.EqualTo(OfficialFormulas.Version));
            playStore.UpsertAsync(evaluated).GetAwaiter().GetResult();

            foreach (string staleVersion in new[] { "2026-01-01", "" })
            {
                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE plays SET official_rating_version = $ver, pp = 1.23;";
                    cmd.Parameters.AddWithValue("$ver", staleVersion);
                    cmd.ExecuteNonQuery();
                });

                using var scanner = new ReplayRepairScanner(root, playStore, (hash, _) => hash == diff.ChartHash ? new ResolvedReplayChart(set, diff) : default, report: _ => { });
                Assert.That(playStore.LoadPlaysWithoutR7(), Has.Count.EqualTo(1));

                var pass = scanner.ScanOnce();
                Assert.That((pass.ScoredAtR7, pass.WaitingForR7), Is.EqualTo((1, 0)));
                var refreshed = playStore.GetByReplayPath(written.RelativePath)!;
                Assert.That(refreshed.OfficialRatingVersion, Is.EqualTo(OfficialFormulas.Version));
                Assert.That(refreshed.Pp, Is.EqualTo(evaluated.Pp));

                var noop = scanner.ScanOnce();
                Assert.That((noop.ScoredAtR7, noop.WaitingForR7), Is.EqualTo((0, 0)));
            }
        }

        [Test]
        public void OutdatedChartRatingVersionClearsStaleScoreWhenChartBecomesUnrated()
        {
            var set = new BeatmapSet
            {
                SetKey = "repair-unrated",
                Meta = new BeatmapMeta
                {
                    SongName = "Repair Unrated",
                    Bpm = 150.0,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } } }
                }
            };
            var diff = new BeatmapDifficulty
            {
                Name = "Unrated",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 7.0,
                Notes = new List<HitNote>
                {
                    new() { Key = "a", TypeString = "tap", Time = TimeSpan.FromMilliseconds(1000) },
                    new() { Key = "a", TypeString = "tap", Time = TimeSpan.FromMilliseconds(1001) }
                },
                IsLoaded = true,
                ParentSet = set
            };
            set.Difficulties.Add(diff);
            diff.Summarize();
            NotesIdentity.Give(diff);

            Assert.That(RhythmRating.Rate(set, diff, 1.0).Status, Is.EqualTo(RatingStatus.Unrated));
            var replay = BuildTypingReplayForRepair(diff);
            var written = ReplayPath.WriteAtomic(root, replay, "UnratedRefresh");

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var evaluated = PlayEvaluator.Evaluate(
                replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
            Assert.That(evaluated.RhythmScore, Is.Null);
            playStore.UpsertAsync(evaluated).GetAwaiter().GetResult();

            foreach (string staleVersion in new[] { "2026-01-01", "" })
            {
                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "UPDATE plays SET rhythm_score = 19.5, chart_rating_version = $ver, play_rating_version = $ver;";
                    cmd.Parameters.AddWithValue("$ver", staleVersion);
                    cmd.ExecuteNonQuery();
                });

                using var scanner = new ReplayRepairScanner(root, playStore, (hash, _) => hash == diff.ChartHash ? new ResolvedReplayChart(set, diff) : default, report: _ => { });
                var pass = scanner.ScanOnce();
                Assert.That((pass.ScoredAtR7, pass.WaitingForR7), Is.EqualTo((1, 0)));

                var cleared = playStore.GetByReplayPath(written.RelativePath)!;
                Assert.That(cleared.RhythmScore, Is.Null);
                Assert.That(cleared.ChartRatingVersion, Is.EqualTo(RhythmRating.Version));
                Assert.That(cleared.PlayRatingVersion, Is.EqualTo(RhythmScore.Version));
                Assert.That(playStore.LoadPlaysWithoutR7(), Is.Empty);

                var secondPass = scanner.ScanOnce();
                Assert.That((secondPass.ScoredAtR7, secondPass.WaitingForR7), Is.EqualTo((0, 0)));
            }
        }

        [Test]
        public void OutdatedChartRatingVersionOnKeptNotesOnlyPlayWaitsWithoutLooping()
        {
            var (set, diff) = BuildTypingChartForRepair(noteCount: 120);
            var replay = BuildTypingReplayForRepair(diff);
            var written = ReplayPath.WriteAtomic(root, replay, "KeptNotesOnly");

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var evaluated = PlayEvaluator.Evaluate(
                replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
            Assert.That(evaluated.RhythmScore, Is.GreaterThan(0.0));
            playStore.UpsertAsync(evaluated).GetAwaiter().GetResult();
            Assert.That(playStore.ChartNotes.TrySave(diff), Is.True);

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE plays SET chart_rating_version = '2026-01-01';";
                cmd.ExecuteNonQuery();
            });

            // Without the full BeatmapSet, kept notes cannot re-rate Typing RhythmScore: keep the stale rating and wait.
            using (var keptOnlyScanner = new ReplayRepairScanner(root, playStore, (_, _) => default, report: _ => { }))
            {
                var first = keptOnlyScanner.ScanOnce();
                Assert.That((first.ScoredAtR7, first.WaitingForR7), Is.EqualTo((0, 1)));
                var stillWaiting = playStore.GetByReplayPath(written.RelativePath)!;
                Assert.That(stillWaiting.RhythmScore, Is.EqualTo(evaluated.RhythmScore));
                Assert.That(stillWaiting.ChartRatingVersion, Is.EqualTo("2026-01-01"));

                var second = keptOnlyScanner.ScanOnce();
                Assert.That((second.ScoredAtR7, second.WaitingForR7), Is.EqualTo((0, 1)));
            }

            // Once the full chart returns, the play is re-rated and subsequent scans are no-ops.
            using (var fullScanner = new ReplayRepairScanner(root, playStore, (hash, _) => hash == diff.ChartHash ? new ResolvedReplayChart(set, diff) : default, report: _ => { }))
            {
                var refreshedPass = fullScanner.ScanOnce();
                Assert.That((refreshedPass.ScoredAtR7, refreshedPass.WaitingForR7), Is.EqualTo((1, 0)));
                var refreshed = playStore.GetByReplayPath(written.RelativePath)!;
                Assert.That(refreshed.ChartRatingVersion, Is.EqualTo(RhythmRating.Version));
                Assert.That(refreshed.RhythmScore, Is.EqualTo(evaluated.RhythmScore));
                Assert.That(playStore.LoadPlaysWithoutR7(), Is.Empty);
            }
        }

        [Test]
        public void RatingCacheTryGetRateNowAndPrioritizeValidateMidSongTimingEdits()
        {
            string modelPath = Path.Combine(root, "timing-model.json");
            File.WriteAllText(modelPath, "{\"intercept\":0,\"weights\":{\"stream\":1}}");
            string archivePath = Path.Combine(root, "timing-song.rtm");
            File.WriteAllText(archivePath, "constant-bytes");

            BeatmapSet MakeSet(double secondBpm)
            {
                var set = new BeatmapSet
                {
                    SetKey = "mid-song-timing",
                    ArchivePath = archivePath,
                    Meta = new BeatmapMeta
                    {
                        SongName = "Mid Song Timing",
                        Bpm = 150.0,
                        TimingPoints = new List<TimingPoint>
                        {
                            new() { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } },
                            new() { Time = TimeSpan.FromSeconds(10), Bpm = secondBpm, TimeSignature = new[] { 4, 4 } }
                        }
                    }
                };
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    Name = "Hard",
                    EntryName = "hard.rtm.json",
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    OverallDifficulty = 7.0,
                    ParentSet = set
                });
                return set;
            }

            int raterCalls = 0;
            ChartRatings FakeRater(BeatmapDifficulty d)
            {
                int call = Interlocked.Increment(ref raterCalls);
                return new ChartRatings
                {
                    Length = new FileInfo(archivePath).Length,
                    WriteTicks = new FileInfo(archivePath).LastWriteTimeUtc.Ticks,
                    At = RatingCache.Rates.Select(r => new RateRating
                    {
                        Rate = r,
                        RrStatus = RatingStatus.Rated,
                        Rr = call + r,
                        Sr = call * 0.5
                    }).ToList()
                };
            }

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            var initial = MakeSet(secondBpm: 150.0);
            using (var seed = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
            {
                seed.RateNow(initial.Difficulties[0]);
                seed.Save();
                Assert.That(raterCalls, Is.EqualTo(1));
            }

            var edited = MakeSet(secondBpm: 210.0);
            using (var rateNowCache = new RatingCache(store, modelPath: modelPath, workers: 1, persist: false, rater: FakeRater))
            {
                Assert.That(rateNowCache.TryGet(edited.Difficulties[0], out _), Is.False);
                Assert.That(rateNowCache.RatingAt(edited.Difficulties[0], 1.0), Is.Null);

                var updated = rateNowCache.RateNow(edited.Difficulties[0]);
                Assert.That(raterCalls, Is.EqualTo(2));
                Assert.That(updated.RatingAt(1.0)!.Rr, Is.EqualTo(3.0).Within(1e-9));
                Assert.That(rateNowCache.TryGet(edited.Difficulties[0], out var hit), Is.True);
                Assert.That(hit.RatingAt(1.0)!.Rr, Is.EqualTo(3.0).Within(1e-9));
            }

            using (var prioritizeCache = new RatingCache(store, modelPath: modelPath, workers: 1, persist: false, rater: FakeRater))
            {
                prioritizeCache.Prioritize(new[] { edited.Difficulties[0] });
                SpinWait.SpinUntil(() => !prioritizeCache.Busy, TimeSpan.FromSeconds(5));
                Assert.That(raterCalls, Is.EqualTo(3));
                Assert.That(prioritizeCache.RatingAt(edited.Difficulties[0], 1.0)!.Rr, Is.EqualTo(4.0).Within(1e-9));
            }
        }

        [Test]
        public void RatingCacheRejectsNonFiniteAndMissingStoredInputs()
        {
            string modelPath = Path.Combine(root, "nan-model.json");
            File.WriteAllText(modelPath, "{\"intercept\":0,\"weights\":{\"stream\":1}}");
            string archivePath = Path.Combine(root, "nan-song.rtm");
            File.WriteAllText(archivePath, "constant-bytes");

            BeatmapSet MakeSet(double od, double bpm)
            {
                var set = new BeatmapSet
                {
                    SetKey = "nan-song",
                    ArchivePath = archivePath,
                    Meta = new BeatmapMeta { SongName = "NaN Song", Bpm = bpm }
                };
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    Name = "Hard",
                    EntryName = "hard.rtm.json",
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    OverallDifficulty = od,
                    ParentSet = set
                });
                return set;
            }

            int raterCalls = 0;
            ChartRatings FakeRater(BeatmapDifficulty d)
            {
                Interlocked.Increment(ref raterCalls);
                return new ChartRatings
                {
                    Length = new FileInfo(archivePath).Length,
                    WriteTicks = new FileInfo(archivePath).LastWriteTimeUtc.Ticks,
                    At = RatingCache.Rates.Select(r => new RateRating
                    {
                        Rate = r,
                        RrStatus = RatingStatus.Rated,
                        Rr = 10.0 + r,
                        Sr = 5.0
                    }).ToList()
                };
            }

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            var zeroSet = MakeSet(od: 0.0, bpm: 0.0);
            using (var seed = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater))
            {
                seed.RateNow(zeroSet.Difficulties[0]);
                seed.Save();
                Assert.That(raterCalls, Is.EqualTo(1));

                // Non-finite OD or BPM must never coerce to 0.0 and match a cached 0.0 row.
                Assert.That(seed.TryGet(MakeSet(od: double.NaN, bpm: 0.0).Difficulties[0], out _), Is.False);
                Assert.That(seed.TryGet(MakeSet(od: double.PositiveInfinity, bpm: 0.0).Difficulties[0], out _), Is.False);
                Assert.That(seed.TryGet(MakeSet(od: 0.0, bpm: double.NaN).Difficulties[0], out _), Is.False);
                Assert.That(seed.TryGet(MakeSet(od: 0.0, bpm: double.NegativeInfinity).Difficulties[0], out _), Is.False);
            }

            // Corrupt stored main_blob payloads must be treated as stale and recalculated.
            foreach (string corruptSql in new[]
            {
                "UPDATE chart_ratings SET main_blob = X'0200';",
                "UPDATE chart_ratings SET main_blob = X'01FF';",
                "UPDATE chart_ratings SET main_blob = X'010001000000';"
            })
            {
                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = corruptSql;
                    cmd.ExecuteNonQuery();
                });

                int before = raterCalls;
                using var reopened = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: FakeRater);
                Assert.That(reopened.TryGet(zeroSet.Difficulties[0], out _), Is.False, corruptSql);
                reopened.Start(new[] { zeroSet });
                SpinWait.SpinUntil(() => !reopened.Busy, TimeSpan.FromSeconds(5));
                Assert.That(raterCalls, Is.EqualTo(before + 1), corruptSql);
            }
        }

        [Test]
        public void RatingCacheUsesPerChartTimingPointsAndDetachedDifficultyTiming()
        {
            string archivePath = Path.Combine(root, "per-chart.ortm");
            File.WriteAllText(archivePath, "per-chart-bytes");

            var set = new BeatmapSet
            {
                SetKey = "per-chart-set",
                ArchivePath = archivePath,
                Meta = new BeatmapMeta
                {
                    SongName = "Per Chart Timing",
                    Bpm = 120.0,
                    TimingPoints = new List<TimingPoint>
                    {
                        new() { Time = TimeSpan.Zero, Bpm = 120.0, TimeSignature = new[] { 4, 4 } }
                    }
                }
            };
            var diffInherited = new BeatmapDifficulty
            {
                Name = "Inherited",
                EntryName = "inherited.ortm",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                ParentSet = set
            };
            var diffOverride = new BeatmapDifficulty
            {
                Name = "Override",
                EntryName = "override.ortm",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                ChartTimingPoints = new List<TimingPoint>
                {
                    new() { Time = TimeSpan.Zero, Bpm = 180.0, TimeSignature = new[] { 4, 4 } },
                    new() { Time = TimeSpan.FromSeconds(10), Bpm = 200.0, TimeSignature = new[] { 4, 4 } }
                },
                ParentSet = set
            };
            set.Difficulties.Add(diffInherited);
            set.Difficulties.Add(diffOverride);

            var detachedOverride = new BeatmapDifficulty
            {
                Name = "DetachedOverride",
                EntryName = "detached-override.ortm",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                ChartTimingPoints = new List<TimingPoint>
                {
                    new() { Time = TimeSpan.Zero, Bpm = 180.0, TimeSignature = new[] { 4, 4 } },
                    new() { Time = TimeSpan.FromSeconds(10), Bpm = 200.0, TimeSignature = new[] { 4, 4 } }
                },
                TimingPoints = new List<TimingPoint>
                {
                    new() { Time = TimeSpan.Zero, Bpm = 140.0, TimeSignature = new[] { 4, 4 } }
                }
            };
            var detached = new BeatmapDifficulty
            {
                Name = "Detached",
                EntryName = "detached.ortm",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                TimingPoints = new List<TimingPoint>
                {
                    new() { Time = TimeSpan.Zero, Bpm = 165.0, TimeSignature = new[] { 4, 4 } },
                    new() { Time = TimeSpan.FromSeconds(8), Bpm = 190.0, TimeSignature = new[] { 4, 4 } }
                }
            };

            int raterCalls = 0;
            ChartRatings FakeRater(BeatmapDifficulty d)
            {
                int call = Interlocked.Increment(ref raterCalls);
                return new ChartRatings
                {
                    At = RatingCache.Rates.Select(r => new RateRating
                    {
                        Rate = r,
                        RrStatus = RatingStatus.Rated,
                        Rr = call + r,
                        Sr = call + r
                    }).ToList()
                };
            }

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            using var cache = new RatingCache(store, workers: 1, persist: false, rater: FakeRater);

            var inheritedRatings = cache.RateNow(diffInherited);
            var overrideRatings = cache.RateNow(diffOverride);
            var detachedOverrideRatings = cache.RateNow(detachedOverride);
            var detachedRatings = cache.RateNow(detached);

            // Attached difficulties always use set metadata so unloaded summaries and loaded charts agree.
            Assert.That(inheritedRatings.TempoBpm, Is.EqualTo(120.0));
            Assert.That(overrideRatings.TempoBpm, Is.EqualTo(120.0));
            Assert.That(overrideRatings.TimingHash, Is.EqualTo(inheritedRatings.TimingHash));

            // Detached difficulties fall back to ChartTimingPoints, then TimingPoints.
            Assert.That(detachedOverrideRatings.TempoBpm, Is.EqualTo(180.0));
            Assert.That(detachedOverrideRatings.TimingHash, Is.Not.EqualTo(inheritedRatings.TimingHash));
            Assert.That(detachedRatings.TempoBpm, Is.EqualTo(165.0));
            Assert.That(detachedRatings.TimingHash, Is.Not.Empty);

            set.Meta.TimingPoints[0].Bpm = 132.0;
            Assert.That(cache.TryGet(diffInherited, out _), Is.False);
            Assert.That(cache.TryGet(diffOverride, out _), Is.False);
            var refreshedOverride = cache.RateNow(diffOverride);
            Assert.That(refreshedOverride, Is.Not.SameAs(overrideRatings));
            Assert.That(cache.TryGet(diffOverride, out _), Is.True);

            detachedOverride.ChartTimingPoints[1].Bpm = 220.0;
            Assert.That(cache.TryGet(detachedOverride, out _), Is.False);
            var refreshedDetachedOverride = cache.RateNow(detachedOverride);
            Assert.That(refreshedDetachedOverride, Is.Not.SameAs(detachedOverrideRatings));
            Assert.That(cache.TryGet(detachedOverride, out _), Is.True);

            detached.TimingPoints[1].Bpm = 215.0;
            Assert.That(cache.TryGet(detached, out _), Is.False);
            var refreshedDetached = cache.RateNow(detached);
            Assert.That(refreshedDetached, Is.Not.SameAs(detachedRatings));
            Assert.That(cache.TryGet(detached, out _), Is.True);
        }

        [Test]
        public void RatingCacheRealRateMatchesUnloadedListedSummariesWithoutRerating()
        {
            string notesJson = string.Join(",", Enumerable.Range(0, 40)
                .Select(i => $"{{\"key\":\"{"asdfjkl;"[i % 8]}\",\"time\":{1000 + i * 250},\"type\":\"tap\"}}"));

            string WriteRtm(string fileName, string metaJson)
            {
                string path = Path.Combine(root, fileName);
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                void Add(string name, string text)
                {
                    using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    w.Write(text);
                }
                Add("meta.json", metaJson);
                Add("audio.ogg", "no sound");
                Add("hard.rtm.json", $"{{\"name\":\"Hard\",\"overallDifficulty\":7,\"notes\":[{notesJson}]}}");
                return path;
            }

            // (a) meta.Bpm differs from meta.TimingPoints[0].Bpm.
            string rtmMismatch = WriteRtm("bpm-mismatch.rtm",
                "{\"songName\":\"Mismatch\",\"bpm\":140,\"audioFile\":\"audio.ogg\"," +
                "\"timingPoints\":[{\"time\":0.5,\"bpm\":180,\"timeSignature\":[4,4]}]," +
                "\"difficulties\":[{\"name\":\"Hard\",\"filename\":\"hard.rtm.json\"}]}");

            // (b) meta.Bpm is 0 and meta.TimingPoints is empty (synthesized 120.0 BPM).
            string rtmZeroBpm = WriteRtm("zero-bpm.rtm",
                "{\"songName\":\"ZeroBpm\",\"bpm\":0,\"audioFile\":\"audio.ogg\"," +
                "\"timingPoints\":[]," +
                "\"difficulties\":[{\"name\":\"Hard\",\"filename\":\"hard.rtm.json\"}]}");

            // (c) multi-timing .ortm with per-chart timing override.
            string ortmOverride = Path.Combine(root, "per-chart-override.ortm");
            var map = new OrtmMap
            {
                Title = "Override",
                Artist = "Artist",
                Mapper = "Mapper",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint>
                {
                    new() { TimeTicks = 0L, Bpm = 135.0, MeterNumerator = 4, MeterDenominator = 4 },
                    new() { TimeTicks = TimeSpan.FromSeconds(5).Ticks, Bpm = 170.0, MeterNumerator = 4, MeterDenominator = 4 }
                },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "4K Override",
                        Mode = GameMode.Vsrg,
                        KeyCount = 4,
                        OverallDifficulty = 7.5,
                        TimingPoints = new List<OrtmTimingPoint>
                        {
                            new() { TimeTicks = 0L, Bpm = 190.0, MeterNumerator = 4, MeterDenominator = 4 },
                            new() { TimeTicks = TimeSpan.FromSeconds(4).Ticks, Bpm = 210.0, MeterNumerator = 4, MeterDenominator = 4 }
                        },
                        Notes = Enumerable.Range(0, 40)
                            .Select(i => new OrtmNote((1000 + i * 200) * TimeSpan.TicksPerMillisecond, (byte)(i % 4), OrtmNoteKind.Tap))
                            .ToList()
                    }
                }
            };
            using (var assets = PackageArchive.Create())
            {
                assets.SetEntry("audio.ogg", new byte[] { 1 });
                OrtmPackage.Write(ortmOverride, map, assets);
            }

            var setA = RtmParser.ReadArchive(rtmMismatch)!;
            var setB = RtmParser.ReadArchive(rtmZeroBpm)!;
            var setC = RtmParser.ReadArchive(ortmOverride)!;
            var diffA = setA.Difficulties.Single();
            var diffB = setB.Difficulties.Single();
            var diffC = setC.Difficulties.Single();
            Assert.That(diffA.IsLoaded, Is.False);
            Assert.That(diffB.IsLoaded, Is.False);
            Assert.That(diffC.IsLoaded, Is.False);

            int realRateCalls = 0;
            ChartRatings RealRater(BeatmapDifficulty d)
            {
                Interlocked.Increment(ref realRateCalls);
                return RatingCache.Rate(d);
            }

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            using (var cache = new RatingCache(store, workers: 1, persist: true, rater: RealRater))
            {
                cache.Start(new[] { setA, setC });
                SpinWait.SpinUntil(() => !cache.Busy, TimeSpan.FromSeconds(10));
                cache.RateNow(diffB);
                cache.Save();

                Assert.That(realRateCalls, Is.EqualTo(3));
                Assert.That(cache.TryGet(diffA, out var hitA), Is.True);
                Assert.That(cache.TryGet(diffB, out var hitB), Is.True);
                Assert.That(cache.TryGet(diffC, out var hitC), Is.True);
                Assert.That(hitA.TempoBpm, Is.EqualTo(180.0));
                Assert.That(hitB.TempoBpm, Is.EqualTo(120.0));
                Assert.That(hitC.TempoBpm, Is.EqualTo(135.0));
                Assert.That(cache.RatingAt(diffA, 1.0)?.Rr, Is.GreaterThan(0.0));
                Assert.That(cache.RatingAt(diffB, 1.0)?.Rr, Is.GreaterThan(0.0));
                Assert.That(cache.RatingAt(diffC, 1.0)?.Rr, Is.GreaterThan(0.0));

                cache.Start(new[] { setA, setB, setC });
                SpinWait.SpinUntil(() => !cache.Busy, TimeSpan.FromSeconds(5));
                Assert.That(realRateCalls, Is.EqualTo(3));
            }

            using (var reopened = new RatingCache(store, workers: 1, persist: false, rater: RealRater))
            {
                Assert.That(reopened.TryGet(diffA, out _), Is.True);
                Assert.That(reopened.TryGet(diffB, out _), Is.True);
                Assert.That(reopened.TryGet(diffC, out _), Is.True);
                Assert.That(reopened.RatingAt(diffA, 1.0)?.Rr, Is.GreaterThan(0.0));
                Assert.That(reopened.RatingAt(diffB, 1.0)?.Rr, Is.GreaterThan(0.0));
                Assert.That(reopened.RatingAt(diffC, 1.0)?.Rr, Is.GreaterThan(0.0));
                reopened.Start(new[] { setA, setB, setC });
                SpinWait.SpinUntil(() => !reopened.Busy, TimeSpan.FromSeconds(5));
                Assert.That(realRateCalls, Is.EqualTo(3));
            }
        }

        [Test]
        public void RatingCacheRateGuardedMarksNonFiniteInputsFailedWithoutLooping()
        {
            string modelPath = Path.Combine(root, "guarded-model.json");
            File.WriteAllText(modelPath, "{\"intercept\":0,\"weights\":{\"stream\":1}}");
            string archivePath = Path.Combine(root, "guarded.rtm");
            File.WriteAllText(archivePath, "guarded-bytes");
            var info = new FileInfo(archivePath);

            BeatmapSet MakeBadSet(string key, double od, double metaBpm, double? pointBpm = null)
            {
                var meta = new BeatmapMeta { SongName = key, Bpm = metaBpm };
                if (pointBpm.HasValue)
                    meta.TimingPoints.Add(new TimingPoint { Time = TimeSpan.Zero, Bpm = pointBpm.Value, TimeSignature = new[] { 4, 4 } });
                var set = new BeatmapSet { SetKey = key, ArchivePath = archivePath, Meta = meta };
                set.Difficulties.Add(new BeatmapDifficulty
                {
                    Name = key,
                    EntryName = $"{key}.rtm.json",
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    OverallDifficulty = od,
                    ParentSet = set
                });
                return set;
            }

            var cases = new[]
            {
                MakeBadSet("nan-od", double.NaN, 150.0),
                MakeBadSet("inf-bpm", 7.0, double.PositiveInfinity),
                MakeBadSet("nan-timing", 7.0, 150.0, double.NaN)
            };

            int calls = 0;
            ChartRatings UnfailingRater(BeatmapDifficulty _)
            {
                Interlocked.Increment(ref calls);
                return new ChartRatings
                {
                    Length = info.Length,
                    WriteTicks = info.LastWriteTimeUtc.Ticks,
                    At = RatingCache.Rates.Select(r => new RateRating
                    {
                        Rate = r,
                        RrStatus = RatingStatus.Rated,
                        Rr = 10.0,
                        Sr = 4.0
                    }).ToList()
                };
            }

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            using (var cache = new RatingCache(store, modelPath: modelPath, workers: 1, persist: true, rater: UnfailingRater))
            {
                cache.Start(cases);
                SpinWait.SpinUntil(() => !cache.Busy, TimeSpan.FromSeconds(5));
                Assert.That(calls, Is.EqualTo(cases.Length));
                foreach (var set in cases)
                {
                    var diff = set.Difficulties[0];
                    Assert.That(cache.TryGet(diff, out var failed), Is.True, set.SetKey);
                    Assert.That(failed.Failed, Is.True, set.SetKey);
                    Assert.That(failed.Length, Is.EqualTo(info.Length), set.SetKey);
                    Assert.That(failed.WriteTicks, Is.EqualTo(info.LastWriteTimeUtc.Ticks), set.SetKey);
                    Assert.That(cache.RatingAt(diff, 1.0), Is.Null, set.SetKey);
                }

                cache.Start(cases);
                SpinWait.SpinUntil(() => !cache.Busy, TimeSpan.FromSeconds(5));
                Assert.That(calls, Is.EqualTo(cases.Length));
            }

            using (var reopened = new RatingCache(store, modelPath: modelPath, workers: 1, persist: false, rater: UnfailingRater))
            {
                reopened.Start(cases);
                SpinWait.SpinUntil(() => !reopened.Busy, TimeSpan.FromSeconds(5));
                Assert.That(calls, Is.EqualTo(cases.Length));
            }
        }

        [Test]
        public void PreviouslyUnratedAndNullPpPlaysRefreshOnceWhenRatingVersionsAdvance()
        {
            var unratedSet = new BeatmapSet
            {
                SetKey = "unrated-advance",
                Meta = new BeatmapMeta
                {
                    SongName = "Unrated Advance",
                    Bpm = 150.0,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } } }
                }
            };
            var unratedDiff = new BeatmapDifficulty
            {
                Name = "Unrated",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 7.0,
                Notes = new List<HitNote>
                {
                    new() { Key = "a", TypeString = "tap", Time = TimeSpan.FromMilliseconds(1000) },
                    new() { Key = "a", TypeString = "tap", Time = TimeSpan.FromMilliseconds(1001) }
                },
                IsLoaded = true,
                ParentSet = unratedSet
            };
            unratedSet.Difficulties.Add(unratedDiff);
            unratedDiff.Summarize();
            NotesIdentity.Give(unratedDiff);

            var (ratedSet, ratedDiff) = BuildTypingChartForRepair(noteCount: 120);
            var unratedReplay = BuildTypingReplayForRepair(unratedDiff);
            var ratedReplay = BuildTypingReplayForRepair(ratedDiff);
            var unratedWritten = ReplayPath.WriteAtomic(root, unratedReplay, "PreviouslyUnrated");
            var ratedWritten = ReplayPath.WriteAtomic(root, ratedReplay, "NullPp");
            var keptOnlyWritten = ReplayPath.WriteAtomic(root, ratedReplay, "KeptOnlyUnrated");

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            var unratedEval = PlayEvaluator.Evaluate(
                unratedReplay, unratedWritten.RelativePath, unratedWritten.ReplaySha256, unratedWritten.FileLength, unratedWritten.WriteTicks, unratedSet, unratedDiff);
            var ratedEval = PlayEvaluator.Evaluate(
                ratedReplay, ratedWritten.RelativePath, ratedWritten.ReplaySha256, ratedWritten.FileLength, ratedWritten.WriteTicks, ratedSet, ratedDiff);
            // Kept-notes-only Typing play: rejudged at R7 without BeatmapSet, so rhythm_score is NULL and versions stay empty.
            Assert.That(playStore.ChartNotes.TrySave(ratedDiff), Is.True);
            var keptOnlyDiff = playStore.ChartNotes.LoadDifficulty(
                ratedDiff.ChartHash, firstTicks: ratedDiff.FirstTicks, overallDifficulty: ratedDiff.OverallDifficulty, name: ratedDiff.Name)!;
            var keptOnlyEval = PlayEvaluator.Evaluate(
                ratedReplay, keptOnlyWritten.RelativePath, keptOnlyWritten.ReplaySha256, keptOnlyWritten.FileLength, keptOnlyWritten.WriteTicks, null, keptOnlyDiff);
            Assert.That(unratedEval.RhythmScore, Is.Null);
            Assert.That(keptOnlyEval.RhythmScore, Is.Null);
            Assert.That(keptOnlyEval.ChartRatingVersion, Is.Empty);
            Assert.That(keptOnlyEval.PlayRatingVersion, Is.Empty);
            playStore.UpsertBatchAsync(new[] { unratedEval, ratedEval, keptOnlyEval }).GetAwaiter().GetResult();

            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE plays
                    SET rhythm_score = NULL, chart_rating_version = '2026-01-01', play_rating_version = '2026-01-01'
                    WHERE replay_path = $unrated_path;
                    UPDATE plays
                    SET pp = NULL, official_rating_version = '2026-01-01'
                    WHERE replay_path = $rated_path;
                    """;
                cmd.Parameters.AddWithValue("$unrated_path", unratedWritten.RelativePath);
                cmd.Parameters.AddWithValue("$rated_path", ratedWritten.RelativePath);
                cmd.ExecuteNonQuery();
            });

            var pending = playStore.LoadPlaysWithoutR7();
            Assert.That(pending.Select(p => p.ReplayPath), Is.EquivalentTo(new[] { unratedWritten.RelativePath, ratedWritten.RelativePath }));
            Assert.That(pending.Single(p => p.ReplayPath == unratedWritten.RelativePath).NeedsRhythmRating, Is.True);
            Assert.That(pending.Single(p => p.ReplayPath == ratedWritten.RelativePath).NeedsOfficialRating, Is.True);

            using var scanner = new ReplayRepairScanner(
                root,
                playStore,
                (hash, _) => hash == unratedDiff.ChartHash
                    ? new ResolvedReplayChart(unratedSet, unratedDiff)
                    : hash == ratedDiff.ChartHash
                        ? new ResolvedReplayChart(ratedSet, ratedDiff)
                        : default,
                report: _ => { });
            var first = scanner.ScanOnce();
            Assert.That((first.ScoredAtR7, first.WaitingForR7), Is.EqualTo((2, 0)));

            var refreshedUnrated = playStore.GetByReplayPath(unratedWritten.RelativePath)!;
            Assert.That(refreshedUnrated.RhythmScore, Is.Null);
            Assert.That(refreshedUnrated.ChartRatingVersion, Is.EqualTo(RhythmRating.Version));
            Assert.That(refreshedUnrated.PlayRatingVersion, Is.EqualTo(RhythmScore.Version));

            var refreshedOfficial = playStore.GetByReplayPath(ratedWritten.RelativePath)!;
            Assert.That(refreshedOfficial.Pp, Is.EqualTo(ratedEval.Pp));
            Assert.That(refreshedOfficial.OfficialRatingVersion, Is.EqualTo(OfficialFormulas.Version));

            // Kept-notes-only play remains excluded and a second pass performs no work.
            Assert.That(playStore.LoadPlaysWithoutR7(), Is.Empty);
            var second = scanner.ScanOnce();
            Assert.That((second.ScoredAtR7, second.WaitingForR7), Is.EqualTo((0, 0)));
        }

        [Test]
        public void RatingHashNormalizesNegativeZeroAndRatingStoreRejectsCorruptSiblingInputs()
        {
            var posZeroPoints = new List<TimingPoint>
            {
                new() { TimeSeconds = 0.0, Bpm = 0.0, TimeSignature = new[] { 4, 4 } }
            };
            var negZeroPoints = new List<TimingPoint>
            {
                new() { TimeSeconds = -0.0, Bpm = -0.0, TimeSignature = new[] { 4, 4 } }
            };
            Assert.That(RatingHash.TimingOf(negZeroPoints), Is.EqualTo(RatingHash.TimingOf(posZeroPoints)).And.Not.Empty);

            var posMeta = new BeatmapMeta { Bpm = 0.0, TimingPoints = posZeroPoints };
            var negMeta = new BeatmapMeta { Bpm = -0.0, TimingPoints = negZeroPoints };
            Assert.That(RatingHash.TimingOf(negMeta), Is.EqualTo(RatingHash.TimingOf(posMeta)).And.Not.Empty);

            using var db = OpenRtDatabase.Open(root);
            var store = new RatingStore(db);
            var vsrgScope = RatingScope.For(KeymodeKey.Vsrg(4));
            const string key = "sibling-test.ortm|chart:0";
            const string modelFp = "model-fp";
            const string officialVer = "official-ver";

            ChartRatings MakeValid() => new()
            {
                Length = 100,
                WriteTicks = 200,
                OverallDifficulty = 7.0,
                TempoBpm = 150.0,
                TimingHash = "abc123",
                At = RatingCache.Rates.Select(r => new RateRating
                {
                    Rate = r,
                    RrStatus = RatingStatus.Rated,
                    Rr = 10.0 + r,
                    Sr = 5.0,
                    Skillsets = new SkillsetRatings(10.0, 9.0, 8.0, 7.0, 6.0, 5.0, 4.0, 0.0)
                }).ToList()
            };

            string[] corruptions =
            {
                "UPDATE chart_ratings SET main_blob = X'0200';",
                "UPDATE chart_ratings SET main_blob = X'01000004000000';",
                "UPDATE chart_ratings SET main_blob = X'010000040000F00000';",
                "UPDATE chart_ratings SET skill_blob = X'0100FF' WHERE skill_blob IS NOT NULL;"
            };

            foreach (string sql in corruptions)
            {
                var valid = MakeValid();
                RatingKey expectedRk = RatingKey.FromString(key);
                store.SaveChanges(new Dictionary<string, ChartRatings> { [key] = valid }, Array.Empty<string>(), modelFp, officialVer);
                store.SaveChanges(vsrgScope, new Dictionary<string, ChartRatings> { [key] = valid }, Array.Empty<string>());
                Assert.That(store.LoadValid(modelFp, officialVer, RatingCache.Rates), Contains.Key(expectedRk), sql);
                Assert.That(store.LoadValidForEngine(RatingCatalog.ManiaMultiKeyEngine, vsrgScope.CalcVersion, RatingCache.Rates), Has.Count.EqualTo(1), sql);

                db.ExecuteWriteTransaction((conn, tx) =>
                {
                    using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = sql;
                    cmd.ExecuteNonQuery();
                });

                if (sql.Contains("skill_blob", StringComparison.Ordinal))
                {
                    Assert.That(store.LoadValidForEngine(RatingCatalog.ManiaMultiKeyEngine, vsrgScope.CalcVersion, RatingCache.Rates), Is.Empty, sql);
                }
                else
                {
                    Assert.That(store.LoadValid(modelFp, officialVer, RatingCache.Rates), Is.Empty, sql);
                    Assert.That(store.LoadValidForEngine(RatingCatalog.ManiaMultiKeyEngine, vsrgScope.CalcVersion, RatingCache.Rates), Is.Empty, sql);
                }
            }
        }

        [Test]
        public void ForeignOriginReplayIsNotWatchableInPastPlayResultOrProfileHistory()
        {
            var now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
            var openRtRecord = new PlayRecord
            {
                ReplayPath = "Replays/2026-12/openrt-origin.ortr",
                ReplaySha256 = new string('a', 64),
                ChartHash = new string('b', 64),
                PlayedAtUtc = "2026-12-29T11:55:00Z",
                Origin = OrtrReplay.OriginOpenRt,
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                RulesVersion = TickJudge.OpenRtRulesVersion,
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                Grade = "S",
                Score = 950_000,
                Accuracy = 99.0,
                AccuracyE5 = 9_900_000,
                OverallDifficulty = 7.0,
                RatePermille = 1000,
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Accuracy = 99.0,
                R7AccuracyE5 = 9_900_000,
                R7Score = 950_000
            };
            var foreignRecord = openRtRecord with
            {
                ReplayPath = "Replays/2026-12/foreign-origin.ortr",
                ReplaySha256 = new string('c', 64),
                Origin = 1
            };

            Assert.That(Game.BuildPastPlayResult(openRtRecord, preferR7: false, canExport: true, now).CanWatchReplay, Is.True);
            Assert.That(Game.BuildPastPlayResult(foreignRecord, preferR7: false, canExport: true, now).CanWatchReplay, Is.False);

            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            playStore.UpsertBatchAsync(new[] { openRtRecord, foreignRecord }).GetAwaiter().GetResult();

            var summary = new ProfileSummaryService(playStore);
            var history = summary.GetHistory(KeymodeKey.Typing);
            Assert.That(history.Single(p => p.ReplayPath == openRtRecord.ReplayPath).CanWatch, Is.True);
            Assert.That(history.Single(p => p.ReplayPath == foreignRecord.ReplayPath).CanWatch, Is.False);
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) BuildTypingChartForRepair(int noteCount)
        {
            const string keys = "asdfjkl;";
            var set = new BeatmapSet
            {
                SetKey = $"repair-typing-{noteCount}",
                Meta = new BeatmapMeta
                {
                    SongName = $"Repair Typing {noteCount}",
                    Bpm = 150.0,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 150.0, TimeSignature = new[] { 4, 4 } } }
                }
            };
            var diff = new BeatmapDifficulty
            {
                Name = "Normal",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 7.0,
                Notes = Enumerable.Range(0, noteCount).Select(i => new HitNote
                {
                    Key = keys[i % keys.Length].ToString(),
                    TypeString = "tap",
                    Time = TimeSpan.FromMilliseconds(1000 + i * 200)
                }).ToList(),
                IsLoaded = true,
                ParentSet = set
            };
            set.Difficulties.Add(diff);
            diff.Summarize();
            NotesIdentity.Give(diff);
            return (set, diff);
        }

        private static OrtrReplay BuildTypingReplayForRepair(BeatmapDifficulty diff)
        {
            var w = new ScoreProcessor { OverallDifficulty = diff.OverallDifficulty }.TickWindows;
            return new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(diff.ChartHash),
                FirstTicks = diff.FirstTicks,
                GameVersion = "0.9.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = TickJudge.OpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                Events = diff.Notes.SelectMany(n =>
                {
                    byte key = FormatKeys.FromRhythmTyper(n.Key);
                    return new[]
                    {
                        new OrtrEvent(n.StartTime.Ticks, key, OrtrEventKind.Press),
                        new OrtrEvent(n.StartTime.Ticks + 5_000, key, OrtrEventKind.Release)
                    };
                }).ToList()
            };
        }

        // ---- Fixture builders ----

        private static (OrtmChart Chart, OrtrReplay Replay) BuildTypingFixture(
            JObject ex, ulong ruleset, string rulesVersion, TickJudgeWindows press, TickJudgeWindows release, int? level)
        {
            var chart = new OrtmChart
            {
                Name = ex["name"]!.Value<string>()!,
                Play = new OrtmPlay
                {
                    OverallDifficulty = ex["overallDifficulty"]?.Value<double>() ?? 8.0,
                    Mode = GameMode.Typing,
                    KeyCount = FormatKeys.KeyCount,
                    Notes = ex["notes"]!.Children<JObject>().Select(n =>
                    {
                        long start = n["startTicks"]!.Value<long>();
                        long end = n["endTicks"]!.Value<long>();
                        OrtmNoteKind kind = ParseKind(n["kind"]!.Value<string>()!);
                        return new OrtmNote(start, FormatKeys.FromRhythmTyper(n["key"]!.Value<string>()!), kind, end - start);
                    }).ToList(),
                    TypingSections = (ex["typingSections"] ?? new JArray()).Children<JObject>().Select(s =>
                    {
                        long start = s["startTicks"]!.Value<long>();
                        long end = s["endTicks"]!.Value<long>();
                        return new OrtmTypingSection(start, end - start, s["text"]!.Value<string>()!);
                    }).ToList()
                }
            };
            NotesIdentity.Give(chart);

            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(chart.ChartHash!),
                FirstTicks = chart.FirstTicks,
                GameVersion = "0.9.0",
                Ruleset = ruleset,
                RulesVersion = rulesVersion,
                RhythmJudgeLevel = level,
                RatePermille = ex["ratePermille"]!.Value<ulong>(),
                AudioOffsetMs = ex["audioOffsetMs"]!.Value<long>(),
                ReleaseOffsetMs = ex["releaseOffsetMs"]!.Value<long>(),
                WindowsTicks = new[] { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss },
                ReleaseWindowsTicks = new[] { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad, release.Miss },
                Events = ex["events"]!.Children<JObject>().Select(e => new OrtrEvent(
                    e["ticks"]!.Value<long>(),
                    FormatKeys.FromRhythmTyper(e["key"]!.Value<string>()!),
                    e["kind"]!.Value<string>() == "release" ? OrtrEventKind.Release : OrtrEventKind.Press)).ToList(),
                Typing = (ex["typing"] ?? new JArray()).Children<JObject>().Select(t => new OrtrTypingInput(
                    t["ticks"]!.Value<long>(),
                    t["kind"]!.Value<string>() switch
                    {
                        "backspace" => OrtrTypingKind.Backspace,
                        "freeToggle" => OrtrTypingKind.FreeToggle,
                        _ => OrtrTypingKind.Char
                    },
                    t["text"]?.Value<string>() is { Length: > 0 } txt ? char.ConvertToUtf32(txt, 0) : 0)).ToList()
            };
            return (chart, replay);
        }

        private static (OrtmChart Chart, OrtrReplay Replay) BuildManiaFixture(
            JObject ex, ulong ruleset, string rulesVersion, TickJudgeWindows press, TickJudgeWindows release, int? level)
        {
            int keyCount = ex["keyCount"]!.Value<int>();
            ulong scratchMask = ex["scratchMask"]!.Value<ulong>();
            var chart = new OrtmChart
            {
                Name = ex["name"]!.Value<string>()!,
                Play = new OrtmPlay
                {
                    OverallDifficulty = ex["overallDifficulty"]?.Value<double>() ?? 8.0,
                    Mode = GameMode.Vsrg,
                    KeyCount = keyCount,
                    ScratchMask = scratchMask,
                    Notes = ex["notes"]!.Children<JObject>().Select(n =>
                    {
                        long start = n["startTicks"]!.Value<long>();
                        long end = n["endTicks"]!.Value<long>();
                        OrtmNoteKind kind = ParseKind(n["kind"]!.Value<string>()!);
                        return new OrtmNote(start, n["column"]!.Value<byte>(), kind, end - start);
                    }).ToList()
                }
            };
            NotesIdentity.Give(chart);

            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(chart.ChartHash!),
                FirstTicks = chart.FirstTicks,
                GameVersion = "0.9.0",
                Ruleset = ruleset,
                RulesVersion = rulesVersion,
                RhythmJudgeLevel = level,
                KeyCount = keyCount,
                ScratchMask = scratchMask == 0UL ? null : scratchMask,
                Mods = (ex["mods"] ?? new JArray()).Values<string>().ToList()!,
                RatePermille = ex["ratePermille"]!.Value<ulong>(),
                AudioOffsetMs = ex["audioOffsetMs"]!.Value<long>(),
                ReleaseOffsetMs = ex["releaseOffsetMs"]!.Value<long>(),
                WindowsTicks = new[] { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss },
                ReleaseWindowsTicks = new[] { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad, release.Miss },
                Events = ex["events"]!.Children<JObject>().Select(e => new OrtrEvent(
                    e["ticks"]!.Value<long>(),
                    e["column"]!.Value<byte>(),
                    e["kind"]!.Value<string>() == "release" ? OrtrEventKind.Release : OrtrEventKind.Press)).ToList()
            };
            return (chart, replay);
        }

        private static (BeatmapDifficulty Diff, OrtrReplay Replay) BuildTypingDifficultyFixture(
            JObject ex, ulong ruleset, string rulesVersion, TickJudgeWindows press, TickJudgeWindows release, int? level)
        {
            var (_, replay) = BuildTypingFixture(ex, ruleset, rulesVersion, press, release, level);
            var diff = new BeatmapDifficulty
            {
                Name = ex["name"]!.Value<string>()!,
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 8.0,
                Notes = ex["notes"]!.Children<JObject>().Select(n => new HitNote
                {
                    Key = n["key"]!.Value<string>()!,
                    TypeString = n["kind"]!.Value<string>()!,
                    Time = TimeSpan.FromTicks(n["startTicks"]!.Value<long>()),
                    EndTime = n["kind"]!.Value<string>() == "hold" ? TimeSpan.FromTicks(n["endTicks"]!.Value<long>()) : null
                }).ToList(),
                IsLoaded = true
            };
            diff.Summarize();
            NotesIdentity.Give(diff);
            replay.ChartHash = Convert.FromHexString(diff.ChartHash);
            replay.FirstTicks = diff.FirstTicks;
            return (diff, replay);
        }

        private static (BeatmapDifficulty Diff, OrtrReplay Replay) BuildManiaDifficultyFixture(
            JObject ex, ulong ruleset, string rulesVersion, TickJudgeWindows press, TickJudgeWindows release, int? level)
        {
            var (_, replay) = BuildManiaFixture(ex, ruleset, rulesVersion, press, release, level);
            var diff = new BeatmapDifficulty
            {
                Name = ex["name"]!.Value<string>()!,
                Mode = GameMode.Vsrg,
                KeyCount = ex["keyCount"]!.Value<int>(),
                ScratchMask = ex["scratchMask"]!.Value<ulong>(),
                OverallDifficulty = 8.0,
                Notes = ex["notes"]!.Children<JObject>().Select(n => new HitNote
                {
                    Column = n["column"]!.Value<byte>(),
                    TypeString = n["kind"]!.Value<string>()!,
                    Time = TimeSpan.FromTicks(n["startTicks"]!.Value<long>()),
                    EndTime = n["kind"]!.Value<string>() is "hold" or "roll" ? TimeSpan.FromTicks(n["endTicks"]!.Value<long>()) : null
                }).ToList(),
                IsLoaded = true
            };
            diff.Summarize();
            NotesIdentity.Give(diff);
            replay.ChartHash = Convert.FromHexString(diff.ChartHash);
            replay.FirstTicks = diff.FirstTicks;
            return (diff, replay);
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) BuildRatingTypingChart(JObject ex)
        {
            double bpm = ex["bpm"]?.Value<double>() ?? 150.0;
            var set = new BeatmapSet
            {
                SetKey = ex["name"]!.Value<string>()!,
                Meta = new BeatmapMeta
                {
                    SongName = ex["name"]!.Value<string>()!,
                    Bpm = bpm,
                    TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = bpm, TimeSignature = new[] { 4, 4 } } }
                }
            };
            var diff = new BeatmapDifficulty
            {
                Name = ex["name"]!.Value<string>()!,
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = ex["overallDifficulty"]!.Value<double>(),
                Notes = ex["notes"]!.Children<JObject>().Select(n => new HitNote
                {
                    Key = n["key"]!.Value<string>()!,
                    TypeString = n["kind"]!.Value<string>()!,
                    Time = TimeSpan.FromMilliseconds(n["startMs"]!.Value<double>()),
                    EndTime = n["endMs"] != null ? TimeSpan.FromMilliseconds(n["endMs"]!.Value<double>()) : null
                }).ToList(),
                TypingSections = (ex["typingSections"] ?? new JArray()).Children<JObject>().Select(s => new TypingSection
                {
                    StartTime = TimeSpan.FromMilliseconds(s["startMs"]!.Value<double>()),
                    EndTime = TimeSpan.FromMilliseconds(s["endMs"]!.Value<double>()),
                    Text = s["text"]!.Value<string>()!
                }).ToList(),
                IsLoaded = true,
                ParentSet = set
            };
            set.Difficulties.Add(diff);
            diff.Summarize();
            return (set, diff);
        }

        private static BeatmapDifficulty BuildRatingManiaChart(JObject ex)
        {
            var diff = new BeatmapDifficulty
            {
                Name = ex["name"]!.Value<string>()!,
                Mode = GameMode.Vsrg,
                KeyCount = ex["keyCount"]!.Value<int>(),
                ScratchMask = ex["scratchMask"]!.Value<ulong>(),
                OverallDifficulty = 8.0,
                Notes = ex["notes"]!.Children<JObject>().Select(n => new HitNote
                {
                    Column = n["column"]!.Value<byte>(),
                    TypeString = n["kind"]!.Value<string>()!,
                    Time = TimeSpan.FromMilliseconds(n["startMs"]!.Value<double>()),
                    EndTime = n["endMs"] != null ? TimeSpan.FromMilliseconds(n["endMs"]!.Value<double>()) : null
                }).ToList(),
                IsLoaded = true
            };
            diff.Summarize();
            return diff;
        }

        private static OrtmNoteKind ParseKind(string kind) => kind switch
        {
            "hold" => OrtmNoteKind.Hold,
            "roll" => OrtmNoteKind.Roll,
            "mine" => OrtmNoteKind.Mine,
            _ => OrtmNoteKind.Tap
        };

        private static void AssertSummary(JToken exp, TickJudgeSummary summary, string grade, string name, int? mineHits = null)
        {
            Assert.Multiple(() =>
            {
                long[] actualCounts = { summary.Marvelous, summary.Perfect, summary.Great, summary.Good, summary.Bad, summary.Miss };
                Assert.That(actualCounts, Is.EqualTo(exp["counts"]!.Values<long>().ToArray()),
                    name + " counts=[" + string.Join(",", actualCounts) + "]");
                Assert.That(summary.Score, Is.EqualTo(exp["score"]!.Value<long>()), name + " score");
                Assert.That(summary.AccuracyE5, Is.EqualTo(exp["accuracyE5"]!.Value<long>()), name + " accuracyE5");
                Assert.That(summary.MaxCombo, Is.EqualTo(exp["maxCombo"]!.Value<long>()), name + " maxCombo");
                Assert.That(grade, Is.EqualTo(exp["grade"]!.Value<string>()), name + " grade");
                if (mineHits is int m && exp["mineHits"] != null)
                    Assert.That(m, Is.EqualTo(exp["mineHits"]!.Value<int>()), name + " mineHits");
            });
        }
    }
}
