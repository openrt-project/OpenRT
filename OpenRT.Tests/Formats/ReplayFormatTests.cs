using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// End-to-end verification of the dated replay format: version refusal without touching files,
    /// press and release windows across all rulesets, map-specified vs played lane layouts, BMS MD5
    /// propagation, random local profile ID persistence, and ownership isolation.
    /// </summary>
    [TestFixture]
    public sealed class ReplayFormatTests
    {
        private sealed class NullSamplePlayer : ISamplePlayer
        {
            public void PlaySample(string name, float volume = 1f) { }
        }

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-replay-270-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        [Test]
        public void UnsupportedAndNumberedReplaysAreRefusedCleanlyByPlaybackAndRepairScannerWithoutTouchingDisk()
        {
            string dataRoot = Path.Combine(root, "data");
            string replaysDir = Path.Combine(dataRoot, "Replays", "2026-12");
            Directory.CreateDirectory(replaysDir);

            byte[] legacyV1 = MakeRawVersionedReplay(w => { w.WriteStartArray(2); w.WriteUInt64(1); w.WriteUInt64(0); w.WriteEndArray(); });
            byte[] legacyV21 = MakeRawVersionedReplay(w => { w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(1); w.WriteEndArray(); });
            byte[] futureDated = MakeRawVersionedReplay(w => w.WriteTextString("2099-01-01"));

            string legacyV1Path = Path.Combine(replaysDir, "legacy-v1.ortr");
            string legacyV21Path = Path.Combine(replaysDir, "legacy-v21.ortr");
            string futurePath = Path.Combine(replaysDir, "future.ortr");
            WriteRawOrtr(legacyV1Path, legacyV1);
            WriteRawOrtr(legacyV21Path, legacyV21);
            WriteRawOrtr(futurePath, futureDated);

            byte[] legacyV1Bytes = File.ReadAllBytes(legacyV1Path);
            byte[] legacyV21Bytes = File.ReadAllBytes(legacyV21Path);
            byte[] futureBytes = File.ReadAllBytes(futurePath);

            // Playback loader refuses every numbered/unknown version with a plain player-facing message and zero ERR_ text.
            foreach (string rel in new[] { "Replays/2026-12/legacy-v1.ortr", "Replays/2026-12/legacy-v21.ortr", "Replays/2026-12/future.ortr" })
            {
                var loaded = Game.TryLoadReplayForPlayback(dataRoot, rel, expectedChartHash: null);
                Assert.That(loaded.Succeeded, Is.False, rel);
                Assert.That(loaded.ErrorCode, Is.EqualTo("ERR_ORTR_VERSION_UNSUPPORTED"), rel);
                Assert.That(loaded.UserMessage, Is.EqualTo(Texts.Results.ReplayVersionUnsupported()), rel);
                Assert.That(loaded.UserMessage, Does.Not.Contain("ERR_"), rel);
            }

            // Also drop one valid current-format replay beside them to ensure scanner still indexes valid files cleanly.
            long[] win = { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 };
            var validReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Enumerable.Repeat((byte)0x33, 32).ToArray(),
                GameVersion = "0.9.0",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = win,
                ReleaseWindowsTicks = win,
                FirstTicks = 1_000_000,
                ProfileId = SkinManager.GenerateProfileId(),
                Events = new List<OrtrEvent> { new(1_000_000, 0, OrtrEventKind.Press) },
                Results = new OrtrResults { Counts = new ulong[] { 1, 0, 0, 0, 0, 0 }, Score = 320, Accuracy = 10_000_000, MaxCombo = 1 }
            };
            var validWritten = ReplayPath.WriteAtomic(dataRoot, validReplay, "Valid Song");

            using var db = OpenRtDatabase.Open(dataRoot);
            var playStore = new PlayStore(db);
            using var scanner = new ReplayRepairScanner(dataRoot, playStore);
            var report = scanner.ScanOnce();

            Assert.That(report.ScannedFiles, Is.EqualTo(4));
            Assert.That(report.IndexedPlays, Is.EqualTo(1));
            Assert.That(report.CorruptFiles, Is.EqualTo(3));
            Assert.That(playStore.GetByReplayPath(validWritten.RelativePath), Is.Not.Null);
            Assert.That(playStore.GetByReplayPath("Replays/2026-12/legacy-v1.ortr"), Is.Null);
            Assert.That(playStore.GetByReplayPath("Replays/2026-12/legacy-v21.ortr"), Is.Null);
            Assert.That(playStore.GetByReplayPath("Replays/2026-12/future.ortr"), Is.Null);

            // Untouched on disk: never deleted, moved, or overwritten.
            Assert.That(File.ReadAllBytes(legacyV1Path), Is.EqualTo(legacyV1Bytes));
            Assert.That(File.ReadAllBytes(legacyV21Path), Is.EqualTo(legacyV21Bytes));
            Assert.That(File.ReadAllBytes(futurePath), Is.EqualTo(futureBytes));
        }

        [Test]
        public void RepairScannerIgnoresPreDatedNumberedReplaysWithoutInsertingOrTouchingFiles()
        {
            string dataRoot = Path.Combine(root, "legacy-only");
            string replaysDir = Path.Combine(dataRoot, "Replays", "2026-12");
            Directory.CreateDirectory(replaysDir);

            (ulong Major, ulong Minor)[] legacyVersions =
            {
                (1UL, 0UL),
                (1UL, 1UL),
                (2UL, 0UL),
                (2UL, 1UL)
            };

            var snapshots = new List<(string RelativePath, string FullPath, byte[] Bytes, DateTime WriteTimeUtc)>();
            foreach (var (major, minor) in legacyVersions)
            {
                string fileName = $"legacy-{major}-{minor}.ortr";
                string fullPath = Path.Combine(replaysDir, fileName);
                string relativePath = $"Replays/2026-12/{fileName}";
                byte[] cbor = MakeRawVersionedReplay(w =>
                {
                    w.WriteStartArray(2);
                    w.WriteUInt64(major);
                    w.WriteUInt64(minor);
                    w.WriteEndArray();
                });
                WriteRawOrtr(fullPath, cbor);
                snapshots.Add((relativePath, fullPath, File.ReadAllBytes(fullPath), File.GetLastWriteTimeUtc(fullPath)));
            }

            using var db = OpenRtDatabase.Open(dataRoot);
            var playStore = new PlayStore(db);
            using var scanner = new ReplayRepairScanner(dataRoot, playStore);
            var report = scanner.ScanOnce();

            Assert.That(report.ScannedFiles, Is.EqualTo(4));
            Assert.That(report.IndexedPlays, Is.EqualTo(0));
            Assert.That(report.CorruptFiles, Is.EqualTo(4));
            Assert.That(playStore.CountPlays(), Is.EqualTo(0));

            foreach (var (relativePath, fullPath, expectedBytes, expectedWriteTimeUtc) in snapshots)
            {
                Assert.That(playStore.GetByReplayPath(relativePath), Is.Null, relativePath);
                Assert.That(File.Exists(fullPath), Is.True, relativePath);
                Assert.That(File.ReadAllBytes(fullPath), Is.EqualTo(expectedBytes), relativePath);
                Assert.That(File.GetLastWriteTimeUtc(fullPath), Is.EqualTo(expectedWriteTimeUtc), relativePath);
            }
        }

        [Test]
        public void TimedOdReplayUsesStoredPressAndReleaseWindowsEvenAfterChartOdChanges()
        {
            var diff = new BeatmapDifficulty
            {
                Name = "TimedODHold",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 2.0,
                IsLoaded = true,
                Notes =
                {
                    new HitNote
                    {
                        Column = 0,
                        TypeString = "hold",
                        RawStartTime = TimeSpan.FromMilliseconds(1000),
                        EndTime = TimeSpan.FromMilliseconds(2000)
                    }
                },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } }
            };
            diff.Summarize();
            NotesIdentity.Give(diff);

            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "HoldTest" } };
            set.Difficulties.Add(diff);
            diff.ParentSet = set;

            // Record live play at OD 2.0 where release is 210 ms early (within OD 2 release window ~273 ms, outside OD 10 release window ~237 ms).
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            var scores = new ScoreProcessor();
            var mode = new VsrgGameMode(skins, new NullSamplePlayer(), scores);
            var recorder = new ReplayRecorder();
            var keybinds = VsrgKeybindMap.CreateDefault(4);
            var key0 = keybinds.GetBinding(0).PrimaryKey;

            mode.BeginSession(new GameModeSessionConfig
            {
                Set = set,
                Difficulty = diff,
                PlaybackRate = 1.0,
                VsrgRulesetId = OrtrReplay.RulesetVsrgTimedOd,
                KeybindMap = keybinds,
                ReplayRecorder = recorder,
                RecordReplay = true,
                ProfileId = SkinManager.GenerateProfileId()
            });

            mode.HandleKeyDown(key0, repeat: false, InputTiming.MillisecondsToTicks(1000), 1000);
            mode.Update(1000, 8);
            mode.HandleKeyUp(key0, InputTiming.MillisecondsToTicks(1830), 1830, 1830);
            mode.Update(2500, 8);

            OrtrReplay replay = mode.Finish(2500, 3000)!;
            VsrgJudgeSummary liveSummary = mode.GetCurrentSummary()!;
            Assert.That(replay.WindowsTicks, Is.Not.Null.And.Length.EqualTo(6));
            Assert.That(replay.ReleaseWindowsTicks, Is.Not.Null.And.Length.EqualTo(6));
            Assert.That(replay.ReleaseWindowsTicks, Is.Not.EqualTo(replay.WindowsTicks));

            string replayFile = Path.Combine(root, "timed-od.ortr");
            OrtrPackage.Write(replayFile, replay);
            OrtrReplay read = OrtrPackage.Read(replayFile).Replay;

            // Mutate chart OD drastically to 10.0; re-judging must use stored press+release windows and match live play identically.
            diff.OverallDifficulty = 10.0;
            var (rejudged, check) = OrtrPackage.RejudgeVsrg(read, diff);
            Assert.That(check.MatchesStoredResults, Is.True, check.MismatchDetail);
            Assert.That((rejudged.Score, rejudged.AccuracyE5, rejudged.Marvelous, rejudged.Perfect, rejudged.Great, rejudged.Good, rejudged.Bad, rejudged.Miss),
                Is.EqualTo((liveSummary.Score, liveSummary.AccuracyE5, liveSummary.Marvelous, liveSummary.Perfect, liveSummary.Great, liveSummary.Good, liveSummary.Bad, liveSummary.Miss)));
        }

        [Test]
        public void WholeLaneLayoutDistinguishesMapSpecifiedLayoutFromPlayedLayoutWithoutFabrication()
        {
            // osu!mania 12K: chart file did NOT specify two halves (TwoHalves == false), though OpenRT defaults to 6K Double.
            var mania12 = new BeatmapDifficulty
            {
                Name = "12K",
                Mode = GameMode.Vsrg,
                KeyCount = 12,
                ScratchMask = 0UL,
                TwoHalves = false,
                IsLoaded = true,
                Notes = { new HitNote { Column = 0, TypeString = "tap", Time = TimeSpan.FromMilliseconds(1000) } }
            };
            mania12.Summarize();
            NotesIdentity.Give(mania12);
            Assert.That(mania12.Keymode.IsDouble, Is.True, "sanity: Own() assumes double for >10K osu!mania");

            var recorder = new ReplayRecorder();
            var win = VsrgContinuousRuleset.ComputeWindows(new VsrgJudgeConfig(12, 0UL, 1000));
            Assert.That(recorder.Start(null, mania12, OrtrReplay.RulesetVsrgContinuous, 12, 0UL, win, 1.0, 0, 0, 0, twoHalves: true), Is.True);
            OrtrReplay replay12 = recorder.Finish(EmptyVsrgSummary())!;

            string path12 = Path.Combine(root, "mania12.ortr");
            OrtrPackage.Write(path12, replay12);
            OrtrReplay read12 = OrtrPackage.Read(path12).Replay;
            Assert.That(read12.KeyCount, Is.EqualTo(12));
            Assert.That(read12.Halves, Is.EqualTo(2));
            Assert.That(read12.PlayedTwoHalves, Is.True);
            Assert.That(read12.MapLayout, Is.EqualTo(new OrtrLaneLayout(12, 0UL, TwoHalves: false)));

            // BMS 10K+2 chart played in 12K single: MapLayout keeps scratch mask and TwoHalves=true, played layout records 12K single.
            ulong dpScratch = KeymodeKey.EdgeScratches(12);
            var bmsDp = new BeatmapDifficulty
            {
                Name = "10K+2",
                Mode = GameMode.Vsrg,
                KeyCount = 12,
                ScratchMask = dpScratch,
                TwoHalves = true,
                IsLoaded = true,
                Notes = { new HitNote { Column = 0, TypeString = "tap", Time = TimeSpan.FromMilliseconds(1000) } }
            };
            bmsDp.Summarize();
            NotesIdentity.Give(bmsDp);

            Assert.That(recorder.Start(null, bmsDp, OrtrReplay.RulesetVsrgContinuous, 12, 0UL, win, 1.0, 0, 0, 0, twoHalves: false), Is.True);
            OrtrReplay replayDpAsSingle = recorder.Finish(EmptyVsrgSummary())!;
            string pathDp = Path.Combine(root, "bms-dp-single.ortr");
            OrtrPackage.Write(pathDp, replayDpAsSingle);
            OrtrReplay readDp = OrtrPackage.Read(pathDp).Replay;
            Assert.That((readDp.KeyCount, readDp.ScratchMask, readDp.Halves), Is.EqualTo((12, (ulong?)null, (int?)null)));
            Assert.That(readDp.MapLayout, Is.EqualTo(new OrtrLaneLayout(12, dpScratch, TwoHalves: true)));

            // Omitting MapLayout on write must NOT fabricate MapLayout on read.
            readDp.MapLayout = null;
            string pathNoMapLayout = Path.Combine(root, "no-map-layout.ortr");
            OrtrPackage.Write(pathNoMapLayout, readDp);
            Assert.That(OrtrPackage.Read(pathNoMapLayout).Replay.MapLayout, Is.Null);
        }

        [TestCase(".bms")]
        [TestCase(".bme")]
        [TestCase(".bml")]
        [TestCase(".pms")]
        public async Task BmsMd5PropagatesThroughImporterOrtmLibraryStoreReplayAndPlayStore(string extension)
        {
            string songDir = Path.Combine(root, "bms-" + extension.TrimStart('.'));
            Directory.CreateDirectory(songDir);
            string bmsText = "#TITLE Test BMS\n#ARTIST Artist\n#BPM 120\n#WAV01 kick.wav\n#00111:0100\n";
            byte[] rawBytes = Encoding.UTF8.GetBytes(bmsText);
            string bmsPath = Path.Combine(songDir, "chart" + extension);
            File.WriteAllBytes(bmsPath, rawBytes);

            string expectedMd5 = ChartReading.Md5Of(rawBytes);
            string expectedSha256 = ChartReading.Sha256Of(rawBytes);

            var importer = new MeasureChartImporter();
            ChartImportResult imported = importer.ImportFile(bmsPath);
            Assert.That(imported.Succeeded, Is.True, string.Join("; ", imported.Errors.Select(e => e.Message)));
            OrtmMap map = imported.Map!;
            OrtmChart ortmChart = map.Charts.Single();
            Assert.That(ortmChart.BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(ortmChart.SourceFileSha256, Is.EqualTo(expectedSha256));
            Assert.That(ortmChart.ReadingVersion, Is.EqualTo(ChartReading.Version));

            // Round-trip through .ortm.
            string ortmPath = Path.Combine(root, "out" + extension + ".ortm");
            using (var assets = PackageArchive.Create())
            {
                if (!string.IsNullOrEmpty(map.Audio))
                    assets.SetEntry(map.Audio, Array.Empty<byte>(), System.IO.Compression.CompressionLevel.NoCompression);
                OrtmPackage.Write(ortmPath, map, assets);
            }
            OrtmReadResult readOrtm = OrtmPackage.Read(ortmPath);
            Assert.That(readOrtm.Map.Charts.Single().BmsMd5, Is.EqualTo(expectedMd5));
            BeatmapDifficulty diff = OrtmPackage.LoadDifficulty(ortmPath, 0)!;
            Assert.That(diff.BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(diff.SourceFileSha256, Is.EqualTo(expectedSha256));
            Assert.That(diff.ReadingVersion, Is.EqualTo(ChartReading.Version));

            BeatmapSet importedSet = new BeatmapSet { FolderPath = songDir, Meta = new BeatmapMeta { SongName = "Test BMS" } };
            importedSet.Difficulties.Add(diff);
            diff.ParentSet = importedSet;

            // Round-trip through ChartIndexEntry and LibraryStore.
            var entry = ChartIndexEntry.FromFolder(importedSet);
            Assert.That(entry.Difficulties.Single().BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(entry.ToSet(songDir).Difficulties.Single().BmsMd5, Is.EqualTo(expectedMd5));

            string dbDir = Path.Combine(root, "db-" + extension.TrimStart('.'));
            using var db = OpenRtDatabase.Open(dbDir);
            var libStore = new LibraryStore(db);
            libStore.ApplyChanges(new Dictionary<string, ChartIndexEntry> { [songDir] = entry }, Array.Empty<string>());
            var loadedEntries = libStore.LoadEntries();
            Assert.That(loadedEntries[songDir].Difficulties.Single().BmsMd5, Is.EqualTo(expectedMd5));

            // Round-trip through ReplayRecorder -> .ortr -> PlayEvaluator -> PlayStore.
            var recorder = new ReplayRecorder();
            var win = VsrgContinuousRuleset.ComputeWindows(new VsrgJudgeConfig(diff.KeyCount, diff.ScratchMask, 1000));
            string localId = SkinManager.GenerateProfileId();
            Assert.That(recorder.Start(importedSet, diff, OrtrReplay.RulesetVsrgContinuous, diff.KeyCount, diff.ScratchMask, win, 1.0, 0, 0, 0, profileId: localId), Is.True);
            OrtrReplay replay = recorder.Finish(EmptyVsrgSummary())!;
            Assert.That(replay.BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(replay.SourceFileSha256, Is.EqualTo(expectedSha256));
            Assert.That(replay.ReadingVersion, Is.EqualTo(ChartReading.Version));

            ReplayWriteResult written = ReplayPath.WriteAtomic(dbDir, replay, importedSet.Meta.SongName);
            OrtrReplay readReplay = OrtrPackage.Read(written.FullPath).Replay;
            Assert.That(readReplay.BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(readReplay.ProfileId, Is.EqualTo(localId));

            var playStore = new PlayStore(db);
            PlayRecord record = PlayEvaluator.Evaluate(readReplay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, importedSet, diff);
            await playStore.UpsertAsync(record);
            PlayRecord fetched = playStore.GetByReplayPath(written.RelativePath)!;
            Assert.That(fetched.BmsMd5, Is.EqualTo(expectedMd5));
            Assert.That(fetched.ProfileId, Is.EqualTo(localId));
        }

        [Test]
        public async Task LocalProfileIdPersistsAcrossRestartsNeverWritesPlayerNameAndIsolatesProfileAndRating()
        {
            string settingsDir = Path.Combine(root, "settings");
            Directory.CreateDirectory(settingsDir);

            // Generate and persist local profile ID once.
            string firstId;
            using (var settings1 = new SettingsStore(settingsDir))
            {
                var skins1 = new SkinManager(Path.Combine(root, "Skins1"));
                firstId = skins1.BindProfileId(settings1);
                Assert.That(SkinManager.IsValidProfileId(firstId), Is.True);
                settings1.Flush();
            }

            // Reloading keeps the exact same ID across restarts.
            using (var settings2 = new SettingsStore(settingsDir))
            {
                var skins2 = new SkinManager(Path.Combine(root, "Skins2"));
                string secondId = skins2.BindProfileId(settings2);
                Assert.That(secondId, Is.EqualTo(firstId));
            }

            // Replay CBOR holds profileId (key 33), never key 6, and never the player's display name.
            var diff = new BeatmapDifficulty
            {
                Name = "Privacy",
                Mode = GameMode.Typing,
                IsLoaded = true,
                Notes = { new HitNote { Key = "A", StartTime = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } }
            };
            diff.Summarize();
            NotesIdentity.Give(diff);

            var recorder = new ReplayRecorder();
            var scores = new ScoreProcessor();
            Assert.That(recorder.Start(null, diff, scores.TickWindows, 1.0, 0, 0, 0, profileId: firstId), Is.True);
            OrtrReplay replay = recorder.Finish(scores)!;
            byte[] cbor = OrtrPackage.EncodeReplayCbor(replay);
            Assert.That(Encoding.UTF8.GetString(cbor), Does.Not.Contain("SecretLocalName"));
            Assert.That(replay.ProfileId, Is.EqualTo(firstId));

            // ProfileSummaryService and ReadModeRating strictly isolate local profile plays from foreign or missing profileId plays.
            string dbDir = Path.Combine(root, "isolation-db");
            using var db = OpenRtDatabase.Open(dbDir);
            var playStore = new PlayStore(db);
            string foreignId = SkinManager.GenerateProfileId();

            PlayRecord MakePlay(string path, string chartHash, string profileId, double rs) => new()
            {
                ReplayPath = path,
                ReplaySha256 = ChartReading.Sha256Of(Encoding.UTF8.GetBytes(path)),
                ChartHash = chartHash,
                ProfileId = profileId,
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                PlayedAtUtc = "2026-12-20T12:00:00Z",
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Score = 900_000,
                Accuracy = 98.0,
                AccuracyE5 = 9_800_000,
                Grade = "S",
                R7Version = R7Evaluator.Version,
                R7Grade = "S",
                R7Score = 900_000,
                R7Accuracy = 98.0,
                R7AccuracyE5 = 9_800_000,
                RhythmScore = rs
            };

            await playStore.UpsertAsync(MakePlay("Replays/2026-12/own.ortr", "hash-own", firstId, 20.0));
            await playStore.UpsertAsync(MakePlay("Replays/2026-12/foreign.ortr", "hash-foreign", foreignId, 99.0));
            await playStore.UpsertAsync(MakePlay("Replays/2026-12/missing.ortr", "hash-missing", "", 88.0));

            var service = new ProfileSummaryService(playStore, localProfileId: () => firstId);
            var tabs = service.GetModeTabs();
            Assert.That(tabs.Single(t => t.Keymode == KeymodeKey.Typing).PlayCount, Is.EqualTo(1));

            var summary = service.GetModeSummary(KeymodeKey.Typing);
            Assert.That(summary.TotalPlays, Is.EqualTo(1));
            Assert.That(summary.OverallRating, Is.EqualTo(20.0).Within(1e-6));
            Assert.That(summary.TopPlays.Select(p => p.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/own.ortr" }));

            var history = service.GetHistory(KeymodeKey.Typing);
            Assert.That(history.Select(p => p.ReplayPath), Is.EqualTo(new[] { "Replays/2026-12/own.ortr" }));

            double? modeRating = Game.ReadModeRating(playStore, KeymodeKey.Typing, splitByLayout: false, localProfileId: firstId);
            Assert.That(modeRating, Is.EqualTo(20.0).Within(1e-6));
        }

        private static VsrgJudgeSummary EmptyVsrgSummary() =>
            new(0, 0L, 100.0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0.0, 0.0, Array.Empty<VsrgJudgeEvent>());

        private static byte[] MakeRawVersionedReplay(Action<CborWriter> writeVersion) =>
            DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(2);
                w.WriteUInt64(0);
                writeVersion(w);
                w.WriteUInt64(1);
                w.WriteUInt64(0);
                w.WriteEndMap();
            });

        private static void WriteRawOrtr(string path, byte[] replayCbor)
        {
            using var archive = PackageArchive.Create();
            archive.SetEntry(OrtrPackage.ReplayEntryName, replayCbor, System.IO.Compression.CompressionLevel.Optimal);
            archive.SetText(OrtrPackage.HashEntryName, OrtrPackage.ComputeReplaySha256(replayCbor), System.IO.Compression.CompressionLevel.NoCompression);
            archive.Save(path);
        }
    }
}
