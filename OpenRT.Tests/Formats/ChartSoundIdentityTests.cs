using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// The identities of made-up charts of every format that is imported, as fixed values. Saved plays and replays are
    /// filed under them, so reading more of a chart, such as its sounds, must not move one.
    /// </summary>
    [TestFixture]
    public class ChartSoundIdentityTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-chart-identity-" + Guid.NewGuid().ToString("N"));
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
                File.WriteAllText(Path.Combine(folder, file), text, new UTF8Encoding(false));
            return folder;
        }

        private const string Keys =
            "#PLAYER 1\n#TITLE Made Up\n#BPM 150\n#BPM01 180.5\n#STOP01 48\n#LNOBJ ZZ\n#VOLWAV 80\n"
            + "#WAV01 kick.wav\n#WAV02 snare.wav\n#WAV03 ride.wav\n#WAV0A bass.wav\n#WAVZZ end.wav\n"
            + "#00001:01\n#00001:0203\n#00002:0.75\n#00011:01020000\n#00013:0100ZZ00\n#00016:03\n"
            + "#00108:01\n#00109:00010000\n#00151:0100000A\n#00152:02000002\n#00117:01\n#001D4:05000000\n#00131:0A\n"
            + "#00257:010A\n#00353:01\n#00353:02\n";

        private const string KeysAtAnotherTempo =
            "#BPM 90\n#WAV01 kick.wav\n#00001:0101\n#00011:0101\n#00014:01\n#00018:01\n#00019:01\n";

        private const string Buttons =
            "#BPM 200\n#STOP01 96\n#WAV01 a.wav\n#WAV02 b.wav\n#WAV03 c.wav\n#00001:0102\n#00009:00010000\n"
            + "#00011:01\n#00012:02\n#00015:03\n#00022:01\n#00025:0203\n#00016:01\n#00153:0101\n#001D2:01\n";

        private const string Mania =
            "osu file format v14\n\n[General]\nAudioFilename: virtual\nMode: 3\nSampleVolume: 40\n\n"
            + "[Metadata]\nTitle:Made Up\nArtist:Made Up\nCreator:Made Up\nVersion:4K\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:8\n\n[Events]\nSample,500,0,\"ride.wav\",60\n\n"
            + "[TimingPoints]\n0,500,4,1,0,100,1,0\n2000,-50,4,1,0,30,0,0\n4000,333.33,4,1,0,70,1,0\n\n[HitObjects]\n"
            + "64,192,1000,1,0,0:0:0:70:kick.wav\n"
            + "192,192,1500,128,0,2250:1:2:0:0:snare.wav\n"
            + "320,192,1500,1,8,0:0:0:0:\n"
            + "448,192,3000,1,0,0:0:0:40:\n"
            // A hold that ends where it starts and one without extras are taps, and a slider is a hold.
            + "64,192,4000,128,0,4000:0:0:0:0:kick.wav\n"
            + "192,192,4100,128,0\n"
            + "320,192,4200,2,0,L|1:1,1,10\n";

        private const string Steps =
            "#TITLE:Made Up;\n#ARTIST:Made Up;\n#MUSIC:song.ogg;\n#OFFSET:-0.250;\n"
            + "#BPMS:0.000=120.000,6.000=175.000;\n#STOPS:2.000=0.500;\n"
            + "#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n"
            + "1000\n0200\n00M0\n0301\n,\n4000\n0000\n3000\n0011\n;\n";

        [Test]
        public void MeasureChartsKeepTheirIdentities()
        {
            var keys = new MeasureChartImporter().ImportDirectory(Folder("keys",
                ("a.bme", Keys), ("b.bme", KeysAtAnotherTempo)));
            var buttons = new MeasureChartImporter().ImportDirectory(Folder("buttons", ("chart.pms", Buttons)));

            AssertIdentities(
                keys.Map!.Charts.Concat(buttons.Map!.Charts).Select(c => c.ChartHash),
                "BMS",
                "BMS at another tempo",
                "PMS");
        }

        [Test]
        public void ManiaAndStepChartsKeepTheirIdentities()
        {
            var mania = new ManiaChartImporter().ImportDirectory(Folder("mania", ("chart.osu", Mania)));
            var steps = new StepChartImporter().ImportDirectory(Folder("steps", ("chart.sm", Steps)));

            AssertIdentities(
                mania.Map!.Charts.Concat(steps.Map!.Charts).Select(c => c.ChartHash),
                "osu!mania",
                "StepMania");
        }

        [Test]
        public void ARhythmTyperChartKeepsItsIdentity()
        {
            string archive = Path.Combine(root, "typing.rtm");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                foreach (var (name, text) in new[]
                {
                    ("meta.json",
                        "{\"mapsetId\":\"ms-1\",\"songName\":\"Made Up\",\"artistName\":\"Made Up\",\"mapper\":\"Made Up\","
                        + "\"audioFile\":\"audio.ogg\","
                        + "\"timingPoints\":[{\"offset\":200,\"time\":0.2,\"bpm\":120,\"timeSignature\":[4,4]}],"
                        + "\"difficulties\":[{\"diffId\":\"d-1\",\"name\":\"Normal\",\"filename\":\"normal.rtm.json\"}]}"),
                    ("normal.rtm.json",
                        "{\"name\":\"Normal\",\"overallDifficulty\":6.5,\"notes\":["
                        + "{\"key\":\"a\",\"time\":1000,\"type\":\"tap\"},"
                        + "{\"key\":\"j\",\"startTime\":1500,\"endTime\":2000,\"type\":\"hold\"},"
                        + "{\"key\":\"f\",\"time\":2500,\"type\":\"catch\"}],"
                        + "\"typingSections\":[{\"text\":\"made up\",\"startTime\":3000,\"endTime\":5000}]}"),
                    ("audio.ogg", "stand-in audio")
                })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                }
            }
            string package = Path.Combine(root, "typing.ortm");
            var set = RtmParser.ReadArchive(archive)!;
            var difficulty = set.Difficulties.Single();
            Assert.That(RtmParser.LoadDifficulty(difficulty), Is.True);
            Assert.That(OrtmConverter.ConvertRtmToOrtm(archive, package).Succeeded, Is.True);

            AssertIdentities(
                new[] { NotesIdentity.Resolve(difficulty), OrtmPackage.Read(package).Map.Charts.Single().ChartHash },
                "read from the .rtm",
                "read from the .ortm");
        }

        private static void AssertIdentities(IEnumerable<string?> actual, params string[] charts)
        {
            var pinned = new Dictionary<string, string>
            {
                ["BMS"] = "beae4c2ed863807f19f94bccda25c2be0a11c223c93d92f330e4c5bf7ace60da",
                ["BMS at another tempo"] = "0b038414e73549d21ea35972171c71d82381370e1e14dcaebb80682e134459f3",
                ["PMS"] = "9a8ce353fc82d0cd63d3605e7ac083d1ca253b8f6b28a5887be74b1b70c1dd91",
                ["osu!mania"] = "1212e3e994d403ac95da34a8b8c7fd0afca270f13f644911e9904d9ff1c47152",
                ["StepMania"] = "a4d07068498428c4cd0d6dfb8a08cf59c0bdb2fd97c5019fba8f20b0b6ac79f7",
                ["read from the .rtm"] = "dc3901f7fa1fee07298986637abd9b6ab117426ed4fe7080d42db4810ff6a258",
                ["read from the .ortm"] = "dc3901f7fa1fee07298986637abd9b6ab117426ed4fe7080d42db4810ff6a258"
            };
            var found = actual.ToArray();

            Assert.That(found, Is.EqualTo(charts.Select(chart => pinned[chart])),
                () => "found " + string.Join(" ", found.Select(hash => hash ?? "none")));
        }
    }
}
