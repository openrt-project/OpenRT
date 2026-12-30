using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// A note that is not hit is a miss under every ruleset, whatever its last tier says: worth nothing, the end of the combo,
    /// and a miss for the lamps.
    /// </summary>
    [TestFixture]
    public class OwnRulesetMissTests
    {
        private const int Notes = 12;

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static List<VsrgNoteEntry> Taps() =>
            Enumerable.Range(0, Notes).Select(i => new VsrgNoteEntry(i, (byte)(i % 4), NoteType.Tap, Ms(1000 + i * 500), Ms(1000 + i * 500))).ToList();

        private static VsrgJudgeConfig FourKeys() => new(keyCount: 4, ratePermille: 1000);

        private static CustomRulesetDefinition OwnRules(string kind)
        {
            switch (kind)
            {
                case "points, miss tier removed":
                    return CustomRulesetPresets.VsrgTimedOd(8.0).WithoutJudgement(5);
                case "curve, miss tier removed":
                    return CustomRulesetPresets.VsrgContinuous(4).WithoutJudgement(5);
                case "points, miss tier worth something":
                    var generous = CustomRulesetPresets.VsrgTimedOd(8.0).Clone("Generous");
                    generous.Judgements[5].BreaksCombo = false;
                    generous.Accuracy.PointsPerJudgement[5] = 100.0;
                    return generous;
                default:
                    var wide = CustomRulesetPresets.VsrgContinuous(4).Clone("Wide");
                    wide.Judgements[5].BreaksCombo = false;
                    // The curve of J4 gives something for an error of 40 ms, the widest this ruleset accepts.
                    for (int i = 0; i < 6; i++) wide.Judgements[i].TimingWindow = TimingWindowBounds.Symmetric(Math.Min(40.0, 10.0 * (i + 1)));
                    return wide;
            }
        }

        [Test]
        public void ANotePlayedByNobodyIsAMiss([Values(
            "points, miss tier removed", "curve, miss tier removed", "points, miss tier worth something", "curve, every tier with a window")] string kind)
        {
            var rules = CustomRulesetDefinition.FromJson(OwnRules(kind).ToJson());
            Assert.That(rules.Validate().IsValid, Is.True, "a file with such a list still loads");

            var summary = new CustomRulesetSession(Taps(), rules, FourKeys()).FinishCustom();

            Assert.Multiple(() =>
            {
                Assert.That(summary.BaseSummary.Score, Is.EqualTo(0));
                Assert.That(summary.BaseSummary.AccuracyE5, Is.EqualTo(0));
                Assert.That(summary.BaseSummary.MaxCombo, Is.EqualTo(0));
                Assert.That(summary.ComboBreaks, Is.EqualTo(Notes));
                Assert.That(summary.BaseSummary.Miss, Is.EqualTo(Notes));
                Assert.That(summary.TierCounts[^1], Is.EqualTo(Notes), "the last tier counts them");
                Assert.That(summary.AchievedLamp, Is.Null);
                Assert.That((summary.BaseSummary.MeanErrorMs, summary.BaseSummary.UnstableRate), Is.EqualTo((0.0, 0.0)), "a miss has no timing");
            });
        }

        [Test]
        public void ALateHitOnTheLastTierKeepsWhatTheRulesetSays()
        {
            // OD 8 without its miss tier: up to 127 ms is Bad, worth 50 of 305, and keeps the combo.
            var session = new CustomRulesetSession(Taps(), CustomRulesetPresets.VsrgTimedOd(8.0).WithoutJudgement(5), FourKeys());
            session.Press(0, Ms(1110));

            var summary = session.GetCustomSummary();
            Assert.That((summary.TierCounts[4], summary.BaseSummary.Combo, summary.ComboBreaks), Is.EqualTo((1, 1, 0)));
            Assert.That(summary.BaseSummary.AccuracyPercent, Is.EqualTo(50.0 / VsrgTimedOdRuleset.WeightMarvelous * 100.0).Within(1e-9));
        }

        [Test]
        public void AHoldLetGoIsAMissWithoutAMissTier()
        {
            var hold = new List<VsrgNoteEntry> { new(0, 0, NoteType.Hold, Ms(1000), Ms(3000)) };
            var session = new CustomRulesetSession(hold, CustomRulesetPresets.VsrgContinuous(4).WithoutJudgement(5), FourKeys());
            session.Press(0, Ms(1000));
            session.Release(0, Ms(1500));

            var summary = session.FinishCustom();
            Assert.That((summary.BaseSummary.Combo, summary.ComboBreaks, summary.BaseSummary.HoldDrops), Is.EqualTo((0, 1, 1)));
        }

        [Test]
        public void TheResultsShowMissesWithoutTimingErrors()
        {
            var replay = new OrtrReplay { Ruleset = OrtrReplay.RulesetVsrgContinuous, RulesVersion = VsrgContinuousRuleset.Version, KeyCount = 4, RatePermille = 1000 };
            var entry = new RulesetEntry("own", IsBuiltIn: false, FilePath: null, "", CustomRulesetPresets.VsrgTimedOd(8.0).WithoutJudgement(5));

            var view = ResultsLiveRescoreSession.RescoreToView(replay, Taps(), entry);

            Assert.That((view.Score, view.MaxCombo, view.HitErrors.Count), Is.EqualTo((0, 0, 0)));
        }

        // ---------------------------------------------------------------- the editor

        [Test]
        public void TheLastTierCannotBeRemoved()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-last-tier-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var library = new RulesetLibrary(root);
                var editor = new RulesetEditorScreen(
                    new RulesetEditorEnvironment(library, new Bindable<ColourPickerMode>(ColourPickerMode.Rgb)), () => { });
                editor.OpenCloneOf(RulesetLibrary.IdVsrgTimedOd9, "Own");
                editor.SelectSpoke(RulesetEditorSpoke.Judgments);
                editor.SelectTier(5);

                Assert.That(editor.DeleteSelectedTier(), Is.False);
                Assert.That(editor.GetWorkingClone()!.Judgements.Select(j => j.Name).Last(), Is.EqualTo("Miss"));

                using (var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate())
                {
                    if (canvas != null)
                    {
                        Assert.That(DrawnRemoveButton(canvas, editor), Is.EqualTo(0f), "the button takes no press on the last tier");
                        editor.SelectTier(4);
                        Assert.That(DrawnRemoveButton(canvas, editor), Is.GreaterThan(0f));
                    }
                }

                editor.SelectTier(4);
                Assert.That(editor.DeleteSelectedTier(), Is.True);
                Assert.That(editor.SelectedTierIndex, Is.EqualTo(4));
                Assert.That(editor.DeleteSelectedTier(), Is.False, "the miss tier moved to this place");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static float DrawnRemoveButton(Stage3UiAuditTests.HeadlessCanvas canvas, RulesetEditorScreen editor)
        {
            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Light });
            canvas.DrawAndRecord("last-tier", renderer => editor.Draw(renderer, theme, canvas.Images, UiCapture.BuildVsrgSampleCharts()[0]));
            return ScreenRig.Drawn<RulesetEditorHits>(editor, "Hits").TierDelete.Width;
        }
    }
}
