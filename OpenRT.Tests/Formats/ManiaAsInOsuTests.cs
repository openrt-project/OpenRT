using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Formats.Importers;
using OpenRT.Gameplay;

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

        // The scroll speed the playfield has at each time.
        private static double[] SpeedsAt(ChartImportResult imported, params double[] times)
        {
            var curve = new VsrgScrollCurve(imported.Map!.Charts.Single().ScrollVelocities
                .Select(point => new ScrollVelocityPoint(point.TimeTicks, point.Multiplier)).ToList());
            return times.Select(ms => Math.Round(curve.GetMultiplierAt((long)(ms * TimeSpan.TicksPerMillisecond)), 4)).ToArray();
        }

        // Single notes at these times, the last of which ends what the common tempo is measured over.
        private static string Taps(params int[] times) => string.Concat(times.Select(
            ms => $"64,192,{ms.ToString(CultureInfo.InvariantCulture)},1,0,0:0:0:0:\n"));

        [Test]
        public void ATempoChangeChangesTheScrollSpeedAgainstTheTempoThatLastsLongest()
        {
            // 250 ms a beat for 2 s, then 500 ms a beat for 8 s, which is the common one, then 1000 ms a beat.
            var imported = Import(Map(
                "0,250,4,1,0,100,1,0\n2000,500,4,1,0,100,1,0\n10000,1000,4,1,0,100,1,0\n", Taps(1000, 12000)));

            Assert.That(SpeedsAt(imported, -3000, 1000, 5000, 11000), Is.EqualTo(new[] { 2.0, 2.0, 1.0, 0.5 }),
                "the first speed also holds before the first line");
        }

        [Test]
        public void ATempoLineOrAGreenLineWithoutASpeedEndsASpeedChange()
        {
            var imported = Import(Map(
                "0,500,4,1,0,100,1,0\n1000,-50,4,1,0,100,0,0\n2000,500,4,1,0,100,1,0\n"
                + "3000,-25,4,1,0,100,0,0\n4000,50,4,1,0,100,0,0\n5000,-200,4,1,0,100,0,0\n6000,NaN,4,1,0,100,0,0\n",
                Taps(7000)));

            Assert.That(SpeedsAt(imported, 500, 1500, 2500, 3500, 4500, 5500, 6500),
                Is.EqualTo(new[] { 1.0, 2.0, 1.0, 4.0, 1.0, 0.5, 1.0 }));
        }

        [Test]
        public void SpeedChangesAndBeatLengthsAreHeldWithinOsusLimits()
        {
            // Beat lengths count as 6 to 60000 ms and speed changes as 0.01 to 10.
            var imported = Import(Map(
                "0,500,4,1,0,100,1,0\n1000,-1,4,1,0,100,0,0\n2000,-100000,4,1,0,100,0,0\n"
                + "3000,100000,4,1,0,100,1,0\n4000,1,4,1,0,100,1,0\n4100,500,4,1,0,100,1,0\n",
                Taps(200000)));

            Assert.That(SpeedsAt(imported, 500, 1500, 2500, 3500, 4050, 5000),
                Is.EqualTo(new[] { 1.0, 10.0, 0.01, Math.Round(500.0 / 60000, 4), Math.Round(500.0 / 6, 4), 1.0 }));
        }

        [Test]
        public void OfSeveralLinesOfOneTimeTheGreenOneGivesTheSpeed()
        {
            var imported = Import(Map(
                "0,500,4,1,0,100,1,0\n"
                // A green line before and after its tempo line alike.
                + "1000,-50,4,1,0,100,0,0\n1000,500,4,1,0,100,1,0\n"
                + "2000,500,4,1,0,100,1,0\n2000,-25,4,1,0,100,0,0\n"
                // The last of two green lines, and the first of two tempo lines.
                + "3000,-50,4,1,0,100,0,0\n3000,-200,4,1,0,100,0,0\n"
                + "4000,250,4,1,0,100,1,0\n4000,1000,4,1,0,100,1,0\n",
                Taps(5000)));

            Assert.That(SpeedsAt(imported, 1500, 2500, 3500, 4500), Is.EqualTo(new[] { 2.0, 4.0, 0.5, 2.0 }));
        }

        [Test]
        public void SpeedChangesAfterTheLastNoteAreNotShown()
        {
            var imported = Import(Map("0,500,4,1,0,100,1,0\n2000,100,4,1,0,100,1,0\n", Taps(1000)));

            Assert.That(imported.Map!.Charts.Single().ScrollVelocities, Is.Empty);
        }

        // Maps that scrolled right keep what was stored of them, and so their identity.
        [TestCase("500,500,4,1,0,100,1,0\n", TestName = "OneTempo")]
        [TestCase("500,500,4,1,0,100,1,0\n2500,500,4,1,0,100,1,0\n", TestName = "OneTempoWrittenTwice")]
        [TestCase("500,500,4,1,0,100,1,0\n1000,-50,4,1,0,100,0,0\n3000,-100,4,1,0,100,0,0\n", TestName = "OneTempoWithGreenLines")]
        public void AMapOfOneTempoScrollsAsBefore(string timing)
        {
            var imported = Import(Map(timing, TapAndHold));

            Assert.That(imported.EarlierChartHashes.Where(hash => hash != null), Is.Empty);
            Assert.That(imported.Map!.Charts.Single().ScrollVelocities.Count,
                Is.EqualTo(timing.Split('\n').Count(line => line.Contains(",-", StringComparison.Ordinal))));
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
            yield return new TestCaseData(Sliders(1, Curve("L", "|100:100", ManiaSliderPath.MaxPathParts)))
                .SetName("a chart with a path of one point too many is left out");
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

        // Imports the charts as a song folder and as an .osz.
        private IEnumerable<ChartImportResult> Both(ManiaChartImporter importer, params string[] charts)
        {
            string folder = Path.Combine(root, "song" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string archive = folder + ".osz";
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                for (int i = 0; i < charts.Length; i++)
                {
                    string name = i.ToString(CultureInfo.InvariantCulture) + ".osu";
                    File.WriteAllText(Path.Combine(folder, name), charts[i]);
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(charts[i]);
                }
            }
            return new[] { importer.ImportDirectory(folder), importer.ImportOszArchive(archive) };
        }

        private static void AssertTooLargeForASong(IEnumerable<ChartImportResult> results)
        {
            foreach (var imported in results)
            {
                Assert.That(imported.Succeeded, Is.False);
                Assert.That(imported.Errors.Select(e => e.Code), Is.EqualTo(new[] { "ERR_IMPORT_SONG_TOO_LARGE" }));
            }
        }

        [Test]
        public void ASongMayHoldOnlySoMuchInAllItsCharts()
        {
            // Two notes and one timing point in each chart.
            string chart = Map(OneTempo, TapAndHold);

            AssertTooLargeForASong(Both(new ManiaChartImporter { MaxSongParts = 5 }, chart, chart));
            Assert.That(Both(new ManiaChartImporter { MaxSongParts = 6 }, chart, chart).Select(r => r.Succeeded), Is.All.True);
        }

        [Test]
        public void NotesOnlyTheEarlierReadingHasCountAgainstTheSong()
        {
            // Three sliders osu! cannot read beside two notes and one timing point.
            string chart = Map(OneTempo, TapAndHold + "0,0,0,2\n0,0,0,2\n0,0,0,2\n");

            AssertTooLargeForASong(Both(new ManiaChartImporter { MaxSongParts = 5 }, chart));
            Assert.That(Both(new ManiaChartImporter { MaxSongParts = 6 }, chart).Select(r => r.Succeeded), Is.All.True);
        }

        [Test]
        public void SpeedsOnlyTheEarlierReadingHasCountAgainstTheSong()
        {
            // Beside two notes and two tempos, three speeds after the last note, for which one of the tempo stands now.
            string chart = Map(OneTempo + "1200,300,4,1,0,100,1,0\n" + Lines(3, i => $"{9000 + i},{-50 + i},4,1,0,100,0,0"), TapAndHold);
            Assert.That(Import(chart).Map!.Charts.Single().ScrollVelocities, Has.Count.EqualTo(1));

            AssertTooLargeForASong(Both(new ManiaChartImporter { MaxSongParts = 6 }, chart));
            Assert.That(Both(new ManiaChartImporter { MaxSongParts = 7 }, chart).Select(r => r.Succeeded), Is.All.True);
        }

        [Test]
        public void TheManyPartsOfASpinnerLineAreNotHeld()
        {
            string Spinners(string rest) => Map(OneTempo, Lines(20, i => $"256,192,{1000 + i * 1000},8,0,{1500 + i * 1000},0:0:0:0:a.wav:{rest}"));
            long Allocated(string chart)
            {
                string path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".osu");
                File.WriteAllText(path, chart);
                long before = GC.GetAllocatedBytesForCurrentThread();
                var imported = new ManiaChartImporter().ImportFile(path);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(imported.Map!.Charts.Single().Sounds.Single().Name, Is.EqualTo("a.wav"));
                return allocated;
            }

            string onePart = Spinners(new string('b', 60_000));
            Allocated(onePart);

            // Taken apart, the 30,000 parts of each line are about 1 MB.
            Assert.That(Allocated(Spinners(string.Concat(Enumerable.Repeat("b:", 30_000)))), Is.LessThan(Allocated(onePart) + 1024 * 1024));
        }

        [Test]
        public void TheChartFilesOfASongMayHaveOnlySoMuchText()
        {
            string chart = Map(OneTempo, TapAndHold);
            // Sliders osu! cannot read: a note each as 0.1.0-alpha.1 read them, and none now.
            string unreadable = Map(OneTempo, TapAndHold + string.Concat(Enumerable.Repeat("0,0,0,2\n", 1000)));
            // Left out, and read all the same.
            string otherMode = chart.Replace("Mode: 3", "Mode: 0", StringComparison.Ordinal);

            foreach (string first in new[] { chart, unreadable, otherMode })
            {
                long together = first.Length + chart.Length;
                AssertTooLargeForASong(Both(new ManiaChartImporter { MaxSongText = together - 1 }, first, chart));
                Assert.That(Both(new ManiaChartImporter { MaxSongText = together }, first, chart).Select(r => r.Succeeded), Is.All.True);
            }
        }

        [Test]
        public void ChartsAfterTheTextOfASongIsUsedUpAreNotRead()
        {
            string chart = Map(OneTempo, TapAndHold);
            string otherMode = chart.Replace("Mode: 3", "Mode: 0", StringComparison.Ordinal);

            // Each chart of another mode that is taken apart leaves a warning.
            foreach (var imported in Both(new ManiaChartImporter { MaxSongText = otherMode.Length }, otherMode, otherMode, otherMode))
                Assert.That(imported.Warnings, Has.Count.EqualTo(1));
        }

        private static string Lines(int count, Func<int, string> line) => string.Concat(Enumerable.Range(0, count).Select(i => line(i) + "\n"));

        private static IEnumerable<TestCaseData> OverlongCharts()
        {
            // A beat length of 0 gives neither a tempo nor a speed.
            yield return new TestCaseData(Map(Lines(200_001, _ => "0,0"), TapAndHold))
                .SetName("a chart with too many timing lines is left out");
            yield return new TestCaseData(Map(Lines(100_001, _ => "0,9"), TapAndHold))
                .SetName("a chart with too many timing points is left out");
            yield return new TestCaseData(Map(Lines(100_001, _ => "0,-9"), TapAndHold))
                .SetName("a chart with too many scroll speeds is left out");
            // Tempo and green lines in turn, each of which changes the speed.
            yield return new TestCaseData(Map(
                    Lines(120_000, i => $"{i},{(i % 2 == 0 ? 300 + i % 4 * 50 : -50 - i % 4 * 10)}"), Taps(200_000)))
                .SetName("a chart whose lines of both kinds change the speed too often is left out");
            yield return new TestCaseData(Map(OneTempo, TapAndHold) + "[Events]\n" + Lines(1_000_001, _ => "5,0,0,a"))
                .SetName("a chart with too many background sounds is left out");
            yield return new TestCaseData(Map(OneTempo, string.Concat(Enumerable.Repeat("0\n", 1_000_001))))
                .SetName("a chart with too many note lines is left out");
            yield return new TestCaseData(Map(OneTempo, TapAndHold, difficulty: "Note:" + new string(',', ManiaChartImporter.MaxLineBytes) + "\n"))
                .SetName("a chart with an overlong line is left out");
        }

        [TestCaseSource(nameof(OverlongCharts))]
        public void AChartWithTooMuchToReadIsLeftOutAndTheSongKeepsTheRest(string overlong)
        {
            foreach (var imported in Both(new ManiaChartImporter(), overlong, Map(OneTempo, TapAndHold)))
            {
                Assert.That(imported.Succeeded, Is.True, string.Join("; ", imported.Errors.Select(e => e.Message)));
                Assert.That(imported.Map!.Charts.Single().Notes, Has.Count.EqualTo(2), "the other chart");
                Assert.That(imported.Warnings.Select(w => w.Code), Is.EqualTo(new[] { "ERR_IMPORT_CHART_TOO_LARGE" }));
            }
        }

        [Test]
        public void AChartWithAsManyTimingLinesAsAPackageHoldsIsRead()
        {
            string full = Map(Lines(100_000, _ => "0,9") + Lines(100_000, _ => "0,-9"), TapAndHold);

            foreach (var imported in Both(new ManiaChartImporter(), full))
                Assert.That(imported.Warnings, Is.Empty);
        }

        [Test]
        public void ASongWithOnlyATooLargeChartSaysSo()
        {
            foreach (var imported in Both(new ManiaChartImporter(), Map(Lines(100_001, _ => "0,9"), TapAndHold)))
                Assert.That(imported.Errors.Select(e => e.Code), Is.EqualTo(new[] { "ERR_IMPORT_CHART_TOO_LARGE" }));
        }

        [Test]
        public void ASongMayTakeOnlySoManyStepsInAllItsCharts()
        {
            // Two sliders of 10,100 steps in each chart.
            string chart = Map(SliderTiming, Sliders(2, Curve("C", "|100:100|400:300", 50)));

            AssertTooLargeForASong(Both(new ManiaChartImporter { MaxSongSteps = 40_399 }, chart, chart));
            Assert.That(Both(new ManiaChartImporter { MaxSongSteps = 40_400 }, chart, chart).Select(r => r.Succeeded), Is.All.True);
        }

        [Test]
        public void ChartsLeftOutForTheirStepsCountAgainstTheSong()
        {
            string costly = Map(SliderTiming, Sliders(1, Curve("B600", "|100:100|400:300", 499)));
            string other = Map(OneTempo, TapAndHold);
            var importer = new ManiaChartImporter { MaxSongSteps = 2 * ManiaSliderPath.MaxSteps };

            Assert.That(Both(importer, costly, costly, other).Select(r => r.Succeeded), Is.All.True);
            AssertTooLargeForASong(Both(importer, costly, costly, costly, other));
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
