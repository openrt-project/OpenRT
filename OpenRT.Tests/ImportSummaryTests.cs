using System.Linq;
using Newtonsoft.Json.Linq;
using OpenRT.Configuration;
using OpenRT.Framework.Graphics;
using OpenRT.Localization;
using OpenRT.Tests.Localization;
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

            Assert.That(summary.Counts.Select(c => c.Label), Is.EqualTo(new[]
            {
                Texts.Import.ResultTaken(), Texts.Import.ResultReshaped(), Texts.Import.ResultSkipped(),
                Texts.Import.ResultRejected(), Texts.Import.ResultAbsent(), Texts.Import.ResultUnsaved()
            }));
            Assert.That(summary.Tallies.Single(t => t.Kind == ImportOutcome.Invalid).Count, Is.EqualTo(1), "a volume of 500 is out of range");
            Assert.That(summary.Tallies.Single(t => t.Kind == ImportOutcome.Missing).Count, Is.EqualTo(0));
            Assert.That(summary.Counts.Sum(c => c.Count), Is.EqualTo(summary.Entries.Count));
            Assert.That(summary.Failed, Is.False);
            Assert.That(summary.Headline, Is.EqualTo(Texts.Import.SettingsReadFinished()));
        }

        [Test]
        public void EntriesKeepTheReportsOrderPathsAndDetails()
        {
            var report = RtSettingsImport.Parse(Export).Report;
            var summary = ImportSummary.Of(report);

            Assert.That(summary.Entries.Select(e => e.Path), Is.EqualTo(report.Entries.Select(e => e.Path)));
            var approach = summary.Entries.Single(e => e.Path == "visual.approachRate");
            Assert.That(approach.Kind, Is.EqualTo(ImportOutcome.Converted));
            Assert.That(approach.Outcome, Is.EqualTo(Texts.Import.ResultReshaped()));
            Assert.That(approach.Detail, Is.EqualTo(Texts.Import.DetailSecondsChange("0.42", "420")));
        }

        [Test]
        public void ALineIsWordedFromItsNoteAndItsValues()
        {
            var change = new ImportDetail(ImportNote.PixelsLimited) { From = "500", To = "120", Min = "12", Max = "120" };
            var report = new ImportReport(new[]
            {
                new ImportReportEntry("a", ImportOutcome.Applied, null, ImportDetail.None),
                new ImportReportEntry("b", ImportOutcome.Converted, null, new ImportDetail(ImportNote.SessionOnly) { Also = change }),
                new ImportReportEntry("c", ImportOutcome.Converted, null,
                    new ImportDetail(ImportNote.BlankLabels) { Count = 2, Also = ImportNote.NumberrowDropped })
            });

            var entries = ImportSummary.Of(report).Entries;

            Assert.That(entries.Select(e => e.Detail), Is.EqualTo(new[]
            {
                "",
                Texts.Import.DetailSessionAfterChange(Texts.Import.DetailPixelsLimited("500", "120", "12", "120")),
                $"{Texts.Import.DetailBlankLabels(2)}; {Texts.Import.DetailNumberrowDropped()}"
            }));
        }

        [Test]
        public void EveryNoteAndOutcomeHasWords()
        {
            foreach (var note in Enum.GetValues<ImportNote>().Where(n => n != ImportNote.None))
                Assert.That(ImportWords.Detail(note), Is.Not.Empty.And.Not.StartWith(TextSet.OpenMark.ToString()), note.ToString());
            foreach (var outcome in Enum.GetValues<ImportOutcome>())
                Assert.That(ImportWords.Outcome(outcome), Is.Not.Empty.And.Not.StartWith(TextSet.OpenMark.ToString()), outcome.ToString());
        }

        [Test]
        public void AReportShownAlreadyTakesNewWords()
        {
            var summary = ImportSummary.NotAnExport();
            string before = summary.Headline;
            using var folder = new TextFolder();
            folder.Write("en", "import", "import-settings-file-unrecognized = Another headline\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            Assert.That(summary.Headline, Is.EqualTo("Another headline").And.Not.EqualTo(before));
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
            Assert.That(summary.Headline, Is.EqualTo(Texts.Import.SettingsFileUnrecognized()));
            Assert.That(summary.Counts, Is.Empty);
            Assert.That(summary.Entries, Is.Empty);
        }

        [Test]
        public void EachLineNamesItsSettingInAPlayersWords()
        {
            var entries = ImportSummary.Of(RtSettingsImport.Parse(Export).Report).Entries;

            Assert.That(entries.Single(e => e.Path == "visual.approachRate").Name, Is.EqualTo(Texts.Settings.ImportedNoteLeadTime()));
            Assert.That(entries.Single(e => e.Path == "audio.onlineOffsets").Name, Is.EqualTo("Online offsets"));
            Assert.That(entries.Single(e => e.Path == "game.madeUpSetting").Name, Is.EqualTo("game.madeUpSetting"), "nothing is known about it");
        }

        private static string[] NotesOf(string skinJson) => SkinImportSummary.Notes(JObject.Parse(skinJson)).ToArray();

        [Test]
        public void ASkinThatIsUsedWholeHasNoNotes()
        {
            Assert.That(NotesOf("""{ "name": "Plain", "keys": {}, "colors": { "keyColor": "#101010", "keyColors": { "a": "#101010" }, "border": "rgb(1, 2, 3)", "label": { "r": 1, "g": 2, "b": 3, "a": 1 }, "simultaneousNoteColor": "#FFFFFF", "simultaneousNoteGlowColor": "#ffffff" } }"""), Is.Empty);
            Assert.That(NotesOf("""{ "colors": { "keyColors": { "a": "#AA0000" } } }"""), Is.Empty, "without one color for all keys the single-key colors are drawn");
        }

        [Test]
        public void ASkinsPicturesAndSoundsAreNamedAsNotShown()
        {
            Assert.That(NotesOf("""{ "keys": { "key-a": "a.png" }, "judgments": { "perfect": "p.png" }, "hitsounds": { "soft-hitclap": "c.wav" } }"""),
                Is.EqualTo(new[]
                {
                    Texts.Import.SkinFilesUnused(Texts.Import.ListLastPair(
                        $"{Texts.Import.SkinPartKeys()}, {Texts.Import.SkinPartJudgments()}", Texts.Import.SkinPartAudio()))
                }));
            Assert.That(NotesOf("""{ "sounds": { "burstsound": "b.ogg" } }"""),
                Is.EqualTo(new[] { Texts.Import.SkinFilesUnused(Texts.Import.SkinPartAudio()) }));
        }

        private static string Said(string note) => note switch
        {
            nameof(Texts.Import.SkinHoverUnused) => Texts.Import.SkinHoverUnused(),
            nameof(Texts.Import.SkinSingleColorsUnused) => Texts.Import.SkinSingleColorsUnused(),
            nameof(Texts.Import.SkinChordGlowUnused) => Texts.Import.SkinChordGlowUnused(),
            nameof(Texts.Import.SkinColorsUnreadable) => Texts.Import.SkinColorsUnreadable(),
            _ => throw new ArgumentException("ERR_TEST_NOTE_UNKNOWN", nameof(note))
        };

        [TestCase("""{ "keyHoverColors": { "a": "#AA0000" } }""", nameof(Texts.Import.SkinHoverUnused))]
        [TestCase("""{ "keyColor": "#101010", "keyColors": { "a": "#AA0000" } }""", nameof(Texts.Import.SkinSingleColorsUnused))]
        [TestCase("""{ "keyColor": "#101010", "keyBorderColors": { "a": "#101010" } }""", nameof(Texts.Import.SkinSingleColorsUnused))]
        [TestCase("""{ "simultaneousNoteColor": "#FFFFFF", "simultaneousNoteGlowColor": "#FF0000" }""", nameof(Texts.Import.SkinChordGlowUnused))]
        [TestCase("""{ "label": "tomato" }""", nameof(Texts.Import.SkinColorsUnreadable))]
        [TestCase("""{ "keyColors": { "a": "#AAAA" } }""", nameof(Texts.Import.SkinColorsUnreadable))]
        public void AColorOpenRtDoesNotUseIsNamed(string colors, string note)
        {
            Assert.That(NotesOf($$"""{ "colors": {{colors}} }"""), Is.EqualTo(new[] { Said(note) }));
        }

        [TestCase("""{ "simultaneousNoteColor": "#FFFFFF", "simultaneousNoteGlowColor": { "r": null } }""")]
        [TestCase("""{ "simultaneousNoteColor": "#FFFFFF", "simultaneousNoteGlowColor": { "r": "x" } }""")]
        [TestCase("""{ "simultaneousNoteColor": { "a": [] }, "simultaneousNoteGlowColor": "#FFFFFF" }""")]
        [TestCase("""{ "keyColor": { "r": null }, "keyColors": { "a": { "g": "x" } } }""")]
        public void ADamagedColorIsNamedAndDoesNotStopTheImport(string colors)
        {
            Assert.That(NotesOf($$"""{ "colors": {{colors}} }"""), Does.Contain(Texts.Import.SkinColorsUnreadable()));
        }

        [TestCase("""{ "r": null }""")]
        [TestCase("""{ "r": "x" }""")]
        [TestCase("""{ "r": 1, "g": 2, "b": 3, "a": {} }""")]
        public void ADamagedColorDrawsAsItsFallback(string color)
        {
            var fallback = Colour4.FromHex("#123456");

            Assert.That(Colour4.FromObject(JObject.Parse(color), fallback), Is.EqualTo(fallback));
            Assert.That(Colour4.FromObject(System.Text.Json.JsonDocument.Parse(color).RootElement, fallback), Is.EqualTo(fallback));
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
