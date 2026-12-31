using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Tests.Library;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class ChartImporterTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-importer-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static string IdentityOf(OrtmPlay play)
        {
            Assert.That(NotesIdentity.TryCompute(JudgedChart.From(play), out NotesIdentity? identity, out string? fault), Is.True, fault);
            return identity!.Hash;
        }

        private static string WriteZip(string path, params (string Name, string Content)[] entries)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
            return path;
        }

        private const string Sample4KOsu = """
            osu file format v14

            [General]
            AudioFilename: track.ogg
            PreviewTime: 1500
            Mode: 3

            [Metadata]
            Title:Pulse Grid
            Artist:Synth Author
            Creator:Mapper A
            Version:4K Standard
            Tags:stream tech
            BeatmapSetID:4201
            BeatmapID:9001

            [Difficulty]
            CircleSize:4
            OverallDifficulty:7.5

            [Events]
            //Background
            0,0,"cover.jpg",0,0

            [TimingPoints]
            500,500,4,1,0,100,1,0
            1500,-50,4,1,0,100,0,0
            2500,-200,4,1,0,100,0,0
            3000,-1,4,1,0,100,0,0

            [HitObjects]
            64,192,1000,1,0,0:0:0:0:
            192,192,1500,128,0,2250:0:0:0:0:
            320,192,2000,1,0,0:0:0:0:
            448,192,2500,1,0,0:0:0:0:
            """;

        private const string Sample7KOsuDivergentTiming = """
            osu file format v14

            [General]
            AudioFilename: track.ogg
            Mode: 3

            [Metadata]
            Title:Pulse Grid
            Artist:Synth Author
            Creator:Mapper A
            Version:7K Expert
            BeatmapSetID:4201
            BeatmapID:9002

            [Difficulty]
            CircleSize:7
            OverallDifficulty:8.0

            [Events]
            0,0,"cover.jpg",0,0

            [TimingPoints]
            250,400,4,1,0,100,1,0

            [HitObjects]
            36,192,500,1,0,0:0:0:0:
            475,192,1000,128,0,1500:0:0:0:0:
            """;

        private const string SampleMode0Osu = """
            osu file format v14

            [General]
            AudioFilename: track.ogg
            Mode: 0

            [Metadata]
            Title:Pulse Grid
            Artist:Synth Author
            Creator:Mapper A
            Version:Non-VSRG

            [Difficulty]
            CircleSize:4
            OverallDifficulty:5

            [TimingPoints]
            0,500,4,1,0,100,1,0

            [HitObjects]
            256,192,1000,1,0,0:0:0:0:
            """;

        [Test]
        public void ManiaImporterParses4K7KSvLnDivergentTimingAndSkipsNonMode3()
        {
            string oszPath = WriteZip(
                Path.Combine(root, "pulse-grid.osz"),
                ("01-4k.osu", Sample4KOsu),
                ("02-7k.osu", Sample7KOsuDivergentTiming),
                ("03-standard.osu", SampleMode0Osu),
                ("track.ogg", "dummy audio payload"),
                ("cover.jpg", "dummy cover payload"));

            var result = ChartImporterRegistry.Default.ImportFile(oszPath);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.Map, Is.Not.Null);
            Assert.That(result.Warnings.Any(w => w.Code == "ERR_IMPORT_MODE_UNSUPPORTED"), Is.True);

            var map = result.Map!;
            Assert.That(map.Title, Is.EqualTo("Pulse Grid"));
            Assert.That(map.Artist, Is.EqualTo("Synth Author"));
            Assert.That(map.Mapper, Is.EqualTo("Mapper A"));
            Assert.That(map.Audio, Is.EqualTo("track.ogg"));
            Assert.That(map.Backgrounds, Does.Contain("cover.jpg"));
            Assert.That(map.Tags, Is.EqualTo(new[] { "stream", "tech" }));
            Assert.That(map.Charts, Has.Count.EqualTo(2));

            var c4 = map.Charts[0];
            Assert.That(c4.Name, Is.EqualTo("4K Standard"));
            Assert.That(c4.Mode, Is.EqualTo(GameMode.Vsrg));
            Assert.That(c4.KeyCount, Is.EqualTo(4));
            Assert.That(c4.OverallDifficulty, Is.EqualTo(7.5));
            Assert.That(c4.TimingPoints, Is.Null, "Primary chart inherits map timing points.");
            Assert.That(c4.ScrollVelocities.Select(sv => (sv.TimeMs, sv.Multiplier)), Is.EqualTo(new[]
            {
                (1500.0, 2.0),
                (2500.0, 0.5),
                (3000.0, 10.0)
            }));
            Assert.That(c4.Notes, Has.Count.EqualTo(4));
            Assert.That(c4.Notes[0], Is.EqualTo(new OrtmNote(10_000_000L, 0, OrtmNoteKind.Tap)));
            Assert.That(c4.Notes[1], Is.EqualTo(new OrtmNote(15_000_000L, 1, OrtmNoteKind.Hold, 7_500_000L)));
            Assert.That(c4.Notes[2], Is.EqualTo(new OrtmNote(20_000_000L, 2, OrtmNoteKind.Tap)));
            Assert.That(c4.Notes[3], Is.EqualTo(new OrtmNote(25_000_000L, 3, OrtmNoteKind.Tap)));
            Assert.That(c4.ChartHash, Is.EqualTo(IdentityOf(c4.Play)));

            var c7 = map.Charts[1];
            Assert.That(c7.Name, Is.EqualTo("7K Expert"));
            Assert.That(c7.KeyCount, Is.EqualTo(7));
            Assert.That(c7.TimingPoints, Is.Not.Null, "Diverging timing points must be stored per chart.");
            Assert.That(c7.TimingPoints![0].Bpm, Is.EqualTo(150.0).Within(1e-9));
            Assert.That(c7.Notes[0].Key, Is.EqualTo(0));
            Assert.That(c7.Notes[1], Is.EqualTo(new OrtmNote(10_000_000L, 6, OrtmNoteKind.Hold, 5_000_000L)));
            Assert.That(c7.ChartHash, Is.EqualTo(IdentityOf(c7.Play)));

            // Non-mode-3-only archive fails cleanly.
            string nonMode3Only = WriteZip(Path.Combine(root, "mode0.osz"), ("only.osu", SampleMode0Osu), ("track.ogg", "a"));
            var skipped = ChartImporterRegistry.Default.ImportFile(nonMode3Only);
            Assert.That(skipped.Succeeded, Is.False);
            Assert.That(skipped.Errors[0].Code, Is.EqualTo("ERR_IMPORT_NO_SUPPORTED_CHARTS"));
        }

        [Test]
        public void StepImporterParsesSmAndSsc4K7KMinesStopsAndPerChartTiming()
        {
            string songDir = Path.Combine(root, "step-song");
            Directory.CreateDirectory(songDir);
            File.WriteAllText(Path.Combine(songDir, "song.ogg"), "audio");
            File.WriteAllText(Path.Combine(songDir, "bg.png"), "image");

            string sscPath = Path.Combine(songDir, "track.ssc");
            File.WriteAllText(sscPath, """
                #VERSION:0.83;
                #TITLE:Step Suite;
                #ARTIST:Beat Composer;
                #CREDIT:Step Author;
                #MUSIC:song.ogg;
                #BACKGROUND:bg.png;
                #OFFSET:-0.250;
                #BPMS:0.000=120.000;
                #STOPS:2.000=0.500;
                #SCROLLS:0.000=1.000,1.000=1.500;

                #NOTEDATA:;
                #STEPSTYPE:dance-single;
                #DIFFICULTY:Hard;
                #METER:9;
                #NOTES:
                1000
                0200
                00M0
                0301
                ;

                #NOTEDATA:;
                #STEPSTYPE:kb7-single;
                #DIFFICULTY:Challenge;
                #METER:12;
                #BPMS:0.000=150.000;
                #SCROLLS:0.000=2.000;
                #NOTES:
                1000000
                0000004
                00M0000
                0000003
                ;
                """);

            var result = ChartImporterRegistry.Default.ImportFile(sscPath);

            Assert.That(result.Succeeded, Is.True);
            var map = result.Map!;
            Assert.That(map.Title, Is.EqualTo("Step Suite"));
            Assert.That(map.Artist, Is.EqualTo("Beat Composer"));
            Assert.That(map.Mapper, Is.EqualTo("Step Author"));
            // #OFFSET:-0.250 => beat 0 time = -(-0.250) = +0.250s (2_500_000 ticks).
            Assert.That(map.TimingPoints[0].TimeTicks, Is.EqualTo(2_500_000L));
            Assert.That(map.TimingPoints[0].Bpm, Is.EqualTo(120.0));
            Assert.That(map.Charts, Has.Count.EqualTo(2));

            var c4 = map.Charts[0];
            Assert.That(c4.KeyCount, Is.EqualTo(4));
            Assert.That(c4.TimingPoints, Is.Null);
            // Beat 0: 0.25s, beat 1: 0.75s, beat 2: 1.25s (stop of 0.5s follows), beat 3: 1.25 + 0.5 + 0.5 = 2.25s.
            Assert.That(c4.Notes.First(n => n.Key == 0).StartTicks, Is.EqualTo(2_500_000L));
            Assert.That(c4.Notes.First(n => n.Key == 1), Is.EqualTo(new OrtmNote(7_500_000L, 1, OrtmNoteKind.Hold, 15_000_000L)));
            Assert.That(c4.Notes.First(n => n.Key == 2), Is.EqualTo(new OrtmNote(12_500_000L, 2, OrtmNoteKind.Mine)));
            Assert.That(c4.Notes.First(n => n.Key == 3).StartTicks, Is.EqualTo(22_500_000L));
            Assert.That(c4.ScrollVelocities.Any(sv => sv.TimeTicks == 12_500_000L && sv.Multiplier == 0.0), Is.True);
            Assert.That(c4.ScrollVelocities.Any(sv => sv.TimeTicks == 17_500_000L && sv.Multiplier == 1.5), Is.True);

            var c7 = map.Charts[1];
            Assert.That(c7.KeyCount, Is.EqualTo(7));
            Assert.That(c7.TimingPoints, Is.Not.Null, "Per-chart #BPMS in .ssc must populate OrtmPlay.TimingPoints.");
            Assert.That(c7.TimingPoints![0].Bpm, Is.EqualTo(150.0));
            Assert.That(c7.ScrollVelocities.Any(sv => sv.Multiplier == 2.0), Is.True);
            Assert.That(c7.Notes.Count(n => n.Kind == OrtmNoteKind.Mine), Is.EqualTo(1));
            Assert.That(c7.Notes.Single(n => n.Kind == OrtmNoteKind.Roll).Key, Is.EqualTo(6));
        }

        [Test]
        public void StepImporterParsesSmFileWithOffsetSignAndMultipleStepTypes()
        {
            string smPath = Path.Combine(root, "classic.sm");
            File.WriteAllText(Path.Combine(root, "audio.mp3"), "audio");
            File.WriteAllText(smPath, """
                #TITLE:Classic Step;
                #ARTIST:Author B;
                #MUSIC:audio.mp3;
                #OFFSET:0.100;
                #BPMS:0.000=120.000;
                #NOTES:
                     dance-single:
                     :
                     Medium:
                     6:
                     0,0,0,0,0:
                1000
                0000
                0100
                0000
                ;
                #NOTES:
                     pnm-nine:
                     :
                     Hard:
                     9:
                     0,0,0,0,0:
                100000001
                000000000
                000000000
                000000000
                ;
                """);

            var result = ChartImporterRegistry.Default.ImportFile(smPath);

            Assert.That(result.Succeeded, Is.True);
            var map = result.Map!;
            // #OFFSET:0.100 => beat 0 time = -0.100s (-1_000_000 ticks).
            Assert.That(map.TimingPoints[0].TimeTicks, Is.EqualTo(-1_000_000L));
            Assert.That(map.Charts, Has.Count.EqualTo(2));
            Assert.That(map.Charts[0].KeyCount, Is.EqualTo(4));
            Assert.That(map.Charts[0].Notes[0].StartTicks, Is.EqualTo(-1_000_000L));
            Assert.That(map.Charts[0].Notes[1].StartTicks, Is.EqualTo(9_000_000L));
            Assert.That(map.Charts[1].KeyCount, Is.EqualTo(9));
            Assert.That(map.Charts[1].Notes.Select(n => n.Key), Is.EqualTo(new byte[] { 0, 8 }));
        }

        [Test]
        public void StepImporterReadsRollsAndSaysWhatItLeavesOut()
        {
            string smPath = Path.Combine(root, "rolls.sm");
            File.WriteAllText(Path.Combine(root, "audio.mp3"), "audio");
            File.WriteAllText(smPath, """
                #TITLE:Rolls;
                #MUSIC:audio.mp3;
                #BPMS:0.000=120.000;
                #NOTES:
                     dance-single:
                     :
                     Hard:
                     9:
                     0,0,0,0,0:
                4200
                00LF
                3300
                4000
                ,
                3000
                0000
                0000
                0000
                ;
                """);

            var result = ChartImporterRegistry.Default.ImportFile(smPath);

            Assert.That(result.Succeeded, Is.True);
            Assert.That(
                result.Map!.Charts[0].Notes.Select(n => (n.Key, n.Kind, n.EndTicks - n.StartTicks)),
                Is.EqualTo(new[]
                {
                    ((byte)0, OrtmNoteKind.Roll, 10_000_000L),
                    ((byte)1, OrtmNoteKind.Hold, 10_000_000L),
                    ((byte)0, OrtmNoteKind.Roll, 5_000_000L)
                }));
            var leftOut = result.Warnings.Single(w => w.Code == "ERR_IMPORT_NOTES_LEFT_OUT");
            Assert.That(leftOut.Message, Does.StartWith("Left out 1 lift note and 1 fake note, "));
        }

        [TestCase("L001", "Left out 1 lift note, ")]
        [TestCase("LL01", "Left out 2 lift notes, ")]
        [TestCase("0FF1", "Left out 2 fake notes, ")]
        [TestCase("LFF1", "Left out 1 lift note and 2 fake notes, ")]
        public void StepImporterNamesOnlyWhatItLeftOut(string row, string message)
        {
            string smPath = Path.Combine(root, "left-out.sm");
            File.WriteAllText(Path.Combine(root, "audio.mp3"), "audio");
            File.WriteAllText(smPath,
                "#TITLE:Left out;\n#MUSIC:audio.mp3;\n#BPMS:0.000=120.000;\n#NOTES:\ndance-single:\n:\nHard:\n9:\n0,0,0,0,0:\n" + row + "\n;\n");

            var result = ChartImporterRegistry.Default.ImportFile(smPath);

            Assert.That(result.Map!.Charts[0].Notes.Select(n => (n.Key, n.Kind)), Is.EqualTo(new[] { ((byte)3, OrtmNoteKind.Tap) }));
            Assert.That(result.Warnings.Single(w => w.Code == "ERR_IMPORT_NOTES_LEFT_OUT").Message, Does.StartWith(message));
        }

        [Test]
        public void MeasureImporterParses7KPlus1ScratchLnMinesBpmChangesAnd5KPlus1And9KPms()
        {
            string bmeDir = Path.Combine(root, "measure-set");
            Directory.CreateDirectory(bmeDir);
            File.WriteAllText(Path.Combine(bmeDir, "bgm.ogg"), "audio");
            File.WriteAllText(Path.Combine(bmeDir, "stage.png"), "stage");

            string bmePath = Path.Combine(bmeDir, "01-another.bme");
            File.WriteAllText(bmePath, """
                #TITLE Measure Track
                #ARTIST Key Composer
                #GENRE Electronic
                #BPM 120
                #BPM01 180.5
                #STOP01 48
                #RANK 1
                #LNTYPE 1
                #LNOBJ ZZ
                #WAV01 bgm.ogg
                #STAGEFILE stage.png
                #00001:01
                #00016:0100
                #00011:0100ZZ00
                #00019:0001
                #00056:0101
                #000D6:0001
                #000D8:0100
                #00102:0.5
                #00103:96
                #00108:0001
                #00109:0001
                #00211:01
                """);

            var bmeRes = ChartImporterRegistry.Default.ImportFile(bmePath);
            Assert.That(bmeRes.Succeeded, Is.True);
            var chart = bmeRes.Map!.Charts.Single();

            Assert.That(chart.Mode, Is.EqualTo(GameMode.Vsrg));
            Assert.That(chart.KeyCount, Is.EqualTo(8));
            Assert.That(chart.ScratchMask, Is.EqualTo(1UL));
            Assert.That(chart.Keymode.Label, Is.EqualTo("7K+1"));
            Assert.That(chart.Keymode.RoleOf(0), Is.EqualTo(LaneRole.Scratch));
            Assert.That(chart.Keymode.RoleOf(7), Is.EqualTo(LaneRole.Normal));
            Assert.That(chart.OverallDifficulty, Is.EqualTo(7.5));
            Assert.That(bmeRes.Map.Backgrounds, Does.Contain("stage.png"));

            // Scratch channel 16 tap on lane 0 at tick 0, scratch LN channel 56 on lane 0 (0..1s), scratch mine D6 on lane 0 at 1s.
            Assert.That(chart.Notes.Any(n => n.Key == 0 && n.Kind == OrtmNoteKind.Tap && n.StartTicks == 0L), Is.True);
            Assert.That(chart.Notes.Any(n => n.Key == 0 && n.Kind == OrtmNoteKind.Hold && n.StartTicks == 0L && n.HoldLengthTicks == 10_000_000L), Is.True);
            Assert.That(chart.Notes.Any(n => n.Key == 0 && n.Kind == OrtmNoteKind.Mine && n.StartTicks == 10_000_000L), Is.True);
            // Key 1 (channel 11) with #LNOBJ ZZ turns beat 0..2 into a 1-second hold on lane 1.
            Assert.That(chart.Notes.Any(n => n.Key == 1 && n.Kind == OrtmNoteKind.Hold && n.StartTicks == 0L && n.HoldLengthTicks == 10_000_000L), Is.True);
            // Key 6 mine (D8 -> lane 6) and Key 7 tap (19 -> lane 7).
            Assert.That(chart.Notes.Any(n => n.Key == 6 && n.Kind == OrtmNoteKind.Mine && n.StartTicks == 0L), Is.True);
            Assert.That(chart.Notes.Any(n => n.Key == 7 && n.Kind == OrtmNoteKind.Tap && n.StartTicks == 10_000_000L), Is.True);

            // BPM changes: 120 at measure 0, 0x96 = 150 at measure 1 beat 4 (2.0s), 180.5 at measure 1 half (beat 5, 2.4s).
            Assert.That(bmeRes.Map.TimingPoints.Select(tp => tp.Bpm), Is.EqualTo(new[] { 120.0, 150.0, 180.5 }));
            Assert.That(chart.ScrollVelocities.Any(sv => sv.Multiplier == 0.0), Is.True, "#STOP01 produces zero-SV pause.");

            // 5K+1 .bms (no channels 18/19).
            string bms5Path = Path.Combine(root, "five.bms");
            File.WriteAllText(bms5Path, "#TITLE FiveKey\n#BPM 140\n#00016:01\n#00015:01\n");
            var bms5 = ChartImporterRegistry.Default.ImportFile(bms5Path);
            Assert.That(bms5.Succeeded, Is.True);
            Assert.That(bms5.Map!.Charts[0].KeyCount, Is.EqualTo(6));
            Assert.That(bms5.Map.Charts[0].ScratchMask, Is.EqualTo(1UL));
            Assert.That(bms5.Map.Charts[0].Keymode.Label, Is.EqualTo("5K+1"));

            // 9K .pms (no scratch).
            string pmsPath = Path.Combine(root, "nine.pms");
            File.WriteAllText(pmsPath, "#TITLE NineKey\n#BPM 140\n#00011:01\n#00025:01\n");
            var pms = ChartImporterRegistry.Default.ImportFile(pmsPath);
            Assert.That(pms.Succeeded, Is.True);
            Assert.That(pms.Map!.Charts[0].KeyCount, Is.EqualTo(9));
            Assert.That(pms.Map.Charts[0].ScratchMask, Is.EqualTo(0UL));
            Assert.That(pms.Map.Charts[0].Notes.Select(n => n.Key), Is.EqualTo(new byte[] { 0, 8 }));
        }

        [Test]
        public void ExternalFolderChartSourceHashMatchesOrtmByteForByteAndIsZeroCopy()
        {
            string externalRoot = Path.Combine(root, "external-songs");
            string osuFolder = Path.Combine(externalRoot, "01-osu-set");
            string bmeFolder = Path.Combine(externalRoot, "02-bme-set");
            Directory.CreateDirectory(osuFolder);
            Directory.CreateDirectory(bmeFolder);

            File.WriteAllText(Path.Combine(osuFolder, "01-4k.osu"), Sample4KOsu);
            File.WriteAllText(Path.Combine(osuFolder, "02-7k.osu"), Sample7KOsuDivergentTiming);
            File.WriteAllText(Path.Combine(osuFolder, "track.ogg"), "raw audio");
            File.WriteAllText(Path.Combine(osuFolder, "cover.jpg"), "raw cover");

            File.WriteAllText(Path.Combine(bmeFolder, "chart.bme"), """
                #TITLE Folder Measure
                #ARTIST Composer C
                #BPM 145
                #WAV01 music.ogg
                #STAGEFILE bg.png
                #00001:01
                #00016:0100
                #00019:0001
                #000D1:0001
                """);
            File.WriteAllText(Path.Combine(bmeFolder, "music.ogg"), "raw bme audio");
            File.WriteAllText(Path.Combine(bmeFolder, "bg.png"), "raw bme bg");

            string fp1 = ExternalFolderChartSource.ComputeFolderFingerprint(osuFolder);
            string fp2 = ExternalFolderChartSource.ComputeFolderFingerprint(osuFolder);
            Assert.That(fp1, Has.Length.EqualTo(64));
            Assert.That(fp1, Is.EqualTo(fp2));

            var source = new ExternalFolderChartSource(externalRoot);
            var scanned = source.ScanSets();
            Assert.That(scanned, Has.Count.EqualTo(2));

            // Verify zero-copy SourceKind=3 properties and chart identity parity with .ortm export.
            var osuSet = scanned.Single(s => s.Meta.SongName == "Pulse Grid");
            Assert.That(osuSet.SourceKind, Is.EqualTo(3));
            Assert.That(osuSet.ArchivePath, Is.Null);
            Assert.That(osuSet.AudioFilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(osuFolder, "track.ogg"))));
            Assert.That(osuSet.BackgroundFilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(osuFolder, "cover.jpg"))));

            string mediaCache = Path.Combine(root, "Cache", "Media");
            RtmParser.ExtractMedia(osuSet, mediaCache);
            RtmParser.ExtractBackgrounds(osuSet, mediaCache);
            Assert.That(Directory.Exists(mediaCache), Is.False, "Read-only external folders must never copy media.");

            string osuOrtmPath = Path.Combine(root, "out", "osu-set.ortm");
            var osuConv = ChartImporterRegistry.Default.ConvertToOrtm(osuFolder, osuOrtmPath);
            Assert.That(osuConv.Succeeded, Is.True);
            var osuRead = OrtmPackage.Read(osuOrtmPath);

            Assert.That(osuSet.Difficulties.Select(d => d.ChartHash).ToArray(),
                Is.EqualTo(osuRead.Map.Charts.Select(c => c.ChartHash).ToArray()));

            var bmeSet = scanned.Single(s => s.Meta.SongName == "Folder Measure");
            string bmeOrtmPath = Path.Combine(root, "out", "bme-set.ortm");
            var bmeConv = ChartImporterRegistry.Default.ConvertToOrtm(bmeFolder, bmeOrtmPath);
            Assert.That(bmeConv.Succeeded, Is.True);
            var bmeRead = OrtmPackage.Read(bmeOrtmPath);
            Assert.That(bmeSet.Difficulties[0].ChartHash, Is.EqualTo(bmeRead.Map.Charts[0].ChartHash));

            // Lazy-load notes on SourceKind=3 via RtmParser.LoadDifficulty.
            var diff4k = osuSet.Difficulties[0];
            Assert.That(diff4k.IsLoaded, Is.False);
            Assert.That(RtmParser.LoadDifficulty(diff4k), Is.True);
            Assert.That(diff4k.IsLoaded, Is.True);
            Assert.That(diff4k.Notes, Has.Count.EqualTo(4));
            Assert.That(diff4k.ScrollVelocities, Has.Count.EqualTo(3));

            // ChartLibrary discovers mounted externalFolders in library.json alongside Beatmaps/.osz.
            string dataRoot = Path.Combine(root, "data-root");
            Directory.CreateDirectory(Path.Combine(dataRoot, "Beatmaps"));
            File.WriteAllText(
                Path.Combine(dataRoot, ChartLibrary.SettingsFileName),
                "{ \"externalFolders\": [ \"" + externalRoot.Replace("\\", "\\\\") + "\" ] }");
            var loadedSets = TestLibraryFolder.Read(dataRoot);
            Assert.That(loadedSets.Any(s => s.Meta.SongName == "Pulse Grid" && s.SourceKind == 3), Is.True);
            Assert.That(loadedSets.Any(s => s.Meta.SongName == "Folder Measure" && s.SourceKind == 3), Is.True);

            // Fingerprint changes deterministically when a file in the folder changes.
            File.AppendAllText(Path.Combine(osuFolder, "track.ogg"), "!");
            string fp3 = ExternalFolderChartSource.ComputeFolderFingerprint(osuFolder);
            Assert.That(fp3, Is.Not.EqualTo(fp1));
        }

        [Test]
        public void OszDropImportConvertsToOrtmAndRejectsTraversalDuplicatesAndOversize()
        {
            string chartsDir = Path.Combine(root, "Beatmaps");
            string skinsDir = Path.Combine(root, "Skins");
            string dropsDir = Path.Combine(root, "Drops");
            Directory.CreateDirectory(dropsDir);

            // Valid .osz dropped onto the window converts to .ortm via OrtmPackage.Write.
            string validOsz = WriteZip(
                Path.Combine(dropsDir, "pulse.osz"),
                ("01-4k.osu", Sample4KOsu),
                ("track.ogg", "dummy audio"),
                ("cover.jpg", "dummy image"));

            var drop = FileDropImport.Import(new[] { validOsz }, chartsDir, skinsDir).Single();
            Assert.That(drop.Kind, Is.EqualTo(DropKind.Chart));
            Assert.That(drop.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(drop.Destination, Does.EndWith(".ortm"));
            Assert.That(File.Exists(drop.Destination!), Is.True);

            var readOrtm = OrtmPackage.Read(drop.Destination!);
            Assert.That(readOrtm.Map.Charts, Has.Count.EqualTo(1));
            Assert.That(readOrtm.Map.Charts[0].KeyCount, Is.EqualTo(4));
            Assert.That(readOrtm.Map.Charts[0].ChartHash,
                Is.EqualTo(ChartImporterRegistry.Default.ImportFile(validOsz).Map!.Charts[0].ChartHash));

            // Path traversal: parent directory segment '..'
            string traversalOsz = WriteZip(
                Path.Combine(dropsDir, "traversal.osz"),
                ("../evil.osu", Sample4KOsu),
                ("track.ogg", "a"));
            var traversalDrop = FileDropImport.Import(new[] { traversalOsz }, chartsDir, skinsDir).Single();
            Assert.That(traversalDrop.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(traversalDrop.Error!.Code, Is.EqualTo("ERR_IMPORT_PATH_TRAVERSAL"));

            // Absolute path inside zip.
            string absOsz = WriteZip(
                Path.Combine(dropsDir, "abs.osz"),
                ("/etc/evil.osu", Sample4KOsu),
                ("track.ogg", "a"));
            var absDrop = FileDropImport.Import(new[] { absOsz }, chartsDir, skinsDir).Single();
            Assert.That(absDrop.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(absDrop.Error!.Code, Is.EqualTo("ERR_IMPORT_PATH_TRAVERSAL"));

            // Backslash path traversal inside zip.
            string backslashOsz = WriteZip(
                Path.Combine(dropsDir, "backslash.osz"),
                ("..\\evil.osu", Sample4KOsu),
                ("track.ogg", "a"));
            var bsResult = ChartImporterRegistry.Default.ImportFile(backslashOsz);
            Assert.That(bsResult.Succeeded, Is.False);
            Assert.That(bsResult.Errors[0].Code, Is.EqualTo("ERR_IMPORT_PATH_TRAVERSAL"));

            // Duplicate zip entries.
            string dupOsz = Path.Combine(dropsDir, "dup.osz");
            using (var zip = ZipFile.Open(dupOsz, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry("chart.osu").Open())) w.Write(Sample4KOsu);
                using (var w = new StreamWriter(zip.CreateEntry("chart.osu").Open())) w.Write(Sample4KOsu);
                using (var w = new StreamWriter(zip.CreateEntry("track.ogg").Open())) w.Write("a");
            }
            var dupDrop = FileDropImport.Import(new[] { dupOsz }, chartsDir, skinsDir).Single();
            Assert.That(dupDrop.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(dupDrop.Error!.Code, Is.EqualTo("ERR_IMPORT_DUPLICATE_ENTRY"));

            // Unpack size limit enforcement (tested via bounded internal limit without writing 2 GiB).
            var mania = new ManiaChartImporter();
            var oversize = mania.ImportOszArchive(validOsz, maxUnpackedBytes: 64);
            Assert.That(oversize.Succeeded, Is.False);
            Assert.That(oversize.Errors[0].Code, Is.EqualTo("ERR_IMPORT_SIZE_EXCEEDED"));
        }

        [Test]
        public void ChartLibraryLoadsOszArchivesAndExternalSscFolderMatchesOrtmHash()
        {
            string dataRoot = Path.Combine(root, "lib-root");
            string beatmapsDir = Path.Combine(dataRoot, "Beatmaps");
            string externalRoot = Path.Combine(root, "ext-step");
            string sscFolder = Path.Combine(externalRoot, "song-a");
            Directory.CreateDirectory(beatmapsDir);
            Directory.CreateDirectory(sscFolder);

            WriteZip(
                Path.Combine(beatmapsDir, "direct.osz"),
                ("diff.osu", Sample4KOsu),
                ("track.ogg", "audio"),
                ("cover.jpg", "cover"));

            File.WriteAllText(Path.Combine(sscFolder, "music.ogg"), "audio");
            File.WriteAllText(Path.Combine(sscFolder, "song.ssc"), """
                #TITLE:All Modes;
                #ARTIST:Author Z;
                #MUSIC:music.ogg;
                #OFFSET:0.000;
                #BPMS:0.000=120.000;
                #NOTEDATA:;
                #STEPSTYPE:dance-threepanel;
                #DIFFICULTY:Easy;
                #METER:3;
                #NOTES:
                101
                ;
                #NOTEDATA:;
                #STEPSTYPE:pump-single;
                #DIFFICULTY:Normal;
                #METER:5;
                #NOTES:
                10001
                ;
                #NOTEDATA:;
                #STEPSTYPE:dance-solo;
                #DIFFICULTY:Hard;
                #METER:6;
                #NOTES:
                100001
                ;
                #NOTEDATA:;
                #STEPSTYPE:dance-double;
                #DIFFICULTY:Challenge;
                #METER:8;
                #NOTES:
                10000001
                ;
                """);

            File.WriteAllText(
                Path.Combine(dataRoot, ChartLibrary.SettingsFileName),
                "{ \"externalFolders\": [ \"" + externalRoot.Replace("\\", "\\\\") + "\" ] }");

            var sets = TestLibraryFolder.Read(dataRoot);
            Assert.That(sets, Has.Count.EqualTo(2));

            var oszSet = sets.Single(s => s.Meta.SongName == "Pulse Grid");
            Assert.That(oszSet.Difficulties, Has.Count.EqualTo(1));
            Assert.That(oszSet.Difficulties[0].IsLoaded, Is.False);
            Assert.That(RtmParser.LoadDifficulty(oszSet.Difficulties[0]), Is.True);
            Assert.That(oszSet.Difficulties[0].Notes, Has.Count.EqualTo(4));

            var sscSet = sets.Single(s => s.Meta.SongName == "All Modes");
            Assert.That(sscSet.SourceKind, Is.EqualTo(3));
            Assert.That(sscSet.Difficulties.Select(d => d.KeyCount), Is.EqualTo(new[] { 3, 5, 6, 8 }));

            string sscOrtm = Path.Combine(root, "out", "all-modes.ortm");
            Assert.That(ChartImporterRegistry.Default.ConvertToOrtm(sscFolder, sscOrtm).Succeeded, Is.True);
            var readSsc = OrtmPackage.Read(sscOrtm);
            Assert.That(sscSet.Difficulties.Select(d => d.ChartHash).ToArray(),
                Is.EqualTo(readSsc.Map.Charts.Select(c => c.ChartHash).ToArray()));
        }

        // The screen words these two by their kind; without it a player reads the reader's own message.
        [Test]
        public void AnOszThatCannotBeReadOrWrittenSaysSo()
        {
            var mania = new ManiaChartImporter();
            var unread = mania.ImportOszArchive(Path.Combine(root, "absent.osz"));
            Assert.That(unread.Errors.Single().Fault?.Kind, Is.EqualTo(ImportFaultKind.Unreadable));

            string osz = Path.Combine(root, "song.osz");
            using (var zip = ZipFile.Open(osz, ZipArchiveMode.Create))
            {
                using (var chart = new StreamWriter(zip.CreateEntry("a.osu").Open()))
                    chart.Write("osu file format v14\n[General]\nAudioFilename: audio.ogg\nMode: 3\n[Difficulty]\nCircleSize:4\n" +
                        "[TimingPoints]\n0,500\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n");
                using var audio = new StreamWriter(zip.CreateEntry("audio.ogg").Open());
                audio.Write("sound");
            }

            // A folder stands where the package should go.
            var unwritten = mania.ConvertOszToOrtm(osz, Directory.CreateDirectory(Path.Combine(root, "taken.ortm")).FullName);
            Assert.That(unwritten.Errors.Single().Fault?.Kind, Is.EqualTo(ImportFaultKind.Unwritable));
        }

        [Test]
        public void ManiaImporterMapsTitleUnicodeAndArtistUnicodeToOriginalAndRomanized()
        {
            string osuPath = Path.Combine(root, "unicode.osu");
            File.WriteAllText(Path.Combine(root, "track.ogg"), "audio");
            File.WriteAllText(osuPath, """
                osu file format v14

                [General]
                AudioFilename: track.ogg
                Mode: 3

                [Metadata]
                Title:Hoshi no Uta
                TitleUnicode:星の歌
                Artist:Aoi Sora
                ArtistUnicode:青い空
                Creator:Mapper U
                Version:4K Normal

                [Difficulty]
                CircleSize:4
                OverallDifficulty:6

                [TimingPoints]
                0,500,4,1,0,100,1,0

                [HitObjects]
                64,192,1000,1,0,0:0:0:0:
                """);

            var result = ChartImporterRegistry.Default.ImportFile(osuPath);
            Assert.That(result.Succeeded, Is.True);
            var map = result.Map!;
            Assert.That(map.Title, Is.EqualTo("星の歌"));
            Assert.That(map.TitleRomanized, Is.EqualTo("Hoshi no Uta"));
            Assert.That(map.Artist, Is.EqualTo("青い空"));
            Assert.That(map.ArtistRomanized, Is.EqualTo("Aoi Sora"));
        }

        [Test]
        public void ExternalFolderScanSurvivesOverLimitChartAndHugeMeasureLength()
        {
            string extRoot = Path.Combine(root, "resilient-ext");
            string badFolder = Path.Combine(extRoot, "01-over-limit-osu");
            string hugeMeasureFolder = Path.Combine(extRoot, "02-huge-measure-bme");
            string goodFolder = Path.Combine(extRoot, "03-valid-osu");
            Directory.CreateDirectory(badFolder);
            Directory.CreateDirectory(hugeMeasureFolder);
            Directory.CreateDirectory(goodFolder);

            // Folder 1: exceeds OrtmPackage.MaxTimingPoints, which triggers InvalidDataException in FinalizeMapIdentities.
            var badSb = new StringBuilder();
            badSb.AppendLine("[General]\nAudioFilename: a.ogg\nMode: 3\n[Metadata]\nTitle:OverLimit\nVersion:4K\n[Difficulty]\nCircleSize:4\n[TimingPoints]");
            for (int i = 0; i <= OrtmPackage.MaxTimingPoints; i++)
                badSb.Append(i * 10).AppendLine(",500,4,1,0,100,1,0");
            badSb.AppendLine("[HitObjects]\n64,192,1000,1,0,0:0:0:0:");
            File.WriteAllText(Path.Combine(badFolder, "bad.osu"), badSb.ToString());

            // Folder 2: unbounded #00002:1e308 measure length is safely ignored without NaN/OverflowException.
            File.WriteAllText(Path.Combine(hugeMeasureFolder, "huge.bme"), """
                #TITLE Huge Measure
                #BPM 120
                #00002:1e308
                #00011:01
                #00111:01
                """);

            // Folder 3: valid sibling folder.
            File.WriteAllText(Path.Combine(goodFolder, "good.osu"), Sample4KOsu);
            File.WriteAllText(Path.Combine(goodFolder, "track.ogg"), "audio");

            var badImport = ChartImporterRegistry.Default.ImportDirectory(badFolder);
            Assert.That(badImport.Succeeded, Is.False);

            var sets = new ExternalFolderChartSource(extRoot).ScanSets();
            Assert.That(sets.Select(s => s.Meta.SongName), Is.EquivalentTo(new[] { "Huge Measure", "Pulse Grid" }));
        }

        [Test]
        public void MeasureImporterEndRandomInsideNestedIfDoesNotCorruptOuterBranch()
        {
            string bmePath = Path.Combine(root, "nested-random.bme");
            File.WriteAllText(bmePath, """
                #TITLE Branch Test
                #BPM 120
                #IF 2
                #RANDOM 2
                #IF 1
                #00011:01
                #ENDIF
                #ENDRANDOM
                #00012:01
                #ENDIF
                #IF 1
                #RANDOM 2
                #IF 2
                #00013:01
                #ENDIF
                #ENDRANDOM
                #00014:01
                #ENDIF
                """);

            var result = ChartImporterRegistry.Default.ImportFile(bmePath);
            Assert.That(result.Succeeded, Is.True);
            var notes = result.Map!.Charts.Single().Notes;
            // Only #00014:01 (lane 4 in 7K+1) is in an active branch; #00012:01 stays suppressed by outer #IF 2.
            Assert.That(notes.Select(n => n.Key), Is.EqualTo(new byte[] { 4 }));
        }
    }
}
