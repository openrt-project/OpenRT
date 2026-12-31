using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Rating;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// Every play is judged again at R7 for ratings: the same inputs give the same result under any rules, and the scanner
    /// judges the plays that wait without losing what it cannot judge.
    /// </summary>
    [TestFixture]
    public class R7RatingTests
    {
        private string root = "";
        private OpenRtDatabase? database;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-r7-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            database?.Dispose();
            database = null;
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static PlayRecord Evaluate(OrtrReplay replay, BeatmapSet set, BeatmapDifficulty chart) =>
            PlayEvaluator.Evaluate(replay, "Replays/r7.ortr", new string('a', 64), 100, 100, set, chart);

        private static object R7Of(PlayRecord r) => (r.R7Version, r.R7Score, r.R7AccuracyE5, r.R7Grade,
            (r.R7Marvelous, r.R7Perfect, r.R7Great, r.R7Good, r.R7Bad, r.R7Miss), r.RhythmScore);

        private static OrtrReplay Under(OrtrReplay play, ulong ruleset, TickJudgeWindows press, int? level = null)
        {
            play.Ruleset = ruleset;
            play.WindowsTicks = R7RatingFixtures.Ticks(press);
            play.RhythmJudgeLevel = level;
            play.ReleaseWindowsTicks = level is int l
                ? R7RatingFixtures.Ticks(RhythmJudgeRules.ReleaseWindows(l, (int)play.RatePermille))
                : null;
            return play;
        }

        // The same play under every kind of rules of its mode, the last two being Rhythm Judge at R1 and R7.
        private static IEnumerable<(string Rules, OrtrReplay Replay)> UnderEveryRules(BeatmapDifficulty chart, int seed, int rate)
        {
            bool lanes = chart.Mode == GameMode.Vsrg;
            OrtrReplay Play() => R7RatingFixtures.Play(chart, seed, rate, mirrored: lanes, paused: lanes);
            if (chart.Mode == GameMode.Typing)
            {
                foreach (int judge in new[] { 4, 9 })
                {
                    var scores = new ScoreProcessor { JudgeLevel = judge, SpeedMultiplier = rate / 1000.0 };
                    yield return ($"J{judge}", Under(Play(), OrtrReplay.RulesetOpenRt, scores.TickWindows));
                }
                var od = new ScoreProcessor { OverallDifficulty = 0, SpeedMultiplier = rate / 1000.0 };
                yield return ("OD 0", Under(Play(), OrtrReplay.RulesetOpenRt, od.TickWindows));
                foreach (int level in new[] { 13, 1, 7 })
                    yield return ($"R{level}", Under(Play(), OrtrReplay.RulesetRhythmJudgeTyping, RhythmJudgeRules.PressWindows(level, rate), level));
                yield break;
            }

            foreach (int judge in new[] { 4, 9 })
            {
                var config = new VsrgJudgeConfig(4, ratePermille: rate, judgeLevel: judge);
                yield return ($"J{judge}", Under(Play(), OrtrReplay.RulesetVsrgContinuous, VsrgContinuousRuleset.ComputeWindows(config)));
            }
            foreach (int od in new[] { 0, 10 })
            {
                var config = new VsrgJudgeConfig(4, ratePermille: rate, overallDifficulty: od);
                OrtrReplay replay = Under(Play(), OrtrReplay.RulesetVsrgTimedOd, VsrgTimedOdRuleset.ComputeWindows(config));
                replay.Mods.Add("od-override=" + od.ToString(CultureInfo.InvariantCulture));
                yield return ($"OD {od}", replay);
            }
            foreach (int level in new[] { 13, 1, 7 })
                yield return ($"R{level}", Under(Play(), OrtrReplay.RulesetRhythmJudgeLanes, RhythmJudgeRules.PressWindows(level, rate), level));
        }

        [TestCase(GameMode.Typing, 1000)]
        [TestCase(GameMode.Typing, 1500)]
        [TestCase(GameMode.Vsrg, 1000)]
        [TestCase(GameMode.Vsrg, 750)]
        public void TheSameInputsGiveTheSameR7UnderEveryRules(GameMode mode, int rate)
        {
            for (int seed = 1; seed <= 5; seed++)
            {
                (BeatmapSet set, BeatmapDifficulty chart) = mode == GameMode.Typing
                    ? R7RatingFixtures.TypingChart(seed, typingSections: true)
                    : R7RatingFixtures.LaneChart(seed);
                var records = UnderEveryRules(chart, seed, rate)
                    .Select(p => (p.Rules, Record: Evaluate(p.Replay, set, chart)))
                    .ToList();

                PlayRecord first = records[0].Record;
                foreach (var (rules, record) in records)
                    Assert.That(R7Of(record), Is.EqualTo(R7Of(first)), $"seed {seed}, {rules}");
                Assert.That(first.R7Version, Is.EqualTo(R7Evaluator.Version));
                Assert.That(first.RhythmScore, Is.GreaterThan(0.0), $"seed {seed}: the chart is ratable");
                Assert.That(records.Select(r => r.Record.AccuracyE5).Distinct().Count(), Is.GreaterThan(2), "as played they differ");

                // A play made at R7 is judged the same way both times.
                PlayRecord atR7 = records[^1].Record;
                Assert.That((atR7.Score, atR7.AccuracyE5, atR7.Grade, atR7.RhythmJudgeLevel),
                    Is.EqualTo((atR7.R7Score, atR7.R7AccuracyE5, atR7.R7Grade, (int?)7)));
                Assert.That(records[^2].Record.RhythmJudgeLevel, Is.EqualTo(1));
            }
        }

        [Test]
        public void AConvertedPlayShowsItsR7ResultWhereverItCounts()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.TypingChart(1);
            OrtrReplay replay = R7RatingFixtures.Play(chart, 1);
            replay.Origin = OrtrReplay.OriginRhythmTyper;
            replay.Ruleset = OrtrReplay.RulesetRhythmTyper;
            replay.WindowsTicks = null;
            PlayRecord record = Evaluate(replay, set, chart);
            Assert.That((record.Grade, record.HasOnlyR7), Is.EqualTo(("", true)), "nothing as played, a result at R7");

            var shown = (record.R7Grade, record.R7Score, record.R7Accuracy);
            foreach (bool r7 in new[] { false, true })
            {
                var row = Game.ProjectScoreRow(record, r7, DateTimeOffset.UtcNow);
                Assert.That((row.Grade, row.Score, row.Accuracy), Is.EqualTo(shown));
                Assert.That(row.JudgeLabel, Is.EqualTo(Texts.Common.RhythmJudgeLevel(7)));

                var past = Game.BuildPastPlayResult(record, r7, canExport: false, DateTimeOffset.UtcNow);
                Assert.That((past.Grade, past.Score, past.Accuracy), Is.EqualTo(shown));
                Assert.That((past.Good, past.Miss), Is.EqualTo((record.R7Good, record.R7Miss)));
                Assert.That((past.RatingLabel, past.RatingText), Is.EqualTo(
                    (RatingWords.Heading(official: false), record.RhythmScore!.Value.ToString("0.00", CultureInfo.InvariantCulture))));
                Assert.That(past.AlternateR7, Is.Null, "there is no other view");
                Assert.That(new[] { PreviewScreens.ComboText(row.MaxCombo), PreviewScreens.ComboText(past.MaxCombo) },
                    Is.All.EqualTo("-"), "its longest combo is not known");
            }
            Assert.That((PreviewScreens.ComboText(0), PreviewScreens.ComboText(1234)), Is.EqualTo((Texts.Common.ComboLength(0), Texts.Common.ComboLength(1234))));
        }

        [Test]
        public void AConvertedPlayOfAChartWithTypingSectionsHasNoR7Result()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.TypingChart(1);
            OrtrReplay replay = R7RatingFixtures.Play(chart, 1);
            replay.Origin = OrtrReplay.OriginRhythmTyper;
            replay.Ruleset = OrtrReplay.RulesetRhythmTyper;
            Assert.That(Evaluate(replay, set, chart).R7Grade, Is.Not.Empty, "without typing sections it can be judged");

            chart.TypingSections.Add(new TypingSection { Text = "words", StartTime = TimeSpan.FromSeconds(60), EndTime = TimeSpan.FromSeconds(63) });
            PlayRecord record = Evaluate(replay, set, chart);

            Assert.That((record.R7Version, record.R7Grade, record.RhythmScore), Is.EqualTo((R7Evaluator.Version, "", (double?)null)));
        }

        // ---- The scanner. ----

        private sealed record Saved(BeatmapSet Set, BeatmapDifficulty Chart, string Path, string FullPath);

        private Saved Save(BeatmapSet set, BeatmapDifficulty chart, int seed)
        {
            ReplayWriteResult written = ReplayPath.WriteAtomic(root, R7RatingFixtures.Play(chart, seed), set.Meta.SongName);
            return new Saved(set, chart, written.RelativePath, ReplayPath.ResolveFullPath(root, written.RelativePath));
        }

        private static Func<string, ResolvedReplayChart> Charts(params Saved[] plays) => hash =>
        {
            Saved? play = plays.FirstOrDefault(p => p.Chart.ChartHash == hash);
            return play == null ? default : new ResolvedReplayChart(play.Set, play.Chart);
        };

        private ReplayRepairReport Scan(PlayStore store, Func<string, ResolvedReplayChart> charts, CancellationToken token = default)
        {
            using var scanner = new ReplayRepairScanner(root, store, charts, report: _ => { });
            return scanner.ScanOnce(token);
        }

        // Rows that wait: indexed, with a rating of an old kind and no R7 result.
        private PlayStore Waiting(params Saved[] plays)
        {
            database = OpenRtDatabase.Open(root);
            var store = new PlayStore(database);
            Scan(store, _ => default);
            database.ExecuteWriteTransaction((connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE plays SET rhythm_score = 99.0;";
                command.ExecuteNonQuery();
            });
            Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(plays.Length));
            return store;
        }

        private static double? Rating(PlayStore store) =>
            Game.ReadModeRating(store, KeymodeKey.Typing, new Dictionary<string, string>());

        // Version 3 rates a chart of 8 lanes without a mark as one with a scratch, on another scale than a later version.
        [Test]
        public void APlayRatedByAnEarlierEvaluatorIsRatedAgain()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.LaneChart(3);
            Saved play = Save(set, chart, 3);
            database = OpenRtDatabase.Open(root);
            var store = new PlayStore(database);
            Scan(store, Charts(play));
            double? rated = store.GetByReplayPath(play.Path)!.RhythmScore;
            Assert.That(rated, Is.GreaterThan(0.0));
            database.ExecuteWriteTransaction((connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE plays SET r7_version = 3, rhythm_score = 99.0;";
                command.ExecuteNonQuery();
            });

            ReplayRepairReport report = Scan(store, Charts(play));

            Assert.That((report.ScoredAtR7, Game.ReadModeRating(store, KeymodeKey.Vsrg(4), new Dictionary<string, string>())),
                Is.EqualTo((1, rated)));
        }

        [Test]
        public void APlayThatCannotBeJudgedKeepsItsRowAndCountsOnceItCan()
        {
            (BeatmapSet set1, BeatmapDifficulty chart1) = R7RatingFixtures.TypingChart(1);
            (BeatmapSet set2, BeatmapDifficulty chart2) = R7RatingFixtures.TypingChart(2);
            (BeatmapSet set3, BeatmapDifficulty chart3) = R7RatingFixtures.TypingChart(3);
            Saved fine = Save(set1, chart1, 1);
            Saved missing = Save(set2, chart2, 2);
            Saved failing = Save(set3, chart3, 3);
            PlayStore store = Waiting(fine, missing, failing);
            Assert.That(Rating(store), Is.Null, "an old rating does not count");

            // A key no keyboard has stops the judging of the third play.
            string key = chart3.Notes[0].Key;
            chart3.Notes[0].Key = "no such key";
            ReplayRepairReport report = Scan(store, Charts(fine, failing));

            Assert.That((report.ScoredAtR7, report.WaitingForR7, report.MissingReplays), Is.EqualTo((1, 2, 0)));
            PlayRecord judged = store.GetByReplayPath(fine.Path)!;
            Assert.That(judged.R7Grade, Is.Not.Empty);
            Assert.That(Rating(store), Is.EqualTo(judged.RhythmScore));
            foreach (Saved waiting in new[] { missing, failing })
            {
                PlayRecord kept = store.GetByReplayPath(waiting.Path)!;
                // The one whose judging failed is marked, so that it is not tried again.
                int mark = waiting == failing ? -R7Evaluator.Version : 0;
                Assert.That((kept.R7Version, kept.R7Grade, kept.RhythmScore), Is.EqualTo((mark, "", (double?)99.0)));
            }

            // The failed play is not tried again, whatever the chart says now; the missing one is, and is found.
            chart3.Notes[0].Key = key;
            report = Scan(store, Charts(fine, missing, failing));

            Assert.That((report.ScoredAtR7, report.WaitingForR7), Is.EqualTo((1, 0)));
            PlayRecord untried = store.GetByReplayPath(failing.Path)!;
            Assert.That((untried.R7Version, untried.R7Grade, untried.RhythmScore), Is.EqualTo((-R7Evaluator.Version, "", (double?)99.0)));

            // The mark of another version of the evaluator does not hold this one back.
            database!.ExecuteWriteTransaction((connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"UPDATE plays SET r7_version = {-(R7Evaluator.Version + 1)} WHERE r7_version < 0;";
                command.ExecuteNonQuery();
            });
            report = Scan(store, Charts(fine, missing, failing));

            Assert.That((report.ScoredAtR7, report.WaitingForR7), Is.EqualTo((1, 0)));
            Assert.That(Rating(store), Is.EqualTo(new[] { fine, missing, failing }.Average(p => store.GetByReplayPath(p.Path)!.RhythmScore!.Value)).Within(1e-9));
        }

        [Test]
        public void ReadingAChangedReplayWithoutItsChartLosesNoRating()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.TypingChart(4);
            Saved play = Save(set, chart, 4);
            database = OpenRtDatabase.Open(root);
            var store = new PlayStore(database);
            Scan(store, Charts(play));
            PlayRecord before = store.GetByReplayPath(play.Path)!;
            Assert.That(before.R7Grade, Is.Not.Empty);

            File.SetLastWriteTimeUtc(play.FullPath, DateTime.UtcNow.AddMinutes(-7));
            Assert.That(Scan(store, _ => default).IndexedPlays, Is.EqualTo(1));

            PlayRecord after = store.GetByReplayPath(play.Path)!;
            Assert.That(R7Of(after), Is.EqualTo(R7Of(before)));
            Assert.That(after.WriteTicks, Is.Not.EqualTo(before.WriteTicks));
        }

        [Test]
        public void AStoppedPassGoesOnWithWhatIsLeft()
        {
            var plays = new List<Saved>();
            for (int c = 1; c <= 3; c++)
            {
                (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.TypingChart(c);
                for (int i = 0; i < 40; i++) plays.Add(Save(set, chart, c * 100 + i));
            }
            PlayStore store = Waiting(plays.ToArray());
            Func<string, ResolvedReplayChart> charts = Charts(plays.ToArray());

            using var stop = new CancellationTokenSource();
            int read = 0;
            Scan(store, hash =>
            {
                if (++read == 3) stop.Cancel();
                return charts(hash);
            }, stop.Token);

            // The full batch was saved before the stop; the rest is still in line.
            Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(120 - 64));
            Assert.That(store.CountPlays(), Is.EqualTo(120));

            Assert.That(Scan(store, charts).ScoredAtR7, Is.EqualTo(120 - 64));
            Assert.That(store.LoadPlaysWithoutR7(), Is.Empty);
        }

        [Test]
        public void TheBackgroundPassWaitsForThePlayToEndAndSaysWhenItIsDone()
        {
            (BeatmapSet set, BeatmapDifficulty chart) = R7RatingFixtures.TypingChart(5);
            Saved play = Save(set, chart, 5);
            PlayStore store = Waiting(play);
            using var scanner = new ReplayRepairScanner(root, store, Charts(play), report: _ => { });
            var passes = new List<ReplayRepairReport>();
            scanner.PassCompleted += passes.Add;

            scanner.PauseForPlay();
            scanner.Start();
            Assert.That(scanner.WaitForIdle(TimeSpan.FromMilliseconds(200)), Is.False);
            Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(1));

            scanner.ResumeAfterPlay();
            Assert.That(scanner.WaitForIdle(TimeSpan.FromMinutes(1)), Is.True);

            Assert.That(passes.Select(p => p.ScoredAtR7), Is.EqualTo(new[] { 1 }));
            Assert.That(store.LoadPlaysWithoutR7(), Is.Empty);
        }
    }
}
