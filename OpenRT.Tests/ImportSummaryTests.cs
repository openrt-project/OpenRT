using System.Linq;
using OpenRT.Configuration;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ImportSummaryTests
    {
        // An invented export: it has values the import applies, converts, ignores and drops.
        private const string Export = """
{
  "version": 1,
  "audio": { "masterVolume": 40, "hitsoundVolume": 500, "onlineOffsets": true },
  "keyboard": { "size": 1.2 },
  "visual": { "approachRate": 0.42 },
  "game": { "madeUpSetting": 1 }
}
""";

        [Test]
        public void EveryOutcomeIsCountedInOrderIncludingThoseWithNoEntries()
        {
            var summary = ImportSummary.Of(RtSettingsImport.Parse(Export).Report);

            Assert.That(summary.Counts.Select(c => c.Label), Is.EqualTo(new[] { "Applied", "Converted", "Ignored", "Invalid", "Missing", "Failed" }));
            Assert.That(summary.Counts.Single(c => c.Label == "Invalid").Count, Is.EqualTo(1), "a volume of 500 is out of range");
            Assert.That(summary.Counts.Single(c => c.Label == "Missing").Count, Is.EqualTo(0));
            Assert.That(summary.Counts.Sum(c => c.Count), Is.EqualTo(summary.Entries.Count));
            Assert.That(summary.Failed, Is.False);
            Assert.That(summary.Headline, Is.EqualTo("Import finished"));
        }

        [Test]
        public void EntriesKeepTheReportsOrderPathsAndDetails()
        {
            var report = RtSettingsImport.Parse(Export).Report;
            var summary = ImportSummary.Of(report);

            Assert.That(summary.Entries.Select(e => e.Path), Is.EqualTo(report.Entries.Select(e => e.Path)));
            var approach = summary.Entries.Single(e => e.Path == "visual.approachRate");
            Assert.That(approach.Kind, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(approach.Outcome, Is.EqualTo("Converted"));
            Assert.That(approach.Detail, Does.Contain("420 ms"));
        }

        [Test]
        public void AnIgnoredEntryWithoutADetailGivesItsReasonInWords()
        {
            var report = new ImportReport(new[]
            {
                new ImportReportEntry("a", ImportOutcome.Ignored, IgnoreReason.NotSupportedYet, ""),
                new ImportReportEntry("b", ImportOutcome.Ignored, IgnoreReason.OnlineOnly, "shared offsets"),
                new ImportReportEntry("c", ImportOutcome.Applied, null, "")
            });

            var entries = ImportSummary.Of(report).Entries;

            Assert.That(entries[0].Detail, Is.EqualTo("Not supported yet"));
            Assert.That(entries[1].Detail, Is.EqualTo("shared offsets"));
            Assert.That(entries[2].Detail, Is.EqualTo(""));
        }

        [Test]
        public void AnEmptyReportStillFinishesWithEveryCountAtZero()
        {
            var summary = ImportSummary.Of(ImportReport.Empty);

            Assert.That(summary.Counts, Has.Count.EqualTo(6));
            Assert.That(summary.Counts.All(c => c.Count == 0), Is.True);
            Assert.That(summary.Entries, Is.Empty);
        }

        [Test]
        public void AFileThatIsNotAnExportFailsWithoutCountsOrEntries()
        {
            var summary = ImportSummary.NotAnExport();

            Assert.That(summary.Failed, Is.True);
            Assert.That(summary.Headline, Is.EqualTo("This file is not a Rhythm Typer settings export"));
            Assert.That(summary.Counts, Is.Empty);
            Assert.That(summary.Entries, Is.Empty);
        }

        [TestCase("not json at all", "ERR_RT_IMPORT_NOT_JSON")]
        [TestCase("[1, 2]", "ERR_RT_IMPORT_NOT_AN_EXPORT")]
        public void ParseErrorsCarryTheCodesTheScreenTreatsAsNotAnExport(string text, string code)
        {
            var error = Assert.Throws<RtSettingsImportException>(() => RtSettingsImport.Parse(text));

            Assert.That(error!.Code, Is.EqualTo(code));
        }
    }
}
