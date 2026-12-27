using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Storage;

namespace OpenRT.Tests.Storage
{
    /// <summary>
    /// A play stays in the database when its replay file is missing, damaged or cannot be read, and is connected with the
    /// file again, as it was, when the file comes back.
    /// </summary>
    [TestFixture]
    public class KeptPlaysTests
    {
        private const string MissingLine = "without a replay file";

        private string root = "";
        private OpenRtDatabase database = null!;
        private PlayStore store = null!;
        private BeatmapSet set = null!;
        private BeatmapDifficulty chart = null!;
        private readonly List<string> log = new();

        private string Replays => ChartLibrary.ReplaysDirectory(root);
        private string Elsewhere => Path.Combine(root, "left-behind");

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-kept-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            database = OpenRtDatabase.Open(root);
            store = new PlayStore(database);
            (set, chart) = R7RatingFixtures.TypingChart(1, notes: 24);
            log.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            database.Dispose();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private Func<string, ResolvedReplayChart> WithChart => hash =>
            hash == chart.ChartHash ? new ResolvedReplayChart(set, chart) : default;

        private static Func<string, ResolvedReplayChart> WithoutChart => _ => default;

        private ReplayRepairScanner Scanner(Func<string, ResolvedReplayChart>? charts = null) =>
            new(root, store, charts ?? WithChart, report: log.Add);

        private ReplayRepairReport Scan(Func<string, ResolvedReplayChart>? charts = null)
        {
            using var scanner = Scanner(charts);
            return scanner.ScanOnce();
        }

        private ReplayWriteResult Write(int seed) =>
            ReplayPath.WriteAtomic(root, R7RatingFixtures.Play(chart, seed), set.Meta.SongName);

        // Saved and indexed plays, each with a result at R7 and a rating.
        private List<ReplayWriteResult> Saved(int count)
        {
            var written = Enumerable.Range(1, count).Select(Write).ToList();
            Scan();
            Assert.That(Rows(), Has.Count.EqualTo(count));
            Assert.That(Rows(), Has.All.Matches<PlayRecord>(r => r.R7Grade.Length > 0 && r.RhythmScore != null && r.MeanErrorMs != null));
            return written;
        }

        private List<PlayRecord> Rows() => store.GetTopPlaysForChart(chart.ChartHash!, limit: 1000);

        // Everything of a play that does not say where its file is.
        private static object Result(PlayRecord r) => (
            (r.ReplaySha256, r.PlayedAtUtc, r.Score, r.AccuracyE5, r.MaxCombo, r.Grade, r.Miss),
            (r.OverallDifficulty, r.MeanErrorMs, r.UnstableRate),
            (r.R7Version, r.R7Score, r.R7AccuracyE5, r.R7Grade, r.RhythmScore, r.Pp));

        private Dictionary<string, object> Results() => Rows().ToDictionary(r => r.ReplaySha256, Result);

        private void LeaveReplaysBehind() => Directory.Move(Replays, Elsewhere);

