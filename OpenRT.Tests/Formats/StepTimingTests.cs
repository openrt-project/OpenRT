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

        [TestCase("0.83", "", AsTheSong, TestName = "a chart without a timing has that of its song")]
        [TestCase("0.83", "#OFFSET:5;", AsTheSong, TestName = "an offset alone is no timing")]
        [TestCase("0.83", "#OFFSET:5;\n#BPMS:;\n#STOPS:1=0;", AsTheSong, TestName = "lists without a usable entry are no timing")]
        [TestCase("0.83", "#BPMS:0=250;", "100 340 580 820 1060 1300 1540 1780", TestName = "a chart with a timing takes the offset of its song only")]
        [TestCase("0.83", "#OFFSET:0;\n#BPMS:0=250;\n#STOPS:1=1;", "0 240 1480 1720 1960 2200 2440 2680", TestName = "a chart with a timing may have its own offset")]
        [TestCase("0.83", "#STOPS:2=1;", "100 1100 2100 4100 5100 6100 7100 8100", TestName = "a chart with a timing without a tempo has 60")]
        [TestCase("0.83", "#TIMESIGNATURES:0=4=4;", "100 1100 2100 3100 4100 5100 6100 7100", TestName = "a time signature is a timing")]
        [TestCase("0.6", "#BPMS:0=250;", AsTheSong, TestName = "the charts of an old file have no timing")]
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
        public void TheTimingOfASongMayStandBehindItsCharts()
        {
            OrtmChart chart = Charts("chart.sm",
                $"#TITLE:Song;\n#ARTIST:Artist;\n#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n{EightBeats};\n#OFFSET:-1;\n#BPMS:0=125;\n").Single();

            Assert.That(Times(chart), Is.EqualTo("1000 1480 1960 2440 2920 3400 3880 4360"));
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
        [TestCase("#BPMS:0=125,1=300=5,1=x,1;\n#STOPS:2=1;", TestName = "an entry that is no pair of numbers is ignored")]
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

        [Test]
        public void AnEndlessTempoIsAWarpToTheNextTempo()
        {
            Assert.That(Times(Sm("#BPMS:0=125,2=inf,4=125;")), Is.EqualTo("0 480 960 1440 1920 2400"));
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
