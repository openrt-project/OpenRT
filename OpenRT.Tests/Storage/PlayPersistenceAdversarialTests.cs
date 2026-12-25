using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Storage
{
    [TestFixture]
    public sealed class PlayPersistenceAdversarialTests
    {
        private const int MaxSuitePropertyBudgetMs = HangGuard.LimitMs;
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-play-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public async Task LiveVsRejudgeVsDbRebuild_DifferentialProperty_200SeededPlays()
        {
            const int iterations = 200;
            var rng = new Random(20261122);
            var budget = Stopwatch.StartNew();

            string dataRoot = Path.Combine(root, "diff-prop");
            Directory.CreateDirectory(dataRoot);
            var chartByHash = new Dictionary<string, ResolvedReplayChart>(StringComparer.Ordinal);
            var liveRecordsByPath = new Dictionary<string, PlayRecord>(StringComparer.Ordinal);

            using var liveDb = OpenRtDatabase.Open(dataRoot);
            using var liveQueue = new DatabaseWriteQueue(liveDb);
            var liveStore = new PlayStore(liveDb, liveQueue);
            var skinManager = new SkinManager("TestSkins");

            double[] candidateRates = { 0.5, 0.7, 0.75, 0.9, 1.0, 1.1, 1.15, 1.25, 1.3, 1.5, 1.75, 2.0 };

            for (int iter = 0; iter < iterations; iter++)
            {
                Assert.That(
                    budget.ElapsedMilliseconds,
                    Is.LessThan(MaxSuitePropertyBudgetMs),
                    HangGuard.Message($"the differential property to finish; it stopped at iteration {iter}"));

                var (set, diff) = GenerateRandomChart(rng, iter);
                string? hash = ChartHashResolver.Resolve(set, diff);
                Assert.That(ChartHashResolver.IsValidHex(hash), Is.True, $"Seed iter={iter}: failed to resolve chart hash.");
                chartByHash[hash!] = new ResolvedReplayChart(set, diff);

                int modeRoll = rng.Next(3);
                int? judgeLevel = modeRoll == 0 ? rng.Next(JudgeLevels.Min, JudgeLevels.Max + 1) : null;
                double? odOverride = modeRoll == 2
                    ? OdOverrideMod.Normalize(Math.Round(rng.NextDouble() * 11.0, 1))
                    : null;
                double playbackRate = candidateRates[rng.Next(candidateRates.Length)];
                int audioOffsetMs = rng.Next(-80, 81);
                int visualOffsetMs = rng.Next(-60, 61);
                int releaseOffsetMs = rng.Next(-50, 51);
                bool storyboard = rng.Next(2) == 1;
                set.HasStoryboard = rng.Next(2) == 1;

                var activeMods = new List<string>();
                if (Math.Abs(playbackRate - 1.5) < 0.001) activeMods.Add(rng.Next(2) == 0 ? "double-time" : "nightcore");
                else if (Math.Abs(playbackRate - 0.75) < 0.001) activeMods.Add(rng.Next(2) == 0 ? "half-time" : "daycore");
                if (odOverride.HasValue) activeMods.Add(OdOverrideMod.Id);
                if (rng.Next(3) == 0) activeMods.Add("no-fail");

                var (replay, scores) = SimulateRandomizedPlay(
                    rng,
                    skinManager,
                    set,
                    diff,
                    judgeLevel,
                    odOverride,
                    playbackRate,
                    audioOffsetMs,
                    visualOffsetMs,
                    releaseOffsetMs,
                    activeMods,
                    storyboard,
                    playedAtUtc: new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(iter * 17),
                    injectOutOfOrderRawTicks: false);

                var written = ReplayPath.WriteAtomic(dataRoot, replay, set.Meta.SongName);
                var readBack = OrtrPackage.Read(written.FullPath);
                Assert.That(readBack.ReplaySha256, Is.EqualTo(written.ReplaySha256));

                var rejudge = OrtrPackage.Rejudge(readBack.Replay, diff);
                Assert.That(rejudge.MatchesStoredResults, Is.True, $"iter={iter}: OrtrPackage.Rejudge mismatch: {rejudge.MismatchDetail}");
                AssertSummaryMatchesScoreProcessor(rejudge.Summary, scores, $"iter={iter}");

                var liveEval = PlayEvaluator.EvaluateDetailed(
                    replay,
                    written.RelativePath,
                    written.ReplaySha256,
                    written.FileLength,
                    written.WriteTicks,
                    set,
                    diff,
                    odOverride: odOverride,
                    fallbackPlayedAtUtc: new DateTimeOffset(written.WriteTicks, TimeSpan.Zero));
                var rereadEval = PlayEvaluator.EvaluateDetailed(
                    readBack.Replay,
                    written.RelativePath,
                    readBack.ReplaySha256,
                    written.FileLength,
                    written.WriteTicks,
                    set,
                    diff,
                    odOverride: null,
                    fallbackPlayedAtUtc: new DateTimeOffset(written.WriteTicks, TimeSpan.Zero));

                Assert.That(liveEval.Rejudged, Is.True, $"iter={iter}");
                Assert.That(liveEval.MatchesStoredResults, Is.True, $"iter={iter}: {liveEval.MismatchDetail}");
                Assert.That(rereadEval.Rejudged, Is.True, $"iter={iter}");
                Assert.That(rereadEval.MatchesStoredResults, Is.True, $"iter={iter}: {rereadEval.MismatchDetail}");
                AssertPlayRecordBitExact(liveEval.Record, rereadEval.Record, $"iter={iter} live vs reread");

                await liveStore.UpsertAsync(liveEval.Record);
                liveRecordsByPath[written.RelativePath] = liveEval.Record;
            }

            await liveQueue.FlushAsync();

            // Verify every live-committed row in SQLite matches bit-for-bit.
            foreach (var (relPath, expected) in liveRecordsByPath)
            {
                PlayRecord? stored = liveStore.GetByReplayPath(relPath);
                Assert.That(stored, Is.Not.Null, $"Missing DB row for {relPath}");
                AssertPlayRecordBitExact(stored!, expected, $"SQLite roundtrip {relPath}");
            }

            // Rebuild from scratch into a second database via ReplayRepairScanner and compare all 50 columns.
            string rebuildDbRoot = Path.Combine(root, "diff-rebuild-db");
            Directory.CreateDirectory(rebuildDbRoot);
            using var rebuildDb = OpenRtDatabase.Open(rebuildDbRoot);
            using var rebuildQueue = new DatabaseWriteQueue(rebuildDb);
            var rebuildStore = new PlayStore(rebuildDb, rebuildQueue);
            using var scanner = new ReplayRepairScanner(
                dataRoot,
                rebuildStore,
                hash => chartByHash.TryGetValue(hash, out var resolved) ? resolved : default,
                persist: true,
                report: _ => { });

            var report = scanner.ScanOnce();
            await rebuildQueue.FlushAsync();
            Assert.That(report.ScannedFiles, Is.EqualTo(iterations));
            Assert.That(report.IndexedPlays, Is.EqualTo(iterations));
            Assert.That(report.CorruptFiles, Is.EqualTo(0));
            Assert.That(rebuildStore.CountPlays(), Is.EqualTo(iterations));

            foreach (var (relPath, expected) in liveRecordsByPath)
            {
                PlayRecord? rebuilt = rebuildStore.GetByReplayPath(relPath);
                Assert.That(rebuilt, Is.Not.Null, $"Missing rebuilt DB row for {relPath}");
                AssertPlayRecordBitExact(rebuilt!, expected, $"DB rebuild {relPath}");
            }
        }

        [Test]
        public void OutOfOrderRawTimestamps_RecorderClampsMonotonicallyAndRoundTripsBitExact_50SeededPlays()
        {
            const int iterations = 50;
            var rng = new Random(20261129);
            var budget = Stopwatch.StartNew();
            string dataRoot = Path.Combine(root, "ooo-prop");
            Directory.CreateDirectory(dataRoot);
            var skinManager = new SkinManager("TestSkins");

            for (int iter = 0; iter < iterations; iter++)
            {
                Assert.That(budget.ElapsedMilliseconds, Is.LessThan(MaxSuitePropertyBudgetMs), HangGuard.Message("the property to finish"));
                var (set, diff) = GenerateRandomChart(rng, 10_000 + iter);
                var (replay, _) = SimulateRandomizedPlay(
                    rng,
                    skinManager,
                    set,
                    diff,
                    judgeLevel: rng.Next(2) == 0 ? rng.Next(JudgeLevels.Min, JudgeLevels.Max + 1) : null,
                    odOverride: null,
                    playbackRate: 1.0,
                    audioOffsetMs: rng.Next(-40, 41),
                    visualOffsetMs: 0,
                    releaseOffsetMs: rng.Next(-30, 31),
                    activeMods: Array.Empty<string>(),
                    storyboardVisuals: true,
                    playedAtUtc: new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(iter),
                    injectOutOfOrderRawTicks: true);

                // Verify strict monotonicity of events, typing, and pauses after clamping.
                for (int i = 1; i < replay.Events.Count; i++)
                    Assert.That(replay.Events[i].TimeTicks, Is.GreaterThanOrEqualTo(replay.Events[i - 1].TimeTicks));
                for (int i = 1; i < replay.Typing.Count; i++)
                    Assert.That(replay.Typing[i].TimeTicks, Is.GreaterThanOrEqualTo(replay.Typing[i - 1].TimeTicks));
                for (int i = 1; i < replay.Pauses.Count; i++)
                    Assert.That(replay.Pauses[i].TimeTicks, Is.GreaterThanOrEqualTo(replay.Pauses[i - 1].TimeTicks));

                var written = ReplayPath.WriteAtomic(dataRoot, replay, set.Meta.SongName);
                var readBack = OrtrPackage.Read(written.FullPath);
                var rejudge = OrtrPackage.Rejudge(readBack.Replay, diff);
                var liveEval = PlayEvaluator.EvaluateDetailed(replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
                var rereadEval = PlayEvaluator.EvaluateDetailed(readBack.Replay, written.RelativePath, readBack.ReplaySha256, written.FileLength, written.WriteTicks, set, diff);
                AssertPlayRecordBitExact(liveEval.Record, rereadEval.Record, $"ooo iter={iter}");
                Assert.That(rereadEval.Record.Score, Is.EqualTo(rejudge.Summary.Score), $"ooo iter={iter}");
            }
        }

        [Test]
        public void MinimalRepro_GameOrderKeyDownBeforeText_AtSameTimestamp_BreaksLiveVsRejudgeParity()
        {
            // Mirrors Game.EnqueueSnapshot and Game.ProcessQueuedInput, which stamp KeyDown and Text with the
            // same timestamp and dispatch PlayfieldKeyDown before PlayfieldText.
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "TypingEdge", Bpm = 120.0 } };
            var diff = new BeatmapDifficulty
            {
                ParentSet = set,
                Name = "Minimal",
                OverallDifficulty = 5.0,
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { new() { Time = TimeSpan.Zero, Bpm = 120.0, TimeSignature = new[] { 4, 4 } } },
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(1050), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(0), EndTime = ChartTime.FromMilliseconds(1100), Text = "a" }
                }
            };
            diff.Summarize();

            var scores = new ScoreProcessor { OverallDifficulty = 5.0, JudgeLevel = 4, SpeedMultiplier = 1.0 };
            var skinManager = new SkinManager("TestSkins");
            using var playfield = new PlayfieldDrawable(skinManager, new RecordingSamplePlayer(), scores) { PlaybackRate = 1.0 };
            playfield.LoadDifficulty(diff);

            var recorder = new ReplayRecorder();
            Assert.That(recorder.Start(set, diff, scores.TickWindows, 1.0, 0, 0, 0), Is.True);

            // Single keystroke at rawMs = 1000.0 (same timestamp for KeyDown('A') and Text('a')):
            const long rawTicks = 1000L * InputTiming.TicksPerMillisecond;
            const double judgedMs = 1000.0;

            // Step 1 (Game.ProcessQueuedInput key loop): KeyDown runs first while typing section is still active -> SuppressedByTyping.
            playfield.HandleKeyDown("A", judgedMs);
            recorder.RecordKeyDown("A", rawTicks);

            // Step 2 (Game.ProcessQueuedInput text loop): Text runs second at identical rawTicks -> completes typing section "a".
            playfield.HandleText('a', judgedMs);
            recorder.RecordTypingChar(rawTicks, 'a');

            playfield.MissUnjudged(2000.0);
            var replay = recorder.Finish(scores)!;

            var rejudge = OrtrPackage.Rejudge(replay, diff);
            Assert.That(
                rejudge.MatchesStoredResults,
                Is.True,
                $"Live-vs-rejudge parity broke under Game.cs KeyDown-before-Text dispatch order: {rejudge.MismatchDetail}");
        }

        [Test]
        public void ChartHashResolver_ParityAndBoundaryFuzz_150SeededRtmCharts()
        {
            const int validIterations = 150;
            var rng = new Random(20261123);
            var budget = Stopwatch.StartNew();
            string fuzzDir = Path.Combine(root, "hash-fuzz");
            Directory.CreateDirectory(fuzzDir);

            for (int iter = 0; iter < validIterations; iter++)
            {
                Assert.That(budget.ElapsedMilliseconds, Is.LessThan(MaxSuitePropertyBudgetMs), HangGuard.Message($"the hash fuzzing to finish; it stopped at iteration {iter}"));
                string rtmPath = Path.Combine(fuzzDir, $"chart-{iter}.rtm");
                string ortmPath = Path.Combine(fuzzDir, $"chart-{iter}.ortm");
                WriteRandomRtmArchive(rng, rtmPath, iter);

                var converted = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
                Assert.That(converted.Succeeded, Is.True, $"iter={iter}: ConvertRtmToOrtm failed: {string.Join("; ", converted.Errors.Select(e => e.Message))}");
                string expectedHash = OrtmPackage.Read(ortmPath).Map.Charts[0].ChartHash!;

                var rtmSet = RtmParser.ReadArchive(rtmPath);
                Assert.That(rtmSet, Is.Not.Null, $"iter={iter}: RtmParser.ReadArchive returned null.");
                var diff = rtmSet!.Difficulties[0];
                Assert.That(diff.IsLoaded, Is.False);
                Assert.That(ChartHashResolver.Resolve(rtmSet, diff), Is.Null, $"iter={iter}: unloaded diff must resolve to null.");

                Assert.That(RtmParser.LoadDifficulty(diff), Is.True, $"iter={iter}: LoadDifficulty failed.");
                string? actualHash = ChartHashResolver.Resolve(rtmSet, diff);
                Assert.That(actualHash, Is.EqualTo(expectedHash), $"iter={iter}: ChartHashResolver diverged from OrtmConverter.");
                Assert.That(diff.ChartHash, Is.EqualTo(expectedHash), $"iter={iter}: ChartHash was not cached.");
            }

            // Invalid/boundary fuzz: must return null cleanly without throwing.
            string[] invalidKeys = { "", " ", "F1", "Enter", "Tab", "Shift", "ArrowUp", "ESC", "ñ", "AB" };
            for (int b = 0; b < 100; b++)
            {
                var diff = new BeatmapDifficulty { Name = $"Bad-{b}", IsLoaded = true, OverallDifficulty = 5.0 };
                var set = new BeatmapSet { Meta = new BeatmapMeta { Bpm = 120.0 } };
                diff.ParentSet = set;

                switch (b % 10)
                {
                    case 0:
                        diff.IsLoaded = false;
                        break;
                    case 1:
                        string badKey = invalidKeys[rng.Next(invalidKeys.Length)];
                        if (badKey == " ") badKey = "F12";
                        diff.Notes.Add(new HitNote { Key = badKey, StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" });
                        break;
                    case 2:
                        diff.OverallDifficulty = b % 20 == 2 ? double.NaN : double.PositiveInfinity;
                        break;
                    case 3:
                        diff.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(900), TypeString = "hold" });
                        break;
                    case 4:
                        diff.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), Duration = TimeSpan.Zero, TypeString = "hold" });
                        break;
                    case 5:
                        diff.Notes.Add(new HitNote { Key = "A", StartTime = ChartTime.FromMilliseconds(1000), TypeString = "hold" });
                        break;
                    case 6:
                        diff.TypingSections.Add(new TypingSection { StartTime = ChartTime.FromMilliseconds(2000), EndTime = ChartTime.FromMilliseconds(1000), Text = "abc" });
                        break;
                    case 7:
                        diff.TimingPoints.Add(new TimingPoint { Offset = TimeSpan.Zero, Bpm = -10.0 });
                        break;
                    case 8:
                        diff.TimingPoints.Add(new TimingPoint { Offset = TimeSpan.Zero, Bpm = double.NaN });
                        break;
                    case 9:
                        diff.Notes.Add(null!);
                        break;
                }

                string? resolved = null;
                Assert.That(() => resolved = ChartHashResolver.Resolve(set, diff), Throws.Nothing, $"Boundary case b={b} threw unexpectedly.");
                Assert.That(resolved, Is.Null, $"Boundary case b={b} should resolve to null.");
            }
        }

        [Test]
        public void MinimalRepro_ChartHashResolver_NullNoteTypeInRtmJson_MatchesOrtmConverterWithoutThrowing()
        {
            string rtmPath = Path.Combine(root, "null-type.rtm");
            string ortmPath = Path.Combine(root, "null-type.ortm");
            using (var zip = ZipFile.Open(rtmPath, ZipArchiveMode.Create))
            {
                WriteZipEntry(zip, "audio.mp3", new byte[] { 0x49, 0x44, 0x33 });
                WriteZipEntry(zip, "meta.json", """{"songName":"NullType","bpm":120,"audioFile":"audio.mp3","difficulties":[{"name":"Normal","filename":"normal.rtm.json"}]}""");
                WriteZipEntry(zip, "normal.rtm.json", """{"name":"Normal","overallDifficulty":5,"notes":[{"key":"a","time":1000,"type":null}]}""");
            }

            var converted = OrtmConverter.ConvertRtmToOrtm(rtmPath, ortmPath);
            Assert.That(converted.Succeeded, Is.True);
            string expectedHash = OrtmPackage.Read(ortmPath).Map.Charts[0].ChartHash!;

            var set = RtmParser.ReadArchive(rtmPath)!;
            var diff = set.Difficulties[0];
            Assert.That(RtmParser.LoadDifficulty(diff), Is.True);

            string? resolved = ChartHashResolver.Resolve(set, diff);
            Assert.That(resolved, Is.EqualTo(expectedHash));
        }

        [Test]
        public async Task ConcurrentReplayWriteAtomic_CollidingTimestampsAndSlugs_ZeroLostFilesZeroTmpLeftovers()
        {
            string dataRoot = Path.Combine(root, "concurrent-writes");
            Directory.CreateDirectory(dataRoot);
            var rng = new Random(20261124);
            var (set, diff) = GenerateRandomChart(rng, 42);
            var skinManager = new SkinManager("TestSkins");

            DateTimeOffset identicalUtc = new DateTimeOffset(2026, 9, 15, 12, 0, 0, TimeSpan.Zero);
            var identicalReplay = SimulateRandomizedPlay(
                rng, skinManager, set, diff, 4, null, 1.0, 0, 0, 0, Array.Empty<string>(), true, identicalUtc, false).Replay;

            const int threadCount = 8;
            const int writesPerThread = 12;
            var results = new ConcurrentBag<ReplayWriteResult>();
            var exceptions = new ConcurrentBag<Exception>();
            using var startGate = new ManualResetEventSlim(false);

            var tasks = Enumerable.Range(0, threadCount).Select(t => Task.Run(() =>
            {
                var localRng = new Random(9000 + t);
                startGate.Wait();
                for (int i = 0; i < writesPerThread; i++)
                {
                    try
                    {
                        OrtrReplay target = i % 2 == 0
                            ? identicalReplay
                            : CloneWithPlayer(identicalReplay, $"P{t}_{i}_{localRng.Next(1000)}");
                        var written = ReplayPath.WriteAtomic(dataRoot, target, "Colliding Title!!!");
                        results.Add(written);
                    }
                    catch (Exception ex)
                    {
                        exceptions.Add(ex);
                    }
                }
            })).ToArray();

            startGate.Set();
            await Task.WhenAll(tasks);

            Assert.That(exceptions, Is.Empty, string.Join("; ", exceptions.Select(e => e.ToString())));
            int expectedTotal = threadCount * writesPerThread;
            Assert.That(results.Count, Is.EqualTo(expectedTotal));

            var uniquePaths = new HashSet<string>(results.Select(r => r.RelativePath), StringComparer.Ordinal);
            Assert.That(uniquePaths.Count, Is.EqualTo(expectedTotal), "Collision overwrite caused lost replay paths.");

            string replaysDir = ChartLibrary.ReplaysDirectory(dataRoot);
            string[] allFiles = Directory.GetFiles(replaysDir, "*", SearchOption.AllDirectories);
            Assert.That(allFiles.Where(f => f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)), Is.Empty, "Found leftover .tmp files.");
            Assert.That(allFiles.Length, Is.EqualTo(expectedTotal));

            foreach (var r in results)
            {
                Assert.That(File.Exists(r.FullPath), Is.True);
                var read = OrtrPackage.Read(r.FullPath);
                Assert.That(read.ReplaySha256, Is.EqualTo(r.ReplaySha256));
            }

            using var db = OpenRtDatabase.Open(dataRoot);
            using var queue = new DatabaseWriteQueue(db);
            var store = new PlayStore(db, queue);
            using var scanner = new ReplayRepairScanner(dataRoot, store, _ => new ResolvedReplayChart(set, diff), persist: true, report: _ => { });
            var report = scanner.ScanOnce();
            await queue.FlushAsync();

            Assert.That(report.ScannedFiles, Is.EqualTo(expectedTotal));
            // Files that hold one and the same replay are one play.
            int plays = results.Select(r => r.ReplaySha256).Distinct().Count();
            Assert.That(plays, Is.LessThan(expectedTotal));
            Assert.That(report.IndexedPlays, Is.EqualTo(plays));
            Assert.That(report.CorruptFiles, Is.EqualTo(0));
            Assert.That(store.CountPlays(), Is.EqualTo(plays));
        }

        [Test]
        public async Task ConcurrentScannerChaos_StartPauseResumeMutateDispose_ZeroDeadlocksAndCleanConvergence()
        {
            string dataRoot = Path.Combine(root, "scanner-chaos");
            Directory.CreateDirectory(dataRoot);
            var rng = new Random(20261125);
            var (set, diff) = GenerateRandomChart(rng, 77);
            string chartHash = ChartHashResolver.Resolve(set, diff)!;
            var skinManager = new SkinManager("TestSkins");

            var baseReplay = SimulateRandomizedPlay(
                rng, skinManager, set, diff, 5, null, 1.0, 5, 0, -5, Array.Empty<string>(), false,
                new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), false).Replay;

            // Seed initial replays on disk.
            var trackedValidPaths = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < 16; i++)
            {
                var r = CloneWithPlayer(baseReplay, $"Seed_{i}");
                var w = ReplayPath.WriteAtomic(dataRoot, r, "ChaosSong");
                trackedValidPaths[w.RelativePath] = w.FullPath;
            }

            using var db = OpenRtDatabase.Open(dataRoot);
            using var queue = new DatabaseWriteQueue(db);
            var store = new PlayStore(db, queue);
            var exceptions = new ConcurrentBag<Exception>();

            var scanner = new ReplayRepairScanner(
                dataRoot,
                store,
                hash => string.Equals(hash, chartHash, StringComparison.Ordinal) ? new ResolvedReplayChart(set, diff) : default,
                persist: true,
                report: _ => { });

            using var stopCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1800));

            Task controllerTask = Task.Run(() =>
            {
                var localRng = new Random(31337);
                try
                {
                    while (!stopCts.IsCancellationRequested)
                    {
                        switch (localRng.Next(4))
                        {
                            case 0: scanner.Start(); break;
                            case 1: scanner.PauseForPlay(); break;
                            case 2: scanner.ResumeAfterPlay(); break;
                            case 3: scanner.WaitForIdle(TimeSpan.FromMilliseconds(5)); break;
                        }
                        Thread.Sleep(localRng.Next(0, 6));
                    }
                }
                catch (Exception ex) { exceptions.Add(ex); }
            });

            Task mutatorTask = Task.Run(() =>
            {
                var localRng = new Random(42424);
                int seq = 0;
                try
                {
                    while (!stopCts.IsCancellationRequested)
                    {
                        int action = localRng.Next(4);
                        if (action == 0 || trackedValidPaths.Count < 6)
                        {
                            var r = CloneWithPlayer(baseReplay, $"Dyn_{seq++}");
                            var w = ReplayPath.WriteAtomic(dataRoot, r, "ChaosSong");
                            trackedValidPaths[w.RelativePath] = w.FullPath;
                        }
                        else if (action == 1)
                        {
                            var pick = trackedValidPaths.Keys.FirstOrDefault();
                            if (pick != null && trackedValidPaths.TryRemove(pick, out string? fullPath))
                                WindowsFileLock.Retry(() => File.Delete(fullPath));
                        }
                        else if (action == 2)
                        {
                            var pick = trackedValidPaths.Keys.FirstOrDefault();
                            if (pick != null && trackedValidPaths.TryRemove(pick, out string? fullPath))
                                WindowsFileLock.Retry(() => File.WriteAllBytes(fullPath, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }));
                        }
                        else
                        {
                            var pick = trackedValidPaths.Keys.FirstOrDefault();
                            if (pick != null && trackedValidPaths.TryGetValue(pick, out string? fullPath) && File.Exists(fullPath))
                            {
                                var r = CloneWithPlayer(baseReplay, $"Mut_{seq++}");
                                string tmp = fullPath + $".mut-{Guid.NewGuid():N}.tmp";
                                try
                                {
                                    using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                                        OrtrPackage.Write(fs, r);
                                    WindowsFileLock.Retry(() => File.Move(tmp, fullPath, overwrite: true));
                                }
                                catch (IOException)
                                {
                                    if (File.Exists(tmp)) File.Delete(tmp);
                                }
                            }
                        }
                        Thread.Sleep(localRng.Next(1, 8));
                    }
                }
                catch (Exception ex) { exceptions.Add(ex); }
            });

            await Task.WhenAll(controllerTask, mutatorTask);
            scanner.ResumeAfterPlay();

            // Dispose gives up on a slow worker by itself, so the only thing to catch here is a Dispose that never returns.
            HangGuard.Wait("ReplayRepairScanner.Dispose to return", Task.Run(scanner.Dispose));
            Assert.That(exceptions, Is.Empty, string.Join("; ", exceptions.Select(e => e.ToString())));

            // Final convergence pass on a fresh scanner against the same DB must match every valid file on disk. The plays
            // of files that were deleted or damaged on the way keep their rows.
            using var finalScanner = new ReplayRepairScanner(
                dataRoot,
                store,
                hash => string.Equals(hash, chartHash, StringComparison.Ordinal) ? new ResolvedReplayChart(set, diff) : default,
                persist: true,
                report: _ => { });
            finalScanner.ScanOnce();
            await queue.FlushAsync();

            var finalStamps = store.LoadFileStamps();
            Assert.That(trackedValidPaths.Keys, Is.SubsetOf(finalStamps.Keys), "a valid replay on disk has no row");
            Assert.That(
                trackedValidPaths.Keys.Select(path => finalStamps[path].ReplaySha256),
                Is.EqualTo(trackedValidPaths.Keys.Select(path => OrtrPackage.Read(trackedValidPaths[path]).ReplaySha256)),
                "DB rows failed to converge to valid replays on disk.");
        }

        [Test]
        public void MinimalRepro_ReplayRepairScanner_WorkExitRaceClobbersActiveWorker()
        {
            string dataRoot = Path.Combine(root, "scanner-worker-race");
            Directory.CreateDirectory(dataRoot);
            var rng = new Random(20261126);
            var (set, diff) = GenerateRandomChart(rng, 88);
            string chartHash = ChartHashResolver.Resolve(set, diff)!;
            var skinManager = new SkinManager("TestSkins");

            var replay = SimulateRandomizedPlay(
                rng, skinManager, set, diff, 4, null, 1.0, 0, 0, 0, Array.Empty<string>(), false,
                new DateTimeOffset(2026, 10, 5, 0, 0, 0, TimeSpan.Zero), false).Replay;
            var written = ReplayPath.WriteAtomic(dataRoot, replay, "RaceSong");

            using var db = OpenRtDatabase.Open(dataRoot);
            using var queue = new DatabaseWriteQueue(db);
            var store = new PlayStore(db, queue);

            int activeResolvers = 0;
            int maxConcurrentResolvers = 0;
            int prematureIdleCount = 0;
            long tickBump = 1;

            using var scanner = new ReplayRepairScanner(
                dataRoot,
                store,
                hash =>
                {
                    int nowActive = Interlocked.Increment(ref activeResolvers);
                    int prevMax;
                    while (nowActive > (prevMax = Volatile.Read(ref maxConcurrentResolvers)))
                        Interlocked.CompareExchange(ref maxConcurrentResolvers, nowActive, prevMax);
                    // Bump mtime so the next scan invokes chartResolver again without extra work in the Start() loop.
                    File.SetLastWriteTimeUtc(written.FullPath, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Interlocked.Increment(ref tickBump)));
                    Thread.Sleep(2);
                    Interlocked.Decrement(ref activeResolvers);
                    return string.Equals(hash, chartHash, StringComparison.Ordinal) ? new ResolvedReplayChart(set, diff) : default;
                },
                persist: true,
                report: _ => { });

            // Rapidly hammer Start() right after WaitForIdle() wakes up while Work() is exiting.
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 1500
                && Volatile.Read(ref maxConcurrentResolvers) <= 1
                && Volatile.Read(ref prematureIdleCount) == 0)
            {
                scanner.Start();
                if (scanner.WaitForIdle(TimeSpan.FromMilliseconds(50)))
                {
                    if (Volatile.Read(ref activeResolvers) > 0)
                        Interlocked.Increment(ref prematureIdleCount);
                    // Immediately kick Start() again to race the exiting worker's lock release and finally block.
                    scanner.Start();
                    scanner.Start();
                }
            }

            Assert.That(scanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("ReplayRepairScanner to go idle after the Start/WaitForIdle race"));
            Assert.That(scanner.Busy, Is.False);
            Assert.That(maxConcurrentResolvers, Is.LessThanOrEqualTo(1),
                $"ReplayRepairScanner spawned {maxConcurrentResolvers} concurrent worker scans (Work() finally clobbered new worker).");
            Assert.That(prematureIdleCount, Is.EqualTo(0),
                $"WaitForIdle returned true {prematureIdleCount} time(s) while a worker scan was still active.");
        }

        [Test]
        public async Task ReadOnlyAndNonPersistentIsolation_UnderConcurrentMutations_ZeroDiskArtifacts()
        {
            string roRoot = Path.Combine(root, "ro-isolated");
            // Intentionally do NOT create roRoot; read-only DB and non-persistent scanner must create 0 dirs/files.
            using var roDb = OpenRtDatabase.Open(roRoot, writable: false);
            Assert.That(roDb.IsWritable, Is.False);
            using var roQueue = new DatabaseWriteQueue(roDb);
            var roStore = new PlayStore(roDb, roQueue);
            using var roScanner = new ReplayRepairScanner(roRoot, roStore, null, persist: false, report: _ => { });

            var sampleRecord = new PlayRecord
            {
                ReplayPath = "Replays/2026-10/20261001T000000Z-test-12345678.ortr",
                ReplaySha256 = new string('a', 64),
                ChartHash = new string('b', 64),
                PlayedAtUtc = "2026-10-01T00:00:00Z",
                Grade = "S",
                P7Grade = "S"
            };

            var exceptions = new ConcurrentBag<Exception>();
            var tasks = Enumerable.Range(0, 6).Select(t => Task.Run(async () =>
            {
                try
                {
                    for (int i = 0; i < 20; i++)
                    {
                        Assert.That(roStore.TryEnqueueUpsert(sampleRecord), Is.False);
                        await roStore.UpsertAsync(sampleRecord);
                        await roStore.UpsertBatchAsync(new[] { sampleRecord });
                        await roStore.UpdateFilesAsync(new[] { new PlayFileChange(sampleRecord.ReplayPath, sampleRecord.ReplayPath, 1, 1) });
                        roScanner.Start();
                        roScanner.PauseForPlay();
                        roScanner.ResumeAfterPlay();
                        var rep = roScanner.ScanOnce();
                        Assert.That(rep.IndexedPlays, Is.EqualTo(0));
                        Assert.That(roScanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the read-only scanner to go idle"));
                    }
                }
                catch (Exception ex) { exceptions.Add(ex); }
            })).ToArray();

            await Task.WhenAll(tasks);
            await roQueue.FlushAsync();

            Assert.That(exceptions, Is.Empty);
            Assert.That(Directory.Exists(roRoot), Is.False, "Read-only mode must not create any directory or files on disk.");
            Assert.That(roStore.CountPlays(), Is.EqualTo(0));

            // Also verify persist: false scanner against a WRITABLE DB with replays on disk writes 0 rows.
            string nonPersistRoot = Path.Combine(root, "non-persist-writable");
            Directory.CreateDirectory(nonPersistRoot);
            var rng = new Random(20261127);
            var (set, diff) = GenerateRandomChart(rng, 99);
            var skinManager = new SkinManager("TestSkins");
            var replay = SimulateRandomizedPlay(
                rng, skinManager, set, diff, 4, null, 1.0, 0, 0, 0, Array.Empty<string>(), false,
                new DateTimeOffset(2026, 10, 10, 0, 0, 0, TimeSpan.Zero), false).Replay;
            ReplayPath.WriteAtomic(nonPersistRoot, replay, "NoPersist");

            using var writableDb = OpenRtDatabase.Open(nonPersistRoot, writable: true);
            using var writableQueue = new DatabaseWriteQueue(writableDb);
            var writableStore = new PlayStore(writableDb, writableQueue);
            using var disabledScanner = new ReplayRepairScanner(nonPersistRoot, writableStore, _ => new ResolvedReplayChart(set, diff), persist: false, report: _ => { });
            disabledScanner.Start();
            Assert.That(disabledScanner.WaitForIdle(HangGuard.Limit), Is.True, HangGuard.Message("the disabled scanner to go idle"));
            var disabledReport = disabledScanner.ScanOnce();
            await writableQueue.FlushAsync();

            Assert.That(disabledReport.ScannedFiles, Is.EqualTo(0));
            Assert.That(disabledReport.IndexedPlays, Is.EqualTo(0));
            Assert.That(writableStore.CountPlays(), Is.EqualTo(0));
        }

        private static (BeatmapSet Set, BeatmapDifficulty Diff) GenerateRandomChart(Random rng, int id)
        {
            double bpm = 80.0 + rng.Next(140);
            var tp = new TimingPoint
            {
                Offset = ChartTime.FromMilliseconds(rng.Next(-200, 300)),
                Bpm = bpm,
                TimeSignature = new[] { 4, 4 }
            };
            tp.Time = tp.Offset.Value;

            var set = new BeatmapSet
            {
                Meta = new BeatmapMeta
                {
                    MapsetId = $"adv-map-{id}",
                    SongName = $"Adversarial Song {id}",
                    ArtistName = "Synth",
                    Mapper = "Critic",
                    Bpm = bpm,
                    Offset = tp.Offset.Value,
                    TimingPoints = new List<TimingPoint> { tp }
                },
                TimingPoints = new List<TimingPoint> { tp }
            };

            int noteCount = rng.Next(8, 18);
            var notes = new List<HitNote>(noteCount);
            long tMs = 600;
            for (int i = 0; i < noteCount; i++)
            {
                tMs += rng.Next(70, 260);
                string key = FormatKeys.ToPlayfieldKey(rng.Next(FormatKeys.KeyCount));
                int kindRoll = rng.Next(10);
                if (kindRoll < 3)
                {
                    long holdLen = rng.Next(250, 900);
                    notes.Add(new HitNote
                    {
                        Key = key,
                        StartTime = ChartTime.FromMilliseconds(tMs),
                        EndTime = ChartTime.FromMilliseconds(tMs + holdLen),
                        TypeString = "hold",
                        CatchStart = rng.Next(2) == 1,
                        CatchEnd = rng.Next(2) == 1
                    });
                }
                else
                {
                    string typeStr = kindRoll == 3 ? "catch" : (kindRoll == 4 ? "typing" : "tap");
                    notes.Add(new HitNote
                    {
                        Key = key,
                        StartTime = ChartTime.FromMilliseconds(tMs),
                        TypeString = typeStr
                    });
                }
            }

            int secCount = rng.Next(0, 4);
            var sections = new List<TypingSection>(secCount);
            long secCursorMs = 900;
            string[] words = { "ok", "hi", "run", "test", "a", "xy", "go!", "12" };
            for (int i = 0; i < secCount; i++)
            {
                long startMs = secCursorMs + rng.Next(200, 900);
                long endMs = startMs + rng.Next(400, 1200);
                sections.Add(new TypingSection
                {
                    StartTime = ChartTime.FromMilliseconds(startMs),
                    EndTime = ChartTime.FromMilliseconds(endMs),
                    Text = words[rng.Next(words.Length)]
                });
                secCursorMs = endMs + rng.Next(200, 600);
            }

            var diff = new BeatmapDifficulty
            {
                ParentSet = set,
                DiffId = $"adv-diff-{id}",
                Name = $"Diff {id}",
                OverallDifficulty = Math.Round(rng.NextDouble() * 10.0, 1),
                IsLoaded = true,
                TimingPoints = new List<TimingPoint> { tp },
                Notes = notes.OrderBy(n => n.StartTime).ToList(),
                TypingSections = sections
            };
            diff.Summarize();
            set.Difficulties.Add(diff);
            return (set, diff);
        }

        private enum SimActionKind { KeyDown, KeyUp, TypeChar, Backspace, FreeToggle, BeginPause, EndPause }

        private readonly record struct SimAction(long RawTicks, int TieOrder, SimActionKind Kind, string Key, char Char, double WallMs);

        private static (OrtrReplay Replay, ScoreProcessor Scores) SimulateRandomizedPlay(
            Random rng,
            SkinManager skinManager,
            BeatmapSet set,
            BeatmapDifficulty diff,
            int? judgeLevel,
            double? odOverride,
            double playbackRate,
            int audioOffsetMs,
            int visualOffsetMs,
            int releaseOffsetMs,
            IReadOnlyList<string> activeMods,
            bool storyboardVisuals,
            DateTimeOffset playedAtUtc,
            bool injectOutOfOrderRawTicks)
        {
            var scores = new ScoreProcessor
            {
                OverallDifficulty = odOverride ?? diff.OverallDifficulty,
                MaxOverallDifficulty = odOverride.HasValue ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty,
                SpeedMultiplier = playbackRate,
                JudgeLevel = judgeLevel
            };

            int ratePermille = InputTiming.RateToPermille(playbackRate);
            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);

            using var playfield = new PlayfieldDrawable(skinManager, new RecordingSamplePlayer(), scores)
            {
                PlaybackRate = playbackRate,
                JudgementOffsetMs = InputTiming.TicksToMilliseconds(pressOffset),
                RenderOffsetMs = InputTiming.TicksToMilliseconds(InputTiming.PressOffsetTicks(audioOffsetMs + visualOffsetMs, ratePermille))
            };
            playfield.LoadDifficulty(diff);

            var recorder = new ReplayRecorder();
            bool started = recorder.Start(
                set, diff, scores.TickWindows, playbackRate, audioOffsetMs, visualOffsetMs, releaseOffsetMs,
                activeModIds: activeMods, odOverride: odOverride, playerName: rng.Next(4) == 0 ? null : "AdvPlayer",
                storyboardVisualsEnabled: storyboardVisuals, isAutoplay: false, playedAtUtc: playedAtUtc, gameVersion: "0.9.0-adv");
            Assert.That(started, Is.True);

            var actions = new List<SimAction>();
            long ToRawPress(long judgedTicks) => judgedTicks + pressOffset;
            long ToRawRelease(long releaseJudgedTicks) => releaseJudgedTicks + releaseOffsetTotal;

            // Schedule key presses & releases around chart notes (with varied offsets, early releases, misses).
            for (int i = 0; i < diff.Notes.Count; i++)
            {
                var n = diff.Notes[i];
                if (rng.Next(6) == 0) continue; // deliberate miss
                long jitterTicks = (long)rng.Next(-160, 161) * InputTiming.TicksPerMillisecond;
                long downRaw = ToRawPress(n.StartTime.Ticks + jitterTicks);
                actions.Add(new SimAction(downRaw, 2, SimActionKind.KeyDown, n.Key, '\0', 0));

                long upRaw;
                if (n.Type == NoteType.Hold)
                {
                    long tailOffset = rng.Next(3) == 0
                        ? -(long)rng.Next(220, 400) * InputTiming.TicksPerMillisecond
                        : (long)rng.Next(-40, 80) * InputTiming.TicksPerMillisecond;
                    upRaw = Math.Max(downRaw + 100_000, ToRawRelease(n.EffectiveEndTime.Ticks + tailOffset));
                }
                else
                {
                    upRaw = downRaw + rng.Next(30, 120) * InputTiming.TicksPerMillisecond;
                }
                actions.Add(new SimAction(upRaw, 3, SimActionKind.KeyUp, n.Key, '\0', 0));
            }

            // Schedule typing characters, mistakes + backspaces, and free-typing toggles.
            foreach (var sec in diff.TypingSections)
            {
                long cursor = sec.StartTime.Ticks + 50 * InputTiming.TicksPerMillisecond;
                foreach (char ch in sec.Text)
                {
                    if (cursor >= sec.EndTime.Ticks) break;
                    if (rng.Next(4) == 0)
                    {
                        actions.Add(new SimAction(ToRawPress(cursor), 1, SimActionKind.TypeChar, "", '?', 0));
                        cursor += 30 * InputTiming.TicksPerMillisecond;
                        actions.Add(new SimAction(ToRawPress(cursor), 1, SimActionKind.Backspace, "", '\0', 0));
                        cursor += 30 * InputTiming.TicksPerMillisecond;
                    }
                    actions.Add(new SimAction(ToRawPress(cursor), 1, SimActionKind.TypeChar, "", ch, 0));
                    cursor += rng.Next(40, 110) * InputTiming.TicksPerMillisecond;
                }
            }

            // Occasionally schedule a free-typing toggle well before or after notes.
            if (rng.Next(2) == 0)
            {
                long freeStart = ToRawPress(150 * InputTiming.TicksPerMillisecond);
                actions.Add(new SimAction(freeStart, 0, SimActionKind.FreeToggle, "", '\0', 0));
                actions.Add(new SimAction(freeStart + 60 * InputTiming.TicksPerMillisecond, 0, SimActionKind.FreeToggle, "", '\0', 0));
            }

            // Schedule pauses: empty pauses, key-release during pause, and optional pause open at play end.
            long maxChartTicks = diff.Length.Ticks + 500 * InputTiming.TicksPerMillisecond;
            int pauseCount = rng.Next(0, 4);
            double wallClock = 1000.0;
            for (int p = 0; p < pauseCount; p++)
            {
                long pRaw = ToRawPress((long)(maxChartTicks * (p + 1) / (pauseCount + 2)));
                actions.Add(new SimAction(pRaw, 0, SimActionKind.BeginPause, "", '\0', wallClock));
                wallClock += rng.Next(100, 1500);
                bool leaveOpenAtEnd = p == pauseCount - 1 && rng.Next(4) == 0;
                if (!leaveOpenAtEnd)
                    actions.Add(new SimAction(pRaw, 4, SimActionKind.EndPause, "", '\0', wallClock));
                wallClock += 200.0;
            }

            // Sort chronologically (tie order: BeginPause < Typing < KeyDown < KeyUp < EndPause).
            actions.Sort((a, b) =>
            {
                int cmp = a.RawTicks.CompareTo(b.RawTicks);
                return cmp != 0 ? cmp : a.TieOrder.CompareTo(b.TieOrder);
            });

            if (injectOutOfOrderRawTicks && actions.Count >= 4)
            {
                // Deliberately perturb a few timestamps backwards to exercise ReplayRecorder monotonicity clamping.
                for (int i = 2; i < actions.Count; i += 5)
                {
                    var act = actions[i];
                    actions[i] = act with { RawTicks = act.RawTicks - rng.Next(10, 500) * InputTiming.TicksPerMillisecond };
                }
            }

            // Execute actions against both PlayfieldDrawable (live) and ReplayRecorder.
            bool paused = false;
            foreach (var act in actions)
            {
                long judgedPressTicks = InputTiming.JudgedPressTicks(act.RawTicks, pressOffset);
                double judgedMs = InputTiming.TicksToMilliseconds(judgedPressTicks);
                switch (act.Kind)
                {
                    case SimActionKind.BeginPause:
                        if (!paused)
                        {
                            paused = true;
                            playfield.PauseHolds(judgedMs);
                            recorder.BeginPause(act.RawTicks, act.WallMs);
                        }
                        break;
                    case SimActionKind.EndPause:
                        if (paused)
                        {
                            paused = false;
                            playfield.ResumeHolds();
                            recorder.EndPause(act.WallMs);
                        }
                        break;
                    case SimActionKind.KeyDown:
                        if (!paused)
                        {
                            playfield.HandleKeyDown(act.Key, judgedMs);
                            recorder.RecordKeyDown(act.Key, act.RawTicks);
                        }
                        break;
                    case SimActionKind.KeyUp:
                        long releaseTicks = InputTiming.JudgedReleaseTicks(act.RawTicks, releaseOffsetTotal);
                        playfield.HandleKeyUp(act.Key, judgedMs, InputTiming.TicksToMilliseconds(releaseTicks));
                        recorder.RecordKeyUp(act.Key, act.RawTicks);
                        break;
                    case SimActionKind.TypeChar:
                        if (!paused)
                        {
                            bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedMs);
                            playfield.HandleText(act.Char, judgedMs);
                            if (typingActive) recorder.RecordTypingChar(act.RawTicks, act.Char);
                        }
                        break;
                    case SimActionKind.Backspace:
                        if (!paused)
                        {
                            bool typingActive = playfield.Typing.Free.IsOpen || playfield.Typing.IsActive(judgedMs);
                            playfield.HandleBackspace(judgedMs);
                            if (typingActive) recorder.RecordTypingBackspace(act.RawTicks);
                        }
                        break;
                    case SimActionKind.FreeToggle:
                        if (!paused && playfield.ToggleFreeTyping(judgedMs))
                            recorder.RecordFreeTypingToggle(act.RawTicks);
                        break;
                }
            }

            playfield.MissUnjudged(InputTiming.TicksToMilliseconds(maxChartTicks + 1000 * InputTiming.TicksPerMillisecond));
            var replay = recorder.Finish(scores, wallClock + 250.0);
            Assert.That(replay, Is.Not.Null);
            return (replay!, scores);
        }

        private static void WriteRandomRtmArchive(Random rng, string rtmPath, int iter)
        {
            using var zip = ZipFile.Open(rtmPath, ZipArchiveMode.Create);
            WriteZipEntry(zip, "audio.mp3", new byte[] { 0x49, 0x44, 0x33, 0x03, 0x00 });

            var metaSb = new StringBuilder();
            double metaBpm = rng.Next(5) == 0 ? 0.0 : Math.Round(60.0 + rng.NextDouble() * 180.0, 2);
            double metaOffset = Math.Round((rng.NextDouble() - 0.3) * 1000.0, 3);
            metaSb.Append('{');
            metaSb.Append($"\"songName\":\"Fuzz {iter}\",\"artistName\":\"A\",\"mapper\":\"M\",");
            metaSb.Append($"\"audioFile\":\"audio.mp3\",\"bpm\":{metaBpm.ToString("R", CultureInfo.InvariantCulture)},\"offset\":{metaOffset.ToString("R", CultureInfo.InvariantCulture)},");

            bool includeTimingPoints = rng.Next(4) != 0;
            if (includeTimingPoints)
            {
                int tpCount = rng.Next(1, 7);
                metaSb.Append("\"timingPoints\":[");
                for (int i = 0; i < tpCount; i++)
                {
                    if (i > 0) metaSb.Append(',');
                    int tpKind = rng.Next(4); // 0=offset only, 1=time only, 2=both, 3=neither
                    double bpm = rng.Next(8) == 0 ? 0.0 : Math.Round(40.0 + rng.NextDouble() * 240.0, 3);
                    metaSb.Append('{');
                    metaSb.Append($"\"bpm\":{bpm.ToString("R", CultureInfo.InvariantCulture)}");
                    if (tpKind is 0 or 2)
                    {
                        double off = Math.Round((rng.NextDouble() - 0.2) * 5000.0, 3);
                        metaSb.Append($",\"offset\":{off.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                    if (tpKind is 1 or 2)
                    {
                        double sec = Math.Round((rng.NextDouble() - 0.2) * 5.0, 4);
                        metaSb.Append($",\"time\":{sec.ToString("R", CultureInfo.InvariantCulture)}");
                    }
                    int tsRoll = rng.Next(4);
                    if (tsRoll == 0) metaSb.Append($",\"timeSignature\":[{rng.Next(1, 9)},{rng.Next(1, 9)}]");
                    else if (tsRoll == 1) metaSb.Append(",\"timeSignature\":[0,4]");
                    else if (tsRoll == 2) metaSb.Append(",\"timeSignature\":null");
                    metaSb.Append('}');
                }
                metaSb.Append("],");
            }
            metaSb.Append("\"difficulties\":[{\"name\":\"FuzzDiff\",\"filename\":\"diff.rtm.json\"}]}");
            WriteZipEntry(zip, "meta.json", metaSb.ToString());

            var diffSb = new StringBuilder();
            double od = Math.Round(rng.NextDouble() * 10.0, 2);
            diffSb.Append($"{{\"name\":\"FuzzDiff\",\"overallDifficulty\":{od.ToString("R", CultureInfo.InvariantCulture)},\"notes\":[");
            int noteCount = rng.Next(0, 20);
            for (int i = 0; i < noteCount; i++)
            {
                if (i > 0) diffSb.Append(',');
                string rtmKey = FormatKeys.ToRtmKey(rng.Next(FormatKeys.KeyCount));
                string escapedKey = rtmKey == "\"" ? "\\\"" : rtmKey;
                double startMs = Math.Round((rng.NextDouble() - 0.1) * 8000.0, 3);
                string timeField = rng.Next(2) == 0 ? "startTime" : "time";
                int kindRoll = rng.Next(5);
                if (kindRoll == 0)
                {
                    double len = Math.Round(50.0 + rng.NextDouble() * 1500.0, 3);
                    bool useEndTime = rng.Next(2) == 0;
                    string holdField = useEndTime
                        ? $"\"endTime\":{(startMs + len).ToString("R", CultureInfo.InvariantCulture)}"
                        : $"\"duration\":{len.ToString("R", CultureInfo.InvariantCulture)}";
                    string catchStart = rng.Next(2) == 1 ? ",\"catchStart\":true" : "";
                    string catchEnd = rng.Next(2) == 1 ? ",\"catchEnd\":true" : "";
                    diffSb.Append($"{{\"key\":\"{escapedKey}\",\"{timeField}\":{startMs.ToString("R", CultureInfo.InvariantCulture)},\"type\":\"hold\",{holdField}{catchStart}{catchEnd}}}");
                }
                else
                {
                    string typeName = kindRoll switch { 1 => "catch", 2 => "typing", 3 => "tap", _ => "unknownKind" };
                    diffSb.Append($"{{\"key\":\"{escapedKey}\",\"{timeField}\":{startMs.ToString("R", CultureInfo.InvariantCulture)},\"type\":\"{typeName}\"}}");
                }
            }
            diffSb.Append("],\"typingSections\":[");
            int secCount = rng.Next(0, 4);
            for (int i = 0; i < secCount; i++)
            {
                if (i > 0) diffSb.Append(',');
                double sStart = Math.Round(rng.NextDouble() * 6000.0, 2);
                double sEnd = sStart + Math.Round(rng.NextDouble() * 1500.0, 2);
                diffSb.Append($"{{\"startTime\":{sStart.ToString("R", CultureInfo.InvariantCulture)},\"endTime\":{sEnd.ToString("R", CultureInfo.InvariantCulture)},\"text\":\"word{i}\"}}");
            }
            diffSb.Append("]}");
            WriteZipEntry(zip, "diff.rtm.json", diffSb.ToString());
        }

        private static OrtrReplay CloneWithPlayer(OrtrReplay source, string player) => new()
        {
            MajorVersion = source.MajorVersion,
            MinorVersion = source.MinorVersion,
            Origin = source.Origin,
            ChartHash = source.ChartHash?.ToArray(),
            MapId = source.MapId,
            ChartId = source.ChartId,
            ChartName = source.ChartName,
            Player = player,
            PlayedAtUnixSeconds = source.PlayedAtUnixSeconds,
            GameVersion = source.GameVersion,
            Ruleset = source.Ruleset,
            RulesVersion = source.RulesVersion,
            Mods = new List<string>(source.Mods),
            RatePermille = source.RatePermille,
            AudioOffsetMs = source.AudioOffsetMs,
            VisualOffsetMs = source.VisualOffsetMs,
            ReleaseOffsetMs = source.ReleaseOffsetMs,
            WindowsTicks = source.WindowsTicks?.ToArray(),
            Events = new List<OrtrEvent>(source.Events),
            Results = source.Results is null ? null : new OrtrResults
            {
                Counts = source.Results.Counts.ToArray(),
                Score = source.Results.Score,
                Accuracy = source.Results.Accuracy,
                MaxCombo = source.Results.MaxCombo
            },
            Typing = new List<OrtrTypingInput>(source.Typing),
            Pauses = new List<OrtrPause>(source.Pauses),
            StoryboardVisuals = source.StoryboardVisuals
        };

        private static void WriteZipEntry(ZipArchive zip, string name, string text) =>
            WriteZipEntry(zip, name, Encoding.UTF8.GetBytes(text));

        private static void WriteZipEntry(ZipArchive zip, string name, byte[] bytes)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            using var s = entry.Open();
            s.Write(bytes, 0, bytes.Length);
        }

        private static void AssertSummaryMatchesScoreProcessor(TickJudgeSummary summary, ScoreProcessor scores, string ctx)
        {
            Assert.That(summary.Marvelous, Is.EqualTo(scores.CountMarvelous), $"{ctx}: Marvelous");
            Assert.That(summary.Perfect, Is.EqualTo(scores.CountPerfect), $"{ctx}: Perfect");
            Assert.That(summary.Great, Is.EqualTo(scores.CountGreat), $"{ctx}: Great");
            Assert.That(summary.Good, Is.EqualTo(scores.CountGood), $"{ctx}: Good");
            Assert.That(summary.Bad, Is.EqualTo(scores.CountBad), $"{ctx}: Bad");
            Assert.That(summary.Miss, Is.EqualTo(scores.CountMiss), $"{ctx}: Miss");
            Assert.That(summary.Score, Is.EqualTo(scores.Score), $"{ctx}: Score");
            Assert.That(summary.AccuracyE5, Is.EqualTo(scores.AccuracyE5), $"{ctx}: AccuracyE5");
            Assert.That(summary.MaxCombo, Is.EqualTo(scores.MaxCombo), $"{ctx}: MaxCombo");
        }

        private static void AssertPlayRecordBitExact(PlayRecord actual, PlayRecord expected, string ctx)
        {
            // Compare all 49 data columns bit-for-bit (Id is SQLite autoincrement key).
            Assert.That(actual.ReplayPath, Is.EqualTo(expected.ReplayPath), $"{ctx}: ReplayPath");
            Assert.That(actual.ReplaySha256, Is.EqualTo(expected.ReplaySha256), $"{ctx}: ReplaySha256");
            Assert.That(actual.FileLength, Is.EqualTo(expected.FileLength), $"{ctx}: FileLength");
            Assert.That(actual.WriteTicks, Is.EqualTo(expected.WriteTicks), $"{ctx}: WriteTicks");
            Assert.That(actual.ChartHash, Is.EqualTo(expected.ChartHash), $"{ctx}: ChartHash");
            Assert.That(actual.OnlineMapId, Is.EqualTo(expected.OnlineMapId), $"{ctx}: OnlineMapId");
            Assert.That(actual.OnlineChartId, Is.EqualTo(expected.OnlineChartId), $"{ctx}: OnlineChartId");
            Assert.That(actual.ChartName, Is.EqualTo(expected.ChartName), $"{ctx}: ChartName");
            Assert.That(actual.Player, Is.EqualTo(expected.Player), $"{ctx}: Player");
            Assert.That(actual.PlayedAtUtc, Is.EqualTo(expected.PlayedAtUtc), $"{ctx}: PlayedAtUtc");
            Assert.That(actual.GameVersion, Is.EqualTo(expected.GameVersion), $"{ctx}: GameVersion");
            Assert.That(actual.Origin, Is.EqualTo(expected.Origin), $"{ctx}: Origin");
            Assert.That(actual.Ruleset, Is.EqualTo(expected.Ruleset), $"{ctx}: Ruleset");
            Assert.That(actual.RulesVersion, Is.EqualTo(expected.RulesVersion), $"{ctx}: RulesVersion");
            Assert.That(actual.Score, Is.EqualTo(expected.Score), $"{ctx}: Score");
            AssertDoubleBitExact(actual.Accuracy, expected.Accuracy, $"{ctx}: Accuracy");
            Assert.That(actual.AccuracyE5, Is.EqualTo(expected.AccuracyE5), $"{ctx}: AccuracyE5");
            Assert.That(actual.MaxCombo, Is.EqualTo(expected.MaxCombo), $"{ctx}: MaxCombo");
            Assert.That(actual.Grade, Is.EqualTo(expected.Grade), $"{ctx}: Grade");
            Assert.That(actual.Marvelous, Is.EqualTo(expected.Marvelous), $"{ctx}: Marvelous");
            Assert.That(actual.Perfect, Is.EqualTo(expected.Perfect), $"{ctx}: Perfect");
            Assert.That(actual.Great, Is.EqualTo(expected.Great), $"{ctx}: Great");
            Assert.That(actual.Good, Is.EqualTo(expected.Good), $"{ctx}: Good");
            Assert.That(actual.Bad, Is.EqualTo(expected.Bad), $"{ctx}: Bad");
            Assert.That(actual.Miss, Is.EqualTo(expected.Miss), $"{ctx}: Miss");
            Assert.That(actual.JudgeLevel, Is.EqualTo(expected.JudgeLevel), $"{ctx}: JudgeLevel");
            AssertDoubleBitExact(actual.OverallDifficulty, expected.OverallDifficulty, $"{ctx}: OverallDifficulty");
            AssertNullableDoubleBitExact(actual.OdOverride, expected.OdOverride, $"{ctx}: OdOverride");
            AssertDoubleBitExact(actual.PlaybackRate, expected.PlaybackRate, $"{ctx}: PlaybackRate");
            Assert.That(actual.RatePermille, Is.EqualTo(expected.RatePermille), $"{ctx}: RatePermille");
            Assert.That(actual.Mods, Is.EqualTo(expected.Mods), $"{ctx}: Mods");
            Assert.That(actual.AudioOffsetMs, Is.EqualTo(expected.AudioOffsetMs), $"{ctx}: AudioOffsetMs");
            Assert.That(actual.VisualOffsetMs, Is.EqualTo(expected.VisualOffsetMs), $"{ctx}: VisualOffsetMs");
            Assert.That(actual.ReleaseOffsetMs, Is.EqualTo(expected.ReleaseOffsetMs), $"{ctx}: ReleaseOffsetMs");
            Assert.That(actual.StoryboardVisuals, Is.EqualTo(expected.StoryboardVisuals), $"{ctx}: StoryboardVisuals");
            AssertNullableDoubleBitExact(actual.RhythmScore, expected.RhythmScore, $"{ctx}: RhythmScore");
            AssertNullableDoubleBitExact(actual.Pp, expected.Pp, $"{ctx}: Pp");
            AssertNullableDoubleBitExact(actual.MeanErrorMs, expected.MeanErrorMs, $"{ctx}: MeanErrorMs");
            AssertNullableDoubleBitExact(actual.UnstableRate, expected.UnstableRate, $"{ctx}: UnstableRate");
            Assert.That(actual.P7Score, Is.EqualTo(expected.P7Score), $"{ctx}: P7Score");
            AssertDoubleBitExact(actual.P7Accuracy, expected.P7Accuracy, $"{ctx}: P7Accuracy");
            Assert.That(actual.P7AccuracyE5, Is.EqualTo(expected.P7AccuracyE5), $"{ctx}: P7AccuracyE5");
            Assert.That(actual.P7Grade, Is.EqualTo(expected.P7Grade), $"{ctx}: P7Grade");
            Assert.That(actual.P7Marvelous, Is.EqualTo(expected.P7Marvelous), $"{ctx}: P7Marvelous");
            Assert.That(actual.P7Perfect, Is.EqualTo(expected.P7Perfect), $"{ctx}: P7Perfect");
            Assert.That(actual.P7Great, Is.EqualTo(expected.P7Great), $"{ctx}: P7Great");
            Assert.That(actual.P7Good, Is.EqualTo(expected.P7Good), $"{ctx}: P7Good");
            Assert.That(actual.P7Bad, Is.EqualTo(expected.P7Bad), $"{ctx}: P7Bad");
            Assert.That(actual.P7Miss, Is.EqualTo(expected.P7Miss), $"{ctx}: P7Miss");
        }

        private static void AssertDoubleBitExact(double actual, double expected, string ctx) =>
            Assert.That(BitConverter.DoubleToInt64Bits(actual), Is.EqualTo(BitConverter.DoubleToInt64Bits(expected)),
                $"{ctx}: actual={actual:R}, expected={expected:R}");

        private static void AssertNullableDoubleBitExact(double? actual, double? expected, string ctx)
        {
            Assert.That(actual.HasValue, Is.EqualTo(expected.HasValue), $"{ctx}: nullability mismatch");
            if (actual.HasValue)
                AssertDoubleBitExact(actual.Value, expected!.Value, ctx);
        }
    }
}
