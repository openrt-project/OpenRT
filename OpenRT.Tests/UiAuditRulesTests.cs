using Newtonsoft.Json.Linq;
using OpenRT.UI.Audit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiAuditRulesTests
    {
        [Test]
        public void TheShippedRulesHoldTheOperatorsThresholds()
        {
            var rules = UiAuditRules.Default;

            Assert.That(rules.TextSize.FailBelowFontSize.Value, Is.EqualTo(14));
            Assert.That(rules.TextSize.WarnBelowBodyHeight.Value, Is.EqualTo(18));
            Assert.That(rules.TextContrast.NormalText.Value, Is.EqualTo(4.5));
            Assert.That(rules.TextContrast.LargeText.Value, Is.EqualTo(3));
            Assert.That(rules.TextContrast.InactiveText.Value, Is.EqualTo(3));
            Assert.That(rules.TextContrast.LargeTextBodyHeight.Value, Is.EqualTo(36));
        }

        [Test]
        public void EveryThresholdNamesItsSource()
        {
            var rules = UiAuditRules.Default;

            Assert.That(rules.Describe(), Is.Not.Empty);
            Assert.That(rules.Describe().Select(l => l.Source), Has.All.Not.Empty);
        }

        [Test]
        public void ImpactNamesStandForThreeSevenAndTen()
        {
            var rules = UiAuditRules.Default;

            Assert.That(rules.ImpactScale["low"], Is.EqualTo(3));
            Assert.That(rules.ImpactScale["medium"], Is.EqualTo(7));
            Assert.That(rules.ImpactScale["high"], Is.EqualTo(10));
            Assert.That(rules.Weight(rules.TextContrast.Audit), Is.EqualTo(7));
            Assert.That(rules.Weight(rules.TextSize.Audit), Is.EqualTo(7));
        }

        [Test]
        public void PerformanceIsDeclaredButNotMeasured()
        {
            var performance = UiAuditRules.Default.Categories.Single(c => c.Id == "performance");

            Assert.That(performance.Measured, Is.False);
        }

        [Test]
        public void CutTextWarnsInDropdownsRowLabelsAndButtons()
        {
            Assert.That(UiAuditRules.Default.CutText.WarnRoles, Is.EquivalentTo(new[] { UiTextRole.DropdownValue, UiTextRole.RowLabel, UiTextRole.Button }));
        }

        [Test]
        public void AnImpactTheScaleDoesNotDefineIsRejected()
        {
            string json = File.ReadAllText(UiAuditRules.DefaultPath).Replace("\"impact\": \"low\"", "\"impact\": \"huge\"");

            var ex = Assert.Throws<InvalidDataException>(() => UiAuditRules.Parse(json));

            Assert.That(ex!.Message, Does.StartWith("ERR_UI_AUDIT_RULES_INVALID"));
        }

        [Test]
        public void AnUnknownPropertyIsRejectedSoATypoCannotHideAThreshold()
        {
            string json = File.ReadAllText(UiAuditRules.DefaultPath).Replace("\"failBelowFontSize\"", "\"failBelowFontSzie\"");

            Assert.Throws<InvalidDataException>(() => UiAuditRules.Parse(json));
        }

        private static string Mutated(Action<JObject> change)
        {
            var json = JObject.Parse(File.ReadAllText(UiAuditRules.DefaultPath));
            change(json);
            return json.ToString();
        }

        private static void AssertRejected(string json)
        {
            var ex = Assert.Throws<InvalidDataException>(() => UiAuditRules.Parse(json));
            Assert.That(ex!.Message, Does.StartWith("ERR_UI_AUDIT_RULES_INVALID"));
        }

        [TestCase("textSize", "failBelowFontSize")]
        [TestCase("textSize", "warnBelowBodyHeight")]
        [TestCase("textContrast", "normalText")]
        [TestCase("textContrast", "largeText")]
        [TestCase("textContrast", "largeTextBodyHeight")]
        [TestCase("textContrast", "inactiveText")]
        public void ALeftOutThresholdIsRejected(string block, string threshold)
        {
            AssertRejected(Mutated(json => ((JObject)json[block]!).Remove(threshold)));
        }

        [TestCase("textSize")]
        [TestCase("textContrast")]
        [TestCase("cutText")]
        [TestCase("impactScale")]
        [TestCase("categories")]
        public void ALeftOutAuditBlockIsRejected(string block)
        {
            AssertRejected(Mutated(json => json.Remove(block)));
        }

        [TestCase("textSize", "audit")]
        [TestCase("cutText", "warnRoles")]
        [TestCase("cutText", "source")]
        public void ALeftOutPartOfABlockIsRejected(string block, string part)
        {
            AssertRejected(Mutated(json => ((JObject)json[block]!).Remove(part)));
        }

        [Test]
        public void AnAuditWithoutAnIdOrScoredSeveritiesIsRejected()
        {
            AssertRejected(Mutated(json => ((JObject)json["textSize"]!["audit"]!).Remove("id")));
            AssertRejected(Mutated(json => ((JObject)json["textSize"]!["audit"]!).Remove("scoredSeverities")));
            AssertRejected(Mutated(json => ((JObject)json["textSize"]!["audit"]!).Remove("impact")));
        }

        [Test]
        public void AnAuditWithNoScoredSeveritiesIsRejectedBecauseItCouldNeverFail()
        {
            AssertRejected(Mutated(json => json["textSize"]!["audit"]!["scoredSeverities"] = new JArray()));
        }

        [Test]
        public void ARulesFileWithoutAVersionIsRejected()
        {
            AssertRejected(Mutated(json => json.Remove("version")));
        }

        [Test]
        public void AThresholdWithoutAValueIsRejectedInsteadOfBecomingZero()
        {
            AssertRejected(Mutated(json => ((JObject)json["textSize"]!["failBelowFontSize"]!).Remove("value")));
        }

        [Test]
        public void AThresholdOfZeroOrLessIsRejected()
        {
            AssertRejected(Mutated(json => json["textSize"]!["failBelowFontSize"]!["value"] = 0));
            AssertRejected(Mutated(json => json["textContrast"]!["normalText"]!["value"] = -4.5));
        }

        [Test]
        public void AThresholdWithoutASourceOrUnitIsRejected()
        {
            AssertRejected(Mutated(json => ((JObject)json["textContrast"]!["normalText"]!).Remove("source")));
            AssertRejected(Mutated(json => ((JObject)json["textContrast"]!["normalText"]!).Remove("unit")));
        }

        [Test]
        public void TwoAuditsWithTheSameIdAreRejected()
        {
            AssertRejected(Mutated(json => json["cutText"]!["audit"]!["id"] = "text-size"));
        }

        [Test]
        public void ARulesFileWithNothingInItIsRejected()
        {
            AssertRejected("{}");
            AssertRejected("null");
        }

        [Test]
        public void ARulesFileThatIsNotThereIsReportedWithTheErrorCode()
        {
            var ex = Assert.Throws<InvalidDataException>(() => UiAuditRules.Load(Path.Combine(Path.GetTempPath(), "openrt-no-such-rules.json")));

            Assert.That(ex!.Message, Does.StartWith("ERR_UI_AUDIT_RULES_INVALID"));
        }
    }
}
