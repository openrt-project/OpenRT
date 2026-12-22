using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UrBarSharedRendererTests
    {
        // 384 px container with 4 px corner-radius horizontal inset yields a 376 px inner track (1 px/ms at ±188 ms).
        private static readonly RectangleF SampleBar = new(100f, 50f, 384f, 24f);

        private static TimingWindowBandRect RectOf(IReadOnlyList<TimingWindowBandRect> rects, int tierIndex) =>
            rects.Single(r => r.Band.TierIndex == tierIndex);

        [Test]
        public void JudgeJ4VsJ9ProduceDistinctProportionalBandRectsOnSharedAxis()
        {
            var j4Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgContinuous(4));
            var j9Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgContinuous(9));

            var j4Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, j4Bands, TimingWindowBarRenderer.DefaultSharedAxisMs);
            var j9Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, j9Bands, TimingWindowBarRenderer.DefaultSharedAxisMs);

            Assert.That(j4Bands, Has.Count.EqualTo(5));
            Assert.That(j9Bands, Has.Count.EqualTo(5));
            // Outermost band painted first (tier 4 Bad), innermost last (tier 0 Marvelous).
            Assert.That(j4Rects[0].Band.TierIndex, Is.EqualTo(4));
            Assert.That(j4Rects[^1].Band.TierIndex, Is.EqualTo(0));

            // J4 Marvelous (±22.5 ms) vs J9 Marvelous (±4.5 ms) on ±188 ms over 376 px (1 px per ms).
            Assert.That(RectOf(j4Rects, 0).Rect.Width, Is.EqualTo(45.0f).Within(1e-3f));
            Assert.That(RectOf(j9Rects, 0).Rect.Width, Is.EqualTo(9.0f).Within(1e-3f));
            Assert.That(RectOf(j9Rects, 1).Rect.Width, Is.LessThan(RectOf(j4Rects, 1).Rect.Width));
            Assert.That(RectOf(j9Rects, 2).Rect.Width, Is.LessThan(RectOf(j4Rects, 2).Rect.Width));
            Assert.That(RectOf(j9Rects, 3).Rect.Width, Is.LessThan(RectOf(j4Rects, 3).Rect.Width));
            // Bad stays fixed at ±180 ms in JudgeLevels -> 360 px on ±188 ms over 376 px.
            Assert.That(RectOf(j4Rects, 4).Rect.Width, Is.EqualTo(360.0f).Within(1e-3f));
            Assert.That(RectOf(j9Rects, 4).Rect.Width, Is.EqualTo(360.0f).Within(1e-3f));
        }

        [Test]
        public void OsuManiaOd0VsOd10ProduceDistinctProportionalBandRects()
        {
            var od0Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgTimedOd(0.0));
            var od10Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgTimedOd(10.0));

            var od0Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, od0Bands, TimingWindowBarRenderer.DefaultSharedAxisMs);
            var od10Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, od10Bands, TimingWindowBarRenderer.DefaultSharedAxisMs);

            Assert.That(od0Bands, Has.Count.EqualTo(6));
            Assert.That(od10Bands, Has.Count.EqualTo(6));

            // MAX stays ±16 ms -> 32 px; 300 shrinks from ±64 ms (128 px) to ±34 ms (68 px).
            Assert.That(RectOf(od0Rects, 0).Rect.Width, Is.EqualTo(32.0f).Within(1e-3f));
            Assert.That(RectOf(od10Rects, 0).Rect.Width, Is.EqualTo(32.0f).Within(1e-3f));
            Assert.That(RectOf(od0Rects, 1).Rect.Width, Is.EqualTo(128.0f).Within(1e-3f));
            Assert.That(RectOf(od10Rects, 1).Rect.Width, Is.EqualTo(68.0f).Within(1e-3f));
            Assert.That(RectOf(od10Rects, 2).Rect.Width, Is.LessThan(RectOf(od0Rects, 2).Rect.Width));
            Assert.That(RectOf(od10Rects, 5).Rect.Width, Is.EqualTo(316.0f).Within(1e-3f));
            Assert.That(RectOf(od0Rects, 5).Rect.Width, Is.EqualTo(376.0f).Within(1e-3f));
        }

        [Test]
        public void AsymmetricWindowsAndArbitraryTierCountsProjectProportionallyAroundCenter()
        {
            var asym = new CustomRulesetDefinition
            {
                Name = "Three-Tier Asymmetric",
                TargetMode = GameMode.Vsrg,
                Judgements = new List<CustomJudgementTier>
                {
                    new() { Name = "Pure", ColorHex = "#59D8FF", TimingWindow = new TimingWindowBounds(-15.0, 35.0) },
                    new() { Name = "Far", ColorHex = "#F7CF54", TimingWindow = new TimingWindowBounds(-60.0, 100.0) },
                    new() { Name = "Lost", ColorHex = "#F0545C", BreaksCombo = true, TimingWindow = new TimingWindowBounds(-140.0, 0.0) }
                }
            };

            var bands = TimingWindowBarRenderer.BuildBands(asym);
            var rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, bands, axisMaxMs: 188.0);
            float centreX = SampleBar.X + SampleBar.Width * 0.5f;

            Assert.That(bands, Has.Count.EqualTo(3));

            var pureRect = RectOf(rects, 0).Rect;
            Assert.That(centreX - pureRect.X, Is.EqualTo(15.0f).Within(1e-3f), "early span matches -15 ms");
            Assert.That(pureRect.Right - centreX, Is.EqualTo(35.0f).Within(1e-3f), "late span matches +35 ms");

            var farRect = RectOf(rects, 1).Rect;
            Assert.That(centreX - farRect.X, Is.EqualTo(60.0f).Within(1e-3f));
            Assert.That(farRect.Right - centreX, Is.EqualTo(100.0f).Within(1e-3f));

            var earlyOnlyRect = RectOf(rects, 2).Rect;
            Assert.That(centreX - earlyOnlyRect.X, Is.EqualTo(140.0f).Within(1e-3f));
            Assert.That(earlyOnlyRect.Right, Is.EqualTo(centreX).Within(1e-3f));
        }

        [Test]
        public void CustomStrictnessLevelsResizeSharedUrBarProportionally()
        {
            var custom = CustomRulesetPresets.VsrgContinuous(4);
            custom.Name = "Tournament Strict";
            custom.Abbreviation = "TS";
            custom.Levels = new[]
            {
                new CustomRulesetLevel("L1", 1.00),
                new CustomRulesetLevel("L2", 0.75),
                new CustomRulesetLevel("L3", 0.50)
            };

            var l1Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, TimingWindowBarRenderer.BuildBands(custom.ApplyLevel("L1")), 188.0);
            var l2Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, TimingWindowBarRenderer.BuildBands(custom.ApplyLevel("L2")), 188.0);
            var l3Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, TimingWindowBarRenderer.BuildBands(custom.ApplyLevel("L3")), 188.0);

            Assert.That(RectOf(l2Rects, 0).Rect.Width, Is.EqualTo(RectOf(l1Rects, 0).Rect.Width * 0.75f).Within(0.05f));
            Assert.That(RectOf(l3Rects, 0).Rect.Width, Is.EqualTo(RectOf(l1Rects, 0).Rect.Width * 0.50f).Within(0.05f));
            Assert.That(RectOf(l3Rects, 4).Rect.Width, Is.EqualTo(RectOf(l1Rects, 4).Rect.Width * 0.50f).Within(0.05f));
        }

        [Test]
        public void LiveUrBarDrawableSwitchesBetweenActiveRulesetAndScoreProcessorFallback()
        {
            var scores = new ScoreProcessor { JudgeLevel = 4 };
            var bar = new URBarDrawable(scores, new SkinManager("TestSkins"));

            // Default fallback uses ScoreProcessor (J4: 5 bands, Bad = 180 ms, axis = 225 ms).
            var defaultBands = bar.GetActiveBands();
            Assert.That(bar.ActiveRuleset, Is.Null);
            Assert.That(defaultBands, Has.Count.EqualTo(5));
            Assert.That(defaultBands[0].LateMs, Is.EqualTo(22.5).Within(1e-6));
            Assert.That(bar.GetActiveAxisMaxMs(defaultBands), Is.EqualTo(225.0).Within(1e-6));

            // Setting active ruleset to osu!mania OD 10 dynamically updates bands and axis.
            var od10 = CustomRulesetPresets.VsrgTimedOd(10.0);
            bar.SetActiveRuleset(od10);
            var odBands = bar.GetActiveBands();
            Assert.That(bar.ActiveRuleset, Is.Not.Null);
            Assert.That(odBands, Has.Count.EqualTo(6));
            Assert.That(odBands[0].LateMs, Is.EqualTo(16.0).Within(1e-6));
            Assert.That(odBands[5].LateMs, Is.EqualTo(158.0).Within(1e-6));
            Assert.That(bar.GetActiveAxisMaxMs(odBands), Is.EqualTo(158.0 * 1.25).Within(1e-6));

            // Clearing active ruleset restores ScoreProcessor fallback (including OD mode with 6 bands).
            scores.JudgeLevel = null;
            scores.OverallDifficulty = 8.0;
            bar.SetActiveRuleset(null);
            var fallbackOdBands = bar.GetActiveBands();
            Assert.That(bar.ActiveRuleset, Is.Null);
            Assert.That(fallbackOdBands, Has.Count.EqualTo(6));
            Assert.That(fallbackOdBands[1].LateMs, Is.EqualTo(scores.WindowPerfect).Within(1e-6));
        }

        [Test]
        public void PopoverCustomLevelsAndPinningSyncBadgesResultsLabelsAndLiveUrBar()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-popover-wiring-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var lib = new RulesetLibrary(tempDir);
                var clonedA = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Alpha Custom");
                var clonedB = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Zeta Strict");

                var leveledDef = UiCapture.BuildSampleLeveledCustomRuleset();
                leveledDef.Name = "Zeta Strict";
                leveledDef.Abbreviation = "ZS";
                var savedB = lib.SaveCustom(clonedB.Id, leveledDef);

                Assert.That(lib.IsPinned(savedB.Id), Is.False);
                Assert.That(lib.TogglePinned(savedB.Id), Is.True);
                Assert.That(lib.IsPinned(savedB.Id), Is.True);

                var ordered = lib.ListAll()
                    .Where(e => !e.IsBuiltIn)
                    .OrderByDescending(e => lib.IsPinned(e.Id))
                    .ThenBy(e => e.Definition.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                Assert.That(ordered[0].Id, Is.EqualTo(savedB.Id), "pinned custom ruleset sorts ahead of unpinned entries");
                Assert.That(ordered[1].Id, Is.EqualTo(clonedA.Id));

                // Level chips scale popover bar, badge, Results rescore label, and live URBarDrawable together.
                Assert.That(savedB.Definition.FormatBadge("L3"), Is.EqualTo("ZS · L3"));
                Assert.That(ScoringPopoverView.FormatResultsRescoreLabel(savedB.Definition, "L3"), Is.EqualTo("Zeta Strict (ZS · L3)"));
                Assert.That(ScoringPopoverView.FormatResultsRescoreLabel(savedB.Definition, null), Is.EqualTo("Zeta Strict"));

                var l1Bar = ScoringPopoverView.ResolveBarDefinition(false, false, true, 8.0, 4, savedB.Definition, "L1");
                var l4Bar = ScoringPopoverView.ResolveBarDefinition(false, false, true, 8.0, 4, savedB.Definition, "L4");
                var l1Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, TimingWindowBarRenderer.BuildBands(l1Bar), 188.0);
                var l4Rects = TimingWindowBarRenderer.ComputeBandRects(SampleBar, TimingWindowBarRenderer.BuildBands(l4Bar), 188.0);
                Assert.That(RectOf(l4Rects, 0).Rect.Width, Is.EqualTo(RectOf(l1Rects, 0).Rect.Width * 0.48f).Within(0.1f));

                var bar = new URBarDrawable(new ScoreProcessor { JudgeLevel = 4 }, new SkinManager(Path.Combine(tempDir, "Skins")));
                bar.SetActiveRuleset(l4Bar);
                Assert.That(bar.GetActiveBands()[0].LateMs, Is.EqualTo(22.5 * 0.48).Within(0.05));

                bar.SetActiveRuleset(CustomRulesetPresets.TypingStandard(8));
                Assert.That(bar.GetActiveBands()[0].LateMs, Is.EqualTo(JudgeLevels.WindowsOf(8).Marvelous).Within(0.05));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void BandRectsStayStrictlyContainedInsideInnerTrackAcrossAllRulesets()
        {
            var wideCustom = new CustomRulesetDefinition
            {
                Name = "Wide 500ms Custom",
                TargetMode = GameMode.Vsrg,
                Judgements = new List<CustomJudgementTier>
                {
                    new() { Name = "Pure", ColorHex = "#59D8FF", TimingWindow = new TimingWindowBounds(-40.0, 40.0) },
                    new() { Name = "Near", ColorHex = "#F7CF54", TimingWindow = new TimingWindowBounds(-200.0, 250.0) },
                    new() { Name = "Far", ColorHex = "#F0545C", BreaksCombo = true, TimingWindow = new TimingWindowBounds(-500.0, 500.0) }
                }
            };

            var rulesets = new[]
            {
                CustomRulesetPresets.VsrgTimedOd(0.0),
                CustomRulesetPresets.VsrgTimedOd(10.0),
                CustomRulesetPresets.VsrgContinuous(4),
                CustomRulesetPresets.VsrgContinuous(9),
                wideCustom
            };

            var containers = new[]
            {
                new RectangleF(100f, 50f, 384f, 24f),
                new RectangleF(20f, 20f, 340f, 16f),
                new RectangleF(0f, 0f, 280f, 14f),
                new RectangleF(12f, 18f, 120f, 10f)
            };

            foreach (var barRect in containers)
            {
                foreach (float scale in new[] { 1f, 1.5f })
                {
                    float corner = TimingWindowBarRenderer.ComputeCornerRadius(barRect, scale);
                    var inner = TimingWindowBarRenderer.ComputeInnerTrack(barRect, scale);

                    Assert.That(inner.X, Is.GreaterThanOrEqualTo(barRect.X + corner - 1e-4f));
                    Assert.That(inner.Right, Is.LessThanOrEqualTo(barRect.Right - corner + 1e-4f));
                    Assert.That(inner.Y, Is.GreaterThanOrEqualTo(barRect.Y));
                    Assert.That(inner.Bottom, Is.LessThanOrEqualTo(barRect.Bottom));

                    foreach (var def in rulesets)
                    {
                        var bands = TimingWindowBarRenderer.BuildBands(def);
                        foreach (double axis in new[] { TimingWindowBarRenderer.ComputeProportionalAxisMs(bands), TimingWindowBarRenderer.DefaultSharedAxisMs })
                        {
                            var rects = TimingWindowBarRenderer.ComputeBandRects(barRect, bands, axis, scale);
                            Assert.That(rects, Is.Not.Empty);
                            foreach (var bandRect in rects)
                            {
                                var r = bandRect.Rect;
                                Assert.That(r.X, Is.GreaterThanOrEqualTo(inner.X), $"{def.Name} band {bandRect.Band.Name} left overflow");
                                Assert.That(r.Right, Is.LessThanOrEqualTo(inner.Right), $"{def.Name} band {bandRect.Band.Name} right overflow");
                                Assert.That(r.Y, Is.GreaterThanOrEqualTo(inner.Y), $"{def.Name} band {bandRect.Band.Name} top overflow");
                                Assert.That(r.Bottom, Is.LessThanOrEqualTo(inner.Bottom), $"{def.Name} band {bandRect.Band.Name} bottom overflow");
                            }
                        }
                    }
                }
            }
        }

        [Test]
        public void ProportionalPopoverAxisFillsFixedInnerTrackWhileShiftingInnerProportions()
        {
            var fixedPopoverBar = new RectangleF(40f, 80f, 360f, 16f);
            var inner = TimingWindowBarRenderer.ComputeInnerTrack(fixedPopoverBar);

            var od0Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgTimedOd(0.0));
            var od10Bands = TimingWindowBarRenderer.BuildBands(CustomRulesetPresets.VsrgTimedOd(10.0));

            var od0Rects = TimingWindowBarRenderer.ComputeBandRects(
                fixedPopoverBar, od0Bands, TimingWindowBarRenderer.ComputeProportionalAxisMs(od0Bands));
            var od10Rects = TimingWindowBarRenderer.ComputeBandRects(
                fixedPopoverBar, od10Bands, TimingWindowBarRenderer.ComputeProportionalAxisMs(od10Bands));

            // Both OD 0 and OD 10 fill 100% of the fixed inner track with their outermost band.
            var od0Outer = RectOf(od0Rects, 5).Rect;
            var od10Outer = RectOf(od10Rects, 5).Rect;
            Assert.That(od0Outer.X, Is.EqualTo(inner.X).Within(1e-3f));
            Assert.That(od0Outer.Right, Is.EqualTo(inner.Right).Within(1e-3f));
            Assert.That(od10Outer.X, Is.EqualTo(inner.X).Within(1e-3f));
            Assert.That(od10Outer.Right, Is.EqualTo(inner.Right).Within(1e-3f));

            // Relative inner band proportions differ cleanly between OD 0 and OD 10.
            float od0MaxRatio = RectOf(od0Rects, 0).Rect.Width / inner.Width;
            float od10MaxRatio = RectOf(od10Rects, 0).Rect.Width / inner.Width;
            float od0GreatRatio = RectOf(od0Rects, 1).Rect.Width / inner.Width;
            float od10GreatRatio = RectOf(od10Rects, 1).Rect.Width / inner.Width;

            Assert.That(od10MaxRatio, Is.GreaterThan(od0MaxRatio), "MAX takes a larger share of the tighter OD 10 bar");
            Assert.That(od10GreatRatio, Is.LessThan(od0GreatRatio), "300 takes a smaller share of the tighter OD 10 bar");
        }

        [Test]
        public void OsuManiaOdCaptionsFormatToOneDecimalWithoutLiteralOneTypo()
        {
            string od0ThreeHundred = ScoringPopoverView.FormatOsuMania300Caption(0.0);
            string od0Ln = ScoringPopoverView.FormatOsuManiaLnReleaseCaption(0.0);

            Assert.That(od0ThreeHundred, Is.EqualTo("300 ±64.0 ms"));
            Assert.That(od0Ln, Is.EqualTo("LN release ±96.0 ms"));
            Assert.That(od0ThreeHundred, Does.Not.Contain("641"));
            Assert.That(od0Ln, Does.Not.Contain("961"));

            Assert.That(ScoringPopoverView.FormatOsuMania300Caption(10.0), Is.EqualTo("300 ±34.0 ms"));
            Assert.That(ScoringPopoverView.FormatOsuManiaLnReleaseCaption(10.0), Is.EqualTo("LN release ±51.0 ms"));
            Assert.That(ScoringPopoverView.FormatOsuMania300Caption(8.5), Is.EqualTo("300 ±38.5 ms"));
            Assert.That(ScoringPopoverView.FormatOsuManiaLnReleaseCaption(8.5), Is.EqualTo("LN release ±57.8 ms"));
        }
    }
}
