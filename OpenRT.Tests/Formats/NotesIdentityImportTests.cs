using System.Globalization;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// Charts of other games, however they are read. StepMania and BMS charts are written in beats, so their times have to be
    /// worked out, and writing the same notes in another way must not move one of them by a tick.
    /// </summary>
    [TestFixture]
    public class NotesIdentityImportTests
    {
        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-notes-identity-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(root, recursive: true);

        private string Folder(string file, string content)
        {
            string folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, file), content, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, "song.ogg"), "song");
            return folder;
        }

        // The text of the notes, and the time of the first one.
        private static (string Text, long First) Of(JudgedChart chart)
        {
            Assert.That(NotesIdentity.TryWriteText(chart, out string? text, out long first, out string? fault), Is.True, fault);
            return (text!, first);
        }

        private static (string Text, long First) InPlace(string folder) =>
            Of(JudgedChart.From(ExternalFolderChartSource.LoadFolder(folder, loadNotes: true)!.Difficulties.Single()));

        private (string Text, long First) Read(string file, string content) => InPlace(Folder(file, content));

        // Notes on each other, a hold of no length, one that ends early, times before the song, between two milliseconds and
        // beyond the last one a chart can have.
        private const string OddMania =
            "osu file format v14\n\n[General]\nAudioFilename: song.ogg\nMode: 3\n\n[Metadata]\nTitle:Song\nArtist:Artist\nCreator:Mapper\nVersion:Hard\n\n"
            + "[Difficulty]\nCircleSize:4\nOverallDifficulty:7\n\n[TimingPoints]\n0,500,4,1,0,100,1,0\n\n[HitObjects]\n"
            + "64,192,1000,1,0,0:0:0:0:\n64,192,1000,128,0,2000:0:0:0:0:\n64,192,1000,1,0,0:0:0:0:\n192,192,1000,128,0,1000:0:0:0:0:\n"
            + "192,192,1500,128,0,1200:0:0:0:0:\n320,192,-250,1,0,0:0:0:0:\n320,192,1000.45678,1,0,0:0:0:0:\n448,192,1000.4,128,0,1000.40009:0:0:0:0:\n"
            + "448,192,3000,128,0,1e300:0:0:0:0:\n64,192,-1e300,1,0,0:0:0:0:\n192,192,1e300,1,0,0:0:0:0:\n";

        // Taps and long notes on each other, a long note of no length, one ended by #LNOBJ, mines, a stop and two tempos.
        private const string OddMeasures =
            "#PLAYER 1\n#TITLE Song\n#ARTIST Artist\n#BPM 128\n#BPM01 170.5\n#STOP01 24\n#LNOBJ ZZ\n#WAV01 song.ogg\n#WAV02 key.wav\n"
            + "#00101:01\n#00111:02000200\n#00111:02000000\n#00112:0200ZZ00\n#00151:02000002\n#00153:02\n#00153:02\n#001D1:02000000\n#00113:02\n"
            + "#00208:0001\n#00209:0100\n#00211:02020202\n#00216:02\n#00218:0002\n";

        // Notes before the song starts, holds, a roll, mines, a stop and two tempos.
        private const string OddSteps =
            "#TITLE:Song;\n#ARTIST:Artist;\n#MUSIC:song.ogg;\n#OFFSET:0.750;\n#BPMS:0.000=128.000,6.000=171.234;\n#STOPS:3.000=0.250;\n"
            + "#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n"
            + "1M00\n0200\n0010\n4300\n0000\n3001\n1111\n0M2M\n,\n0030\n1000\n0100\n0010\n0001\n1000\n0100\n0010\n0001\n1000\n0100\n0010\n;\n";

        [TestCase("chart.osu", OddMania, 11)]
        [TestCase("chart.bms", OddMeasures, 14)]
        [TestCase("chart.sm", OddSteps, 24)]
        public void AConvertedChartKeepsItsIdentityInEveryLanguage(string file, string content, int notes)
        {
            string folder = Folder(file, content), package = Path.Combine(root, "converted.ortm");
            var inPlace = InPlace(folder);
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                // Another sign for minus in one and for the decimal point in both.
                foreach (string language in new[] { "sv-SE", "fa-IR" })
                {
                    CultureInfo.CurrentCulture = new CultureInfo(language);
                    ChartImportResult converted = ChartImporterRegistry.Default.ConvertToOrtm(folder, package);

                    Assert.That(converted.Succeeded, Is.True, string.Join("; ", converted.Errors.Select(error => error.Message)));
                    Assert.That(InPlace(folder), Is.EqualTo(inPlace), language);
                    Assert.That(Of(JudgedChart.From(converted.Map!.Charts.Single().Play)), Is.EqualTo(inPlace), language);
                    Assert.That(Of(JudgedChart.From(RtmParser.ReadDetached(RtmParser.ReadArchive(package)!.Difficulties.Single())!)), Is.EqualTo(inPlace), language);
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
            // The two lines before the notes.
            Assert.That(inPlace.Text.Count(c => c == '\n'), Is.EqualTo(notes + 2));
        }

        private (string Text, long First) Steps(string offset, string tempos, string stops, params string[] measures) => Read("chart.sm",
            $"#TITLE:Song;\n#ARTIST:Artist;\n#MUSIC:song.ogg;\n#OFFSET:{offset};\n#BPMS:{tempos};\n#STOPS:{stops};\n"
            + "#NOTES:\n     dance-single:\n     :\n     Hard:\n     9:\n     0,0,0,0,0:\n" + string.Join(",\n", measures) + ";\n");

        // At 128 BPM every second 32nd note falls half way between two ticks.
        private static readonly string ThirtySeconds = string.Concat(Enumerable.Range(0, 32).Select(row => row % 2 == 0 ? "1000\n" : "0100\n"));

        // 9 ms is what separates the two common ways to line up a StepMania song.
        [TestCase("-0.009", 90_000)]
        [TestCase("-0.034", 340_000)]
        [TestCase("0.0000001", -1)]
        [TestCase("0.7", -7_000_000)]
        [TestCase("-600.0000003", 6_000_000_003)]
        public void AStepManiaChartMovedInItsSongKeepsItsNotes(string offset, long ticks)
        {
            const string Tempos = "0.000=128.000,8.000=133.333,17.333=128.000";
            const string Stops = "5.000=0.123,24.000=0.250";
            string[] measures = Enumerable.Repeat(ThirtySeconds, 12).ToArray();

            var first = Steps("0.000", Tempos, Stops, measures);
            var moved = Steps(offset, Tempos, Stops, measures);

            Assert.That(moved.Text, Is.EqualTo(first.Text));
            Assert.That(moved.First - first.First, Is.EqualTo(ticks));
        }

        [TestCase("0.000=128.000,8.000=128.000")]
        [TestCase("4.000=128.000")]
        [TestCase("0.000=128,1.1=128.0,2.2=128.00,3.3=1.28e2,40.123=128.000")]
        public void ATempoAStepManiaChartStatesAgainKeepsItsNotes(string tempos)
        {
            string[] measures = Enumerable.Repeat(ThirtySeconds, 12).ToArray();

            Assert.That(Steps("-0.034", tempos, "", measures), Is.EqualTo(Steps("-0.034", "0.000=128.000", "", measures)));
        }

        // What the notes of a chart are, one line each, without the two lines before them.
        private static string[] Lines((string Text, long First) chart) => chart.Text.Split('\n')[2..^1];

        private static long[] Starts((string Text, long First) chart) =>
            Lines(chart).Select(line => long.Parse(line.Split(' ')[0], CultureInfo.InvariantCulture)).ToArray();

        // The second note of a triplet is on beat 4/3. A stop holds back what comes after its beat, and Etterna takes every beat
        // for the nearest 48th.
        [TestCase("1.333")]
        [TestCase("1.333333")]
        [TestCase("1.3333333333333333")]
        [TestCase("1.33333333333333333333333333333333333")]
        public void ANoteOnTheBeatOfAStopIsPlayedBeforeItHoweverTheBeatIsWritten(string beat)
        {
            const string Triplet = "1000\n0100\n0010\n";

            Assert.That(Starts(Steps("0", "0=120", beat + "=0.5", Triplet)), Is.EqualTo(new long[] { 0, 6_666_667, 18_333_333 }));
            Assert.That(Starts(Steps("0", $"0=120,{beat}=240", "", Triplet)), Is.EqualTo(new long[] { 0, 6_666_667, 10_000_000 }));
        }

        // 125 BPM, where a 48th of a beat takes exactly 10 ms, and a stop of 1 s on every one of them.
        [TestCase("F3")]
        [TestCase("F6")]
        [TestCase("R")]
        public void EveryNoteOfTheFinestGridIsPlayedBeforeTheStopOnItsBeat(string digits)
        {
            string[] measures = Enumerable.Repeat(string.Concat(Enumerable.Repeat("1000\n", 192)), 3).ToArray();
            string stops = string.Join(",", Enumerable.Range(1, 575).Select(row => (row / 48.0).ToString(digits, CultureInfo.InvariantCulture) + "=1"));

            Assert.That(Starts(Steps("0", "0=125", stops, measures)),
                Is.EqualTo(Enumerable.Range(0, 576).Select(row => row * 100_000L + Math.Max(0, row - 1) * 10_000_000L)));
        }

        // A measure of 20 lines, as real charts have them for quintuplets: line 1 is 9.6 rows after the first and line 2 is 19.2.
        [Test]
        public void ANoteBetweenTwo48thsOfABeatIsPlayedOnTheNearerOne()
        {
            string measure = string.Concat(Enumerable.Range(0, 20).Select(line => line < 3 ? "1000\n" : "0000\n"));

            Assert.That(Starts(Steps("0", "0=125", "", measure, measure)),
                Is.EqualTo(new long[] { 0, 1_000_000, 1_900_000, 19_200_000, 20_200_000, 21_100_000 }));
        }

        // Every second line of a measure of 384 is half way between two rows and falls on the later one. The first lane is
        // written as line and object; a tap in the second lane keeps the first row.
        [TestCase("3:1 4:1", "200000 0 tap", TestName = "two taps on one row are one")]
        [TestCase("3:1 4:M", "200000 0 mine", TestName = "a mine after a tap on one row stays")]
        [TestCase("3:2 4:1 8:3", "200000 0 tap", TestName = "a tap takes the place of a hold that starts on its row")]
        [TestCase("3:1 4:2 8:3", "200000 0 hold end=400000", TestName = "a hold takes the place of a tap on the row of its start")]
        [TestCase("3:2 4:3 8:3", "200000 0 hold end=400000", TestName = "an end on the row of its start does not end a hold")]
        [TestCase("3:2 4:3", "", TestName = "a hold that only ends on the row of its start is no note")]
        [TestCase("1:2 3:3 4:2 8:3", "100000 0 hold end=200000|200000 0 hold end=400000", TestName = "a hold starts on the row where another ends")]
        [TestCase("1:2 3:2 4:3 8:3", "100000 0 hold end=200000|200000 0 hold end=400000", TestName = "a hold ends on the row where the next one, written first, starts")]
        [TestCase("1:2 3:2 4:1 8:3", "100000 0 hold end=400000|200000 0 tap", TestName = "a tap takes the place of a start on its row and leaves the hold before it")]
        [TestCase("1:2 3:3 4:3 5:3", "100000 0 hold end=200000", TestName = "a second end of a hold is passed over")]
        [TestCase("1:2 7:3 8:1", "100000 0 hold end=400000|400000 0 tap", TestName = "a tap on the row where a hold ends stays")]
        [TestCase("1:4 7:3", "100000 0 roll end=400000", TestName = "a roll is a roll and no hold")]
        [TestCase("3:2 4:4 8:3", "200000 0 roll end=400000", TestName = "a roll takes the place of a hold that starts on its row")]
        [TestCase("1:4 3:3 4:2 8:3", "100000 0 roll end=200000|200000 0 hold end=400000", TestName = "a hold starts on the row where a roll ends")]
        [TestCase("1:2 3:4 4:3 8:3", "100000 0 hold end=200000|200000 0 roll end=400000", TestName = "a hold ends on the row where a roll, written first, starts")]
        [TestCase("3:4 4:3", "", TestName = "a roll that only ends on the row of its start is no note")]
        public void OfTwoObjectsOfALaneOnOneRowTheLaterStays(string lane, string expected)
        {
            var written = lane.Split(' ').Select(one => one.Split(':')).ToDictionary(one => int.Parse(one[0], CultureInfo.InvariantCulture), one => one[1]);
            string measure = string.Concat(Enumerable.Range(0, 384).Select(line => $"{written.GetValueOrDefault(line, "0")}{(line == 0 ? 1 : 0)}00\n"));

            Assert.That(string.Join("|", Lines(Steps("0", "0=125", "", measure)).Where(line => line != "0 1 tap")), Is.EqualTo(expected));
        }

        // Etterna keeps one stop for a row, here row 96: the one of the latest beat, or the later in the file. A stop before
        // the first beat moves the whole song, so the notes stay the same distances apart.
        [TestCase("2=2,2=1")]
        [TestCase("2=0.5,2=1")]
        [TestCase("2.001=1,2=2")]
        [TestCase("1.999=1.5,2=2,2.004=1")]
        [TestCase("2=1,-1=4,-0.001=3")]
        public void OfSeveralStopsOnOneBeatOfAStepManiaChartTheLastCounts(string stops)
        {
            Assert.That(Starts(Steps("0", "0=125", stops, "1000\n0100\n0010\n0001\n")), Is.EqualTo(new long[] { 0, 4_800_000, 9_600_000, 24_400_000 }));
        }

        [TestCase("0=250,0=125,-0.001=60")]
        [TestCase("0=125,2.001=125,2=60")]
        [TestCase("0.01=125")]
        public void OfSeveralTemposOnOneBeatOfAStepManiaChartTheLastCounts(string tempos)
        {
            Assert.That(Starts(Steps("0", tempos, "", "1000\n0100\n0010\n0001\n")), Is.EqualTo(new long[] { 0, 4_800_000, 9_600_000, 14_400_000 }));
        }

        // 128 BPM, written 80 in hexadecimal. A note on every 192nd of a measure: some fall half way between two ticks, on a
        // beat that is no binary fraction.
        private (string Text, long First) Measures(int firstMeasure, string everyMeasure) => Read("chart.bms",
            "#TITLE Song\n#ARTIST Artist\n#BPM 128\n#STOP01 24\n#00211:01\n" + string.Concat(Enumerable.Range(firstMeasure, 16).Select(measure =>
                string.Create(CultureInfo.InvariantCulture, $"#{measure:000}12:{string.Concat(Enumerable.Repeat("01", 192))}\n")
                + everyMeasure.Replace("MMM", measure.ToString("000", CultureInfo.InvariantCulture)))));

        [Test]
        public void ATempoABmsChartStatesAgainKeepsItsNotes()
        {
            Assert.That(Measures(3, "#MMM03:808080\n"), Is.EqualTo(Measures(3, "")));
            Assert.That(Measures(3, "#MMM03:808080\n#MMM09:0001\n"), Is.EqualTo(Measures(3, "#MMM09:0001\n")));
        }

        // The first note stays in measure 2, and a measure is a whole number of ticks long.
        [Test]
        public void MeasuresLaterInABmsChartKeepTheirNotes()
        {
            long[] early = Starts(Measures(3, ""))[1..], late = Starts(Measures(40, ""))[1..];

            Assert.That(early, Has.Length.EqualTo(16 * 192));
            Assert.That(late, Is.EqualTo(early.Select(start => start + 37 * 18_750_000)));
        }

        // 120 BPM and 240 BPM. The chart states the one that counts once more on up to 20 beats of the next measure.
        [TestCase("#00103:78\n#00108:01\n", "08:01", 2_500_000)]
        [TestCase("#00108:01\n#00103:78\n", "03:78", 5_000_000)]
        public void OfTwoTemposOnOneBeatOfABmsChartTheLaterCountsHoweverManyItStates(string both, string later, long beat)
        {
            string Chart(string more) => $"#TITLE Song\n#ARTIST Artist\n#BPM 120\n#BPM01 240\n{more}{both}#00111:01010101\n";
            string[] parts = later.Split(':');

            var once = Read("chart.bms", Chart(""));

            Assert.That(Starts(once), Is.EqualTo(new[] { 0, beat, 2 * beat, 3 * beat }));
            Assert.That(Read("chart.bms", Chart("#00003:78\n")), Is.EqualTo(once));
            for (int again = 1; again <= 20; again++)
                Assert.That(Read("chart.bms", Chart($"#002{parts[0]}:{string.Concat(Enumerable.Repeat(parts[1], again))}\n")), Is.EqualTo(once), $"{again} more");
        }

        // A measure that is over at once, as charts use it to play with the measure lines.
        [TestCase("0.000000000001")]
        [TestCase("0.0000000000004")]
        [TestCase("1e-300")]
        public void AVeryShortMeasureOfABmsChartDoesNotBecomeAWholeOne(string length)
        {
            var chart = Read("chart.bms", $"#TITLE Song\n#ARTIST Artist\n#BPM 120\n#00002:{length}\n#00012:01\n#00111:0101\n");

            Assert.That(Starts(chart), Is.EqualTo(new long[] { 0, 0, 10_000_000 }));
        }

        [TestCase("0")]
        [TestCase("-0.5")]
        [TestCase("1024.5")]
        [TestCase("long")]
        public void AMeasureOfABmsChartWithoutAUsableLengthIsAWholeOne(string length)
        {
            var chart = Read("chart.bms", $"#TITLE Song\n#ARTIST Artist\n#BPM 120\n#00002:{length}\n#00012:01\n#00111:0101\n");

            Assert.That(Starts(chart), Is.EqualTo(new long[] { 0, 20_000_000, 30_000_000 }));
        }
    }
}
