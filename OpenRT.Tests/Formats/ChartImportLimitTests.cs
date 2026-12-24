using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Formats.Importers;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// What a chart may make the readers hold: a few bytes of a chart file stand for one object, and an archive packs
    /// millions of them into very little.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // The reason a chart is refused is read from the console.
    public class ChartImportLimitTests
    {
        private const int MostBackgroundSounds = 1_000_000;
        private const int MostNotes = 1_000_000;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-limits-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static (ChartImportResult Result, string Log) Logged(Func<ChartImportResult> import)
        {
            TextWriter console = Console.Out;
            var log = new StringWriter();
            Console.SetOut(TextWriter.Synchronized(log));
            try
            {
                return (import(), log.ToString());
            }
            finally
            {
                Console.SetOut(console);
            }
        }

        private (ChartImportResult Result, string Log) Measure(string text)
        {
            string path = Path.Combine(root, "chart.bme");
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return Logged(() => new MeasureChartImporter().ImportFile(path));
        }

        private static string Objects(string channel, int count) =>
            $"#000{channel}:" + new StringBuilder(count * 2).Insert(0, "01", count) + "\n";

        private ChartImportResult Archive(int samples)
        {
            string path = Path.Combine(root, "samples.osz");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("chart.osu").Open(), new UTF8Encoding(false)))
            {
                writer.Write("osu file format v14\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n[Difficulty]\nCircleSize:4\n\n[Events]\n");
                for (int i = 0; i < samples; i++) writer.Write("5,0,0,a\n");
                writer.Write("\n[TimingPoints]\n0,500\n\n[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n");
            }
            return new ManiaChartImporter().ImportFile(path);
        }

        [Test]
        public void ManiaSamplesAreKeptUpToTheLimit()
        {
            var result = Archive(MostBackgroundSounds);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Map!.Charts[0].BackgroundSounds, Has.Count.EqualTo(MostBackgroundSounds));
        }

        [Test]
        public void AManiaChartWithMoreSamplesThanTheLimitIsRefused()
        {
            var result = Archive(MostBackgroundSounds + 1);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Errors.Single().Code, Is.EqualTo("ERR_IMPORT_CHART_TOO_LARGE"));
        }

        [Test]
        public void MeasureBackgroundSoundsAreKeptUpToTheLimit()
        {
            var (result, _) = Measure("#WAV01 a.wav\n#00011:01\n" + Objects("01", MostBackgroundSounds));

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Map!.Charts[0].BackgroundSounds, Has.Count.EqualTo(MostBackgroundSounds));
        }

        [Test]
        public void AMeasureChartWithMoreBackgroundSoundsThanTheLimitIsRefused()
        {
            var (result, log) = Measure("#WAV01 a.wav\n#00011:01\n" + Objects("01", MostBackgroundSounds + 1));

            Assert.That(result.Succeeded, Is.False);
            Assert.That(log, Does.Contain($"more than {MostBackgroundSounds} background sounds"));
        }

        // Channel 57 has no lane, and with no #WAV line none of these would ever reach the background.
        [Test]
        public void LongNoteEndsOfAChannelWithoutALaneAreNotCollectedWithoutEnd()
        {
            var (result, log) = Measure("#00011:01\n" + Objects("57", MostBackgroundSounds + 1));

            Assert.That(result.Succeeded, Is.False);
            Assert.That(log, Does.Contain($"more than {MostBackgroundSounds} background sounds"));
        }

        // A note is made of two objects at most: the two ends of a long note, or a note and its #LNOBJ marker.
        [Test]
        public void AChartOfTheMostNotesThereCanBeStillLoadsWithTwoObjectsForEach()
        {
            var (result, _) = Measure(Objects("51", 2 * MostNotes));

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Map!.Charts[0].Notes, Has.Count.EqualTo(MostNotes));
        }

        [Test]
        public void MoreObjectsInLanesThanAnyChartCanUseAreNotCollected()
        {
            var (result, log) = Measure(Objects("51", 2 * MostNotes) + "#00011:01\n");

            Assert.That(result.Succeeded, Is.False);
            Assert.That(log, Does.Contain($"more than {2 * MostNotes} objects in lanes"));
        }

        [Test]
        public void ASoundFileOverTheLimitIsNotRead()
        {
            string path = Path.Combine(root, "huge.wav");
            using (var stream = File.Create(path))
                stream.SetLength(ChartSoundFiles.MaxSoundFileBytes + 1);
            using var files = new ChartSoundFiles(new OpenRT.Beatmaps.BeatmapSet { FolderPath = root });

            var thrown = Assert.Throws<InvalidDataException>(() => ChartSoundImportTests.Read(files, "huge.wav"));
            Assert.That(thrown!.Message, Does.StartWith("ERR_CHART_SOUND_TOO_LARGE"));
        }
    }
}
