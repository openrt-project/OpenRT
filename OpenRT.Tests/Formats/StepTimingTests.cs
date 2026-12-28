using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    /// <summary>The times Etterna gives the notes of a step chart, worked out by hand from its source.</summary>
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

        [TestCase("#BPMS:0=125\n#STOPS:2=1;", TestName = "a list without its end stops at the next line with a tag")]
        [TestCase("#CREDIT:somebody\n\n \t#BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag without its end does not take the tempos with it")]
        [TestCase("#CREDIT: #BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag that is empty up to the next one ends there")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1;\n#CREDIT:#BPMS:0=300;", TestName = "a # right behind a colon starts no tag")]
        [TestCase("#BPMS:0=125;\n#STOPS:2=1;\n#CREDIT:a #BPMS:0=300;", TestName = "a # behind other signs starts no tag")]
        [TestCase("#CREDIT;\n##BPMS:0=125;\n#STOPS:2=1;", TestName = "a tag without a value ends at its semicolon")]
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
    }
}
