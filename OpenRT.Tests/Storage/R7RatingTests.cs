using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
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
    /// Every play is judged again at R7 for ratings: the same inputs give the same result under any rules, a database of
    /// schema 4 keeps every row, and the scanner judges the plays that wait without losing what it cannot judge.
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

        // ---- The upgrade from schema 4. ----

        private static List<Dictionary<string, object>> Rows(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM plays ORDER BY id;";
            using var reader = command.ExecuteReader();
            var rows = new List<Dictionary<string, object>>();
            while (reader.Read())
            {
                var row = new Dictionary<string, object>();
                for (int i = 0; i < reader.FieldCount; i++) row[reader.GetName(i)] = reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }

        private static object Scalar(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar()!;
        }

        private static SqliteConnection OpenFile(string path)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
            connection.Open();
            return connection;
        }

        // Plays of every ruleset, with and without the optional values, and rows no game would write.
        private void SeedSchema4()
        {
            using var seeded = OpenRtDatabase.Open(root);
            seeded.ExecuteWriteTransaction((connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                var random = new Random(9);
                string[] odd = { "'abc'", "-5", "9223372036854775807", "1e308", "''", "x'00ff'" };
                for (int i = 0; i < 300; i++)
                {
                    int ruleset = i % 6;
                    bool lanes = ruleset is 2 or 3 or 5;
                    string hash = i % 17 == 0 ? "" : new string((char)('a' + i % 6), 64);
                    string Maybe(string value) => i % 3 == 0 ? "NULL" : value;
                    string score = i % 23 == 0 ? odd[random.Next(odd.Length)] : random.Next(1_000_000).ToString(CultureInfo.InvariantCulture);
                    command.CommandText = $"""
                        INSERT INTO plays (
                            replay_path, chart_hash, chart_name, player, played_at_utc, ruleset, mode, key_count,
                            score, accuracy, accuracy_e5, max_combo, grade,
                            marvelous, perfect, great, good, bad, miss, judge_level, overall_difficulty, od_override,
                            rhythm_score, pp, mean_error_ms, storyboard_visuals,
                            r7_score, r7_accuracy, r7_accuracy_e5, r7_grade,
                            r7_marvelous, r7_perfect, r7_great, r7_good, r7_bad, r7_miss
                        ) VALUES (
                            'Replays/{i}-é.ortr', '{hash}', {Maybe("'Hard'")}, {Maybe("'Nova'")}, '2026-12-01T00:00:00Z',
                            {ruleset}, {(lanes ? 1 : 0)}, {(lanes ? 4 : 41)},
                            {score}, 97.5, 9750000, 120, 'S', 100, 10, 5, 1, 0, 2, {Maybe("4")}, 7.0, {Maybe("8.0")},
                            {Maybe("12.25")}, {Maybe("80.5")}, {Maybe("-3.5")}, {Maybe("1")},
                            {i}, 98.25, 9825000, {(i % 2 == 0 ? "'A'" : "''")}, 90, 20, 5, 1, 0, 2
                        );
                        """;
                    command.ExecuteNonQuery();
                }
                OldSchema.BackToVersion4(connection, transaction);
            });
        }

        [Test]
        public void TheUpgradeToSchema5KeepsEveryRowAndACopyOfTheOldFile()
        {
            SeedSchema4();
            string path = OpenRtDatabase.PathIn(root);
            string backup = OpenRtDatabase.BackupPathOf(path);
            List<Dictionary<string, object>> before;
            using (var connection = OpenFile(path)) before = Rows(connection);
            Assert.That(File.Exists(backup), Is.False);

            database = OpenRtDatabase.Open(root);

            using (var connection = database.CreateConnection())
            {
                Assert.That(Scalar(connection, "PRAGMA user_version;"), Is.EqualTo((long)OpenRtDatabase.CurrentSchemaVersion));
                List<Dictionary<string, object>> after = Rows(connection);
                Assert.That(after, Has.Count.EqualTo(300));
                for (int i = 0; i < before.Count; i++)
                {
                    foreach (var (column, value) in before[i])
                    {
                        string now = column.StartsWith("j4_", StringComparison.Ordinal) ? "r7_" + column[3..] : column;
                        Assert.That(after[i][now], Is.EqualTo(column == "j4_grade" ? "" : value), $"row {i}, {column}");
                    }
                    Assert.That((after[i]["r7_version"], after[i]["rhythm_judge_level"]), Is.EqualTo(((object)0L, (object)DBNull.Value)));
                }
            }

            using (var copy = OpenFile(backup))
            {
                Assert.That(Scalar(copy, "PRAGMA user_version;"), Is.EqualTo(4L));
                Assert.That(Rows(copy), Is.EqualTo(before));
            }
            Assert.That(Directory.GetFiles(root, "*.partial"), Is.Empty);

            var store = new PlayStore(database);
            Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(300));
            Assert.That(() => store.GetTopPlaysForChart(new string('b', 64)), Throws.Nothing);

            // Opening again changes neither the file nor the copy.
            DateTime copied = File.GetLastWriteTimeUtc(backup);
            database.Dispose();
            database = OpenRtDatabase.Open(root);
            Assert.That(File.GetLastWriteTimeUtc(backup), Is.EqualTo(copied));
            Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(300));
        }

        [Test]
        public void AnUpgradeCutShortStartsAgainWithoutLosingARow()
        {
            SeedSchema4();
            string path = OpenRtDatabase.PathIn(root);
            List<Dictionary<string, object>> before;
            using (var connection = OpenFile(path))
            {
                before = Rows(connection);
                // A table under the name of the second new index stops the upgrade after the columns were renamed.
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE idx_plays_chart_p7_acc (x);";
                command.ExecuteNonQuery();
            }

            Assert.Throws<SqliteException>(() => OpenRtDatabase.Open(root));

            using (var connection = OpenFile(path))
            {
                Assert.That(Scalar(connection, "PRAGMA user_version;"), Is.EqualTo(4L));
                Assert.That(Rows(connection), Is.EqualTo(before));
                using var command = connection.CreateCommand();
                command.CommandText = "DROP TABLE idx_plays_chart_p7_acc;";
                command.ExecuteNonQuery();
            }
            database = OpenRtDatabase.Open(root);
            Assert.That(new PlayStore(database).CountPlays(), Is.EqualTo(300));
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

        // Rows as the upgrade leaves them: indexed, with the rating of the old kind and no R7 result.
        private PlayStore Upgraded(params Saved[] plays)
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
            PlayStore store = Upgraded(fine, missing, failing);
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
            PlayStore store = Upgraded(plays.ToArray());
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
            PlayStore store = Upgraded(play);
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
