using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Snapshots;
using OpenRT.Timing;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SnapshotToolingTests
    {
        private string root = null!;
        private readonly List<string> log = new();

        [SetUp]
        public void SetUp()
        {
            root = Directory.CreateTempSubdirectory("openrt-snapshot-tooling-").FullName;
            log.Clear();
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine(new[] { root }.Concat(parts).ToArray())).FullName;

        private static void SavePng(string folder, string file, RgbaPixel color)
        {
            var image = new RgbaImage(4, 4, color);
            PngFile.Write(Path.Combine(folder, file), image.Pixels, image.Width, image.Height);
        }

        /// <summary>A source checkout and a linked worktree of it, laid out as git does.</summary>
        private (string Main, string Worktree) MakeWorktree()
        {
            string main = Dir("main");
            File.WriteAllText(Path.Combine(main, UserStorage.SolutionFile), "");
            string gitDir = Dir("main", ".git", "worktrees", "wt");
            File.WriteAllText(Path.Combine(gitDir, "commondir"), "../..\n");
            string worktree = Dir("wt-root");
            File.WriteAllText(Path.Combine(worktree, UserStorage.SolutionFile), "");
            File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {gitDir}\n");
            return (main, worktree);
        }

        [Test]
        public void TestALinkedWorktreeFindsTheMainCheckoutAndANormalCheckoutIsItsOwnMain()
        {
            var (main, worktree) = MakeWorktree();

            Assert.That(SourceCheckout.MainRoot(worktree), Is.EqualTo(main));
            Assert.That(SourceCheckout.MainRoot(main), Is.EqualTo(main));
            Assert.That(SourceCheckout.MainRoot(Dir("no-git")), Is.EqualTo(Path.Combine(root, "no-git")));
        }

        [Test]
        public void TestTheCheckoutRootIsTheNearestFolderWithTheSolutionFile()
        {
            var (_, worktree) = MakeWorktree();
            string program = Dir("wt-root", "OpenRT", "bin", "Debug", "net10.0");

            Assert.That(SourceCheckout.FindRoot(program), Is.EqualTo(worktree));
            Assert.That(SourceCheckout.FindRoot(Dir("elsewhere")), Is.Null);
        }

        [Test]
        public void TestTheStoreIsInTheMainCheckoutOfAWorktreeUnlessTheVariableNamesAFolder()
        {
            var (main, _) = MakeWorktree();
            string program = Dir("wt-root", "OpenRT", "bin");
            string custom = Path.Combine(root, "elsewhere", "store");

            Assert.That(SnapshotStore.Root(program, _ => null), Is.EqualTo(Path.Combine(main, ".local", "snapshots")));
            Assert.That(SnapshotStore.Root(program, name => name == SnapshotStore.StoreVariable ? custom : null), Is.EqualTo(custom));
            Assert.That(() => SnapshotStore.Root(program, name => name == SnapshotStore.StoreVariable ? "relative/store" : null),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_STORE_UNAVAILABLE"));
            Assert.That(() => SnapshotStore.Root(Dir("elsewhere"), _ => null),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_STORE_UNAVAILABLE"));
        }

        [Test]
        public void TestABaselineIsALabelInTheStoreOrAFolderPath()
        {
            string store = Dir("store");
            string labeled = Dir("store", "release");
            SavePng(labeled, "01-a.png", new RgbaPixel(1, 2, 3, 255));
            string folder = Dir("some", "folder");
            SavePng(folder, "01-a.png", new RgbaPixel(1, 2, 3, 255));

            Assert.That(SnapshotStore.ResolveBaseline("release", () => store), Is.EqualTo(labeled));
            Assert.That(SnapshotStore.ResolveBaseline(folder, () => throw new InvalidOperationException("the store is not needed")), Is.EqualTo(folder));
            Assert.That(() => SnapshotStore.ResolveBaseline("nothing", () => store),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_BASELINE_MISSING"));
            Assert.That(() => SnapshotStore.ResolveBaseline("bad label", () => store),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_LABEL_INVALID"));
        }

        [Test]
        public void TestApprovingAFilteredRunReplacesOnlyItsShotsAndReplaceEmptiesTheBaseline()
        {
            string store = Dir("store");
            string baseline = Dir("store", "release");
            SavePng(baseline, "01-a.png", new RgbaPixel(10, 10, 10, 255));
            SavePng(baseline, "02-b.png", new RgbaPixel(10, 10, 10, 255));
            string run = Dir("run");
            SavePng(run, "07-b.png", new RgbaPixel(200, 200, 200, 255));
            Dir("run", "diff");
            SavePng(Path.Combine(run, "diff"), "b.png", new RgbaPixel(255, 0, 0, 255));

            SnapshotStore.Approve(run, "release", replace: false, store);

            Assert.That(Directory.GetFiles(baseline, "*.png").Select(Path.GetFileName).Order(), Is.EqualTo(new[] { "01-a.png", "07-b.png" }));
            Assert.That(ImageDecoding.DecodeFile(Path.Combine(baseline, "07-b.png"), out var b), Is.EqualTo(ImageReadStatus.Ok));
            Assert.That(b![0, 0].R, Is.EqualTo(200));

            SnapshotStore.Approve(run, "release", replace: true, store);

            Assert.That(Directory.GetFiles(baseline, "*.png").Select(Path.GetFileName), Is.EqualTo(new[] { "07-b.png" }));
        }

        [Test]
        public void TestApprovingAnEmptyOrMissingRunIsRefused()
        {
            string store = Dir("store");

            Assert.That(() => SnapshotStore.Approve(Dir("empty"), "release", false, store),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_RUN_MISSING"));
            Assert.That(() => SnapshotStore.Approve(Path.Combine(root, "missing"), "release", false, store),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_RUN_MISSING"));
        }

        [Test]
        public void TestTheLibraryIsTheDataFoldersOrElseTheMainCheckouts()
        {
            var (main, worktree) = MakeWorktree();
            string program = Dir("wt-root", "OpenRT", "bin");
            Dir("main", "Beatmaps");

            Assert.That(SnapshotDataFolder.FindLibrary(worktree, program), Is.EqualTo(Path.Combine(main, "Beatmaps")));

            string own = Dir("wt-root", "Beatmaps");
            Assert.That(SnapshotDataFolder.FindLibrary(worktree, program), Is.EqualTo(own));

            Directory.Delete(own);
            Directory.Delete(Path.Combine(main, "Beatmaps"));
            Assert.That(SnapshotDataFolder.FindLibrary(worktree, program), Is.Null);
        }

        [Test]
        public void TestDeletingAFreshDataFolderLeavesTheLinkedLibraryAlone()
        {
            string library = Dir("library");
            File.WriteAllText(Path.Combine(library, "chart.rtm"), "x");
            string fresh = Dir("fresh");
            File.WriteAllText(Path.Combine(fresh, "settings.json"), "{}");
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(fresh, "Beatmaps"), library);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                Assert.Ignore("Symbolic links are not available here: " + ex.Message);
            }

            Assert.That(SnapshotDataFolder.TryDelete(new StorageLocation(fresh, StorageKind.Snapshot)), Is.True);

            Assert.That(Directory.Exists(fresh), Is.False);
            Assert.That(File.Exists(Path.Combine(library, "chart.rtm")), Is.True);
        }

        [Test]
        public void TestAFreshFolderIsEmptyApartFromTheLinkToTheResolvedFoldersLibrary()
        {
            string player = Dir("player");
            string library = Dir("player", "Beatmaps");
            File.WriteAllText(Path.Combine(library, "chart.rtm"), "x");
            File.WriteAllText(Path.Combine(player, "settings.json"), "{\"secret\":1}");
            var normal = new StorageLocation(player, StorageKind.Development);

            var fresh = SnapshotDataFolder.CreateFresh(normal, Dir("program"), log.Add);
            try
            {
                Assert.That(fresh.Kind, Is.EqualTo(StorageKind.Snapshot));
                Assert.That(fresh.Root, Is.Not.EqualTo(player));
                Assert.That(Directory.Exists(fresh.Root), Is.True);
                Assert.That(File.Exists(Path.Combine(fresh.Root, "settings.json")), Is.False);
                var link = new DirectoryInfo(Path.Combine(fresh.Root, "Beatmaps"));
                if (link.LinkTarget == null) Assert.That(log, Has.Some.Contain("ERR_SNAPSHOT_LIBRARY_LINK_FAILED"));
                else Assert.That(link.LinkTarget, Is.EqualTo(library));
                Assert.That(File.ReadAllText(Path.Combine(player, "settings.json")), Is.EqualTo("{\"secret\":1}"));
            }
            finally
            {
                SnapshotDataFolder.TryDelete(fresh);
            }
        }

        [Test]
        public void TestAFreshFolderWithoutAnyLibraryReportsItAndStillExists()
        {
            var normal = new StorageLocation(Dir("player"), StorageKind.Development);

            var fresh = SnapshotDataFolder.CreateFresh(normal, Dir("program"), log.Add);
            try
            {
                Assert.That(Directory.Exists(fresh.Root), Is.True);
                Assert.That(Directory.Exists(Path.Combine(fresh.Root, "Beatmaps")), Is.False);
                Assert.That(log, Has.Some.Contain("ERR_SNAPSHOT_NO_LIBRARY"));
            }
            finally
            {
                SnapshotDataFolder.TryDelete(fresh);
            }
        }

        [Test]
        public void TestAUsableDataDirOverrideIsKeptByARun()
        {
            string program = Dir("wt-root", "OpenRT", "bin");
            MakeWorktree();
            string chosen = Dir("chosen");
            var resolved = UserStorage.Resolve(program, name => name == UserStorage.OverrideVariable ? chosen : null, false, false, Dir("home"), log.Add);

            var storage = SnapshotDataFolder.ForRun(resolved, program, log.Add);

            Assert.That(resolved.Kind, Is.EqualTo(StorageKind.Override));
            Assert.That(storage, Is.EqualTo(resolved));
        }

        [Test]
        public void TestARelativeDataDirFallsBackToAFreshFolderNotThePlayersOwn()
        {
            var (_, worktree) = MakeWorktree();
            string program = Dir("wt-root", "OpenRT", "bin");

            var resolved = UserStorage.Resolve(program, name => name == UserStorage.OverrideVariable ? "relative/data" : null, false, false, Dir("home"), log.Add);
            var storage = SnapshotDataFolder.ForRun(resolved, program, log.Add);
            try
            {
                Assert.That(resolved.Kind, Is.EqualTo(StorageKind.Development));
                Assert.That(resolved.Root, Is.EqualTo(worktree));
                Assert.That(storage.Kind, Is.EqualTo(StorageKind.Snapshot));
                Assert.That(storage.Root, Is.Not.EqualTo(resolved.Root));
                Assert.That(log, Has.Some.Contain("ERR_STORAGE_OVERRIDE_RELATIVE"));
            }
            finally
            {
                SnapshotDataFolder.TryDelete(storage);
            }
        }

        [Test]
        public void TestAnUnwritableDataDirFallsBackToAFreshFolderNotThePlayersOwn()
        {
            var (_, worktree) = MakeWorktree();
            string program = Dir("wt-root", "OpenRT", "bin");
            // A folder cannot be made below a file.
            string blocker = Path.Combine(root, "a-file");
            File.WriteAllText(blocker, "x");
            string unusable = Path.Combine(blocker, "data");

            var resolved = UserStorage.Resolve(program, name => name == UserStorage.OverrideVariable ? unusable : null, false, false, Dir("home"), log.Add);
            var storage = SnapshotDataFolder.ForRun(resolved, program, log.Add);
            try
            {
                Assert.That(resolved.Root, Is.EqualTo(worktree));
                Assert.That(storage.Kind, Is.EqualTo(StorageKind.Snapshot));
                Assert.That(storage.Root, Is.Not.EqualTo(worktree));
                Assert.That(log, Has.Some.Contain("ERR_STORAGE_UNWRITABLE"));
            }
            finally
            {
                SnapshotDataFolder.TryDelete(storage);
            }
        }

        [Test]
        public void TestApprovingABaselineIntoItselfIsRefusedAndKeepsItsShots()
        {
            string store = Dir("store");
            string baseline = Dir("store", "release");
            SavePng(baseline, "01-a.png", new RgbaPixel(1, 2, 3, 255));

            Assert.That(() => SnapshotStore.Approve(baseline + Path.DirectorySeparatorChar, "release", replace: true, store),
                Throws.TypeOf<SnapshotException>().With.Property("Code").EqualTo("ERR_SNAPSHOT_APPROVE_SAME_FOLDER"));
            Assert.That(File.Exists(Path.Combine(baseline, "01-a.png")), Is.True);
        }

        [Test]
        public void TestAFolderThatIsNotASnapshotFolderIsNeverDeleted()
        {
            string fresh = Dir("player-data");

            Assert.That(SnapshotDataFolder.TryDelete(new StorageLocation(fresh, StorageKind.Development)), Is.False);
            Assert.That(Directory.Exists(fresh), Is.True);
        }

        [Test]
        public void TestTheWatchPassesTextThroughAndRemembersLinesWithErrorCodes()
        {
            var inner = new StringWriter();
            var watch = new ConsoleErrorWatch(inner);

            watch.WriteLine("[INFO] fine");
            watch.Write("[ERROR] ERR_SKIN_IMPORT_FAILED: ");
            watch.Write("not a skin\r\n");
            watch.WriteLine("[WARN] ERR_UI_TEXT_TOO_SMALL: x");
            watch.Write('E');
            watch.Write('R');
            watch.WriteLine("R_SPLIT_ACROSS_WRITES");
            watch.WriteLine("ERRORS are not codes");

            Assert.That(inner.ToString(), Does.Contain("[INFO] fine").And.Contain("ERR_SKIN_IMPORT_FAILED: not a skin"));
            Assert.That(watch.ErrorLines(), Is.EqualTo(new[]
            {
                "[ERROR] ERR_SKIN_IMPORT_FAILED: not a skin", "[WARN] ERR_UI_TEXT_TOO_SMALL: x", "ERR_SPLIT_ACROSS_WRITES"
            }));
        }

        [Test]
        public void TestOnlyCodesTheRulesDoNotAllowAreUnexpected()
        {
            var watch = new ConsoleErrorWatch(new StringWriter());
            watch.WriteLine("[ERROR] ERR_SKIN_ARCHIVE_UNREADABLE: a");
            watch.WriteLine("[ERROR] ERR_SKIN_IMPORT_FAILED: b");
            watch.WriteLine("[WARN] ERR_UI_TEXT_TOO_SMALL: c");

            var rules = SnapshotRules.Load(SnapshotRules.DefaultPath);

            Assert.That(watch.UnexpectedLines(rules), Is.EqualTo(new[] { "[WARN] ERR_UI_TEXT_TOO_SMALL: c" }));
        }

        [Test]
        public void TestRunCommandsAreParsedAndAnOutputFolderWithShotsIsRefused()
        {
            string program = Dir("program");
            string output = Path.Combine(root, "out");

            Assert.That(SnapshotCommand.Prepare(new[] { "--visual-snapshots", output, "song", }, program, _ => null, log.Add, out var plan), Is.EqualTo(0));
            Assert.That(plan, Is.EqualTo(new SnapshotRunPlan(SnapshotMode.VisualSnapshots, output, "song", null, PartialRun: true)));

            Assert.That(SnapshotCommand.Prepare(new[] { "--visual-snapshots", output }, program, _ => null, log.Add, out plan), Is.EqualTo(0));
            Assert.That(plan!.PartialRun, Is.False);

            Assert.That(SnapshotCommand.Prepare(new[] { "--perf-runs", output }, program, _ => null, log.Add, out plan), Is.EqualTo(0));
            Assert.That(plan!.Mode, Is.EqualTo(SnapshotMode.PerfRuns));

            Assert.That(SnapshotCommand.Prepare(new[] { "--perf-runs", output, "--baseline", "x" }, program, _ => null, log.Add, out plan), Is.EqualTo(SnapshotCommand.ExitUsage));
            Assert.That(SnapshotCommand.Prepare(new[] { "--visual-snapshots" }, program, _ => null, log.Add, out plan), Is.EqualTo(SnapshotCommand.ExitUsage));
            Assert.That(plan, Is.Null);

            string used = Dir("used");
            SavePng(used, "01-a.png", new RgbaPixel(0, 0, 0, 255));
            Assert.That(SnapshotCommand.Prepare(new[] { "--visual-snapshots", used }, program, _ => null, log.Add, out plan), Is.EqualTo(SnapshotCommand.ExitUsage));
            Assert.That(log, Has.Some.Contain("ERR_SNAPSHOT_OUTPUT_NOT_EMPTY"));
        }

        [Test]
        public void TestAMissingBaselineStopsTheRunBeforeItStarts()
        {
            string program = Dir("program");

            int code = SnapshotCommand.Prepare(new[] { "--visual-snapshots", Path.Combine(root, "out"), "--baseline", Path.Combine(root, "nowhere") },
                program, _ => null, log.Add, out var plan);

            Assert.That(code, Is.EqualTo(SnapshotCommand.ExitUnusable));
            Assert.That(plan, Is.Null);
            Assert.That(log, Has.Some.Contain("ERR_SNAPSHOT_BASELINE_MISSING"));
        }

        [Test]
        public void TestAFinishedRunFailsOnAnUnexpectedErrorLineOrACrashAndPassesOtherwise()
        {
            var plan = new SnapshotRunPlan(SnapshotMode.VisualSnapshots, Dir("out"), null, null, false);
            var clean = new ConsoleErrorWatch(new StringWriter());
            clean.WriteLine("[ERROR] ERR_SKIN_IMPORT_FAILED: expected");
            var dirty = new ConsoleErrorWatch(new StringWriter());
            dirty.WriteLine("[WARN] ERR_SNAPSHOT_DENSE_RUN_NO_CHART: none");

            Assert.That(SnapshotCommand.Finish(plan, clean, crashed: false, log.Add), Is.EqualTo(0));
            Assert.That(SnapshotCommand.Finish(plan, dirty, crashed: false, log.Add), Is.EqualTo(SnapshotCommand.ExitUnexpectedErrors));
            Assert.That(SnapshotCommand.Finish(plan, clean, crashed: true, log.Add), Is.EqualTo(SnapshotCommand.ExitRunCrashed));
            Assert.That(SnapshotCommand.Finish(plan, dirty, crashed: true, log.Add), Is.EqualTo(SnapshotCommand.ExitUnexpectedErrors | SnapshotCommand.ExitRunCrashed));
            Assert.That(log, Has.Some.Contain("ERR_SNAPSHOT_UNEXPECTED_ERROR_LINE"));
        }

        [Test]
        public void TestAFinishedRunWithABaselineFailsOnADifferenceAndPassesOnNoiseAndTheReadout()
        {
            string baseline = Dir("baseline"), run = Dir("run");
            SavePng(baseline, "01-light-hud.png", new RgbaPixel(50, 50, 50, 255));
            SavePng(run, "03-light-hud.png", new RgbaPixel(50, 50, 50, 255));
            SavePng(baseline, "02-gameplay-dense.png", new RgbaPixel(50, 50, 50, 255));
            SavePng(run, "04-gameplay-dense.png", new RgbaPixel(250, 50, 50, 255));
            var plan = new SnapshotRunPlan(SnapshotMode.VisualSnapshots, run, null, baseline, false);

            Assert.That(SnapshotCommand.Finish(plan, null, crashed: false, log.Add), Is.EqualTo(0));
            Assert.That(log, Has.Some.Contain("1 noisy"));

            SavePng(run, "03-light-hud.png", new RgbaPixel(0, 0, 0, 255));
            Assert.That(SnapshotCommand.Finish(plan, null, crashed: false, log.Add), Is.EqualTo(SnapshotCommand.ExitDifferences));
        }

        [Test]
        public void TestTheOfflineCommandsCompareAndApproveFolders()
        {
            string program = Dir("program");
            string run = Dir("run");
            SavePng(run, "01-a.png", new RgbaPixel(9, 9, 9, 255));
            string store = Dir("store");
            Func<string, string?> environment = name => name == SnapshotStore.StoreVariable ? store : null;

            Assert.That(SnapshotCommand.RunOffline(new[] { "--approve-snapshots", run, "v1" }, program, environment, log.Add), Is.EqualTo(0));
            Assert.That(File.Exists(Path.Combine(store, "v1", "01-a.png")), Is.True);
            Assert.That(SnapshotCommand.RunOffline(new[] { "--compare-snapshots", "v1", run }, program, environment, log.Add), Is.EqualTo(0));

            SavePng(run, "01-a.png", new RgbaPixel(200, 9, 9, 255));
            Assert.That(SnapshotCommand.RunOffline(new[] { "--compare-snapshots", "v1", run }, program, environment, log.Add), Is.EqualTo(SnapshotCommand.ExitDifferences));
            Assert.That(SnapshotCommand.RunOffline(new[] { "--compare-snapshots", "v2", run }, program, environment, log.Add), Is.EqualTo(SnapshotCommand.ExitUnusable));
            Assert.That(SnapshotCommand.RunOffline(new[] { "--compare-snapshots", "v1" }, program, environment, log.Add), Is.EqualTo(SnapshotCommand.ExitUsage));
        }

        [Test]
        public void TestThePerfReportHoldsEveryStatisticOfEveryRun()
        {
            var frames = FrameTimeStatistics.Summarize(new[] { 2.0, 3.0, 4.0, 20.0 }, FrameTimeStatistics.TargetBudgetMs);
            var run = new PerfRunResult("game-song-select-search", frames, FrameTimeStatistics.TargetBudgetMs, 1, 12.5, 2,
                new Dictionary<string, object> { ["queryIntervalMs"] = 400.0, ["afterEachQuery"] = new List<object> { new Dictionary<string, object> { ["query"] = "a", ["longestFrameMs"] = 5.5 } } });

            // Dates stay text, so the assertion sees what the file holds.
            using var reader = new JsonTextReader(new StringReader(PerfRunReport.ToJson(new[] { run }, new DateTimeOffset(2026, 10, 22, 12, 0, 0, TimeSpan.Zero))))
            {
                DateParseHandling = DateParseHandling.None
            };
            var json = JObject.Load(reader);

            Assert.That(json["writtenAt"]!.Value<string>(), Is.EqualTo("2026-10-22T12:00:00.000Z"));
            var entry = json["runs"]![0]!;
            Assert.That(entry["name"]!.Value<string>(), Is.EqualTo("game-song-select-search"));
            Assert.That(entry["frames"]!.Value<int>(), Is.EqualTo(4));
            Assert.That(entry["maxMs"]!.Value<double>(), Is.EqualTo(20.0));
            Assert.That(entry["overBudget"]!.Value<int>(), Is.EqualTo(frames.OverBudget));
            Assert.That(entry["overTwiceBudget"]!.Value<int>(), Is.EqualTo(1));
            Assert.That(entry["gcPauseMs"]!.Value<double>(), Is.EqualTo(12.5));
            Assert.That(entry["gen2Collections"]!.Value<int>(), Is.EqualTo(2));
            Assert.That(entry["details"]!["afterEachQuery"]![0]!["query"]!.Value<string>(), Is.EqualTo("a"));
        }

        [Test]
        public void TestThePerfReportIsWrittenIntoTheOutputFolder()
        {
            string output = Path.Combine(root, "perf", "out");

            string path = PerfRunReport.Write(output, Array.Empty<PerfRunResult>());

            Assert.That(path, Is.EqualTo(Path.Combine(output, PerfRunReport.FileName)));
            Assert.That(JObject.Parse(File.ReadAllText(path))["runs"], Is.Empty);
        }
    }
}
