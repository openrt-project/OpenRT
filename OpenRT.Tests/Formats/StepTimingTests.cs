using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// The times Etterna gives the notes of a step chart whose beats are not all played: warps, delays, and the tempos and stops
    /// below 0 that a <c>.sm</c> file writes warps with. The times are worked out by hand from Etterna's source.
    /// </summary>
    [TestFixture]
    public class StepTimingTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-step-timing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        // One note on each of eight beats, in the lanes 0 to 3 and again. At 125 BPM a beat lasts 480 ms.
        private const string EightBeats = "1000\n0100\n0010\n0001\n,\n1000\n0100\n0010\n0001\n";
        private const string AsWritten = "0 480 960 1440 1920 2400 2880 3360";

        private List<OrtmChart> Charts(string file, string content)
        {
            File.WriteAllText(Path.Combine(root, file), content);
            ChartImportResult read = ChartImporterRegistry.Default.ImportFile(Path.Combine(root, file));
            Assert.That(read.Succeeded, Is.True, string.Join("; ", read.Errors.Select(error => error.Message)));
            return read.Map!.Charts;
        }

        private OrtmChart Sm(string timing, string notes = EightBeats) => Charts("chart.sm",
            $"#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n{timing}\n#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n{notes};\n").Single();

        private static string SscChart(string timing, string notes = EightBeats) =>
            $"#NOTEDATA:;\n#STEPSTYPE:dance-single;\n#DIFFICULTY:Hard;\n#METER:9;\n{timing}\n#NOTES:\n{notes};\n";

        private OrtmChart Ssc(string timing, string notes = EightBeats, string version = "0.83") => Charts("chart.ssc",
            $"#VERSION:{version};\n#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n{timing}\n{SscChart("", notes)}").Single();

        private static string Ms(long ticks) => (ticks / 10_000.0).ToString(CultureInfo.InvariantCulture);

        private static string Times(OrtmChart chart) => string.Join(" ", chart.Notes.Select(note => Ms(note.StartTicks)));

        // The lane, the start, and the end of a hold.
        private static string Notes(OrtmChart chart) => string.Join(" ", chart.Notes.Select(note =>
            $"{note.Key}:{Ms(note.StartTicks)}" + note.Kind switch
            {
                OrtmNoteKind.Hold => $"-{Ms(note.EndTicks)}",
                OrtmNoteKind.Mine => "M",
                _ => ""
            }));

        [TestCase("#STOPS:2=1;", "0 480 960 2440 2920 3400 3880 4360", TestName = "the notes on a stop are played before it")]
        [TestCase("#DELAYS:2=1;", "0 480 1960 2440 2920 3400 3880 4360", TestName = "the notes on a delay are played after it")]
        [TestCase("#STOPS:2=1;\n#DELAYS:2=0.5;", "0 480 1460 2940 3420 3900 4380 4860", TestName = "a delay and a stop on one beat both count")]
        [TestCase("#DELAYS:2=0.5,2=1,3=0,4=-1;", "0 480 1960 2440 2920 3400 3880 4360", TestName = "of two delays on one beat the last counts, and none of 0 or less")]
        [TestCase("#DELAYS:-1=1;", "1000 1480 1960 2440 2920 3400 3880 4360", TestName = "a delay before the first beat holds back all notes")]
        public void APauseHoldsBackTheNotesAfterIt(string timing, string expected)
        {
            Assert.That(Times(Ssc("#BPMS:0=125;\n" + timing)), Is.EqualTo(expected), ".ssc");
            Assert.That(Times(Sm("#BPMS:0=125;\n" + timing)), Is.EqualTo(expected), ".sm");
        }

        [TestCase("#WARPS:2=2;", "0 480 960 1440 1920 2400", TestName = "the notes of a warp are left out, but not the one on its end")]
        [TestCase("#WARPS:2=2;\n#STOPS:3=1;", "0 480 960 1960 2440 2920 3400", TestName = "a note on a stop in a warp stays")]
        [TestCase("#WARPS:2=2;\n#DELAYS:3=1;", "0 480 1960 1960 2440 2920 3400", TestName = "a note on a delay in a warp stays")]
        [TestCase("#WARPS:2=2;\n#STOPS:2=1;", "0 480 960 1960 2440 2920 3400", TestName = "a stop on the start of a warp comes before it")]
        [TestCase("#WARPS:2=2;\n#STOPS:4=1;", "0 480 960 2440 2920 3400", TestName = "a stop on the end of a warp comes after it")]
        [TestCase("#WARPS:2=2;\n#DELAYS:4=1;", "0 480 1960 2440 2920 3400", TestName = "a delay on the end of a warp comes after it")]
        [TestCase("#WARPS:1=2,2=2;", "0 480 960 1440 1920", TestName = "warps that overlap are one")]
        [TestCase("#WARPS:1=2,3=1;", "0 480 960 1440 1920", TestName = "warps that touch are one")]
        // Etterna asks the inner warp about beats 3 to 5, and that one is over. They still take no time.
        [TestCase("#WARPS:1=5,2=1;", "0 480 480 480 480 960", TestName = "notes behind a warp in a longer one stay")]
        [TestCase("#WARPS:2=100;", "0 480", TestName = "nothing follows a warp to the end")]
        [TestCase("#WARPS:2=2,2=1;", "0 480 960 1440 1920 2400 2880", TestName = "of two warps on one beat the last counts")]
        [TestCase("#WARPS:2=2,2=0.01;", AsWritten, TestName = "a warp shorter than half a 48th is none")]
        [TestCase("#WARPS:2=2,3=0.01;", "0 480 960 1440 1920 2400", TestName = "such a warp changes nothing in another one")]
        [TestCase("#WARPS:2=0,3=-1;", AsWritten, TestName = "a warp of 0 or less is none")]
        [TestCase("#WARPS:-1=3;", "-480 0 480 960 1440 1920", TestName = "a warp may start before the first beat")]
        [TestCase("#WARPS:-1=0.01;", "-480 0 480 960 1440 1920 2400 2880", TestName = "a warp of no row before the first beat ends there")]
        [TestCase("#WARPS:-3=1;", "-1440 -960 -480 0 480 960 1440 1920", TestName = "a warp before the first beat ends there")]
        public void TheBeatsOfAWarpTakeNoTime(string timing, string expected)
        {
            Assert.That(Times(Ssc("#BPMS:0=125;\n" + timing)), Is.EqualTo(expected));
            string pauses = string.Join("\n", timing.Split('\n').Where(tag => !tag.StartsWith("#WARPS", StringComparison.Ordinal)));
            Assert.That(Times(Sm("#BPMS:0=125;\n" + timing)), Is.EqualTo(Times(Sm("#BPMS:0=125;\n" + pauses))), "a .sm file has no list of warps");
        }

        [Test]
        public void ATempoInAWarpCountsFromItsEnd()
        {
            Assert.That(Times(Ssc("#BPMS:0=125,3=250;\n#WARPS:2=2;")), Is.EqualTo("0 480 960 1200 1440 1680"));
            Assert.That(Times(Ssc("#BPMS:0=125,2.5=60,3=250;\n#WARPS:2=2;")), Is.EqualTo("0 480 960 1200 1440 1680"));
            Assert.That(Times(Ssc("#BPMS:0=125,3=250,4=125;\n#WARPS:2=2;")), Is.EqualTo("0 480 960 1440 1920 2400"));
        }

        [TestCase("0.69", "2=4", "0 480 960 1440 1920 2400")]
        [TestCase("0.69", "2=2", "0 480 960 1440 1920 2400")]
        [TestCase("0.7", "2=4", "0 480 960 1440")]
        public void AnOldWarpSaysWhereItEnds(string version, string warp, string expected)
        {
            Assert.That(Times(Ssc($"#BPMS:0=125;\n#WARPS:{warp};", version: version)), Is.EqualTo(expected));
        }

        [TestCase("#FAKES:1=2;", "0 1440 1920 2400 2880 3360")]
        [TestCase("#FAKES:1=2;\n#STOPS:1=1;", "0 2440 2920 3400 3880 4360")]
        [TestCase("#FAKES:1=2;\n#DELAYS:2=1;", "0 2440 2920 3400 3880 4360")]
        [TestCase("#FAKES:1=5,2=1;", "0 1440 1920 2400 2880 3360")]
        // Two rows from row -1.5 on, which counts as -2: the first beat is behind them.
        [TestCase("#FAKES:-0.03125=0.0416666667;", AsWritten)]
        public void NotesOfAFakeStretchAreLeftOut(string timing, string expected)
        {
            Assert.That(Times(Ssc("#BPMS:0=125;\n" + timing)), Is.EqualTo(expected));
        }

        // Rows of half a beat at 125 BPM: a row lasts 240 ms.
        [TestCase("#WARPS:2=2;", "2 0 0 0 3 0 0 0", "0:0-960", TestName = "a hold that ends on the start of a warp")]
        [TestCase("#WARPS:2=1;", "0 0 2 0 0 3 0 0", "0:480-960", TestName = "a hold that ends in a warp ends with its start")]
        [TestCase("#WARPS:2=1;", "0 0 2 0 0 0 0 3", "0:480-1200", TestName = "a hold over a warp")]
        [TestCase("#WARPS:2=1;", "0 0 0 0 2 0 0 3", "", TestName = "a hold that starts in a warp is left out")]
        [TestCase("#WARPS:2=1.5;\n#DELAYS:2.5=1;", "0 0 0 0 0 2 3 1", "0:1960 0:1960", TestName = "a hold without a length in a warp is a tap")]
        [TestCase("#WARPS:2=1.5;\n#STOPS:2.5=1;", "0 0 0 0 0 2 3 1", "0:960-1960 0:1960", TestName = "a hold over a stop in a warp")]
        [TestCase("#WARPS:2=1;", "M 0 0 0 M M M 0", "0:0M 0:960M", TestName = "mines in a warp are left out")]
        [TestCase("#FAKES:1=1;", "M 0 2 M M 3 1 0", "0:0M 0:960M 0:1440", TestName = "mines and holds in a fake stretch are left out")]
        [TestCase("#WARPS:2=1;", "0 0 0 0 4 0 0 3", "", TestName = "a roll that starts in a warp is left out")]
        [TestCase("#FAKES:1=1;", "0 0 4 0 0 3 1 0", "0:1440", TestName = "a roll in a fake stretch is left out")]
        [TestCase("", "1 L F 1 0 0 0 0", "0:0 0:720", TestName = "lifts and fakes are no notes")]
        public void HoldsAndMinesFollowTheRowTheyStartOn(string timing, string lane, string expected)
        {
            string notes = string.Concat(lane.Split(' ').Select(sign => sign + "000\n"));

            Assert.That(Notes(Ssc("#BPMS:0=125;\n" + timing, notes)), Is.EqualTo(expected));
        }

        [TestCase("#BPMS:0=125;\n#STOPS:2=-0.96;", "0 480 960 1440 1920 2400", TestName = "a stop below 0 leaves out the beats that make up for it")]
        [TestCase("#BPMS:0=125,2=-125,3=125;", "0 480 960 1440 1920 2400", TestName = "a tempo below 0 leaves out its beats and those that make up for them")]
        [TestCase("#BPMS:0=125,2=10000000,4=125;", "0 480 960 1440 1920 2400", TestName = "a tempo above the fastest leaves out its beats")]
        [TestCase("#BPMS:0=125,2=9999999,4=125;", "0 480 960 960.006 960.012 1440.012 1920.012 2400.012", TestName = "the fastest tempo is one")]
        [TestCase("#BPMS:0=125,2=-125;", "0 480", TestName = "nothing follows a tempo below 0 to the end")]
        [TestCase("#BPMS:0=125,2=-125,3=125,4=10000000;", "0 480", TestName = "nothing follows a tempo above the fastest to the end")]
        // Half a beat gains 240 of the 480 ms that are missing, and the stop has 760 more than the rest.
        [TestCase("#BPMS:0=125;\n#STOPS:2=-0.48,2.5=1;", "0 480 1960 2440 2920 3400 3880", TestName = "a longer stop ends a warp and holds back for its rest")]
        // A beat gains 480 of 960 ms and the stop 240. The other 240 take half a beat.
        [TestCase("#BPMS:0=125;\n#STOPS:2=-0.96,3=0.24;", "0 480 1200 1680 2160 2640", TestName = "a shorter stop shortens a warp")]
        // 0.6875 of 0.9375 seconds are left for the tempo: 49.5 rows, halves up, of which each lasts 1/72 of a second.
        [TestCase("#BPMS:0=90;\n#STOPS:2=-0.9375,3=0.25;", "0 666.6667 1972.2222 2638.8889 3305.5556 3972.2222", TestName = "a stop in a warp rounds nothing")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=-0.48,2.5=-0.48;", "0 480 960 1440 1920 2400", TestName = "two stops below 0 add up")]
        // A beat at 125 BPM gains 480 of 960 ms, and the other 480 take two beats at 250 BPM.
        [TestCase("#BPMS:0=125,3=250;\n#STOPS:2=-0.96;", "0 480 960 1200 1440", TestName = "a new tempo in a warp makes up in its own time")]
        // The stop ends one warp on beat 3, where the next one starts. 520 ms are left of it.
        [TestCase("#BPMS:0=125,2=-125,4=125;\n#STOPS:3=1;", "0 480 960 1480 1960 2440", TestName = "a warp goes on behind a stop while the tempo is below 0")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=0.5,2=-0.96;", "0 480 960 1460 1940 2420 2900", TestName = "a stop above and one below 0 on one beat")]
        [TestCase("#BPMS:0=125;\n#STOPS:-1=1;", "1000 1480 1960 2440 2920 3400 3880 4360", TestName = "a stop before the first beat moves the song")]
        [TestCase("#BPMS:0=125;\n#STOPS:-1=1,-0.5=-2;", "-1000 -520 -40 440 920 1400 1880 2360", TestName = "a stop below 0 before the first beat moves the song back")]
        [TestCase("#BPMS:-2=60,-1=125,4=250;", "0 480 960 1440 1920 2160 2400 2640", TestName = "the last tempo before the first beat counts")]
        [TestCase("#BPMS:0=-60,0.01=125;", AsWritten, TestName = "a chart that starts below 0 has its first tempo from the start")]
        [TestCase("#BPMS:1=60,2=125;", AsWritten, TestName = "without a tempo on the first beat the second one counts")]
        [TestCase("#BPMS:1=125;", AsWritten, TestName = "a single tempo runs from the first beat")]
        [TestCase("#BPMS:0=0;", "0 1000 2000 3000 4000 5000 6000 7000", TestName = "a chart without a tempo has 60")]
        [TestCase("#BPMS:0=125;\n#FREEZES:2=1;", "0 480 960 2440 2920 3400 3880 4360", TestName = "freezes are stops")]
        public void AnSmFileWritesWarpsWithTemposAndStops(string timing, string expected)
        {
            Assert.That(Times(Sm(timing)), Is.EqualTo(expected));
        }

        // The warp starts at row 96.408 and is 48.408 rows long: it starts on row 96 and ends on row 144, although its end is
        // nearer to row 145. At 125 BPM a row lasts 10 ms.
        [Test]
        public void TheStartAndTheLengthOfAWarpAreRoundedApart()
        {
            string rows = string.Concat(Enumerable.Range(0, 192).Select(row => row is 95 or 96 or 144 or 145 ? "1000\n" : "0000\n"));

            Assert.That(Times(Ssc("#BPMS:0=125;\n#WARPS:2.0085=1.0085;", rows)), Is.EqualTo("950 960 970"));
            Assert.That(Times(Sm("#BPMS:0=125;\n#STOPS:2.0085=-0.48408;", rows)), Is.EqualTo("950 960 970"));
        }

        [TestCase("#DELAYS:2=1;")]
        [TestCase("#STOPS:-1=1,2=0.5;")]
        [TestCase("#BPMS:-1=60,0=125,0=-125,3=0;")]
        public void AnSscFileReadsNoTempoOrStopBelow0OrBeforeTheFirstBeat(string timing)
        {
            string base125 = timing.Contains("#BPMS", StringComparison.Ordinal) ? "" : "#BPMS:0=125;\n";
            string expected = timing.Contains("#DELAYS", StringComparison.Ordinal) ? "0 480 1960 2440 2920 3400 3880 4360"
                : timing.Contains("#STOPS", StringComparison.Ordinal) ? "0 480 960 1940 2420 2900 3380 3860" : AsWritten;

            Assert.That(Times(Ssc(base125 + timing)), Is.EqualTo(expected));
        }

        private const string Song = "#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:-0.1;\n#BPMS:0=125;\n#STOPS:2=1;\n#WARPS:4=1;\n#DELAYS:6=1;\n";
        private const string AsTheSong = "100 580 1060 2540 3020 4500 4980";
        private const string WithoutTempo = "100 1100 2100 3100 4100 5100 6100 7100";

        [TestCase("0.83", "", AsTheSong, TestName = "a chart without a timing has that of its song")]
        [TestCase("0.83", "#OFFSET:5;", AsTheSong, TestName = "an offset alone is no timing")]
        [TestCase("0.83", "#OFFSET:5;\n#BPMS:;\n#STOPS:1=0;", AsTheSong, TestName = "lists without a usable entry are no timing")]
        [TestCase("0.83", "#BPMS:0=250;", "100 340 580 820 1060 1300 1540 1780", TestName = "a chart with a timing takes the offset of its song only")]
        [TestCase("0.83", "#OFFSET:0;\n#BPMS:0=250;\n#STOPS:1=1;", "0 240 1480 1720 1960 2200 2440 2680", TestName = "a chart with a timing may have its own offset")]
        [TestCase("0.83", "#STOPS:2=1;", "100 1100 2100 4100 5100 6100 7100 8100", TestName = "a chart with a timing without a tempo has 60")]
        [TestCase("0.83", "#TIMESIGNATURES:0=4=4;", WithoutTempo, TestName = "a time signature is a timing")]
        [TestCase("0.6", "#BPMS:0=250;", AsTheSong, TestName = "the charts of an old file have no timing")]
        [TestCase("", "#BPMS:0=250;", AsTheSong, TestName = "a file with an empty version is old")]
        [TestCase("0.83", "#OFFSET:;\n#BPMS:0=125;", AsWritten, TestName = "an empty offset is 0")]
        [TestCase("0.83", "#WARPS:2=2,2=0.001;", AsTheSong, TestName = "a warp that is taken back is no timing")]
        [TestCase("0.83", "#WARPS:2=0.001;", WithoutTempo, TestName = "a warp without a row is a timing")]
        [TestCase("0.83", "#TIMESIGNATURES:0=4,-1=4=4,0=0=4,0=4=x;", AsTheSong, TestName = "time signatures that Etterna does not take")]
        [TestCase("0.83", "#TICKCOUNTS:0=4=4;", AsTheSong, TestName = "a tick count that Etterna does not take")]
        [TestCase("0.83", "#TICKCOUNTS:0=4;", WithoutTempo, TestName = "a tick count is a timing")]
        [TestCase("0.83", "#COMBOS:0;", AsTheSong, TestName = "a combo that Etterna does not take")]
        [TestCase("0.83", "#COMBOS:0=1;", WithoutTempo, TestName = "a combo is a timing")]
        [TestCase("0.83", "#SPEEDS:0=1,0=1=-1,-1=1=0;", AsTheSong, TestName = "speeds that Etterna does not take")]
        [TestCase("0.83", "#SPEEDS:0=1=0;", WithoutTempo, TestName = "a speed is a timing")]
        [TestCase("0.83", "#LABELS:-1=a,0=a=b;", AsTheSong, TestName = "labels that Etterna does not take")]
        [TestCase("0.83", "#LABELS:0=a;", WithoutTempo, TestName = "a label is a timing")]
        [TestCase("0.83", "#SCROLLS:-1=1,0;", AsTheSong, TestName = "scroll speeds that Etterna does not take")]
        [TestCase("0.83", "#SCROLLS:0=1=1;", WithoutTempo, TestName = "a scroll speed is a timing")]
        public void WhatAnSscChartTakesFromItsSong(string version, string own, string expected)
        {
            // Also in an old file 1 is the length of the warp of the song, because beat 1 is not behind its start.
            OrtmChart chart = Charts("chart.ssc", $"#VERSION:{version};\n{Song}{SscChart(own)}").Single();

            Assert.That(Times(chart), Is.EqualTo(expected));
        }

        [Test]
        public void ASongWithoutATempoHasThoseOfItsFirstChart()
        {
            var charts = Charts("chart.ssc", $"#VERSION:0.83;\n#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n{SscChart("")}{SscChart("#BPMS:0=125;\n#STOPS:1=1;")}{SscChart("#BPMS:0=250;")}");

            Assert.That(charts.Select(Times), Is.EqualTo(new[]
            {
                AsWritten, "0 480 1960 2440 2920 3400 3880 4360", "0 240 480 720 960 1200 1440 1680"
            }));
        }

        [Test]
        public void AByteOf0IsABlank()
        {
            string file = $"#TITLE:Song;\n#ARTIST:Artist;\n#BPMS:\0 0=125;\n#NOTES:\0\n dance-single:\n :\n Hard:\n 9:\n 0:\n\0{EightBeats.Replace("\n", "\0\n", StringComparison.Ordinal)};\n";

            // It also ends a number, here one that has not begun.
            Assert.That(Times(Charts("chart.sm", file).Single()), Is.EqualTo("0 480 960 1440 1920 2400 2880 3360"));
        }

        [Test]
        public void TheTimingOfASongMayStandBehindItsCharts()
        {
            OrtmChart chart = Charts("chart.sm",
                $"#TITLE:Song;\n#ARTIST:Artist;\n#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n{EightBeats};\n#OFFSET:-1;\n#BPMS:0=125;\n").Single();

            Assert.That(Times(chart), Is.EqualTo("1000 1480 1960 2440 2920 3400 3880 4360"));
        }

        private const string Twice = "0 240 480 720 960 1200 1440 1680";
        private const string Untimed = "#NOTEDATA:;\n#STEPSTYPE:dance-single;\n";

        private static IEnumerable<TestCaseData> OrdersOfTags()
        {
            static TestCaseData Case(string name, string tags, params string[] expected) => new TestCaseData(tags, expected).SetName(name);
            string plain = SscChart(""), twice = SscChart("#BPMS:0=250;");

            yield return Case("a version counts for the tags behind it", "#WARPS:2=4;\n#VERSION:0.6;\n" + plain, "0 480 960 1440");
            yield return Case("a version in a chart counts from there on, for the next charts too", twice + SscChart("#VERSION:0.6;\n#BPMS:0=250;") + twice, Twice, AsWritten, AsWritten);
            yield return Case("a file without a version is a new one", twice, Twice);
            yield return Case("tags behind the notes of a chart belong to the song", plain + twice + "#STOPS:2=1;\n", StopOnBeatTwo, Twice);
            yield return Case("a chart starts from the offset that is read by then", plain + twice + "#OFFSET:-1;\n" + twice,
                "1000 1480 1960 2440 2920 3400 3880 4360", Twice, "1000 1240 1480 1720 1960 2200 2440 2680");
            yield return Case("notes in another file end a chart", Untimed + "#STEPFILENAME:other.ssc;\n#STOPS:2=1;\n" + plain, StopOnBeatTwo);
            yield return Case("a chart goes on until its notes", Untimed + "#STOPS:2=1;\n" + twice, "0 240 480 1720 1960 2200 2440 2680");
            yield return Case("notes outside a chart are none", $"#NOTES:\n{EightBeats};\n" + plain, AsWritten);
            yield return Case("notes have a second name", plain.Replace("#NOTES:", "#NOTES2:", StringComparison.Ordinal), AsWritten);
        }

        [TestCaseSource(nameof(OrdersOfTags))]
        public void ATagOfAnSscFileCountsWhereItStands(string tags, string[] expected)
        {
            var charts = Charts("chart.ssc", $"#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n#BPMS:0=125;\n{tags}");

            Assert.That(charts.Select(Times), Is.EqualTo(expected));
        }

        // A file of a few kilobytes more can hold thousands of charts of a song with many tempos.
        [TestCase("chart.ssc")]
        [TestCase("chart.sm")]
        public void TheChartsOfASongShareItsTimes(string file)
        {
            const string Sm = "#NOTES:dance-single::::0:1000;\n";
            string charts = file == "chart.sm" ? Sm + Sm : SscChart("") + SscChart("");
            List<OrtmChart> read = Charts(file, $"#TITLE:Song;\n#ARTIST:Artist;\n#BPMS:0=125,1=250;\n#STOPS:1=1;\n{charts}");

            Assert.That(read[1].BeatAnchors, Is.SameAs(read[0].BeatAnchors));
            Assert.That(read[1].ScrollVelocities, Is.SameAs(read[0].ScrollVelocities));
        }

        private static string Scrolls(OrtmChart chart) => string.Join(" ", chart.ScrollVelocities.Select(change =>
            string.Create(CultureInfo.InvariantCulture, $"{Ms(change.TimeTicks)}x{change.Multiplier}")));

        // The notes stand still for a pause, in a warp too, and then go on with the last speed that was set before its end.
        [TestCase("#DELAYS:2=1;", "960x0 1960x1")]
        [TestCase("#DELAYS:2=1;\n#STOPS:2=1;", "960x0 1960x1 1960x0 2960x1")]
        [TestCase("#WARPS:2=2;", "")]
        [TestCase("#WARPS:2=2;\n#STOPS:3=1;\n#SCROLLS:0=1,2.5=2,3.5=3;", "0x1 960x2 960x0 1960x2 1960x3")]
        [TestCase("#DELAYS:2=1;\n#SCROLLS:0=1,2=2;", "0x1 960x0 1960x2 1960x2")]
        public void ThePlayfieldStandsStillForPausesOnly(string timing, string expected)
        {
            Assert.That(Scrolls(Ssc("#BPMS:0=125;\n" + timing)), Is.EqualTo(expected));
        }

        [Test]
        public void OfTheTemposOfAWarpOnlyTheLastIsShown()
        {
            Charts("chart.ssc", $"#VERSION:0.83;\n#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n#BPMS:0=125,2=300,2.5=60,3=250;\n#WARPS:2=2;\n{SscChart("")}");
            OrtmMap map = ChartImporterRegistry.Default.ImportFile(Path.Combine(root, "chart.ssc")).Map!;

            Assert.That(map.TimingPoints.Select(point => (Ms(point.TimeTicks), point.Bpm)), Is.EqualTo(new[] { ("0", 125.0), ("960", 250.0) }));
        }

        [TestCase("#BPMS:0=125\n#STOPS:2=1;", TestName = "a list without its end stops at the next line with a tag")]
        [TestCase("#CREDIT:somebody\n\n \t#BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag without its end does not take the tempos with it")]
        [TestCase("#CREDIT: #BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag that is empty up to the next one ends there")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1;\n#CREDIT:#BPMS:0=300;", TestName = "a # right behind a colon starts no tag")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1;\n#CREDIT:a #BPMS:0=300;", TestName = "a # behind other signs starts no tag")]
        [TestCase("#CREDIT;\n##BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag without a value ends at its semicolon")]
        [TestCase("#BPMS:0=125.000.5;\n#STOPS:2=1.0s;", TestName = "a number counts up to the first sign that is not part of it")]
        [TestCase("#BPMS:0=125,1=300=5,1=x,1;\n#STOPS:2=1;", TestName = "an entry that is no pair is ignored")]
        public void AFileWithSlipsIsReadAsEtternaReadsIt(string timing)
        {
            const string expected = "0 480 960 2440 2920 3400 3880 4360";
            Assert.That(Times(Ssc(timing)), Is.EqualTo(expected), ".ssc");
            Assert.That(Times(Sm(timing)), Is.EqualTo(expected), ".sm");
        }

        [Test]
        public void AChartWithoutItsEndDoesNotTakeTheNextOneWithIt()
        {
            static string Chart(string difficulty) => $"#NOTES:\n     dance-single:\n     :\n     {difficulty}:\n     9:\n     0,0,0,0,0:\n{EightBeats}";

            List<OrtmChart> charts = Charts("chart.sm", $"#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n#BPMS:0=125;\n{Chart("Easy")}{Chart("Hard")}");

            Assert.That(charts.Select(Times), Is.EqualTo(new[] { AsWritten, AsWritten }));
        }

        private const string FasterFromBeatFour = "0 480 960 1440 1920 2160 2400 2640";
        private const string StopOnBeatTwo = "0 480 960 2440 2920 3400 3880 4360";

        [TestCase("#BPMS:0=125//,4=250;", FasterFromBeatFour, TestName = "a list has no comments")]
        [TestCase("#CREDIT:https://example.com;#BPMS:0=125,4=250;", FasterFromBeatFour, TestName = "a link does not take the rest of its line with it")]
        [TestCase("// #BPMS:0=60;\n#BPMS:0=125; // #STOPS:2=1;\n", AsWritten, TestName = "a comment between tags hides a tag")]
        [TestCase("#BPMS:0=125;\n\\#BPMS:0=60;", AsWritten, TestName = "a backslash hides the start of a tag")]
        [TestCase("#BPMS:0=125;\n#CREDIT:a\\;#STOPS:2=1;", AsWritten, TestName = "a backslash takes the meaning from the next sign")]
        [TestCase("#BPMS:0=125,4=2\\50;", FasterFromBeatFour, TestName = "a backslash is no part of a tag")]
        [TestCase("#CREDIT:a\\\n#BPMS:0=125;", AsWritten, TestName = "a line end behind a backslash is a line end")]
        [TestCase("#BPMS:0=125;\n#CREDIT:a\n\u00a0#STOPS:2=1;", AsWritten, TestName = "a no-break space is no blank")]
        [TestCase("#BPMS:0=125;\n#CREDIT:\u3000#STOPS:2=1;", AsWritten, TestName = "an ideographic space is no blank")]
        [TestCase("#BPMS:0=125\r#STOPS:2=1;", StopOnBeatTwo, TestName = "a carriage return ends a line")]
        [TestCase("#bpms:0=125;\n#Stops:2=1;", StopOnBeatTwo, TestName = "tags may have small letters")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1:4=1;", StopOnBeatTwo, TestName = "a second colon ends a list")]
        [TestCase("#BPMS:0==125,4=250=;", FasterFromBeatFour, TestName = "equals signs in a row are one, and one at the end is none")]
        [TestCase("#BPMS:,,0=125,,4=250,;", FasterFromBeatFour, TestName = "commas in a row are one")]
        [TestCase("#BPMS:x=125,4=250;", FasterFromBeatFour, TestName = "a beat that is no number is 0")]
        [TestCase("#BPMS:0=125,4=x;", AsWritten, TestName = "a tempo that is no number is 0, and so none")]
        [TestCase("#BPMS:0=125,2=inf,4=250;", FasterFromBeatFour, TestName = "an endless tempo is none")]
        [TestCase("#BPMS:0=125,2=1e39,4=250;", FasterFromBeatFour, TestName = "a tempo that no float holds is none")]
        [TestCase("#BPMS:0=125,2=nan;\n#STOPS:2=infinity;", AsWritten, TestName = "an endless stop is none")]
        [TestCase("#BPMS:0=1.25e2,4=25e+1;", FasterFromBeatFour, TestName = "a number may have an exponent")]
        [TestCase("#BPMS: 0 = 125 ,\n4\t=\t250x;", FasterFromBeatFour, TestName = "blanks in front of a number and signs behind it do not count")]
        [TestCase("#BPMS:0=125\u0661,4=\uff12\uff15\uff10;", AsWritten, TestName = "only the digits 0 to 9 are digits")]
        [TestCase("#BPMS:0=125,4=125.00005;", AsWritten, TestName = "a tempo that is almost the one that runs changes nothing")]
        [TestCase("#BPMS:0=125,2=250,4=125,2=125;", AsWritten, TestName = "a tempo that is taken back takes the one that restores it with it")]
        public void AListIsTakenApartAsInEtterna(string timing, string expected)
        {
            Assert.That(Times(Ssc(timing)), Is.EqualTo(expected), ".ssc");
            Assert.That(Times(Sm(timing)), Is.EqualTo(expected), ".sm");
        }

        // A .sm file is put in the order of its beats before a tempo is compared with the one that runs, a .ssc file is not.
        [TestCase("#BPMS:0=125,6=125,4=250;", FasterFromBeatFour, "0 480 960 1440 1920 2160 2400 2880", TestName = "a tempo that runs already is passed over when it is read")]
        [TestCase("#BPMS:0=125,6=250,4=250,4=125;", AsWritten, "0 480 960 1440 1920 2400 2880 3120", TestName = "a tempo that the next one brings is that one, only earlier")]
        [TestCase("#BPMS:0=60;\n#BPMS:4=250;", "0 1000 2000 3000 4000 4240 4480 4720", "0 240 480 720 960 1200 1440 1680", TestName = "tempos of a second tag join or replace the first")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1;\n#STOPS:4=1;", "0 480 960 2440 2920 4400 4880 5360", "0 480 960 1440 1920 3400 3880 4360", TestName = "stops of a second tag join or replace the first")]
        [TestCase("#BPMS:0=125;\n#DELAYS:2=1;\n#DELAYS:4=1;", "0 480 1960 2440 3920 4400 4880 5360", "0 480 1960 2440 3920 4400 4880 5360", TestName = "delays of a second tag join the first")]
        // Etterna puts such a number on the other side of the first beat, where a stop of a .sm file moves the song.
        [TestCase("#BPMS:0=125;\n#STOPS:96r=1;", AsWritten, "1000 1480 1960 2440 2920 3400 3880 4360", TestName = "a stop with an r behind its beat")]
        [TestCase("#BPMS:0=125;\n#DELAYS:R96r=1;", "1000 1480 1960 2440 2920 3400 3880 4360", "1000 1480 1960 2440 2920 3400 3880 4360", TestName = "a delay with an r beside its beat")]
        [TestCase("#BPMS:0=125;\n#WARPS:2=2;\n#FAKES:4=2;", "0 480 1920 2400", AsWritten, TestName = "a .sm file has no fakes")]
        public void TheTwoKindsOfFilesDifferWhereTheyDoInEtterna(string timing, string ssc, string sm)
        {
            Assert.That(Times(Ssc(timing)), Is.EqualTo(ssc), ".ssc");
            Assert.That(Times(Sm(timing)), Is.EqualTo(sm), ".sm");
        }

        // The stop takes back 29.5 rows, and its warp starts on row 48 or 288. Rounded to a digit before, it would be 29.
        [TestCase("#STOPS:1=-0.295;", "0 660 1140 1620 2100 2580 3060")]
        [TestCase("#STOPS:6=-0.295;", "0 480 960 1440 1920 2400 3060")]
        public void TheLengthOfAWarpIsRoundedOnce(string stops, string expected)
        {
            Assert.That(Times(Sm("#BPMS:0=125;\n" + stops)), Is.EqualTo(expected));
        }

        // The first stretch of a kind stays, however short it is, and is the last one that starts before the notes behind it.
        [TestCase("#WARPS:6=0.005,4=3;", "0 480 960 1440 1920 1920")]
        [TestCase("#WARPS:4=3,6=0.005;", "0 480 960 1440 1920")]
        [TestCase("#FAKES:6=0.005,4=3;", "0 480 960 1440 2880 3360")]
        public void AStretchWithoutARowCountsWhenItIsTheFirst(string stretches, string expected)
        {
            Assert.That(Times(Ssc("#BPMS:0=125;\n" + stretches)), Is.EqualTo(expected));
        }

        // The timing of a chart is gone through once more by row. The short warp is no longer the first then, and goes.
        [Test]
        public void AStretchWithoutARowBehindAnotherIsNoneInTheTimingOfAChart()
        {
            OrtmChart chart = Charts("chart.ssc", "#VERSION:0.83;\n#TITLE:Song;\n#ARTIST:Artist;\n#OFFSET:0;\n"
                + SscChart("#BPMS:0=125;\n#WARPS:6=0.005,4=3;")).Single();

            Assert.That(Times(chart), Is.EqualTo("0 480 960 1440 1920"));
        }

        // Four lines of a measure are 480 ms apart at 125 BPM.
        [TestCase("1000\n,,\n1000\n", "0:0 0:1920", TestName = "nothing between two commas is no measure")]
        [TestCase("1000\n,\n,\n1000\n", "0:0 0:3840", TestName = "a line end between two commas is a measure")]
        [TestCase("1000\n,// 2\n,1000", "0:0 0:1920", TestName = "a comment between two commas takes its line end with it")]
        [TestCase("1000 // a\n0100\n0010\n0001\n", "0:0 2:640 3:1280", TestName = "a comment behind a line joins the next one to it")]
        [TestCase("1000\n//0110\n0100\n0010\n0001\n", "0:0 1:480 2:960 3:1440", TestName = "a line of comment is no line")]
        [TestCase("1\n01\n001\n00010\n", "0:0 1:480 2:960 3:1440", TestName = "a short line fills the first lanes, and what is too long is left out")]
        [TestCase("\n,\n1000\n", "0:0", TestName = "a first measure of blanks is none")]
        [TestCase("  // first\n,\n1000\n", "0:0", TestName = "a first measure of comment is none")]
        [TestCase("  // first\n  \n,\n1000\n", "0:1920", TestName = "a first measure of comment and blanks is one")]
        [TestCase("m000\nM000\n0000\n1000\n", "0:480M 0:1440", TestName = "only a large M is a mine")]
        [TestCase("1[12]000\n01[x]00\n00[]10\n0001[\n", "0:0 1:480 2:960 3:1440", TestName = "the sound of a note takes no lane")]
        [TestCase("1 10\n0100\n0010\n0001\n", "0:0 2:0 1:480 2:960 3:1440", TestName = "a blank in a line takes a lane")]
        public void NotesAreTakenApartAsInEtterna(string notes, string expected)
        {
            Assert.That(Notes(Ssc("#BPMS:0=125;", notes)), Is.EqualTo(expected), ".ssc");
            Assert.That(Notes(Sm("#BPMS:0=125;", notes)), Is.EqualTo(expected), ".sm");
        }

        // Lines 1 and 2 of 384 fall on one row, and a row lasts 10 ms.
        [TestCase("1 L", "")]
        [TestCase("1 F", "")]
        [TestCase("1 K", "")]
        [TestCase("1 0", "0:10")]
        [TestCase("L 1", "0:10")]
        [TestCase("2 M 0 0 3", "0:10M")]
        public void ASignThatIsNoNoteHereTakesThePlaceOfOne(string lane, string expected)
        {
            string[] signs = lane.Split(' ');
            string notes = string.Concat(Enumerable.Range(0, 384).Select(line => (line >= 1 && line <= signs.Length ? signs[line - 1] : "0") + "000\n"));

            Assert.That(Notes(Ssc("#BPMS:0=125;", notes)), Is.EqualTo(expected));
        }

        [Test]
        public void AConvertedChartWithWarpsKeepsItsNotes()
        {
            string timing = "#BPMS:0=125,3=250,6=-125,6.5=125;\n#STOPS:2=-0.96,3=0.24;\n#DELAYS:1=0.5;";
            File.WriteAllText(Path.Combine(root, "song.ogg"), "sound");
            string expected = Notes(Sm("#MUSIC:song.ogg;\n" + timing));
            string package = Path.Combine(root, "chart.ortm");

            Assert.That(expected, Is.Not.Empty);
            Assert.That(ChartImporterRegistry.Default.ConvertToOrtm(Path.Combine(root, "chart.sm"), package).Succeeded, Is.True);
            Assert.That(Notes(OrtmPackage.Read(package).Map.Charts.Single()), Is.EqualTo(expected));
        }
    }
}
