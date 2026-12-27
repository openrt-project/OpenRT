using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Library;
using OpenRT.Tests.Library;

namespace OpenRT.Tests.Formats
{
    /// <summary>The readers of chart folders and <c>.osz</c> archives, which take a song's files and no paths.</summary>
    [TestFixture]
    public class ChartReaderTests
    {
        private const string Mania =
            "osu file format v14\n\n[General]\nAudioFilename: song.ogg\nMode: 3\n\n[Metadata]\nTitle:Readers\nVersion:4K\n\n" +
            "[Difficulty]\nCircleSize:4\n\n[Events]\n0,0,\"art/bg.png\",0,0\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n" +
            "[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n";

        private const string Steps =
            "#TITLE:Readers;\n#MUSIC:song.ogg;\n#BACKGROUND:art/bg.png;\n#BPMS:0=120;\n" +
            "#NOTES:\n     dance-single:\n     :\n     Easy:\n     1:\n     0,0,0,0,0:\n1000\n0100\n0010\n0001\n;\n";

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-readers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private string Folder(string name, params (string Name, string Text)[] files)
        {
            string folder = Path.Combine(root, name);
            Directory.CreateDirectory(folder);
            foreach (var (file, text) in files)
            {
                string path = Path.Combine(folder, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            return folder;
        }

        private string Archive(string name, params (string Name, string Text)[] entries)
        {
            string path = Path.Combine(root, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return path;
        }

        [Test]
        public void ImportingAnArchiveUnpacksOnlyItsCharts()
        {
            string archive = Archive("set.osz", ("a.osu", Mania), ("song.ogg", new string('s', 500)), ("art/bg.png", new string('p', 500)));
            ZipDamage.BreakData(archive, "song.ogg");
            ZipDamage.BreakData(archive, "art/bg.png");

            var result = new ManiaChartImporter().ImportFile(archive);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Map!.Charts, Has.Count.EqualTo(1));
            Assert.That(result.AssetPaths, Is.EquivalentTo(new[]
            {
                new System.Collections.Generic.KeyValuePair<string, string>("song.ogg", "song.ogg"),
                new System.Collections.Generic.KeyValuePair<string, string>("art/bg.png", "art/bg.png")
            }));

            // Converting needs the song, so there the damage is met and refused.
            var converted = new ManiaChartImporter().ConvertToOrtm(archive, Path.Combine(root, "set.ortm"));
            Assert.That(converted.Succeeded, Is.False);
            Assert.That(converted.Errors.Single().Code, Is.EqualTo("ERR_IMPORT_ARCHIVE_INVALID"));
        }

        [Test]
        public void AChartFileOverTheLimitIsLeftOutAndTheSongKeepsTheRest()
        {
            string huge = Mania + new string('\n', 64 * 1024 * 1024);
            var packed = new ManiaChartImporter().ImportFile(Archive("huge.osz", ("a.osu", huge), ("b.osu", Mania)));
            var folder = new ManiaChartImporter().ImportDirectory(Folder("huge", ("a.osu", huge), ("b.osu", Mania)));

            foreach (var imported in new[] { packed, folder })
            {
                Assert.That(imported.Errors, Is.Empty);
                Assert.That(imported.Map!.Charts, Has.Count.EqualTo(1));
                Assert.That(imported.Warnings.Select(w => w.Code), Is.EqualTo(new[] { "ERR_IMPORT_CHART_TOO_LARGE" }));
            }
        }

        [TestCase("chart.osu", Mania)]
        [TestCase("chart.sm", Steps)]
        public void APictureInAFolderIsFoundWhateverTheCaseOfItsFolder(string chart, string text)
        {
            IChartImporter importer = chart.EndsWith(".osu", StringComparison.Ordinal) ? new ManiaChartImporter() : new StepChartImporter();
            string folder = Folder("cases", (chart, text), ("Art/BG.png", "picture"), ("other.png", "not it"), ("song.ogg", "song"));

            var result = importer.ImportDirectory(folder);

            Assert.That(result.AssetPaths["art/bg.png"], Is.EqualTo(Path.Combine(folder, "Art", "BG.png")));
        }

        [Test]
        public void ASongInAFolderOfAnArchiveIsReadFromThatFolderAlone()
        {
            string pack = Archive("pack.rtm",
                ("One/a.sm", Steps), ("One/song.ogg", "one"), ("One/art/bg.png", "one"),
                ("Two/a.sm", "#TITLE:Other;"), ("Two/song.ogg", "two"));
            using var files = SongFiles.OpenArchive(pack, "One");

            var result = new StepChartImporter().ReadSong(files);

            Assert.That(result.Errors, Is.Empty);
            Assert.That(result.Map!.Title, Is.EqualTo("Readers"));
            Assert.That(result.AssetPaths.Values, Is.EquivalentTo(new[] { "song.ogg", "art/bg.png" }));
        }

        [TestCase("a.osu", Mania)]
        [TestCase("a.sm", Steps)]
        [TestCase("a.bms", "#TITLE Stop\n#00011:01\n")]
        public void ReadingASongStopsWhenAskedTo(string chart, string text)
        {
            IChartReader reader = ChartImporterRegistry.Default.Importers.Single(i => i.Reads(chart));
            using var files = SongFiles.OpenFolder(Folder("stop", (chart, text)));

            Assert.That(() => reader.ReadSong(files, new CancellationToken(canceled: true)),
                Throws.InstanceOf<OperationCanceledException>());
        }
    }
}
