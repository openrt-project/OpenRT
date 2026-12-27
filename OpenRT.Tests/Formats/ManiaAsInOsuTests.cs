using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Formats;
using OpenRT.Formats.Importers;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// What the importer makes of made-up osu!mania maps where osu! does more than read the numbers as written, and the
    /// identities the maps had before, under which their plays are kept.
    /// </summary>
    [TestFixture]
    public class ManiaAsInOsuTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-mania-as-osu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private ChartImportResult Import(string text, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
        {
            string folder = Path.Combine(root, name + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "chart.osu"), text, new UTF8Encoding(false));
            var imported = new ManiaChartImporter().ImportDirectory(folder);
            Assert.That(imported.Succeeded, Is.True, string.Join("; ", imported.Errors.Select(e => e.Message)));
            return imported;
        }

        private static string Map(string timing, string objects, int version = 14, int keys = 4, string difficulty = "") =>
            $"osu file format v{version.ToString(CultureInfo.InvariantCulture)}\n\n[General]\nAudioFilename: virtual\nMode: 3\nPreviewTime: 600\n\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:Made Up\n\n"
            + $"[Difficulty]\nCircleSize:{keys.ToString(CultureInfo.InvariantCulture)}\nOverallDifficulty:8\n{difficulty}\n"
            + $"[TimingPoints]\n{timing}\n[HitObjects]\n{objects}";

        private static double Ms(long ticks) => ticks / (double)TimeSpan.TicksPerMillisecond;

        private const string OneTempo = "500,500,4,1,0,100,1,0\n";

        private const string TapAndHold = "64,192,1000,1,0,0:0:0:0:\n192,192,1500,128,0,2250:0:0:0:0:\n";

        [TestCase(3, 24)]
        [TestCase(4, 24)]
        [TestCase(5, 0)]
        [TestCase(14, 0)]
        public void TimesOfAFileOfVersion4OrLowerAreMoved(int version, int moved)
        {
            var imported = Import(Map(OneTempo, TapAndHold, version));
            var chart = imported.Map!.Charts.Single();

            Assert.That(chart.Notes.Select(n => (Ms(n.StartTicks), Ms(n.EndTicks))),
                Is.EqualTo(new[] { (1000.0 + moved, 1000.0 + moved), (1500.0 + moved, 2250.0 + moved) }));
            Assert.That(Ms(imported.Map.TimingPoints.Single().TimeTicks), Is.EqualTo(500.0 + moved));
            Assert.That(Ms(imported.Map.PreviewTimeTicks!.Value), Is.EqualTo(600.0 + moved));
        }

        [Test]
        public void PlaysOfAnOldFileStayWithTheChart()
        {
            // The same file as a later version reads as every build before read the old one.
            var later = Import(Map(OneTempo, TapAndHold, version: 14));
            var old = Import(Map(OneTempo, TapAndHold, version: 4));

            Assert.That(later.EarlierChartHashes.Where(hash => hash != null), Is.Empty);
            Assert.That(old.EarlierChartHashes, Is.EqualTo(new[] { later.Map!.Charts.Single().ChartHash }));
            Assert.That(old.Map!.Charts.Single().ChartHash, Is.Not.EqualTo(later.Map.Charts.Single().ChartHash));
        }
    }
}
