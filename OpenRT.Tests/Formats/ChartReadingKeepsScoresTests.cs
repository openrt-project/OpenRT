using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class ChartReadingKeepsScoresTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-reading-keeps-scores-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static string FixturesPath(params string[] parts)
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(new[] { dir, "OpenRT.Tests", "Fixtures" }.Concat(parts).ToArray());
                if (File.Exists(candidate) || Directory.Exists(candidate))
                    return candidate;
            }
            throw new FileNotFoundException("ERR_TEST_FIXTURE_MISSING: could not locate fixtures folder.");
        }

        private static string WriteZip(string path, params (string Name, byte[] Content)[] entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(content, 0, content.Length);
            }
            return path;
        }

        private static string WriteZipText(string path, params (string Name, string Content)[] entries) =>
            WriteZip(path, entries.Select(e => (e.Name, Encoding.UTF8.GetBytes(e.Content))).ToArray());

        [Test]
        public void ChartReadingVersionExamplesMatchCurrentReader()
        {
            string examplesPath = FixturesPath("Versions", "chart-reading", "2026-12-31", "examples.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(examplesPath));
            Assert.That(doc.RootElement.GetProperty("version").GetString(), Is.EqualTo(ChartReading.Version));

            foreach (var ex in doc.RootElement.GetProperty("examples").EnumerateArray())
            {
                string name = ex.GetProperty("name").GetString()!;
                string sourceFile = ex.GetProperty("sourceFile").GetString()!;
                string content = ex.GetProperty("content").GetString()!;

                string dir = Path.Combine(root, name);
                Directory.CreateDirectory(dir);
                byte[] rawBytes = Encoding.UTF8.GetBytes(content);
                string filePath = Path.Combine(dir, sourceFile);
                File.WriteAllBytes(filePath, rawBytes);
                File.WriteAllBytes(Path.Combine(dir, "audio.ogg"), Encoding.ASCII.GetBytes("fake-audio"));
                string expectedSha = ChartReading.Sha256Of(rawBytes);

                var imported = ChartImporterRegistry.Default.ImportDirectory(dir);
                Assert.That(imported.Succeeded, Is.True, name);

                var expectedCharts = ex.GetProperty("expectedCharts").EnumerateArray().ToList();
                Assert.That(imported.Map!.Charts, Has.Count.EqualTo(expectedCharts.Count), name);
                for (int i = 0; i < expectedCharts.Count; i++)
                {
                    var chart = imported.Map.Charts[i];
                    Assert.That(chart.Name, Is.EqualTo(expectedCharts[i].GetProperty("name").GetString()), name);
                    Assert.That(chart.SourceFileSha256, Is.EqualTo(expectedSha), name);
                    Assert.That(chart.SourceChart, Is.EqualTo(expectedCharts[i].GetProperty("sourceChart").GetString()), name);
                    Assert.That(chart.ReadingVersion, Is.EqualTo(expectedCharts[i].GetProperty("readingVersion").GetString()), name);
                }
            }
        }

        [Test]
        public void NotesIdentityParseRoundTripsKeyboardAndManiaCharts()
        {
            var keyboard = new BeatmapDifficulty
            {
                Name = "KeyTest",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 7.5,
                Notes =
                {
                    new HitNote { Key = "a", Time = TimeSpan.FromMilliseconds(-250), TypeString = "tap" },
                    new HitNote { Key = "f", Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" },
                    new HitNote { Key = "j", Time = TimeSpan.FromMilliseconds(1000), TypeString = "catch" },
                    new HitNote { Key = "1", Time = TimeSpan.FromMilliseconds(1200), TypeString = "typing" },
                    new HitNote { Key = " ", RawStartTime = TimeSpan.FromMilliseconds(1500), EndTime = TimeSpan.FromMilliseconds(2200), TypeString = "hold", CatchStart = true, CatchEnd = true }
                },
                TypingSections =
                {
                    new TypingSection { StartTime = TimeSpan.FromMilliseconds(3000), EndTime = TimeSpan.FromMilliseconds(5000), Text = "hello: world 123" }
                },
                IsLoaded = true
            };
            keyboard.Summarize();
            NotesIdentity.Give(keyboard);

            Assert.That(NotesIdentity.TryWriteText(JudgedChart.From(keyboard), out string? kbText, out long kbFirst, out _), Is.True);
            BeatmapDifficulty kbParsed = NotesIdentity.Parse(kbText!, kbFirst, keyboard.OverallDifficulty, 0UL, false, keyboard.Name);

            Assert.That(kbParsed.ChartHash, Is.EqualTo(keyboard.ChartHash));
            Assert.That(kbParsed.FirstTicks, Is.EqualTo(keyboard.FirstTicks));
            Assert.That(kbParsed.Notes, Has.Count.EqualTo(keyboard.Notes.Count));
            Assert.That(kbParsed.TypingSections, Has.Count.EqualTo(1));
            Assert.That(kbParsed.TypingSections[0].Text, Is.EqualTo("hello: world 123"));
            Assert.That(kbParsed.NumberRowEnabled, Is.True);
            Assert.That(kbParsed.SpacebarEnabled, Is.True);

            var mania = new BeatmapDifficulty
            {
                Name = "DoubleRoll",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL | (1UL << 7),
                TwoHalves = true,
                OverallDifficulty = 8.0,
                Notes =
                {
                    new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(500), TypeString = "tap" },
                    new HitNote { Column = 2, RawStartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(2000), TypeString = "hold" },
                    new HitNote { Column = 5, RawStartTime = TimeSpan.FromMilliseconds(1500), EndTime = TimeSpan.FromMilliseconds(2500), TypeString = "roll" },
                    new HitNote { Column = 7, Time = TimeSpan.FromMilliseconds(3000), TypeString = "mine" }
                },
                IsLoaded = true
            };
            mania.Summarize();
            NotesIdentity.Give(mania);

            Assert.That(NotesIdentity.TryWriteText(JudgedChart.From(mania), out string? maniaText, out long maniaFirst, out _), Is.True);
            BeatmapDifficulty maniaParsed = NotesIdentity.Parse(maniaText!, maniaFirst, mania.OverallDifficulty, mania.ScratchMask, mania.TwoHalves, mania.Name);

            Assert.That(maniaParsed.ChartHash, Is.EqualTo(mania.ChartHash));
            Assert.That(maniaParsed.FirstTicks, Is.EqualTo(mania.FirstTicks));
            Assert.That(maniaParsed.KeyCount, Is.EqualTo(8));
            Assert.That(maniaParsed.ScratchMask, Is.EqualTo(1UL | (1UL << 7)));
            Assert.That(maniaParsed.TwoHalves, Is.True);
            Assert.That(maniaParsed.Notes.Select(n => (n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks)).ToArray(),
                Is.EqualTo(mania.Notes.Select(n => (n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks)).ToArray()));
        }

        [Test]
        public void ChartNotesStoreSelfVerifiesSha256AndRefusesCorruptedOrTamperedBlobs()
        {
            using var db = OpenRtDatabase.Open(root);
            var store = new ChartNotesStore(db);

            var chart = new BeatmapDifficulty
            {
                Name = "Scratch8K",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL | (1UL << 7),
                TwoHalves = true,
                OverallDifficulty = 8.0,
                Notes = { new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                IsLoaded = true
            };
            chart.Summarize();
            NotesIdentity.Give(chart);

            // Saving twice stores once cleanly (INSERT OR IGNORE).
            store.SaveAsync(chart).GetAwaiter().GetResult();
            store.SaveAsync(chart).GetAwaiter().GetResult();
            Assert.That(store.HasNotes(chart.ChartHash), Is.True);

            BeatmapDifficulty? loaded = store.LoadDifficulty(chart.ChartHash, firstTicks: chart.FirstTicks, overallDifficulty: 8.0, name: "Scratch8K");
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.ChartHash, Is.EqualTo(chart.ChartHash));
            Assert.That(loaded.ScratchMask, Is.EqualTo(chart.ScratchMask));
            Assert.That(loaded.TwoHalves, Is.True);

            // Tamper with compressed blob: valid GZip holding different notes text -> SHA-256 mismatch refused cleanly.
            byte[] wrongText = Encoding.ASCII.GetBytes($"openrt notes {NotesIdentity.Version}\nlanes 8\n0 1 tap\n");
            byte[] tamperedGzip;
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    gz.Write(wrongText, 0, wrongText.Length);
                tamperedGzip = ms.ToArray();
            }
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE chart_notes SET notes_blob = $blob WHERE chart_hash = $hash;";
                cmd.Parameters.AddWithValue("$blob", tamperedGzip);
                cmd.Parameters.AddWithValue("$hash", chart.ChartHash);
                cmd.ExecuteNonQuery();
            });
            Assert.That(store.LoadDifficulty(chart.ChartHash), Is.Null);

            // Corrupt raw bytes (not valid GZip) -> refused cleanly without throwing.
            db.ExecuteWriteTransaction((conn, tx) =>
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE chart_notes SET notes_blob = $blob WHERE chart_hash = $hash;";
                cmd.Parameters.AddWithValue("$blob", new byte[] { 0xDE, 0xAD, 0xBE, 0xEF });
                cmd.Parameters.AddWithValue("$hash", chart.ChartHash);
                cmd.ExecuteNonQuery();
            });
            Assert.That(store.LoadDifficulty(chart.ChartHash), Is.Null);
        }

        [Test]
        public void AllImportersPopulateSourceIdentityAndOrtmRoundTrips()
        {
            // 1. .rtm -> read in place, folder, and converted .ortm
            const string rtmDiffJson = """{"name":"Hard","overallDifficulty":7,"notes":[{"key":"a","time":1000,"type":"tap"}]}""";
            string expectedRtmSha = ChartReading.Sha256Of(Encoding.UTF8.GetBytes(rtmDiffJson));
            string rtmPath = WriteZipText(Path.Combine(root, "song.rtm"),
                ("meta.json", """{"songName":"T","audioFile":"audio.ogg","difficulties":[{"name":"Hard","filename":"hard.rtm.json"}]}"""),
                ("hard.rtm.json", rtmDiffJson),
                ("audio.ogg", "audio"));
            BeatmapDifficulty rtmListed = RtmParser.ReadArchive(rtmPath)!.Difficulties.Single();
            Assert.That((rtmListed.SourceFileSha256, rtmListed.ReadingVersion, rtmListed.SourceChart),
                Is.EqualTo((expectedRtmSha, ChartReading.Version, "")));

            string rtmOrtmPath = Path.Combine(root, "from-rtm.ortm");
            Assert.That(OrtmConverter.ConvertRtmToOrtm(rtmPath, rtmOrtmPath).Succeeded, Is.True);
            BeatmapDifficulty rtmOrtm = RtmParser.ReadArchive(rtmOrtmPath)!.Difficulties.Single();
            Assert.That((rtmOrtm.SourceFileSha256, rtmOrtm.ReadingVersion, rtmOrtm.SourceChart),
                Is.EqualTo((expectedRtmSha, ChartReading.Version, "")));

            // 2. .osu / .osz -> .ortm
            const string osuText = "osu file format v14\n[General]\nAudioFilename: audio.ogg\nMode: 3\n[Metadata]\nTitle:Osu\nVersion:4K\n[Difficulty]\nCircleSize:4\n[TimingPoints]\n0,500,4,2,0,100,1,0\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n";
            string expectedOsuSha = ChartReading.Sha256Of(Encoding.UTF8.GetBytes(osuText));
            string oszPath = WriteZipText(Path.Combine(root, "song.osz"), ("chart.osu", osuText), ("audio.ogg", "audio"));
            string osuOrtmPath = Path.Combine(root, "from-osu.ortm");
            Assert.That(new ManiaChartImporter().ConvertToOrtm(oszPath, osuOrtmPath).Succeeded, Is.True);
            BeatmapDifficulty osuOrtm = RtmParser.ReadArchive(osuOrtmPath)!.Difficulties.Single();
            Assert.That((osuOrtm.SourceFileSha256, osuOrtm.ReadingVersion, osuOrtm.SourceChart),
                Is.EqualTo((expectedOsuSha, ChartReading.Version, "")));

            // 3. Multi-chart .ssc -> .ortm
            const string sscText = "#TITLE:Multi;\n#MUSIC:audio.ogg;\n#BPMS:0=120;\n#NOTEDATA:;\n#STEPSTYPE:dance-single;\n#DIFFICULTY:Easy;\n#METER:2;\n#NOTES:\n1000\n0000\n0000\n0000\n;\n#NOTEDATA:;\n#STEPSTYPE:dance-single;\n#DIFFICULTY:Hard;\n#METER:8;\n#NOTES:\n0001\n0000\n0000\n0000\n;\n";
            string expectedSscSha = ChartReading.Sha256Of(Encoding.UTF8.GetBytes(sscText));
            string stepDir = Directory.CreateDirectory(Path.Combine(root, "step")).FullName;
            File.WriteAllBytes(Path.Combine(stepDir, "song.ssc"), Encoding.UTF8.GetBytes(sscText));
            File.WriteAllBytes(Path.Combine(stepDir, "audio.ogg"), Encoding.ASCII.GetBytes("audio"));
            string stepOrtmPath = Path.Combine(root, "from-step.ortm");
            Assert.That(new StepChartImporter().ConvertToOrtm(stepDir, stepOrtmPath).Succeeded, Is.True);
            var stepCharts = RtmParser.ReadArchive(stepOrtmPath)!.Difficulties;
            Assert.That(stepCharts, Has.Count.EqualTo(2));
            Assert.That((stepCharts[0].SourceFileSha256, stepCharts[0].ReadingVersion, stepCharts[0].SourceChart),
                Is.EqualTo((expectedSscSha, ChartReading.Version, "0")));
            Assert.That((stepCharts[1].SourceFileSha256, stepCharts[1].ReadingVersion, stepCharts[1].SourceChart),
                Is.EqualTo((expectedSscSha, ChartReading.Version, "1")));

            // 4. .bms -> .ortm
            const string bmsText = "#TITLE BmsSong\n#ARTIST Artist\n#BPM 120\n#WAV01 audio.ogg\n#00111:01\n";
            string expectedBmsSha = ChartReading.Sha256Of(Encoding.UTF8.GetBytes(bmsText));
            string bmsDir = Directory.CreateDirectory(Path.Combine(root, "bms")).FullName;
            File.WriteAllBytes(Path.Combine(bmsDir, "song.bms"), Encoding.UTF8.GetBytes(bmsText));
            File.WriteAllBytes(Path.Combine(bmsDir, "audio.ogg"), Encoding.ASCII.GetBytes("audio"));
            string bmsOrtmPath = Path.Combine(root, "from-bms.ortm");
            Assert.That(new MeasureChartImporter().ConvertToOrtm(bmsDir, bmsOrtmPath).Succeeded, Is.True);
            BeatmapDifficulty bmsOrtm = RtmParser.ReadArchive(bmsOrtmPath)!.Difficulties.Single();
            Assert.That((bmsOrtm.SourceFileSha256, bmsOrtm.ReadingVersion, bmsOrtm.SourceChart),
                Is.EqualTo((expectedBmsSha, ChartReading.Version, "")));
        }

        [Test]
        public void EarlierReadingScoresStayListedMarkedAndReplayOnKeptNotesEvenWhenChartRemoved()
        {
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);

            // Original chart under reading v1 (tap on lane 0 at 1000ms).
            string sourceSha = new string('a', 64);
            var v1Diff = new BeatmapDifficulty
            {
                Name = "Hard",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                SourceFileSha256 = sourceSha,
                ReadingVersion = "2026-01-01",
                SourceChart = "",
                Notes = { new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            v1Diff.Summarize();
            NotesIdentity.Give(v1Diff);

            // Make a clean hit replay on v1Diff (press lane 0 at 1000ms, release at 1050ms).
            var pressW = RhythmJudgeRules.PressWindows(7, 1000);
            var relW = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var v1Replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(v1Diff.ChartHash),
                FirstTicks = v1Diff.FirstTicks,
                ChartName = v1Diff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss },
                Events =
                {
                    new OrtrEvent(10_000_000L, 0, OrtrEventKind.Press),
                    new OrtrEvent(10_500_000L, 0, OrtrEventKind.Release)
                }
            };
            var written = ReplayPath.WriteAtomic(root, v1Replay, "ReadingTest");
            var v1Record = PlayEvaluator.Evaluate(v1Replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, null, v1Diff);
            playStore.ChartNotes.SaveAsync(v1Diff).GetAwaiter().GetResult();
            playStore.UpsertAsync(v1Record).GetAwaiter().GetResult();

            Assert.That(v1Record.Marvelous, Is.EqualTo(1));
            Assert.That(v1Record.Miss, Is.EqualTo(0));
            Assert.That(v1Record.SourceFileSha256, Is.EqualTo(sourceSha));

            // New reading v2 of the exact same source file produces a different ChartHash (e.g. lane 1 at 1000ms).
            var v2Diff = new BeatmapDifficulty
            {
                Name = "Hard",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                SourceFileSha256 = sourceSha,
                ReadingVersion = ChartReading.Version,
                SourceChart = "",
                Notes = { new HitNote { Column = 1, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            v2Diff.Summarize();
            NotesIdentity.Give(v2Diff);
            Assert.That(v2Diff.ChartHash, Is.Not.EqualTo(v1Diff.ChartHash));

            // 1. Listing scores on v2Diff still returns v1Record and marks it as earlier reading.
            var listed = playStore.GetTopPlaysForChart(v2Diff);
            Assert.That(listed, Has.Count.EqualTo(1));
            Assert.That(listed[0].ChartHash, Is.EqualTo(v1Diff.ChartHash));
            Assert.That(listed[0].IsEarlierReadingOf(v2Diff.ChartHash), Is.True);

            var row = Game.ProjectScoreRow(listed[0], isR7: false, DateTimeOffset.UtcNow, isEarlierReading: listed[0].IsEarlierReadingOf(v2Diff.ChartHash));
            Assert.That(row.IsEarlierReading, Is.True);
            var pastResult = Game.BuildPastPlayResult(listed[0], preferR7: false, canExport: true, DateTimeOffset.UtcNow, isEarlierReading: listed[0].IsEarlierReadingOf(v2Diff.ChartHash));
            Assert.That(pastResult.IsEarlierReading, Is.True);

            // 2. Profile summary marks earlier-reading plays via source lookup.
            var profileService = new ProfileSummaryService(
                playStore,
                sourceChartLookup: () => (hash, name, sha, srcChart, rate) =>
                    sha == sourceSha && hash != v2Diff.ChartHash
                        ? new ProfileChartInfo("ReadingTest", "Hard", null, 10.0, false, IsEarlierReading: true)
                        : null);
            var history = profileService.GetHistory(new KeymodeKey(GameMode.Vsrg, 4));
            Assert.That(history, Has.Count.EqualTo(1));
            Assert.That(history[0].IsEarlierReading, Is.True);

            // 3. Re-evaluating with ReplayRepairScanner when library no longer has v1Diff (only v2Diff or completely removed)
            //    uses kept chart_notes of v1Diff — NEVER judges on v2Diff (which would miss lane 1!).
            playStore.UpsertAsync(v1Record with { R7Version = "", R7Grade = "", R7Score = 0 }).GetAwaiter().GetResult();
            using var scanner = new ReplayRepairScanner(root, playStore, chartResolver: (_, _) => default);
            scanner.ScanOnce();

            PlayRecord rejudged = playStore.GetByReplayPath(written.RelativePath)!;
            Assert.That(rejudged.R7Grade, Is.EqualTo("SS"));
            Assert.That(rejudged.R7Marvelous, Is.EqualTo(1));
            Assert.That(rejudged.R7Miss, Is.EqualTo(0));
            Assert.That(rejudged.SourceFileSha256, Is.EqualTo(sourceSha), "source metadata preserved across repair");
        }

        [Test]
        public void MultiChartStepFileDoesNotMixEarlierScoresBetweenChartsOrEmptySources()
        {
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);

            string sharedStepSha = new string('b', 64);
            string hashA1 = new string('1', 64), hashA2 = new string('2', 64);
            string hashB1 = new string('3', 64), hashB2 = new string('4', 64);
            string hashOther = new string('5', 64);

            playStore.UpsertBatchAsync(new[]
            {
                new PlayRecord
                {
                    ReplayPath = "Replays/chart-a.ortr", ReplaySha256 = new string('a', 64),
                    ChartHash = hashA1, SourceFileSha256 = sharedStepSha, SourceChart = "0", ReadingVersion = "2026-01-01",
                    PlayedAtUtc = "2026-01-01T00:00:00Z", Score = 950_000, Grade = "S", R7Grade = "S", R7Score = 950_000, R7Accuracy = 99.0, R7AccuracyE5 = 9_900_000
                },
                new PlayRecord
                {
                    ReplayPath = "Replays/no-source.ortr", ReplaySha256 = new string('c', 64),
                    ChartHash = hashOther, SourceFileSha256 = "", SourceChart = "", ReadingVersion = "",
                    PlayedAtUtc = "2026-01-02T00:00:00Z", Score = 800_000, Grade = "A", R7Grade = "A", R7Score = 800_000, R7Accuracy = 92.0, R7AccuracyE5 = 9_200_000
                }
            }).GetAwaiter().GetResult();

            var playsForA2 = playStore.GetTopPlaysForChart(hashA2, sharedStepSha, "0");
            Assert.That(playsForA2.Select(p => p.ReplayPath), Is.EqualTo(new[] { "Replays/chart-a.ortr" }));

            var playsForB2 = playStore.GetTopPlaysForChart(hashB2, sharedStepSha, "1");
            Assert.That(playsForB2, Is.Empty, "Chart A's earlier play must not appear on Chart B of the same .sm/.ssc file");

            var playsForEmptySource = playStore.GetTopPlaysForChart(hashB1, "", "");
            Assert.That(playsForEmptySource, Is.Empty, "Unrelated plays with empty SourceFileSha256 must never match");
        }

        [Test]
        public void DroppingSameMapUnderAnotherFilenameReplacesWithoutDuplicatesAndSupportsSoundOnlyUpdates()
        {
            string charts = Path.Combine(root, "Beatmaps");
            string skins = Path.Combine(root, "Skins");
            string drops = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(drops);

            const string osuBody = "osu file format v14\n[General]\nAudioFilename: audio.ogg\nMode: 3\n[Metadata]\nTitle:SoundSong\nArtist:Art\nCreator:Map\nVersion:4K\nBeatmapSetID:98765\n[Difficulty]\nCircleSize:4\n[TimingPoints]\n0,500,4,2,0,100,1,0\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n";
            DateTime t1 = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

            // 1. Drop song.osz -> installed as Beatmaps/song.ortm
            string osz1 = WriteZipText(Path.Combine(drops, "song.osz"), ("chart.osu", osuBody), ("audio.ogg", "sound-v1-bytes"));
            File.SetLastWriteTimeUtc(osz1, t1);
            var first = FileDropImport.Import(new[] { osz1 }, charts, skins).Single();
            Assert.That(first.Outcome, Is.EqualTo(DropOutcome.Added));
            string installedPath = first.Destination!;
            Assert.That(Path.GetFileName(installedPath), Is.EqualTo("song.ortm"));

            // 2. Drop identical copy under a browser-renamed filename "song (1).osz" -> AlreadyPresent, no duplicate file!
            string oszCopy = Path.Combine(drops, "song (1).osz");
            File.Copy(osz1, oszCopy);
            File.SetLastWriteTimeUtc(oszCopy, t1.AddHours(1));
            var redrop = FileDropImport.Import(new[] { oszCopy }, charts, skins).Single();
            Assert.That(redrop.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));
            Assert.That(redrop.Destination, Is.EqualTo(installedPath));
            Assert.That(Directory.GetFiles(charts, "*.ortm"), Has.Length.EqualTo(1));

            // 3. Drop sound-only update under "song (2).osz" (identical .osu chart, ONLY audio bytes changed, even at same mtime!)
            string oszSoundUpdate = WriteZipText(Path.Combine(drops, "song (2).osz"), ("chart.osu", osuBody), ("audio.ogg", "sound-v2-bytes"));
            File.SetLastWriteTimeUtc(oszSoundUpdate, t1);
            var updated = FileDropImport.Import(new[] { oszSoundUpdate }, charts, skins).Single();
            Assert.That(updated.Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(updated.Destination, Is.EqualTo(installedPath));
            Assert.That(Directory.GetFiles(charts, "*.ortm"), Has.Length.EqualTo(1), "replaced in place with zero duplicates");

            // Confirm new sound bytes arrived in the installed .ortm AND unpack via RtmParser.ExtractMedia!
            var loadedSet = RtmParser.ReadArchive(installedPath)!;
            string mediaDir = Path.Combine(root, "Media");
            RtmParser.ExtractMedia(loadedSet, mediaDir);
            Assert.That(File.ReadAllText(loadedSet.AudioFilePath!), Is.EqualTo("sound-v2-bytes"));
            Assert.That(loadedSet.Difficulties[0].SourceFileSha256, Is.EqualTo(ChartReading.Sha256Of(Encoding.UTF8.GetBytes(osuBody))));

            // 4. Same check for .rtm without a mapsetId (matched via shared chart identity / source file) + sound-only update
            const string rtmMeta = """{"songName":"NoId","audioFile":"audio.ogg","difficulties":[{"name":"Hard","filename":"hard.rtm.json"}]}""";
            const string rtmChart = """{"name":"Hard","overallDifficulty":6,"notes":[{"key":"a","time":1000,"type":"tap"}]}""";
            string rtm1 = WriteZipText(Path.Combine(drops, "map.rtm"), ("meta.json", rtmMeta), ("hard.rtm.json", rtmChart), ("audio.ogg", "rtm-sound-1"));
            File.SetLastWriteTimeUtc(rtm1, t1);
            var rtmFirst = FileDropImport.Import(new[] { rtm1 }, charts, skins).Single();
            Assert.That(rtmFirst.Outcome, Is.EqualTo(DropOutcome.Added));

            string rtmSoundOnly = WriteZipText(Path.Combine(drops, "map-copy.rtm"), ("meta.json", rtmMeta), ("hard.rtm.json", rtmChart), ("audio.ogg", "rtm-sound-2"));
            File.SetLastWriteTimeUtc(rtmSoundOnly, t1.AddMinutes(5));
            var rtmUpdated = FileDropImport.Import(new[] { rtmSoundOnly }, charts, skins).Single();
            Assert.That(rtmUpdated.Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(rtmUpdated.Destination, Is.EqualTo(rtmFirst.Destination));
            Assert.That(Directory.GetFiles(charts, "*.rtm"), Has.Length.EqualTo(1));

            var rtmSet = RtmParser.ReadArchive(rtmFirst.Destination!)!;
            RtmParser.ExtractMedia(rtmSet, mediaDir);
            Assert.That(File.ReadAllText(rtmSet.AudioFilePath!), Is.EqualTo("rtm-sound-2"));
        }

        [Test]
        public void HasNoIdentityChartStillOpensEarlierScoresMarksThemAndReplaysOnKeptNotesOnly()
        {
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);

            string sourceSha = new string('e', 64);
            var v1Diff = new BeatmapDifficulty
            {
                Name = "Hard",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                SourceFileSha256 = sourceSha,
                ReadingVersion = "2026-01-01",
                SourceChart = "0",
                Notes = { new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            v1Diff.Summarize();
            NotesIdentity.Give(v1Diff);

            var pressW = RhythmJudgeRules.PressWindows(7, 1000);
            var relW = RhythmJudgeRules.ReleaseWindows(7, 1000);
            var v1Replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(v1Diff.ChartHash),
                FirstTicks = v1Diff.FirstTicks,
                ChartName = v1Diff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss },
                Events =
                {
                    new OrtrEvent(10_000_000L, 0, OrtrEventKind.Press),
                    new OrtrEvent(10_500_000L, 0, OrtrEventKind.Release)
                }
            };
            var written = ReplayPath.WriteAtomic(root, v1Replay, "NoIdentitySong");
            var v1Record = PlayEvaluator.Evaluate(v1Replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, null, v1Diff);

            // Reading v2 yields HasNoIdentity (empty ChartHash) for the same source file & chart selector.
            var v2Set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "NoIdentitySong" } };
            var v2Diff = new BeatmapDifficulty
            {
                ParentSet = v2Set,
                Name = "Hard",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                ChartHash = "",
                HasNoIdentity = true,
                SourceFileSha256 = sourceSha,
                SourceChart = "0",
                IsLoaded = true
            };

            // An earlier play on a HasNoIdentity chart is marked earlier-reading and matches the cache by source metadata.
            Assert.That(v1Record.IsEarlierReadingOf(v2Diff.ChartHash), Is.True);
            Assert.That((v1Record with { SourceFileSha256 = "" }).IsEarlierReadingOf(""), Is.False);
            Assert.That(Game.ScoreCacheMatchesChart("", sourceSha, "0", v2Diff), Is.True);
            Assert.That(Game.ScoreCacheMatchesChart("", sourceSha, "1", v2Diff), Is.False);
            Assert.That(Game.ScoreCacheMatchesChart("", "", "", new BeatmapDifficulty { ChartHash = "", SourceFileSha256 = "" }), Is.False);

            // Without kept notes, replay resolution fails instead of running an earlier replay on a HasNoIdentity chart.
            var missingTarget = Game.ResolveReplayPlaybackTarget(root, written.RelativePath, v2Set, v2Diff, playStore.ChartNotes);
            Assert.That(missingTarget.LoadResult.Succeeded, Is.False);
            Assert.That(missingTarget.LoadResult.ErrorCode, Is.EqualTo("ERR_REPLAY_KEPT_NOTES_MISSING"));

            // With kept notes saved, replay resolution loads kept notes instead of v2Diff and marks earlier reading.
            playStore.ChartNotes.SaveAsync(v1Diff).GetAwaiter().GetResult();
            var keptTarget = Game.ResolveReplayPlaybackTarget(root, written.RelativePath, v2Set, v2Diff, playStore.ChartNotes);
            Assert.That(keptTarget.LoadResult.Succeeded, Is.True);
            Assert.That(keptTarget.UsedKeptNotes, Is.True);
            Assert.That(keptTarget.IsEarlierReading, Is.True);
            Assert.That(keptTarget.Difficulty, Is.Not.SameAs(v2Diff));
            Assert.That(keptTarget.Difficulty!.ChartHash, Is.EqualTo(v1Diff.ChartHash));

            // Synthetic results expose DoneAction, and PlayEvaluator never re-judges against HasNoIdentity or mismatched notes.
            var syntheticResult = Game.BuildPastPlayResult(v1Record, preferR7: false, canExport: true, DateTimeOffset.UtcNow, isEarlierReading: false, primaryActionLabel: PlayResult.DoneAction);
            Assert.That(syntheticResult.PrimaryActionLabel, Is.EqualTo(PlayResult.DoneAction));
            var noIdentityEval = PlayEvaluator.EvaluateDetailed(v1Replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, v2Set, v2Diff);
            Assert.That(noIdentityEval.Rejudged, Is.False);

            var wrongDiff = new BeatmapDifficulty
            {
                Name = "Hard",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                Notes = { new HitNote { Column = 2, Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" } },
                IsLoaded = true
            };
            wrongDiff.Summarize();
            NotesIdentity.Give(wrongDiff);
            var mismatchedEval = PlayEvaluator.EvaluateDetailed(v1Replay, written.RelativePath, written.ReplaySha256, written.FileLength, written.WriteTicks, null, wrongDiff);
            Assert.That(mismatchedEval.Rejudged, Is.False);
        }

        [Test]
        public void RepairScannerKeptNotesGuardsNullFirstTicksSupportsExtremeTicksAndPreservesRatings()
        {
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);

            var pressW = RhythmJudgeRules.PressWindows(7, 1000);
            var relW = RhythmJudgeRules.ReleaseWindows(7, 1000);

            // 1. FirstTicks == null replay must NOT be judged against 0-based kept notes (would produce 0% misses).
            var shiftedDiff = new BeatmapDifficulty
            {
                Name = "Shifted",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.5,
                Notes = { new HitNote { Column = 0, Time = TimeSpan.FromMilliseconds(5000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            shiftedDiff.Summarize();
            NotesIdentity.Give(shiftedDiff);
            playStore.ChartNotes.SaveAsync(shiftedDiff).GetAwaiter().GetResult();

            var nullFirstReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(shiftedDiff.ChartHash),
                FirstTicks = null,
                ChartName = shiftedDiff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss },
                Events =
                {
                    new OrtrEvent(50_000_000L, 0, OrtrEventKind.Press),
                    new OrtrEvent(50_500_000L, 0, OrtrEventKind.Release)
                },
                Results = new OrtrResults { Score = 1_000_000, Accuracy = 10_000_000, MaxCombo = 1, Counts = new ulong[] { 1, 0, 0, 0, 0, 0 } }
            };
            var nullFirstWritten = ReplayPath.WriteAtomic(root, nullFirstReplay, "ShiftedSong");
            playStore.UpsertAsync(new PlayRecord
            {
                ReplayPath = nullFirstWritten.RelativePath,
                ReplaySha256 = nullFirstWritten.ReplaySha256,
                FileLength = nullFirstWritten.FileLength,
                WriteTicks = nullFirstWritten.WriteTicks,
                ChartHash = shiftedDiff.ChartHash,
                FirstTicks = null,
                ChartName = shiftedDiff.Name,
                PlayedAtUtc = "2026-07-15T12:00:00Z",
                Ruleset = (int)OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                Score = 1_000_000,
                Accuracy = 100.0,
                AccuracyE5 = 10_000_000,
                MaxCombo = 1,
                Grade = "SS",
                Marvelous = 1,
                OverallDifficulty = 8.5,
                R7Version = ""
            }).GetAwaiter().GetResult();

            // 2. Preserving rhythm_score, pp, rating_hash, and OD on Typing kept-notes R7 repair when FirstTicks is known (set == null).
            var typingDiff = new BeatmapDifficulty
            {
                Name = "TypingKept",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 8.5,
                Notes = { new HitNote { Key = "a", Time = TimeSpan.FromMilliseconds(5000), TypeString = "tap" } },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            typingDiff.Summarize();
            NotesIdentity.Give(typingDiff);
            playStore.ChartNotes.SaveAsync(typingDiff).GetAwaiter().GetResult();

            var knownFirstReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(typingDiff.ChartHash),
                FirstTicks = typingDiff.FirstTicks,
                ChartName = typingDiff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_900UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = RhythmJudgeRules.RhythmTyperVersion,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss },
                Events =
                {
                    new OrtrEvent(50_000_000L, FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Press),
                    new OrtrEvent(50_500_000L, FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Release)
                }
            };
            var knownWritten = ReplayPath.WriteAtomic(root, knownFirstReplay, "TypingKeptSong");
            string storedRatingHash = new string('d', 64);
            playStore.UpsertAsync(new PlayRecord
            {
                ReplayPath = knownWritten.RelativePath,
                ReplaySha256 = knownWritten.ReplaySha256,
                FileLength = knownWritten.FileLength,
                WriteTicks = knownWritten.WriteTicks,
                ChartHash = typingDiff.ChartHash,
                FirstTicks = typingDiff.FirstTicks,
                RatingHash = storedRatingHash,
                RhythmScore = 123.45,
                Pp = 234.56,
                OverallDifficulty = 8.5,
                ChartName = typingDiff.Name,
                PlayedAtUtc = "2026-07-15T12:01:40Z",
                Ruleset = (int)OrtrReplay.RulesetRhythmJudgeTyping,
                RulesVersion = RhythmJudgeRules.RhythmTyperVersion,
                Score = 1_000_000,
                Accuracy = 100.0,
                AccuracyE5 = 10_000_000,
                MaxCombo = 1,
                Grade = "SS",
                Marvelous = 1,
                R7Version = ""
            }).GetAwaiter().GetResult();

            // 3. Extreme-tick chart spanning > MaxMagnitudeTicks (-(1<<60) to +(1<<60)): fails if loaded at firstTicks=0, succeeds with exact FirstTicks.
            long extremeFirst = -(1L << 60);
            long extremeLast = 1L << 60;
            var extremeDiff = new BeatmapDifficulty
            {
                Name = "Extreme",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                Notes =
                {
                    new HitNote { Column = 0, Time = TimeSpan.FromTicks(extremeFirst), TypeString = "tap" },
                    new HitNote { Column = 1, Time = TimeSpan.FromTicks(extremeLast), TypeString = "tap" }
                },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            extremeDiff.Summarize();
            NotesIdentity.Give(extremeDiff);
            playStore.ChartNotes.SaveAsync(extremeDiff).GetAwaiter().GetResult();
            Assert.That(playStore.ChartNotes.LoadDifficulty(extremeDiff.ChartHash, firstTicks: 0L), Is.Null);
            Assert.That(playStore.ChartNotes.LoadDifficulty(extremeDiff.ChartHash, firstTicks: extremeFirst), Is.Not.Null);

            using var scanner = new ReplayRepairScanner(root, playStore, chartResolver: (_, _) => default);
            var report = scanner.ScanOnce();

            // Null-FirstTicks play stayed waiting without corruption or negative R7 failure mark.
            PlayRecord nullFirstRow = playStore.GetByReplayPath(nullFirstWritten.RelativePath)!;
            Assert.That(nullFirstRow.R7Version, Is.EqualTo(""));
            Assert.That(nullFirstRow.Score, Is.EqualTo(1_000_000));
            Assert.That(nullFirstRow.Miss, Is.EqualTo(0));
            Assert.That(report.WaitingForR7, Is.EqualTo(1));

            // Known-FirstTicks play got R7 judged on kept notes while preserving rating_hash, rhythm_score, pp, and OD.
            PlayRecord knownRow = playStore.GetByReplayPath(knownWritten.RelativePath)!;
            Assert.That(knownRow.R7Version, Is.EqualTo(R7Evaluator.Version));
            Assert.That(knownRow.R7Grade, Is.EqualTo("SS"));
            Assert.That(knownRow.RatingHash, Is.EqualTo(storedRatingHash));
            Assert.That(knownRow.RhythmScore, Is.EqualTo(123.45));
            Assert.That(knownRow.Pp, Is.EqualTo(234.56));
            Assert.That(knownRow.OverallDifficulty, Is.EqualTo(8.5));
        }

        [Test]
        public void SongSelectEarlierReadingTagNeverVanishesAndGuardsHold()
        {
            // Narrow (<460px), medium crowded (~580px with Mods+Judge), and wide cards preserve the earlier-reading tag.
            Assert.That(PreviewScreens.EarlierReadingChipFits(cardWidth: 420f, chipRight: 280f, textX: 86f, earlierChipWidth: 110f), Is.False);
            Assert.That(PreviewScreens.EarlierReadingChipFits(cardWidth: 580f, chipRight: 270f, textX: 86f, earlierChipWidth: 110f), Is.False);
            Assert.That(PreviewScreens.EarlierReadingChipFits(cardWidth: 900f, chipRight: 520f, textX: 86f, earlierChipWidth: 110f), Is.True);

            Assert.That(PreviewScreens.FormatScoreCardWhenText("2d ago", isEarlierReading: true, drewEarlierChip: false), Does.Contain(Texts.SongSelect.EarlierReading()));
            Assert.That(PreviewScreens.FormatScoreCardWhenText("2d ago", isEarlierReading: true, drewEarlierChip: true), Is.EqualTo("2d ago"));
            Assert.That(PreviewScreens.FormatScoreCardWhenText("2d ago", isEarlierReading: false, drewEarlierChip: false), Is.EqualTo("2d ago"));

            // Unrelated empty stub .rtm archives do not collide on empty ChartHash.
            string charts = Path.Combine(root, "BeatmapsStub");
            string skins = Path.Combine(root, "SkinsStub");
            string drops = Path.Combine(root, "DropsStub");
            Directory.CreateDirectory(drops);
            const string emptyMetaA = """{"songName":"StubA","audioFile":"audio.ogg","difficulties":[{"name":"Empty","filename":"empty.rtm.json"}]}""";
            const string emptyMetaB = """{"songName":"StubB","audioFile":"audio.ogg","difficulties":[{"name":"Empty","filename":"empty.rtm.json"}]}""";
            const string emptyChartA = """{"name":"Empty","overallDifficulty":5,"notes":[]}""";
            const string emptyChartB = """{"name":"Empty","overallDifficulty":6,"notes":[]}""";
            string stubA = WriteZipText(Path.Combine(drops, "stub-a.rtm"), ("meta.json", emptyMetaA), ("empty.rtm.json", emptyChartA), ("audio.ogg", "a"));
            string stubB = WriteZipText(Path.Combine(drops, "stub-b.rtm"), ("meta.json", emptyMetaB), ("empty.rtm.json", emptyChartB), ("audio.ogg", "b"));

            var resA = FileDropImport.Import(new[] { stubA }, charts, skins).Single();
            var resB = FileDropImport.Import(new[] { stubB }, charts, skins).Single();
            Assert.That(resA.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(resB.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(Directory.GetFiles(charts, "*.rtm"), Has.Length.EqualTo(2));

            // ProfileSummaryService.GetHistory skips chartLookup when sourceChartLookup is supplied.
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);
            int legacyLookupCalls = 0;
            var svc = new ProfileSummaryService(
                playStore,
                chartLookup: () => { legacyLookupCalls++; return (_, _, _) => null; },
                sourceChartLookup: () => (_, _, _, _, _) => null);
            svc.GetHistory(new KeymodeKey(GameMode.Vsrg, 4));
            Assert.That(legacyLookupCalls, Is.EqualTo(0));
        }

        [Test]
        public void SyntheticChartResultsIgnoresRetryAndDrawsSingleDoneButtonWithValidFocusOrder()
        {
            // Pressing R / RequestRetry / RetryPlay on a synthetic-chart Results screen is a no-op and preserves state.
            var game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
            const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
            var originSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Origin" } };
            var originDiff = new BeatmapDifficulty { ParentSet = originSet, Name = "Current" };
            var syntheticSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Removed" } };
            var syntheticDiff = new BeatmapDifficulty { ParentSet = syntheticSet, Name = "Kept" };

            typeof(Game).GetField("currentBeatmapSet", Priv)!.SetValue(game, syntheticSet);
            typeof(Game).GetField("currentDifficulty", Priv)!.SetValue(game, syntheticDiff);
            typeof(Game).GetField("viewingSyntheticChart", Priv)!.SetValue(game, true);
            typeof(Game).GetField("replayOriginChart", Priv)!.SetValue(game, ((BeatmapSet, BeatmapDifficulty)?)(originSet, originDiff));
            typeof(Game).GetField("activeReplayPlayer", Priv)!.SetValue(game, null);
            typeof(Game).GetField("retryPending", Priv)!.SetValue(game, false);

            typeof(Game).GetMethod("RequestRetry", Priv)!.Invoke(game, new object[] { false });
            typeof(Game).GetMethod("RetryPlay", Priv)!.Invoke(game, Array.Empty<object>());

            Assert.That((bool)typeof(Game).GetField("retryPending", Priv)!.GetValue(game)!, Is.False);
            Assert.That((bool)typeof(Game).GetField("viewingSyntheticChart", Priv)!.GetValue(game)!, Is.True);
            Assert.That(typeof(Game).GetField("replayOriginChart", Priv)!.GetValue(game), Is.Not.Null);
            Assert.That(typeof(Game).GetField("currentBeatmapSet", Priv)!.GetValue(game), Is.SameAs(syntheticSet));

            // Synthetic results keep a single Done button and cycle Tab / Shift+Tab cleanly across all controls.
            var record = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/synth.ortr",
                ChartHash = new string('a', 64),
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Score = 950_000,
                Accuracy = 98.5,
                Grade = "S",
                R7Grade = "S",
                R7Score = 950_000,
                R7Accuracy = 98.5,
                R7AccuracyE5 = 9_850_000
            };
            var synthResult = Game.BuildPastPlayResult(
                record, preferR7: false, canExport: true, DateTimeOffset.UtcNow,
                isEarlierReading: false, primaryActionLabel: PlayResult.DoneAction);

            var leftActions = PreviewScreens.BuildResultsLeftActions(synthResult);
            Assert.That(leftActions.Any(a => a.Label == PlayResult.DoneAction), Is.False);
            Assert.That(leftActions.Select(a => a.Label).ToArray(),
                Is.EqualTo(new[] { PlayResult.WatchReplayAction, PlayResult.ExportReplayAction }));

            var tabOrder = new List<string>(leftActions.Select(a => a.Label))
            {
                PlayResult.PlayedModeAction,
                PlayResult.R7ModeAction,
                PlayResult.DoneAction
            };
            Assert.That(tabOrder.Count(a => a == PlayResult.DoneAction), Is.EqualTo(1));

            var controls = new ResultsControls();
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.DoneAction));
            var visitedForward = new List<string>();
            for (int i = 0; i < tabOrder.Count; i++)
            {
                controls.MoveFocus(tabOrder, +1);
                visitedForward.Add(controls.FocusedAction);
            }
            Assert.That(visitedForward, Is.EqualTo(tabOrder));

            controls.MoveFocus(tabOrder, -1);
            Assert.That(controls.FocusedAction, Is.EqualTo(PlayResult.R7ModeAction));
        }

        [Test]
        public void ProfileKeptDifficultyRefusesUnknownFirstTicksAndRecoversFromReplayFile()
        {
            using var db = OpenRtDatabase.Open(root);
            var playStore = new PlayStore(db);

            long extremeFirst = -(1L << 60);
            long extremeLast = 1L << 60;
            var extremeDiff = new BeatmapDifficulty
            {
                Name = "ExtremeProfile",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 7.0,
                Notes =
                {
                    new HitNote { Column = 0, Time = TimeSpan.FromTicks(extremeFirst), TypeString = "tap" },
                    new HitNote { Column = 1, Time = TimeSpan.FromTicks(extremeLast), TypeString = "tap" }
                },
                TimingPoints = { new TimingPoint { Time = TimeSpan.Zero, Bpm = 120.0 } },
                IsLoaded = true
            };
            extremeDiff.Summarize();
            NotesIdentity.Give(extremeDiff);
            playStore.ChartNotes.SaveAsync(extremeDiff).GetAwaiter().GetResult();

            var pressW = RhythmJudgeRules.PressWindows(7, 1000);
            var relW = RhythmJudgeRules.ReleaseWindows(7, 1000);

            // Both record.FirstTicks and replay.FirstTicks null -> returns null instead of fabricating 0-based kept notes.
            var nullFirstReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(extremeDiff.ChartHash),
                FirstTicks = null,
                ChartName = extremeDiff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_800UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss }
            };
            var nullWritten = ReplayPath.WriteAtomic(root, nullFirstReplay, "ExtremeNull");
            var nullRecord = new PlayRecord
            {
                ReplayPath = nullWritten.RelativePath,
                ChartHash = extremeDiff.ChartHash,
                FirstTicks = null,
                OverallDifficulty = 7.0,
                ChartName = extremeDiff.Name
            };
            Assert.That(Game.TryLoadKeptDifficultyForProfilePlay(nullRecord, extremeDiff.Name, root, playStore.ChartNotes), Is.Null);

            // Record lacks FirstTicks in SQLite, but replay file carries extremeFirst -> recovers and loads kept notes cleanly.
            var knownFirstReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(extremeDiff.ChartHash),
                FirstTicks = extremeFirst,
                ChartName = extremeDiff.Name,
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_900UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss }
            };
            var knownWritten = ReplayPath.WriteAtomic(root, knownFirstReplay, "ExtremeKnown");
            var recoveredRecord = nullRecord with { ReplayPath = knownWritten.RelativePath };
            BeatmapDifficulty? recovered = Game.TryLoadKeptDifficultyForProfilePlay(recoveredRecord, extremeDiff.Name, root, playStore.ChartNotes);
            Assert.That(recovered, Is.Not.Null);
            Assert.That(recovered!.FirstTicks, Is.EqualTo(extremeFirst));
            Assert.That(recovered.ChartHash, Is.EqualTo(extremeDiff.ChartHash));

            // Replay file swapped to one from a different chart is refused rather than supplying mismatched FirstTicks.
            var otherChartReplay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = Convert.FromHexString(new string('9', 64)),
                FirstTicks = extremeFirst,
                ChartName = "OtherChart",
                ProfileId = "0123456789abcdef0123456789abcdef",
                PlayedAtUnixSeconds = 1_784_116_950UL,
                GameVersion = "0.1.0",
                Ruleset = OrtrReplay.RulesetRhythmJudgeLanes,
                RulesVersion = VsrgRhythmJudgeRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                RhythmJudgeLevel = 7,
                WindowsTicks = new[] { pressW.Marvelous, pressW.Perfect, pressW.Great, pressW.Good, pressW.Bad, pressW.Miss },
                ReleaseWindowsTicks = new[] { relW.Marvelous, relW.Perfect, relW.Great, relW.Good, relW.Bad, relW.Miss }
            };
            var swappedWritten = ReplayPath.WriteAtomic(root, otherChartReplay, "SwappedChart");
            var swappedRecord = nullRecord with { ReplayPath = swappedWritten.RelativePath };
            Assert.That(Game.TryLoadKeptDifficultyForProfilePlay(swappedRecord, extremeDiff.Name, root, playStore.ChartNotes), Is.Null);

            // Symlink loops and invalid replay paths return null without throwing.
            string replaysDir = Path.Combine(root, "Replays");
            Directory.CreateDirectory(replaysDir);
            string loopA = Path.Combine(replaysDir, "loop-a.ortr");
            string loopB = Path.Combine(replaysDir, "loop-b.ortr");
            File.CreateSymbolicLink(loopA, loopB);
            File.CreateSymbolicLink(loopB, loopA);
            var loopRecord = nullRecord with { ReplayPath = "Replays/loop-a.ortr" };
            Assert.That(Game.TryLoadKeptDifficultyForProfilePlay(loopRecord, extremeDiff.Name, root, playStore.ChartNotes), Is.Null);

            var badPathRecord = nullRecord with { ReplayPath = "Replays/bad\0path.ortr" };
            Assert.That(Game.TryLoadKeptDifficultyForProfilePlay(badPathRecord, extremeDiff.Name, root, playStore.ChartNotes), Is.Null);
        }
    }
}
