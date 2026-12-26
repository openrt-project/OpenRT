using System;
using System.Collections.Generic;
using System.Globalization;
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

        // A tempo of 500 ms a beat and a slider multiplier of 1.4 run a path at 0.28 px a millisecond, and twice that
        // under the speed change at 3000.
        private const string SliderTiming = "500,500,4,1,0,100,1,0\n3000,-50,4,1,0,100,0,0\n";

        private const string SliderAndSpinnerDifficulty = "HPDrainRate:7.3\nApproachRate:6\n";

        // The ends are those osu!lazer 2026.1204 gives these lines; null stands for a single note.
        [TestCase("64,192,1000,2,0,L|64:332,1,140", 1500.0, TestName = "SliderStraight")]
        [TestCase("192,192,2000,2,0,L|192:332,2,140", 3000.0, TestName = "SliderThereAndBack")]
        [TestCase("320,192,3500,2,0,L|320:332,1,140", 3750.0, TestName = "SliderUnderASpeedChange")]
        [TestCase("100,100,4000,2,0,P|200:200|300:100,1", 4560.8104, TestName = "SliderArcWithoutLength")]
        [TestCase("448,192,6000,2,0,B|400:100|300:300|200:100,1", 6544.8103, TestName = "SliderBezierWithoutLength")]
        [TestCase("64,192,8000,2,0,C|100:100|200:250|300:100,1", 8845.2861, TestName = "SliderCatmullWithoutLength")]
        [TestCase("192,192,10000,2,0,B|250:100|300:200|300:200|400:100|450:250,1", 10647.036, TestName = "SliderOfTwoCurves")]
        [TestCase("320,192,12000,2,0,P|320:192|320:192,1,50", null, TestName = "SliderOfNoLength")]
        [TestCase("448,192,13000,2,0,L|448:300|448:300,1,400", 13192.8571, TestName = "SliderEndingOnADoubledPoint")]
        [TestCase("64,192,14000,2,0,B3|100:100|200:300|300:100|400:300|500:100,1", 14998.0386, TestName = "SliderSpline")]
        [TestCase("100.7,100.9,16000,2,0,P|200.5:200.2|300:100,3,300", 17607.1429, TestName = "SliderArcCutToLength")]
        [TestCase("64,192,19000,2,8,P|74:202|300:100,1", 19584.6501, TestName = "SliderFlatArc")]
        // Nearly straight, where the arc's centre lies far off and its last bit moves the length.
        [TestCase("322,195,13474,2,4,P|-372.870:648.595|-1067.740:1102.190,3", 22362.0336, TestName = "SliderWideArcWithoutLength")]
        public void ASliderIsAHoldAsLongAsItsPathTakes(string line, double? end)
        {
            var chart = Import(Map(SliderTiming, line + "\n", difficulty: SliderAndSpinnerDifficulty)).Map!.Charts.Single();

            var note = chart.Notes.Single();
            Assert.That(note.Kind, Is.EqualTo(end == null ? OrtmNoteKind.Tap : OrtmNoteKind.Hold));
            Assert.That(Ms(note.EndTicks), Is.EqualTo(end ?? Ms(note.StartTicks)).Within(0.001));
        }

        [Test]
        public void ANaNGreenLineEndsASliderSpeedWrittenBeforeItInALaterTime()
        {
            // The line at 1000 stands after the NaN line in the file, so that only the NaN line holds from 2000 on.
            var chart = Import(Map(
                "0,500,4,1,0,100,1,0\n2000,NaN,4,1,0,100,0,0\n1000,-200,4,1,0,100,0,0\n",
                "64,192,2500,2,0,L|64:332,1,140\n")).Map!.Charts.Single();

            Assert.That(Ms(chart.Notes.Single().EndTicks), Is.EqualTo(3000).Within(0.001));
        }

        [Test]
        public void ALineOsuCannotReadAddsNoNote()
        {
            var chart = Import(Map(OneTempo, "64,192,1000,2,0,L|64:332\n192,192,2000,8,0,late\n" + TapAndHold)).Map!.Charts.Single();

            Assert.That(chart.Notes, Has.Count.EqualTo(2));
        }

        private static string Spinner(int startMs, int lengthMs, bool finish) => string.Create(
            CultureInfo.InvariantCulture, $"256,192,{startMs},12,{(finish ? 4 : 0)},{startMs + lengthMs},0:0:0:0:\n");

        // The columns are those osu!lazer 2026.1204 draws for these spinners and difficulty values. A spinner with a finish
        // sound that lasts under a second takes the first of 8 columns without drawing one.
        [TestCase(7, new[] { 0, 1, 3, 6, 2, 3, 5, 1, 2 })]
        [TestCase(8, new[] { 1, 2, 4, 7, 3, 4, 7, 2, 0 })]
        public void ASpinnerIsAHoldFrom100MsInTheColumnOsuDraws(int keys, int[] columns)
        {
            int[] lengths = { 1500, 400, 50, 1500, 99, 100, 1500, 400, 400 };
            string lines = string.Concat(lengths.Select((length, i) => Spinner(1000 + i * 700, length, finish: i % 5 == 3)));

            var chart = Import(Map(OneTempo, lines, keys: keys, difficulty: SliderAndSpinnerDifficulty)).Map!.Charts.Single();

            Assert.That(chart.Notes.Select(n => (int)n.Key), Is.EqualTo(columns));
            Assert.That(chart.Notes.Select(n => Ms(n.EndTicks - n.StartTicks)),
                Is.EqualTo(lengths.Select(length => length >= 100 ? (double)length : 0.0)));
        }

        // Every build before read a slider or spinner as a single note at the place the line writes, as this map has it.
        private const string AsCircles = "64,192,1000,1,0,0:0:0:0:\n256,192,3000,1,0,0:0:0:0:\n";

        private const string AsSliderAndSpinner = "64,192,1000,2,0,L|64:332,1,140\n256,192,3000,12,0,4000,0:0:0:0:\n";

        [TestCase(14)]
        [TestCase(4)]
        public void PlaysOfAMapWithSlidersAndSpinnersStayWithIt(int version)
        {
            var before = Import(Map(OneTempo, AsCircles));
            var imported = Import(Map(OneTempo, AsSliderAndSpinner, version));

            Assert.That(imported.Map!.Charts.Single().Notes.Count(n => n.Kind == OrtmNoteKind.Hold), Is.EqualTo(2));
            Assert.That(imported.EarlierChartHashes, Is.EqualTo(new[] { before.Map!.Charts.Single().ChartHash }));
        }

        // Sliders, one a second, whose paths all have the same points.
        private static string Sliders(int count, string path) => string.Concat(Enumerable.Range(1, count)
            .Select(i => $"64,192,{(i * 1000).ToString(CultureInfo.InvariantCulture)},2,0,{path},1\n"));

        private static string Curve(string curve, string points, int times) =>
            curve + string.Concat(Enumerable.Repeat(points, times));

        private static IEnumerable<TestCaseData> CostlyPaths()
        {
            yield return new TestCaseData(Sliders(1, Curve("C", "|1:1", 1_000_000)))
                .SetName("a chart with a Catmull curve of a million points is left out");
            yield return new TestCaseData(Sliders(1, Curve("B", "|100:100|400:300", 500_000)))
                .SetName("a chart with a Bezier curve of a million points is left out");
            yield return new TestCaseData(Sliders(1, Curve("B50000", "|100:100|400:300", 50_000)))
                .SetName("a chart with a spline of a very high degree is left out");
            yield return new TestCaseData(Sliders(1, Curve("B600", "|100:100|400:300", 499)))
                .SetName("a chart with a spline too costly to take apart is left out");
            // 101 points of a Catmull curve, the start among them, take 10,100 steps.
            yield return new TestCaseData(Sliders((int)(ManiaSliderPath.MaxSteps / 10_100) + 1, Curve("C", "|100:100|400:300", 50)))
                .SetName("a chart whose many sliders take too long together is left out");
        }

        [TestCaseSource(nameof(CostlyPaths))]
        public void AChartTooCostlyToMeasureIsLeftOutAndTheSongKeepsTheRest(string objects)
        {
            string costly = Map(SliderTiming, objects);
            string other = Map(OneTempo, TapAndHold);
            string folder = Path.Combine(root, "song");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "a-costly.osu"), costly);
            File.WriteAllText(Path.Combine(folder, "b-other.osu"), other);
            string archive = Path.Combine(root, "song.osz");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                foreach (var (name, text) in new[] { ("a-costly.osu", costly), ("b-other.osu", other) })
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                }
            }

            var importer = new ManiaChartImporter();
            foreach (var imported in new[] { importer.ImportDirectory(folder), importer.ImportOszArchive(archive) })
            {
                Assert.That(imported.Succeeded, Is.True, string.Join("; ", imported.Errors.Select(e => e.Message)));
                Assert.That(imported.Map!.Charts.Single().Notes, Has.Count.EqualTo(2), "the other chart");
                Assert.That(imported.Warnings.Select(w => w.Code), Is.EqualTo(new[] { "ERR_IMPORT_CHART_TOO_LARGE" }));
            }
        }

        [Test]
        public void AsManySlidersAsTheStepsAllowArePlayed()
        {
            int count = (int)(ManiaSliderPath.MaxSteps / 10_100);
            var imported = Import(Map(SliderTiming, Sliders(count, Curve("C", "|100:100|400:300", 50))));

            Assert.That(imported.Map!.Charts.Single().Notes.Count(n => n.EndTicks > n.StartTicks), Is.EqualTo(count));
        }

        [Test]
        public void APathOfAsManyPointsAsAreAllowedIsPlayed()
        {
            // The curve letter and the points make up the parts of the path.
            var imported = Import(Map(SliderTiming, Sliders(1, Curve("L", "|100:100", ManiaSliderPath.MaxPathParts - 1))));

            Assert.That(imported.Map!.Charts.Single().Notes.Single().EndTicks,
                Is.GreaterThan(imported.Map.Charts.Single().Notes.Single().StartTicks));
        }
    }
}
