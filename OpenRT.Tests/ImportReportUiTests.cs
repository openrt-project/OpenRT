using System;
using System.IO;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>The report on a settings file, drawn on the settings page by the real renderer.</summary>
    [TestFixture]
    public class ImportReportUiTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-import-report-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void TheWordsAreChosenAsTheyAreDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var environment = SettingsScenes.Environment(skins, audio, canvas!.Shipped, () => GameMode.Typing);
            var page = new SettingsScreen(environment, () => { }, (_, _, _) => { });
            var report = new ImportReport(new[]
            {
                new ImportReportEntry("visual.approachRate", ImportOutcome.Converted, null,
                    new ImportDetail(ImportNote.SecondsChange) { From = "0.42", To = "420" })
            });
            page.ShowImportResult(ImportSummary.Of(report));
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = skins.InterfaceMode.Value });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            string Draw() => string.Join("\n", canvas.DrawAndRecord("import-report", r => page.Draw(r, theme, canvas.Images, chart)).Texts.Select(t => t.Text));

            string before = Draw();
            Assert.That(before, Does.Contain(Texts.Import.SettingsReadFinished()).And.Contain(Texts.Import.ResultReshaped())
                .And.Contain(Texts.Settings.ImportedNoteLeadTime()).And.Contain(Texts.Import.DetailSecondsChange("0.42", "420")));

            using var folder = new TextFolder();
            folder.Write("en", "import", "import-settings-read-finished = All read\nimport-result-reshaped = Reworked\n"
                + "import-detail-seconds-change = { $from } became { $to }\n");
            folder.Write("en", "settings", "settings-imported-note-lead-time = Lead time\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }));

            // The same page, which has drawn this report before.
            Assert.That(Draw(), Does.Contain("All read").And.Contain("Reworked").And.Contain("Lead time").And.Contain("0.42 became 420"));
        }
    }
}
