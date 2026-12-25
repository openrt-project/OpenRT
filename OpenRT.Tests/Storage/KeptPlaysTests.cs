using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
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
            (set, chart) = P7RatingFixtures.TypingChart(1, notes: 24);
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
            ReplayPath.WriteAtomic(root, P7RatingFixtures.Play(chart, seed), set.Meta.SongName);

        // Saved and indexed plays, each with a result at R7 and a rating.
        private List<ReplayWriteResult> Saved(int count)
        {
            var written = Enumerable.Range(1, count).Select(Write).ToList();
            Scan();
            Assert.That(Rows(), Has.Count.EqualTo(count));
            Assert.That(Rows(), Has.All.Matches<PlayRecord>(r => r.P7Grade.Length > 0 && r.RhythmScore != null && r.MeanErrorMs != null));
            return written;
        }

        private List<PlayRecord> Rows() => store.GetTopPlaysForChart(chart.ChartHash!, limit: 1000);

        // Everything of a play that does not say where its file is.
        private static object Result(PlayRecord r) => (
            (r.ReplaySha256, r.PlayedAtUtc, r.Score, r.AccuracyE5, r.MaxCombo, r.Grade, r.Miss),
            (r.OverallDifficulty, r.MeanErrorMs, r.UnstableRate),
            (r.P7Version, r.P7Score, r.P7AccuracyE5, r.P7Grade, r.RhythmScore, r.Pp));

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

        // The second case puts the folder inside the one a new play has made, so every file has another path.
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