        // As a copy that does not keep file times does.
        private static void Touch(string folder)
        {
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-3));
        }

        [Test]
        public void PlaysStayWhenTheReplaysAreLeftBehind()
        {
            Saved(200);
            var before = Results();
            LeaveReplaysBehind();

            Scan();
            Assert.That(Rows(), Has.Count.EqualTo(200), "no Replays folder");
            Assert.That(Results(), Is.EquivalentTo(before));

            // A new play makes the folder again, with one replay in it and two hundred plays without theirs.
            ReplayWriteResult added = Write(201);
            Scan();
            Scan();

            Assert.That(Rows(), Has.Count.EqualTo(201), "one new replay");
            Assert.That(store.GetByReplayPath(added.RelativePath), Is.Not.Null);
            Assert.That(Results().Where(r => r.Key != added.ReplaySha256), Is.EquivalentTo(before));
        }

        [TestCase("missing", 6)]
        [TestCase("empty", 6)]
        [TestCase("half", 3)]
        [TestCase("one", 1)]
        public void TheLogSaysOnceHowManyPlaysHaveNoReplayFile(string lost, int missing)
        {
            var written = Saved(6);
            switch (lost)
            {
                case "missing":
                    LeaveReplaysBehind();
                    break;
                case "empty":
                    LeaveReplaysBehind();
                    Directory.CreateDirectory(Replays);
                    break;
                default:
                    for (int i = 0; i < missing; i++) File.Delete(written[i].FullPath);
                    break;
            }

            using var scanner = Scanner();
            scanner.ScanOnce();
            scanner.ScanOnce();

            Assert.That(Rows(), Has.Count.EqualTo(6));
            Assert.That(log.Where(line => line.Contains(MissingLine, StringComparison.Ordinal)).ToList(),
                Is.EqualTo(new[] { $"[INFO] plays without a replay file, all kept: {missing}" }));
        }

        [Test]
        public void ARefreshOfTheSongsKeepsPlaysWhoseReplaysWentAway()
        {
            var written = Saved(4);
            using var scanner = Scanner();
            scanner.Start();
            Assert.That(scanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the pass after the songs loaded"));

            File.Delete(written[0].FullPath);
            scanner.Start();
            Assert.That(scanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the pass after a refresh"));
            Assert.That(Rows(), Has.Count.EqualTo(4), "one file gone");

            LeaveReplaysBehind();
            scanner.Start();
            Assert.That(scanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the pass after a second refresh"));
            Assert.That(Rows(), Has.Count.EqualTo(4), "the folder gone");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AReplayCopiedHalfwayKeepsItsPlay(bool chartThere)
        {
            var written = Saved(3);
            var before = Results();
            byte[] whole = File.ReadAllBytes(written[0].FullPath);
            File.WriteAllBytes(written[0].FullPath, whole[..(whole.Length / 2)]);

            Assert.That(Scan(chartThere ? WithChart : WithoutChart).CorruptFiles, Is.EqualTo(1));
            Assert.That(Results(), Is.EquivalentTo(before));

            File.WriteAllBytes(written[0].FullPath, whole);
            Touch(Replays);
            Scan(chartThere ? WithChart : WithoutChart);

            Assert.That(Rows(), Has.Count.EqualTo(3));
            Assert.That(Results(), Is.EquivalentTo(before));
        }

        [Test]
        public void AReplayThatCannotBeReadKeepsItsPlay()
        {
            var written = Saved(3);
            var before = Results();
            Touch(Replays);
            using (new FileStream(written[0].FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(Scan().CorruptFiles, Is.EqualTo(1), "the held file cannot be opened");
                Assert.That(Results(), Is.EquivalentTo(before));
            }
        }

        // A link to nowhere stands for a folder on a drive that is not plugged in.
        [TestCase("nowhere")]
        [TestCase("itself")]
        public void AFolderThatCannotBeReachedLosesNoPlay(string linkedTo)
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("Making a link needs a right that not every Windows account has.");
                return;
            }

            Saved(3);
            var before = Results();
            LeaveReplaysBehind();
            Directory.CreateSymbolicLink(Replays, linkedTo == "itself" ? Replays : Path.Combine(root, "unplugged"));
            try
            {
                Scan();
            }
            finally
            {
                File.Delete(Replays);
            }

            Assert.That(Results(), Is.EquivalentTo(before));
        }

        [Test]
        public void AFolderThatMayNotBeReadLosesNoPlay()
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("Folder permissions are set this way on Linux only.");
                return;
            }

            Saved(3);
            var before = Results();
            UnixFileMode mode = File.GetUnixFileMode(Replays);
            File.SetUnixFileMode(Replays, UnixFileMode.None);
            try
            {
                if (CanList(Replays)) Assert.Ignore("This account reads folders whatever their permissions say.");
                Scan();
            }
            finally
            {
                File.SetUnixFileMode(Replays, mode);
            }

            Assert.That(Results(), Is.EquivalentTo(before));
        }

        private static bool CanList(string folder)
        {
            try
            {
                _ = Directory.GetFiles(folder);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        // Nested puts the folder inside the one a new play has made, so every file has another path.
        [TestCase(false, true)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        public void ReplaysCopiedBackBelongToTheirPlaysAgain(bool nested, bool chartThere)
        {
            var written = Saved(5);
            var before = Results();
            LeaveReplaysBehind();
            Scan(WithoutChart);

            if (nested) Directory.CreateDirectory(Replays);
            string back = nested ? Path.Combine(Replays, "Replays") : Replays;
            Directory.Move(Elsewhere, back);
            Touch(Replays);
            log.Clear();
            ReplayRepairReport report = Scan(chartThere ? WithChart : WithoutChart);
            Scan(chartThere ? WithChart : WithoutChart);

            Assert.That(report.IndexedPlays, Is.EqualTo(5), "the lists read them again");
            Assert.That(Rows(), Has.Count.EqualTo(5), "no doubles");
            Assert.That(Results(), Is.EquivalentTo(before));
            string prefix = nested ? "Replays/Replays/" : "Replays/";
            Assert.That(
                Rows().Select(r => r.ReplayPath),
                Is.EquivalentTo(written.Select(w => prefix + w.RelativePath["Replays/".Length..])));
            Assert.That(log, Has.None.Contains(MissingLine));
        }

        // A further file holding the replay of a saved play, as a backup or a sync tool's conflict copy.
        private string CopyOf(ReplayWriteResult replay, string folder)
        {
            string copy = Path.Combine(Replays, folder, Path.GetFileName(replay.FullPath));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(replay.FullPath, copy);
            return copy;
        }

        private string Relative(string file) => ReplayPath.NormalizeRelativePath(root, file);

        private IEnumerable<string> Paths() => Rows().Select(r => r.ReplayPath);

        [TestCase(true)]
        [TestCase(false)]
        public void ACopyOfAReplayIsNoSecondPlay(bool chartThere)
        {
            var written = Saved(3);
            var before = Results();
            string copy = CopyOf(written[0], "backup");
            Func<string, ResolvedReplayChart> charts = chartThere ? WithChart : WithoutChart;

            Scan(charts);
            Assert.That(Rows(), Has.Count.EqualTo(3), "the copy is there");
            Scan(charts);
            Assert.That(Rows(), Has.Count.EqualTo(3), "on a second pass");

            File.Delete(copy);
            Scan(charts);
            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(Paths(), Is.EquivalentTo(written.Select(w => w.RelativePath)));
        }

        [Test]
        public void TheCopyTakesOverWhenTheOriginalGoes()
        {
            var written = Saved(3);
            var before = Results();
            string copy = CopyOf(written[0], "backup");
            Scan();

            File.Delete(written[0].FullPath);
            Scan();

            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(Paths(), Is.EquivalentTo(new[] { Relative(copy), written[1].RelativePath, written[2].RelativePath }));
        }

        [Test]
        public void TwoCopiesComingBackForOneLostPlayAreOnePlay()
        {
            var written = Saved(2);
            var before = Results();
            byte[] replay = File.ReadAllBytes(written[0].FullPath);
            File.Delete(written[0].FullPath);
            Scan();

            foreach (string folder in new[] { "first", "second" })
            {
                Directory.CreateDirectory(Path.Combine(Replays, folder));
                File.WriteAllBytes(Path.Combine(Replays, folder, "play.ortr"), replay);
            }
            Scan();
            Scan();

            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(Paths(), Is.EquivalentTo(new[] { "Replays/first/play.ortr", written[1].RelativePath }));
        }

        [Test]
        public void AStartBetweenCopyingAFolderAndDeletingItAddsNoPlay()
        {
            var written = Saved(3);
            var before = Results();
            var copies = written.Select(w => CopyOf(w, "moved")).ToList();

            Scan();
            Assert.That(Rows(), Has.Count.EqualTo(3), "both folders are there");
            foreach (ReplayWriteResult original in written) File.Delete(original.FullPath);
            Scan();

            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(Paths(), Is.EquivalentTo(copies.Select(Relative)));
        }

        [TestCase("itself")]
        [TestCase("copies")]
        public void ALinkedFolderInsideTheReplaysAddsNoPlay(string linkedTo)
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Ignore("Making a link needs a right that not every Windows account has.");
                return;
            }

            var written = Saved(3);
            var before = Results();
            string target = Replays;
            if (linkedTo == "copies")
            {
                Directory.CreateDirectory(Elsewhere);
                foreach (ReplayWriteResult w in written) File.Copy(w.FullPath, Path.Combine(Elsewhere, Path.GetFileName(w.FullPath)));
                target = Elsewhere;
            }
            string link = Path.Combine(Replays, "linked");
            Directory.CreateSymbolicLink(link, target);
            try
            {
                Scan();
                Scan();
            }
            finally
            {
                File.Delete(link);
            }

            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(Rows(), Has.Count.EqualTo(3));
        }

        // An earlier version listed a copy as a play of its own. The row of one of the two says less about the play.
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public async Task TwoRowsOfOneReplayBecomeOne(bool laterSaysLess, bool copyStillThere)
        {
            var written = Saved(3);
            var before = Results();
            PlayRecord row = store.GetByReplayPath(written[0].RelativePath)!;
            string copy = Path.Combine(Replays, "backup", "play.ortr");
            await store.UpsertAsync(row with { ReplayPath = Relative(copy) });
            if (copyStillThere)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(written[0].FullPath, copy);
            }
            string poorer = laterSaysLess ? Relative(copy) : written[0].RelativePath;
            database.ExecuteWriteTransaction((connection, transaction) =>
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "UPDATE plays SET r7_version = 0, r7_grade = '', rhythm_score = NULL, mean_error_ms = NULL WHERE replay_path = $path;";
                command.Parameters.AddWithValue("$path", poorer);
                command.ExecuteNonQuery();
            });
            Assert.That(Rows(), Has.Count.EqualTo(4));

            Scan(WithoutChart);
            Scan(WithoutChart);

            Assert.That(Rows(), Has.Count.EqualTo(3));
            Assert.That(Results(), Is.EquivalentTo(before));
            string kept = store.GetTopPlaysForChart(chart.ChartHash!, limit: 10).Single(r => r.ReplaySha256 == row.ReplaySha256).ReplayPath;
            Assert.That(File.Exists(ReplayPath.ResolveFullPath(root, kept)), Is.True, "the row names a file that is there");
        }

        [Test]
        public async Task AScanStoppedWhileItRemovesRepeatedRowsDoesNotReadTheDatabaseAgain()
        {
            var written = Saved(1);
            PlayRecord row = store.GetByReplayPath(written[0].RelativePath)!;
            await store.UpsertAsync(row with { ReplayPath = Relative(Path.Combine(Replays, "backup", "play.ortr")) });
            using var closing = new CancellationTokenSource();
            using var scanner = Scanner();
            bool closed = false;
            scanner.BatchSaved += () =>
            {
                closing.Cancel();
                database.Dispose();
                closed = true;
            };

            scanner.ScanOnce(closing.Token);

            Assert.That(closed, Is.True, "the repeated row was removed");
            Assert.That(log, Has.None.Contains("ERR_REPLAY_REPAIR_DB_READ_FAILED"));
        }

        // A converted replay says nothing of when it was played, so the time its file was written stands in.
        [TestCase(false)]
        [TestCase(true)]
        public void ReadingAReplayAgainKeepsTheDateOfItsPlay(bool moved)
        {
            OrtrReplay replay = R7RatingFixtures.Play(chart, 7);
            replay.PlayedAtUnixSeconds = null;
            ReplayWriteResult written = ReplayPath.WriteAtomic(root, replay, set.Meta.SongName, new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero));
            File.SetLastWriteTimeUtc(written.FullPath, new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc));
            Scan();
            string playedAt = Rows().Single().PlayedAtUtc;
            Assert.That(playedAt, Is.EqualTo("2026-03-04T05:06:07Z"));

            if (moved) File.Move(written.FullPath, Path.Combine(Replays, "moved.ortr"));
            Touch(Replays);
            Scan();

            Assert.That(Rows().Single().PlayedAtUtc, Is.EqualTo(playedAt));
        }

        [Test]
        public void AFileExchangedForAnotherReplayLosesNoPlay()
        {
            var written = Saved(2);
            var before = Results();
            byte[] first = File.ReadAllBytes(written[0].FullPath);
            ReplayWriteResult other = Write(3);
            File.Move(other.FullPath, written[0].FullPath, overwrite: true);
            Touch(Replays);

            Scan();
            Scan();

            Assert.That(Rows(), Has.Count.EqualTo(3));
            Assert.That(Results().Where(r => r.Key != other.ReplaySha256), Is.EquivalentTo(before));
            Assert.That(store.GetByReplayPath(written[0].RelativePath)!.ReplaySha256, Is.EqualTo(other.ReplaySha256));

            // The replay that was there comes back under another name and belongs to its play again.
            File.WriteAllBytes(Path.Combine(Replays, "first.ortr"), first);
            Scan();

            Assert.That(Rows(), Has.Count.EqualTo(3));
            Assert.That(store.GetByReplayPath("Replays/first.ortr")!.ReplaySha256, Is.EqualTo(written[0].ReplaySha256));
        }

        [Test]
        public void TwoFilesThatSwapTheirNamesKeepBothPlays()
        {
            var written = Saved(2);
            var before = Results();
            string spare = Path.Combine(root, "spare.ortr");
            File.Move(written[0].FullPath, spare);
            File.Move(written[1].FullPath, written[0].FullPath);
            File.Move(spare, written[1].FullPath);
            Touch(Replays);

            Scan();
            Assert.That(Rows(), Has.Count.EqualTo(2), "after one pass");
            Scan();

            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(store.GetByReplayPath(written[1].RelativePath)!.ReplaySha256, Is.EqualTo(written[0].ReplaySha256));
            Assert.That(store.GetByReplayPath(written[0].RelativePath)!.ReplaySha256, Is.EqualTo(written[1].ReplaySha256));
        }

        [Test]
        public void AnOldReplayBackUnderItsOwnNameLeavesTheNewerPlayItsRow()
        {
            var written = Saved(1);
            byte[] first = File.ReadAllBytes(written[0].FullPath);
            ReplayWriteResult newer = Write(2);
            File.Move(newer.FullPath, written[0].FullPath, overwrite: true);
            Touch(Replays);
            Scan();
            var both = Results();
            Assert.That(both, Has.Count.EqualTo(2));

            File.WriteAllBytes(written[0].FullPath, first);
            Scan();
            Scan();

            Assert.That(Results(), Is.EquivalentTo(both));
            Assert.That(store.GetByReplayPath(written[0].RelativePath)!.ReplaySha256, Is.EqualTo(written[0].ReplaySha256));
        }

        // The chart is read between the look for the file of a waiting play and the reading of it.
        [Test]
        public void AFileExchangedWhileItsPlayWaitsForR7LeavesThatPlay()
        {
            ReplayWriteResult waiting = Write(1);
            Scan(WithoutChart);
            var before = Results();
            string other = Path.Combine(root, "other.ortr");
            File.Move(Write(2).FullPath, other);

            ReplayRepairReport report = Scan(hash =>
            {
                File.Copy(other, waiting.FullPath, overwrite: true);
                return WithChart(hash);
            });

            Assert.That((report.ScoredAtR7, report.WaitingForR7), Is.EqualTo((0, 1)));
            Assert.That(Results(), Is.EquivalentTo(before));
            Assert.That(store.LoadPlaysWithoutR7(), Has.Count.EqualTo(1), "not marked as failed");

            Scan();

            Assert.That(Rows(), Has.Count.EqualTo(2));
            Assert.That(Results().Where(r => r.Key == waiting.ReplaySha256), Is.EquivalentTo(before));
        }

        // Schema 4 is that of a released version, which saved no result at R7.
        [Test]
        public void AnOlderDatabaseUpgradedWithoutItsReplaysKeepsEveryPlay()
        {
            Saved(4);
            var played = Rows().Select(r => (r.ReplaySha256, r.Score, r.AccuracyE5, r.MaxCombo, r.Miss)).ToList();
            var before = Results();
            database.ExecuteWriteTransaction(OldSchema.BackToVersion4);
            database.Dispose();
            LeaveReplaysBehind();

            database = OpenRtDatabase.Open(root);
            store = new PlayStore(database);
            Scan();

            Assert.That(Rows().Select(r => (r.ReplaySha256, r.Score, r.AccuracyE5, r.MaxCombo, r.Miss)), Is.EquivalentTo(played));

            Directory.Move(Elsewhere, Replays);
            Scan();

            Assert.That(Rows(), Has.Count.EqualTo(4));
            Assert.That(Results(), Is.EquivalentTo(before), "judged at R7 again once the replays are there");
        }
    }
}
