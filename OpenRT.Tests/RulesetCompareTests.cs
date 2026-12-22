using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Scoring;
using OpenRT.Input;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class RulesetCompareTests
    {
        private string root = "";
        private RulesetLibrary library = null!;
        private RulesetCompareScreen compare = null!;
        private int closedCount;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ruleset-cmp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            library = new RulesetLibrary(root);
            closedCount = 0;
            compare = new RulesetCompareScreen(library, () => closedCount++);
            compare.Open(RulesetLibrary.IdVsrgContinuousJ4, RulesetLibrary.IdVsrgTimedOd9);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        [Test]
        public void SharedAxisCoversWidestWindowAndPreservesAsymmetricSegments()
        {
            var asym = CustomRulesetPresets.VsrgContinuous(4);
            asym.Name = "Asymmetric Custom";
            asym.Judgements[0].TimingWindow = new TimingWindowBounds(-15.0, 25.0);
            asym.Judgements[1].TimingWindow = new TimingWindowBounds(-40.0, 60.0);
            asym.Judgements[2].TimingWindow = new TimingWindowBounds(-90.0, 110.0);
            asym.Judgements[3].TimingWindow = new TimingWindowBounds(-150.0, 170.0);
            asym.Judgements[4].TimingWindow = new TimingWindowBounds(-220.0, 260.0);
            var saved = library.SaveCustom("asym-custom", asym);

            compare.Reload();
            Assert.That(compare.SelectLeft(saved.Id), Is.True);
            Assert.That(compare.SelectRight(RulesetLibrary.IdVsrgContinuousJ7), Is.True);

            var snap = compare.BuildSnapshot();
            Assert.That(snap.SharedMaxWindowMs, Is.GreaterThanOrEqualTo(260.0));
            Assert.That(snap.LeftSegments, Has.Count.EqualTo(5));
            Assert.That(snap.LeftSegments[0].EarlyOuterMs, Is.EqualTo(-15.0));
            Assert.That(snap.LeftSegments[0].LateOuterMs, Is.EqualTo(25.0));
            Assert.That(snap.LeftSegments[1].EarlyInnerMs, Is.EqualTo(-15.0));
            Assert.That(snap.LeftSegments[1].EarlyOuterMs, Is.EqualTo(-40.0));
            Assert.That(snap.LeftSegments[1].LateInnerMs, Is.EqualTo(25.0));
            Assert.That(snap.LeftSegments[1].LateOuterMs, Is.EqualTo(60.0));
        }

        [Test]
        public void ContinuousAccuracyCurveMatchesTimingAccuracyAndStricterJudgeDropsFaster()
        {
            Assert.That(compare.SelectLeft(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
            Assert.That(compare.SelectRight(RulesetLibrary.IdVsrgContinuousJ7), Is.True);

            var snap = compare.BuildSnapshot();
            Assert.That(snap.LeftCurve, Has.Count.EqualTo(201));
            Assert.That(snap.RightCurve, Has.Count.EqualTo(201));
            Assert.That(snap.LeftCurve[0].Ms, Is.EqualTo(0.0));
            Assert.That(snap.LeftCurve[200].Ms, Is.EqualTo(200.0));

            Assert.That(snap.LeftCurve[0].AccuracyPercent, Is.EqualTo(100.0).Within(1e-6));
            Assert.That(snap.RightCurve[0].AccuracyPercent, Is.EqualTo(100.0).Within(1e-6));

            double expectedJ4At30 = TimingAccuracy.PercentFromPoints(TimingAccuracy.HitPoints(30.0, JudgeLevels.ScaleOf(4)), 1);
            double expectedJ7At30 = TimingAccuracy.PercentFromPoints(TimingAccuracy.HitPoints(30.0, JudgeLevels.ScaleOf(7)), 1);
            Assert.That(snap.LeftCurve[30].AccuracyPercent, Is.EqualTo(expectedJ4At30).Within(1e-6));
            Assert.That(snap.RightCurve[30].AccuracyPercent, Is.EqualTo(expectedJ7At30).Within(1e-6));
            Assert.That(snap.RightCurve[30].AccuracyPercent, Is.LessThan(snap.LeftCurve[30].AccuracyPercent));
            Assert.That(snap.LeftCurve[200].AccuracyPercent, Is.EqualTo(0.0).Within(1e-6));
        }

        [Test]
        public void DiscreteAccuracyCurveReflectsStepWeightsAcrossTimingWindows()
        {
            Assert.That(compare.SelectLeft(RulesetLibrary.IdVsrgTimedOd9), Is.True);
            var snap = compare.BuildSnapshot();

            // At OD 9: Marv <= 16 ms (305/305 = 100%), Perf <= 37 ms (300/305),
            // Great <= 70 ms (200/305), Good <= 100 ms (100/305),
            // Bad <= 124 ms (50/305), Miss > 124 ms (0%).
            Assert.That(snap.LeftCurve[10].AccuracyPercent, Is.EqualTo(100.0).Within(1e-4));
            Assert.That(snap.LeftCurve[30].AccuracyPercent, Is.EqualTo(300.0 / 305.0 * 100.0).Within(1e-4));
            Assert.That(snap.LeftCurve[50].AccuracyPercent, Is.EqualTo(200.0 / 305.0 * 100.0).Within(1e-4));
            Assert.That(snap.LeftCurve[85].AccuracyPercent, Is.EqualTo(100.0 / 305.0 * 100.0).Within(1e-4));
            Assert.That(snap.LeftCurve[115].AccuracyPercent, Is.EqualTo(50.0 / 305.0 * 100.0).Within(1e-4));
            Assert.That(snap.LeftCurve[180].AccuracyPercent, Is.EqualTo(0.0).Within(1e-4));
        }

        [Test]
        public void EarlyOnlyTimingWindowIsClassifiedInAccuracyCurve()
        {
            var earlyOnly = CustomRulesetPresets.VsrgTimedOd(9.0);
            earlyOnly.Name = "Early Only";
            earlyOnly.Judgements[0].TimingWindow = new TimingWindowBounds(-40.0, 0.0);
            earlyOnly.Judgements[1].TimingWindow = new TimingWindowBounds(-80.0, 0.0);
            earlyOnly.Judgements[2].TimingWindow = new TimingWindowBounds(-120.0, 0.0);
            earlyOnly.Judgements[3].TimingWindow = new TimingWindowBounds(-150.0, 0.0);
            earlyOnly.Judgements[4].TimingWindow = new TimingWindowBounds(-180.0, 0.0);
            earlyOnly.Judgements[5].TimingWindow = null;

            var curve = RulesetVisualMath.SampleAccuracyCurve(earlyOnly, 200.0, 200);
            Assert.That(curve[25].TierIndex, Is.EqualTo(0));
            Assert.That(curve[25].AccuracyPercent, Is.EqualTo(100.0).Within(1e-4));
            Assert.That(curve[60].TierIndex, Is.EqualTo(1));
            Assert.That(curve[190].TierIndex, Is.EqualTo(5));
        }

        [Test]
        public void SwapAndDropdownInputLayerWorkOnInputStack()
        {
            string? origLeft = compare.LeftEntry?.Id;
            string? origRight = compare.RightEntry?.Id;
            compare.Swap();
            Assert.That(compare.LeftEntry?.Id, Is.EqualTo(origRight));
            Assert.That(compare.RightEntry?.Id, Is.EqualTo(origLeft));

            var manager = new RulesetManagerScreen(
                new RulesetManagerEnvironment(library, () => OpenRT.Beatmaps.GameMode.Vsrg, _ => RulesetLibrary.IdVsrgContinuousJ4, (_, _) => { }, () => false, (_, _) => { }),
                () => { });
            var editor = new RulesetEditorScreen(new RulesetEditorEnvironment(library), () => { });
            var stack = new InputStack(new NoOpRootLayer());
            RulesetInputLayers.PushAll(stack, (pt, _, _) => pt, manager, compare, editor);

            // Enter opens left picker dropdown; Esc closes dropdown without closing Compare.
            stack.KeyDown(new TimestampedKeyEvent(Key.Enter, down: true, ModifierKeys.None, timestampMs: 10.0));
            Assert.That(compare.HasOpenDropdown, Is.True);

            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 20.0));
            Assert.That(compare.HasOpenDropdown, Is.False);
            Assert.That(compare.IsOpen, Is.True);
            Assert.That(closedCount, Is.EqualTo(0));

            // Next Esc closes Compare.
            stack.KeyDown(new TimestampedKeyEvent(Key.Escape, down: true, ModifierKeys.None, timestampMs: 30.0));
            Assert.That(compare.IsOpen, Is.False);
            Assert.That(closedCount, Is.EqualTo(1));
        }

        private sealed class NoOpRootLayer : InputLayer
        {
        }
    }
}
