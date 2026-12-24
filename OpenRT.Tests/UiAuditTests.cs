using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiAuditTests
    {
        private static readonly UiAuditRules Rules = UiAuditRules.Default;
        private static readonly TextLayout Layout = new();
        private static readonly Colour4 White = Colour4.White;
        private static readonly Colour4 Black = Colour4.Black;

        /// <summary>A recorded text at <paramref name="size"/>, with its body height measured from Inter as the game measures it.</summary>
        internal static UiTextRecord Text(string text = "Hello", float size = 20f, Colour4? colour = null, UiBackground? background = null,
            bool inactive = false, bool cut = false, UiTextRole role = UiTextRole.Text, FontWeight weight = FontWeight.Regular) =>
            new(text, new RectangleF(100, 100, 80, size * 1.2f), size, FontFace.Text, weight, Layout.BodyHeight(size, FontFace.Text, weight),
                colour ?? Black, background ?? UiBackground.Flat(White), inactive, cut, cut ? text + " and more" : null, role);

        private static List<UiFinding> SizeFindings(params UiTextRecord[] texts)
        {
            var findings = new List<UiFinding>();
            UiAudits.TextSize(texts, Rules.TextSize, findings);
            return findings;
        }

        // ---------------------------------------------------------------- text size

        [Test]
        public void AFontUnderFourteenPixelsFails()
        {
            var findings = SizeFindings(Text(size: 13.9f));

            Assert.That(findings, Has.Count.EqualTo(1));
            Assert.That(findings[0].Severity, Is.EqualTo(UiSeverity.Fail));
            Assert.That(findings[0].Measured, Is.EqualTo(13.9).Within(1e-4));
            Assert.That(findings[0].Threshold, Is.EqualTo(14));
        }

        [Test]
        public void AFourteenPixelFontDoesNotFailButItsLettersAreUnderTheRecommendedBodyHeight()
        {
            var findings = SizeFindings(Text(size: 14f));

            Assert.That(findings, Has.Count.EqualTo(1));
            Assert.That(findings[0].Severity, Is.EqualTo(UiSeverity.Warn));
            Assert.That(findings[0].Measured, Is.EqualTo(13.7).Within(0.1));
            Assert.That(findings[0].Threshold, Is.EqualTo(18));
        }

        [Test]
        public void TheBodyHeightWarnedAboutIsTheOneMeasuredFromTheFontNotTheFontSize()
        {
            var text = Text(size: 16f);

            var finding = SizeFindings(text).Single();

            Assert.That(finding.Measured, Is.EqualTo(Layout.BodyHeight(16f)).Within(1e-3));
            Assert.That(finding.Measured, Is.Not.EqualTo(16.0).Within(0.1));
        }

        [Test]
        public void AFontWhoseBodyReachesEighteenPixelsHasNoFinding()
        {
            float perPixel = Layout.BodyHeight(1f);
            float reaches = 18f / perPixel + 0.05f;

            Assert.That(SizeFindings(Text(size: reaches)), Is.Empty);
        }

        [Test]
        public void AFontJustUnderTheSizeThatReachesEighteenPixelsWarns()
        {
            float perPixel = Layout.BodyHeight(1f);
            float almost = 18f / perPixel - 0.05f;

            var findings = SizeFindings(Text(size: almost));

            Assert.That(findings.Single().Severity, Is.EqualTo(UiSeverity.Warn));
        }

        [Test]
        public void ATextThatFailsTheSizeIsNotAlsoWarnedAbout()
        {
            Assert.That(SizeFindings(Text(size: 12f)).Select(f => f.Severity), Is.EqualTo(new[] { UiSeverity.Fail }));
        }

        [Test]
        public void TheSizeTallyCountsEveryTextAndEachSeverity()
        {
            var findings = new List<UiFinding>();
            var tally = UiAudits.TextSize(new[] { Text(size: 12f), Text(size: 15f), Text(size: 15f), Text(size: 24f) }, Rules.TextSize, findings);

            Assert.That((tally.Checked, tally.Fail, tally.Warn), Is.EqualTo((4, 1, 2)));
        }

        // ---------------------------------------------------------------- text contrast

        private static (UiAuditTally Tally, List<UiFinding> Findings) Contrast(params UiTextRecord[] texts)
        {
            var findings = new List<UiFinding>();
            var tally = UiAudits.TextContrast(texts, Rules.TextContrast, findings);
            return (tally, findings);
        }

        private static readonly Colour4 Grey767676 = new((byte)0x76, (byte)0x76, (byte)0x76);
        private static readonly Colour4 Grey777777 = new((byte)0x77, (byte)0x77, (byte)0x77);

        [Test]
        public void NormalTextAtJustOverFourPointFiveToOnePasses()
        {
            // #767676 on white is the lightest grey that reaches 4.5:1.
            var (tally, findings) = Contrast(Text(colour: Grey767676));

            Assert.That(findings, Is.Empty);
            Assert.That((tally.Checked, tally.Fail), Is.EqualTo((1, 0)));
        }

        [Test]
        public void NormalTextJustUnderFourPointFiveToOneFails()
        {
            var (_, findings) = Contrast(Text(colour: Grey777777));

            Assert.That(findings, Has.Count.EqualTo(1));
            Assert.That(findings[0].Severity, Is.EqualTo(UiSeverity.Fail));
            Assert.That(findings[0].Threshold, Is.EqualTo(4.5));
            Assert.That(findings[0].Measured, Is.EqualTo(UiColourMath.ContrastRatio(Grey777777, White)).Within(0.01));
            Assert.That(findings[0].Group, Does.Contain("normal text"));
        }

        [Test]
        public void TranslucentTextIsJudgedAsItLooksOverTheOpaqueFillBehindIt()
        {
            // The recorder hands the audit the colour the viewer sees; black at 50% over white is mid grey, about 3.9:1.
            var drawn = new Colour4(0f, 0f, 0f, 0.5f);
            var seen = UiPainter.Over(drawn, White);
            double expected = UiColourMath.ContrastRatio(drawn, White);

            var (_, findings) = Contrast(Text(colour: seen));

            Assert.That(expected, Is.LessThan(4.5));
            Assert.That(findings.Single().Measured, Is.EqualTo(expected).Within(0.01));
        }

        [Test]
        public void TranslucentTextOverAnOpaqueFillIsJudgedByItsCompositedColourNotTheBareOne()
        {
            // Bare white on near black is far above 4.5:1; at 25% it shows as a dark grey and fails.
            var drawn = new Colour4(1f, 1f, 1f, 0.25f);
            var fill = new Colour4(0.1f, 0.1f, 0.1f, 1f);
            var recorder = new UiTextRecorder();
            recorder.Begin();
            recorder.NoteFill(new RectangleF(0, 0, 1920, 1080), fill);
            var glyph = UiTextRecorderTests.Glyph();
            recorder.NoteLine(glyph, "Dim", 20f, FontFace.Text, FontWeight.Regular, 19.6f);
            recorder.NoteDraw(glyph, 100, 100, drawn);

            var record = recorder.End().Single();
            var (_, findings) = Contrast(record);

            Assert.That(UiColourMath.ContrastRatio(Colour4.White, fill), Is.GreaterThan(4.5));
            Assert.That(record.Background.Colour.R, Is.EqualTo(0.1f).Within(1e-4));
            Assert.That(record.Colour.A, Is.EqualTo(1f));
            Assert.That(findings.Single().Measured, Is.EqualTo(UiColourMath.ContrastRatio(drawn, fill)).Within(0.01));
        }

        [Test]
        public void LargeTextNeedsOnlyThreeToOne()
        {
            // A 40 px font has a body height over 36 px.
            var large = Text(size: 40f, colour: Grey777777);

            var (tally, findings) = Contrast(large);

            Assert.That(large.BodyHeight, Is.GreaterThanOrEqualTo(36f));
            Assert.That(findings, Is.Empty);
            Assert.That(tally.Fail, Is.EqualTo(0));
        }

        [Test]
        public void TextJustUnderTheLargeBodyHeightStillNeedsFourPointFive()
        {
            float perPixel = Layout.BodyHeight(1f);
            float notLarge = 36f / perPixel - 0.1f;

            var (_, findings) = Contrast(Text(size: notLarge, colour: Grey777777));

            Assert.That(findings.Single().Threshold, Is.EqualTo(4.5));
        }

        [Test]
        public void LargeTextStillFailsBelowThreeToOne()
        {
            var (_, findings) = Contrast(Text(size: 40f, colour: new Colour4((byte)0xA0, (byte)0xA0, (byte)0xA0)));

            Assert.That(findings.Single().Threshold, Is.EqualTo(3));
            Assert.That(findings.Single().Group, Does.Contain("large text"));
        }

        [Test]
        public void InactiveTextNeedsOnlyThreeToOne()
        {
            var (_, passes) = Contrast(Text(colour: Grey777777, inactive: true));
            var (_, fails) = Contrast(Text(colour: new Colour4((byte)0xA0, (byte)0xA0, (byte)0xA0), inactive: true));

            Assert.That(passes, Is.Empty);
            Assert.That(fails.Single().Threshold, Is.EqualTo(3));
            Assert.That(fails.Single().Group, Does.Contain("inactive text"));
        }

        [TestCase(UiBackgroundKind.Image)]
        [TestCase(UiBackgroundKind.Gradient)]
        [TestCase(UiBackgroundKind.Unknown)]
        public void TextOnABackgroundThatIsNotFlatIsListedAsNotChecked(UiBackgroundKind kind)
        {
            // White on white would fail on any flat background; here nothing is judged.
            var text = Text(colour: White, background: new UiBackground(kind, Colour4.Transparent));

            var (tally, findings) = Contrast(text);

            Assert.That(tally.Checked, Is.EqualTo(0));
            Assert.That(tally.NotChecked, Is.EqualTo(1));
            Assert.That(tally.Fail, Is.EqualTo(0));
            Assert.That(findings.Single().Severity, Is.EqualTo(UiSeverity.NotChecked));
            Assert.That(findings.Single().Group, Does.Contain(kind.ToString().ToLowerInvariant()));
        }

        [Test]
        public void TextBehindAnOverlayIsNotCheckedAndNamesThatAsTheReason()
        {
            // Dark on dark would fail on any flat background; behind an overlay it is not judged.
            var text = Text(colour: Black, background: UiBackground.BehindOverlay);

            var (tally, findings) = Contrast(text);

            Assert.That((tally.Checked, tally.Fail, tally.NotChecked), Is.EqualTo((0, 0, 1)));
            Assert.That(findings.Single().Severity, Is.EqualTo(UiSeverity.NotChecked));
            Assert.That(findings.Single().Group, Is.EqualTo("behind an overlay"));
        }

        [Test]
        public void DimmedInPlaceTextKeepsTheThreeToOneRuleButBehindAnOverlayItDoesNot()
        {
            var dim = new Colour4((byte)0xA0, (byte)0xA0, (byte)0xA0);

            var (_, inPlace) = Contrast(Text(colour: dim, inactive: true));
            var (_, behind) = Contrast(Text(colour: dim, inactive: true, background: UiBackground.BehindOverlay));

            Assert.That(inPlace.Single().Severity, Is.EqualTo(UiSeverity.Fail));
            Assert.That(behind.Single().Severity, Is.EqualTo(UiSeverity.NotChecked));
        }

        [Test]
        public void TextBehindAnOverlayIsSkippedByEveryAuditAndOnlyCountedAsNotChecked()
        {
            // Tiny, cut and low contrast: on its own screen each of these would be a finding.
            var covered = Text("Tiny", size: 12f, colour: Grey777777, cut: true, role: UiTextRole.DropdownValue, background: UiBackground.BehindOverlay);

            var shot = UiAudits.Run("01-modal", new[] { covered, Text("Fine", size: 24f) }, Rules);

            Assert.That(shot.TextCount, Is.EqualTo(2));
            Assert.That(shot.Audits.Single(t => t.AuditId == "text-size"), Has.Property("Checked").EqualTo(1).And.Property("Fail").EqualTo(0));
            Assert.That(shot.Audits.Single(t => t.AuditId == "cut-text"), Has.Property("Checked").EqualTo(1).And.Property("Warn").EqualTo(0));
            var contrast = shot.Audits.Single(t => t.AuditId == "text-contrast");
            Assert.That((contrast.Checked, contrast.Fail, contrast.NotChecked), Is.EqualTo((1, 0, 1)));
            Assert.That(shot.Findings.Select(f => (f.AuditId, f.Severity, f.Group)),
                Is.EqualTo(new[] { ("text-contrast", UiSeverity.NotChecked, "behind an overlay") }));
        }

        // ---------------------------------------------------------------- cut text

        private static (UiAuditTally Tally, List<UiFinding> Findings) Cut(params UiTextRecord[] texts)
        {
            var findings = new List<UiFinding>();
            var tally = UiAudits.CutText(texts, Rules.CutText, findings);
            return (tally, findings);
        }

        [Test]
        public void AUncutTextHasNoCutFinding()
        {
            var (tally, findings) = Cut(Text(), Text("Other"));

            Assert.That(findings, Is.Empty);
            Assert.That(tally.Checked, Is.EqualTo(2));
        }

        [Test]
        public void ACutButtonWithoutWordsIsOnlyInformationAndOneWithWordsWarns()
        {
            var open = Text("‹add so…", cut: true, role: UiTextRole.Button) with { Original = "‹add songs›" };

            var (tally, findings) = Cut(open, Text("Import so…", cut: true, role: UiTextRole.Button));

            Assert.That(findings.Select(f => f.Severity), Is.EqualTo(new[] { UiSeverity.Info, UiSeverity.Warn }));
            Assert.That((tally.Warn, tally.Info), Is.EqualTo((1, 1)));
        }

        [Test]
        public void ASongTitleCutInAListIsOnlyInformation()
        {
            var (tally, findings) = Cut(Text("Long title", cut: true, role: UiTextRole.Text));

            Assert.That(findings.Single().Severity, Is.EqualTo(UiSeverity.Info));
            Assert.That((tally.Warn, tally.Info), Is.EqualTo((0, 1)));
        }

        [TestCase(UiTextRole.DropdownValue)]
        [TestCase(UiTextRole.RowLabel)]
        [TestCase(UiTextRole.Button)]
        public void ATextCutInAControlIsAWarning(UiTextRole role)
        {
            var (tally, findings) = Cut(Text("Value", cut: true, role: role));

            Assert.That(findings.Single().Severity, Is.EqualTo(UiSeverity.Warn));
            Assert.That(tally.Warn, Is.EqualTo(1));
            Assert.That(findings.Single().Detail, Does.Contain("Value and more"));
        }

        // ---------------------------------------------------------------- scoring

        private static UiAuditTally Tally(string id, int checkedCount = 10, int fail = 0, int warn = 0, int info = 0, int notChecked = 0) =>
            new(id, checkedCount, fail, warn, info, notChecked);

        private static double? ScoreOf(IReadOnlyList<UiCategoryScore> scores, string category) => scores.Single(s => s.Category == category).Score;

        [Test]
        public void WhenEveryAuditPassesAccessibilityAndLayoutScoreOneHundred()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(100));
            Assert.That(ScoreOf(scores, "layout"), Is.EqualTo(100));
        }

        [Test]
        public void OneFailingElementFailsTheWholeAuditAndTheEqualWeightsHalveTheScore()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size", fail: 1), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(50));
        }

        [Test]
        public void ManyFailingElementsScoreTheSameAsOne()
        {
            var one = UiAudits.Score(Rules, new[] { Tally("text-size", fail: 1), Tally("text-contrast"), Tally("cut-text") });
            var many = UiAudits.Score(Rules, new[] { Tally("text-size", fail: 40), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(ScoreOf(many, "accessibility"), Is.EqualTo(ScoreOf(one, "accessibility")));
        }

        [Test]
        public void BothAccessibilityAuditsFailingScoreZero()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size", fail: 1), Tally("text-contrast", fail: 3), Tally("cut-text") });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(0));
        }

        [Test]
        public void WarningsInTextSizeDoNotChangeTheScore()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size", warn: 30), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(100));
        }

        [Test]
        public void AnAuditThatCheckedNothingLeavesTheAverageToTheOthers()
        {
            // Every text of the shot is over a picture, so contrast checked nothing: the category rests on text size alone.
            var passing = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast", checkedCount: 0, notChecked: 9), Tally("cut-text") });
            var failing = UiAudits.Score(Rules, new[] { Tally("text-size", fail: 1), Tally("text-contrast", checkedCount: 0, notChecked: 9), Tally("cut-text") });

            Assert.That(ScoreOf(passing, "accessibility"), Is.EqualTo(100));
            Assert.That(ScoreOf(failing, "accessibility"), Is.EqualTo(0));
        }

        [Test]
        public void ACategoryWithNothingCheckedHasNoScore()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size", checkedCount: 0), Tally("text-contrast", checkedCount: 0), Tally("cut-text", checkedCount: 0) });

            Assert.That(ScoreOf(scores, "accessibility"), Is.Null);
            Assert.That(ScoreOf(scores, "layout"), Is.Null);
        }

        [Test]
        public void ACutInAControlFailsLayoutButASongTitleCutDoesNot()
        {
            var control = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast"), Tally("cut-text", warn: 1) });
            var title = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast"), Tally("cut-text", info: 12) });

            Assert.That(ScoreOf(control, "layout"), Is.EqualTo(0));
            Assert.That(ScoreOf(title, "layout"), Is.EqualTo(100));
        }

        [Test]
        public void NotCheckedAndInformationNeverChangeAScore()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast", notChecked: 50), Tally("cut-text", info: 50) });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(100));
            Assert.That(ScoreOf(scores, "layout"), Is.EqualTo(100));
        }

        [Test]
        public void PerformanceHasASlotThatReadsNothing()
        {
            var scores = UiAudits.Score(Rules, new[] { Tally("text-size"), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(scores.Select(s => s.Category), Is.EqualTo(new[] { "accessibility", "layout", "performance" }));
            Assert.That(ScoreOf(scores, "performance"), Is.Null);
        }

        [Test]
        public void AuditWeightsFollowTheImpactScale()
        {
            // With contrast at weight 7 and text size lowered to 3, failing text size costs 30% of the category.
            var lighter = Rules with
            {
                TextSize = Rules.TextSize with { Audit = Rules.TextSize.Audit with { Impact = "low" } }
            };

            var scores = UiAudits.Score(lighter,new[] { Tally("text-size", fail: 1), Tally("text-contrast"), Tally("cut-text") });

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(70).Within(1e-9));
        }

        [Test]
        public void ARunScoreIsTheMeanOfTheShotsThatHaveOne()
        {
            UiShotAudit Shot(string name, double? accessibility) => new(name, 1, 0, new List<UiFinding>(), new List<UiAuditTally>(),
                new[] { new UiCategoryScore("accessibility", accessibility), new UiCategoryScore("layout", null), new UiCategoryScore("performance", null) });
            var run = new UiRunAudit(Rules, new[] { Shot("a", 100), Shot("b", 50), Shot("c", null) });

            var scores = UiAudits.RunScores(run);

            Assert.That(ScoreOf(scores, "accessibility"), Is.EqualTo(75));
            Assert.That(ScoreOf(scores, "layout"), Is.Null);
        }

        // ---------------------------------------------------------------- a whole shot

        [Test]
        public void ARunOverTheTextsOfAShotAuditsAndScoresThem()
        {
            var texts = new[]
            {
                Text("Title", size: 24f, colour: Black),
                Text("Tiny", size: 12f, colour: Black),
                Text("Faint", size: 20f, colour: Grey777777),
                Text("Over art", size: 20f, colour: White, background: UiBackground.Image),
                Text("Dropdown value", size: 20f, cut: true, role: UiTextRole.DropdownValue)
            };

            var shot = UiAudits.Run("01-test", texts, Rules);

            Assert.That(shot.TextCount, Is.EqualTo(5));
            Assert.That(shot.Audits.Single(t => t.AuditId == "text-size").Fail, Is.EqualTo(1));
            Assert.That(shot.Audits.Single(t => t.AuditId == "text-contrast"), Has.Property("Fail").EqualTo(1).And.Property("NotChecked").EqualTo(1));
            Assert.That(shot.Audits.Single(t => t.AuditId == "cut-text").Warn, Is.EqualTo(1));
            Assert.That(ScoreOf(shot.Scores, "accessibility"), Is.EqualTo(0));
            Assert.That(ScoreOf(shot.Scores, "layout"), Is.EqualTo(0));
        }

        [Test]
        public void AShotWithNoTextHasNoScores()
        {
            var shot = UiAudits.Run("02-empty", Array.Empty<UiTextRecord>(), Rules);

            Assert.That(shot.Scores.Select(s => s.Score), Is.All.Null);
        }

        [Test]
        public void TheWorstFindingsListNamesEachKindOfProblemOnceWithItsWorstCase()
        {
            // Two contrast failures with the same colours and different text are one problem.
            var grey = new Colour4((byte)0xA0, (byte)0xA0, (byte)0xA0);
            var shot = UiAudits.Run("a", new[] { Text("RR 10.1", colour: grey), Text("RR 20.2", colour: grey), Text("Tiny", size: 12f) }, Rules);

            var worst = UiAudits.Worst(new UiRunAudit(Rules, new[] { shot }), 10);

            Assert.That(worst.Select(w => w.Finding.AuditId), Is.EqualTo(new[] { "text-size", "text-contrast" }).Or.EqualTo(new[] { "text-contrast", "text-size" }));
            Assert.That(worst, Has.Count.EqualTo(2));
        }

        [Test]
        public void TheWorstFindingsListFailsBeforeWarningsAndSkipTheSameFindingInAnotherShot()
        {
            var a = UiAudits.Run("a", new[] { Text("Tiny", size: 12f), Text("Small", size: 15f) }, Rules);
            var b = UiAudits.Run("b", new[] { Text("Tiny", size: 12f) }, Rules);

            var worst = UiAudits.Worst(new UiRunAudit(Rules, new[] { a, b }), 10);

            Assert.That(worst.Select(w => w.Finding.Text), Is.EqualTo(new[] { "Tiny", "Small" }));
            Assert.That(worst[0].Shot, Is.EqualTo("a"));
        }
    }
}
