using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// A chart whose notes are read another way than before also keeps them as they were, for the replays recorded on them.
    /// </summary>
    [TestFixture]
    public class ManiaEarlierPlaysTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-mania-earlier-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        // The note's sound takes the volume of the timing line it stands on.
        private static string Chart(int version, string tempoChange = "") =>
            $"osu file format v{version}\n\n[General]\nAudioFilename: virtual\nMode: 3\n\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n"
            + "[TimingPoints]\n0,500,4,1,0,100,1,0\n1000,-100,4,1,0,40,0,0\n" + tempoChange + "\n"
            + "[HitObjects]\n64,192,1000,1,0,0:0:0:0:clap.wav\n";

        private BeatmapDifficulty Listed(int version, string tempoChange = "", bool packed = false)
        {
            string songs = Path.Combine(root, Guid.NewGuid().ToString("N"));
            string folder = Path.Combine(songs, "set");
            Directory.CreateDirectory(folder);
            string text = Chart(version, tempoChange);
            if (!packed)
            {
                File.WriteAllText(Path.Combine(folder, "chart.osu"), text, new UTF8Encoding(false));
                return new ExternalFolderChartSource(songs).ScanSets().Single().Difficulties.Single();
            }

            string archive = Path.Combine(folder, "set.osz");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("chart.osu").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            return RtmParser.ReadArchive(archive)!.Difficulties.Single();
        }

        private static (long Start, float Volume)[] Notes(BeatmapDifficulty difficulty) =>
            difficulty.Notes.Select(note => ((long)note.StartTime.TotalMilliseconds, note.Sound!.Volume)).ToArray();

        [TestCase(false, TestName = "a song folder keeps the notes as they were")]
        [TestCase(true, TestName = "an osz archive keeps the notes as they were")]
        public void MovedNotesAreAlsoKeptAsTheyWere(bool packed)
        {
            var listed = Listed(version: 4, packed: packed);
            var loaded = RtmParser.ReadDetached(listed)!;
            var was = loaded.ReadingOf(listed.EarlierChartHash);

            Assert.That(listed.EarlierChartHash, Is.Not.Empty.And.Not.EqualTo(listed.ChartHash));
            Assert.That(was, Is.Not.SameAs(loaded));
            Assert.That(was.ChartHash, Is.EqualTo(listed.EarlierChartHash));
            Assert.That(loaded.ReadingOf(loaded.ChartHash), Is.SameAs(loaded));
            Assert.That(Notes(loaded), Is.EqualTo(new[] { (1024L, 0.4f) }));
            Assert.That(Notes(was), Is.EqualTo(new[] { (1000L, 0.4f) }), "with its sound, at the volume it had there");
            Assert.That(was.Sounds.Select(sound => sound.Name), Is.EqualTo(new[] { "clap.wav" }));
            Assert.That(was.ParentSet, Is.SameAs(listed.ParentSet));

            Assert.That(RtmParser.LoadDifficulty(listed), Is.True);
            Assert.That(listed.ReadingOf(listed.EarlierChartHash).ChartHash, Is.EqualTo(listed.EarlierChartHash));
        }

        [Test]
        public void AMapThatOnlyScrollsDifferentlyHasOneReading()
        {
            var loaded = RtmParser.ReadDetached(Listed(version: 14, tempoChange: "900,250,4,1,0,40,1,0\n"))!;

            Assert.That(loaded.EarlierChartHash, Is.Not.Empty);
            Assert.That(loaded.ReadingOf(loaded.EarlierChartHash), Is.SameAs(loaded));
        }

        [Test]
        public void AMapThatReadsAsBeforeHasNoEarlierIdentity()
        {
            var loaded = RtmParser.ReadDetached(Listed(version: 14))!;

            Assert.That(loaded.EarlierChartHash, Is.Empty);
            Assert.That(loaded.EarlierReading, Is.Null);
        }
    }
}
