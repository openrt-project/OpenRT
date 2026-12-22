using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.UI.Audit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiAuditReportTests
    {
        private static readonly UiAuditRules Rules = UiAuditRules.Default;
        private static readonly DateTime Stamp = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);

        private static UiRunAudit Run()
        {
            var shots = new[]
            {
                UiAudits.Run("01-song-select-light", new[]
                {
                    UiAuditTests.Text("Title", size: 24f),
                    UiAuditTests.Text("<b>Tiny & small</b>", size: 12f),
                    UiAuditTests.Text("Over art", colour: Colour4.White, background: UiBackground.Image),
                    UiAuditTests.Text("Under a modal", background: UiBackground.BehindOverlay),
                    UiAuditTests.Text("Song", size: 20f, cut: true)
                }, Rules),
                UiAudits.Run("02-settings-dark", new[] { UiAuditTests.Text("Fine", size: 24f) }, Rules),
                UiAudits.Run("03-empty", Array.Empty<UiTextRecord>(), Rules)
            };
            return new UiRunAudit(Rules, shots);
        }

        // ---------------------------------------------------------------- json

        // Dates stay strings, so the stamp is read back as it was written.
        private static JObject RenderedJson()
        {
            using var reader = new JsonTextReader(new StringReader(UiAuditJson.Render(Run(), Stamp))) { DateParseHandling = DateParseHandling.None };
            return JObject.Load(reader);
        }

        [Test]
        public void TheJsonHoldsEveryShotWithItsScoresTalliesAndFindings()
        {
            var json = RenderedJson();

            Assert.That(json["version"]!.Value<int>(), Is.EqualTo(UiAuditJson.Version));
            Assert.That(json["generated"]!.Value<string>(), Is.EqualTo("2026-03-04T05:06:07.000Z"));
            var shots = (JArray)json["shots"]!;
            Assert.That(shots.Select(s => s["shot"]!.Value<string>()), Is.EqualTo(new[] { "01-song-select-light", "02-settings-dark", "03-empty" }));
            Assert.That(shots[0]["texts"]!.Value<int>(), Is.EqualTo(5));
            Assert.That(((JObject)shots[0]["scores"]!).Properties().Select(p => p.Name), Is.EqualTo(new[] { "accessibility", "layout", "performance" }));
            Assert.That(shots[0]["audits"]!.Select(a => a["audit"]!.Value<string>()), Is.EqualTo(new[] { "text-size", "text-contrast", "cut-text" }));
        }

        [Test]
        public void AFindingCarriesItsAuditSeverityTextBoxMeasureThresholdAndSource()
        {
            var json = RenderedJson();

            var tiny = json["shots"]![0]!["findings"]!.Single(f => f["audit"]!.Value<string>() == "text-size" && f["severity"]!.Value<string>() == "fail");

            Assert.That(tiny["text"]!.Value<string>(), Is.EqualTo("<b>Tiny & small</b>"));
            Assert.That(tiny["measured"]!.Value<double>(), Is.EqualTo(12));
            Assert.That(tiny["threshold"]!.Value<double>(), Is.EqualTo(14));
            Assert.That(tiny["unit"]!.Value<string>(), Is.EqualTo("px"));
            Assert.That(tiny["box"]!["x"]!.Value<double>(), Is.EqualTo(100));
            Assert.That(tiny["rule"]!.Value<string>(), Is.EqualTo("fail below font size"));
            Assert.That(tiny["source"], Is.Null, "the source is written once, with the rules");
            var rule = json["rules"]!.Single(r => r["id"]!.Value<string>() == "text-size")["thresholds"]!.Single(t => t["name"]!.Value<string>() == "fail below font size");
            Assert.That(rule["source"]!.Value<string>(), Is.Not.Empty);
        }

        [Test]
        public void TextsThatWereNotCheckedAreCountedPerReasonAndNotListed()
        {
            var json = RenderedJson();

            var shot = json["shots"]![0]!;
            Assert.That(shot["findings"]!.Select(f => f["severity"]!.Value<string>()), Has.None.EqualTo("notChecked"));
            var counts = shot["notChecked"]!.ToDictionary(n => n["reason"]!.Value<string>()!, n => n["count"]!.Value<int>());
            Assert.That(counts, Is.EqualTo(new Dictionary<string, int> { ["background: image"] = 1, ["behind an overlay"] = 1 }));
            Assert.That(json["shots"]![1]!["notChecked"], Is.Empty);
        }

        [Test]
        public void ScoresAreNumbersAndAMissingScoreIsNull()
        {
            var json = RenderedJson();

            Assert.That(json["shots"]![0]!["scores"]!["accessibility"]!.Value<double>(), Is.EqualTo(50));
            Assert.That(json["shots"]![1]!["scores"]!["accessibility"]!.Value<double>(), Is.EqualTo(100));
            Assert.That(json["shots"]![2]!["scores"]!["accessibility"]!.Type, Is.EqualTo(JTokenType.Null));
            Assert.That(json["run"]!["scores"]!["performance"]!.Type, Is.EqualTo(JTokenType.Null));
            Assert.That(json["run"]!["shots"]!.Value<int>(), Is.EqualTo(3));
        }

        [Test]
        public void TheJsonRepeatsTheRulesWithTheirSources()
        {
            var json = RenderedJson();

            var rules = (JArray)json["rules"]!;
            Assert.That(rules.Select(r => r["id"]!.Value<string>()), Is.EqualTo(new[] { "text-size", "text-contrast", "cut-text" }));
            Assert.That(rules.SelectMany(r => r["thresholds"]!).Select(t => t["source"]!.Value<string>()), Has.All.Not.Empty);
        }

        // ---------------------------------------------------------------- html

        [Test]
        public void ThePageListsEveryShot()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            foreach (string shot in new[] { "01-song-select-light", "02-settings-dark", "03-empty" })
            {
                Assert.That(html, Does.Contain($"href=\"#shot-{shot}\""), shot);
                Assert.That(html, Does.Contain($"id=\"shot-{shot}\""), shot);
            }
        }

        [Test]
        public void ThePageIsOneSelfContainedFileThatMakesNoRequests()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.StartWith("<!DOCTYPE html>"));
            Assert.That(html, Does.Contain("<meta charset=\"utf-8\">"));
            Assert.That(html, Does.Contain("<meta name=\"viewport\""));
            Assert.That(html, Does.Contain("<title>"));
            Assert.That(html, Does.Not.Contain("<script"));
            Assert.That(html, Does.Not.Contain("<link"));
            Assert.That(html, Does.Not.Contain("src="));
            Assert.That(html, Does.Not.Contain("@import"));
            Assert.That(html, Does.Not.Contain("url("));
            Assert.That(html, Does.Not.Contain("http://"));
        }

        [Test]
        public void ThePageFollowsTheSystemColourSchemeAndHasAPrintStylesheet()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.Contain("prefers-color-scheme: dark"));
            Assert.That(html, Does.Contain("@media print"));
            Assert.That(html, Does.Contain("system-ui"));
        }

        [Test]
        public void TextFromTheGameIsEscaped()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.Not.Contain("<b>Tiny"));
            Assert.That(html, Does.Contain("&lt;b&gt;Tiny &amp; small&lt;/b&gt;"));
        }

        [Test]
        public void ThePageShowsRunScoresWithAnUnmeasuredCategoryReadingNotMeasured()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.Contain("Performance (not measured yet)"));
            Assert.That(html, Does.Contain(">n/a<"));
        }

        [Test]
        public void AShotWithFindingsIsOpenSoAPrintoutCarriesThemAndOneWithNothingIsNot()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.Contain("<details id=\"shot-01-song-select-light\" open>"));
            Assert.That(html, Does.Contain("behind an overlay (1)"));
            Assert.That(html, Does.Contain("<details id=\"shot-02-settings-dark\">"));
        }

        [Test]
        public void ThePageNamesThresholdsAndTheirSources()
        {
            string html = UiAuditHtml.Render(Run(), Stamp);

            Assert.That(html, Does.Contain("Xbox Accessibility Guideline 101"));
            Assert.That(html, Does.Contain("WCAG 2.2"));
        }
    }
}
