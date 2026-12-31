using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class CustomRulesetTests
    {
        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        internal static CustomRulesetDefinition MakeCustomDiscreteRuleset() => new()
        {
            Name = "Asymmetric Test Ruleset",
            Description = "Asymmetric windows for verification.",
            TargetMode = GameMode.Vsrg,
            DecimalPlaces = 3,
            Judgements = new List<CustomJudgementTier>
            {
                new() { Name = "Exact", ColorHex = "#66E6FF", BreaksCombo = false, TimingWindow = new TimingWindowBounds(-20.0, 25.0) },
                new() { Name = "Close", ColorHex = "#FFE066", BreaksCombo = false, TimingWindow = new TimingWindowBounds(-55.0, 65.0) },
                new() { Name = "Rough", ColorHex = "#D966FF", BreaksCombo = false, TimingWindow = new TimingWindowBounds(-110.0, 120.0) },
                new() { Name = "Miss", ColorHex = "#FF5C5C", BreaksCombo = true, TimingWindow = null }
            },
            Accuracy = new CustomAccuracyModel
            {
                Kind = CustomAccuracyKind.DiscretePoints,
                PointsPerJudgement = new[] { 100.0, 75.0, 30.0, 0.0 },
                JudgeLevel = 4
            },
            HitMechanics = new CustomHitMechanics
            {
                NotePriority = CustomNotePriority.EarliestWithLock,
                GhostTapJudgement = 2
            },
            HoldMechanics = new CustomHoldMechanics
            {
                Kind = CustomHoldKind.JudgeReleasesSeparately,
                ReleaseGraceMs = 50.0,
                ReleaseWindows = new TimingWindowBounds?[]
                {
                    new TimingWindowBounds(-30.0, 35.0),
                    new TimingWindowBounds(-70.0, 80.0),
                    new TimingWindowBounds(-130.0, 140.0),
                    null
                },
                OverheldJudgement = 2,
                DroppedJudgement = 3
            },
            MineMechanics = new CustomMineMechanics
            {
                Enabled = true,
                HitWindowMs = 80.0,
                PenaltyPoints = -100.0,
                BreaksCombo = true
            },
            Grades = new List<CustomGradeThreshold>
            {
                new() { MinAccuracy = 0.0, Name = "C", ColorHex = "#FF5C5C" },
                new() { MinAccuracy = 80.0, Name = "A", ColorHex = "#66FF8C" },
                new() { MinAccuracy = 95.0, Name = "S", ColorHex = "#66E6FF" }
            },
            Lamps = new List<CustomLampRule>
            {
                new() { Name = "FC", ColorHex = "#66FF8C", Kind = LampRuleKind.ComboBreaksAtMost, Threshold = 0, JudgementIndex = 0 },
                new() { Name = "AllClose", ColorHex = "#FFE066", Kind = LampRuleKind.JudgementAtMost, Threshold = 0, JudgementIndex = 2 },
                new() { Name = "AllExact", ColorHex = "#66E6FF", Kind = LampRuleKind.JudgementAtMost, Threshold = 0, JudgementIndex = 1 }
            }
        };

        // ---------------------------------------------------------------- Validation & Presets

        [Test]
        public void PresetsValidateCleanlyAcrossJudgeLevelsAndOd()
        {
            for (int j = JudgeLevels.Min; j <= JudgeLevels.Max; j++)
            {
                Assert.That(CustomRulesetPresets.TypingStandard(j).Validate().IsValid, Is.True, $"Typing J{j}");
                Assert.That(CustomRulesetPresets.VsrgContinuous(j).Validate().IsValid, Is.True, $"VSRG Continuous J{j}");
            }

            foreach (double od in new[] { 0.0, 5.0, 8.5, 10.0 })
            {
                Assert.That(CustomRulesetPresets.VsrgTimedOd(od, 1.0).Validate().IsValid, Is.True, $"OD {od}");
                Assert.That(CustomRulesetPresets.ResolveForChartOd(od, 1.25).Validate().IsValid, Is.True, $"Chart OD {od}");
            }

            // Extreme window scale still clamps safely into [-500, +500].
            Assert.That(CustomRulesetPresets.VsrgTimedOd(0.0, 5.0).Validate().IsValid, Is.True);
            Assert.That(CustomRulesetPresets.VsrgContinuous(4).CalculateFunctionalHash(),
                Is.Not.EqualTo(CustomRulesetPresets.VsrgContinuous(7).CalculateFunctionalHash()));
        }

        [Test]
        public void ValidateRejectsNonMonotonicAsymmetricOutOfRangeAndInvalidIndices()
        {
            var valid = MakeCustomDiscreteRuleset();
            Assert.That(valid.Validate().IsValid, Is.True);

            // Non-monotonic early window (tier 1 narrower than tier 0 on early side).
            var nonMonotonicEarly = valid.Clone();
            nonMonotonicEarly.Judgements[1].TimingWindow = new TimingWindowBounds(-15.0, 65.0);
            Assert.That(nonMonotonicEarly.Validate().Errors.Any(e => e.Code == "ERR_RULESET_WINDOW_NON_MONOTONIC"), Is.True);

            // Non-monotonic late window (tier 1 narrower than tier 0 on late side).
            var nonMonotonicLate = valid.Clone();
            nonMonotonicLate.Judgements[1].TimingWindow = new TimingWindowBounds(-55.0, 20.0);
            Assert.That(nonMonotonicLate.Validate().Errors.Any(e => e.Code == "ERR_RULESET_WINDOW_NON_MONOTONIC"), Is.True);

            // Out of [-500, +500] cap and wrong signs.
            var outOfRange = valid.Clone();
            outOfRange.Judgements[2].TimingWindow = new TimingWindowBounds(-501.0, 501.0);
            Assert.That(outOfRange.Validate().Errors.Any(e => e.Code == "ERR_RULESET_WINDOW_BOUNDS"), Is.True);

            var wrongSign = valid.Clone();
            wrongSign.Judgements[0].TimingWindow = new TimingWindowBounds(5.0, -5.0);
            Assert.That(wrongSign.Validate().Errors.Any(e => e.Code == "ERR_RULESET_WINDOW_BOUNDS"), Is.True);

            // Invalid indices & length mismatches.
            var badRefs = valid.Clone();
            badRefs.Name = "   ";
            badRefs.DecimalPlaces = 5;
            badRefs.Accuracy.PointsPerJudgement = new[] { 100.0, 50.0 };
            badRefs.HitMechanics.GhostTapJudgement = 9;
            badRefs.HoldMechanics.DroppedJudgement = -1;
            badRefs.HoldMechanics.OverheldJudgement = 99;
            badRefs.Lamps[1].JudgementIndex = 7;

            var res = badRefs.Validate();
            Assert.That(res.IsValid, Is.False);
            var codes = res.Errors.Select(e => e.Code).ToHashSet();
            Assert.That(codes, Does.Contain("ERR_RULESET_NAME_EMPTY"));
            Assert.That(codes, Does.Contain("ERR_RULESET_DECIMAL_PLACES_RANGE"));
            Assert.That(codes, Does.Contain("ERR_RULESET_POINTS_LENGTH_MISMATCH"));
            Assert.That(codes, Does.Contain("ERR_RULESET_GHOST_TAP_INDEX_INVALID"));
            Assert.That(codes, Does.Contain("ERR_RULESET_HOLD_DROPPED_INDEX_INVALID"));
            Assert.That(codes, Does.Contain("ERR_RULESET_HOLD_OVERHELD_INDEX_INVALID"));
            Assert.That(codes, Does.Contain("ERR_RULESET_LAMP_INDEX_INVALID"));

            // Fewer than 2 tiers rejected.
            var oneTier = valid.Clone();
            oneTier.Judgements = new List<CustomJudgementTier> { valid.Judgements[0].Clone() };
            Assert.That(oneTier.Validate().Errors.Any(e => e.Code == "ERR_RULESET_MIN_TIERS"), Is.True);
        }

        [Test]
        public void DuplicateAndRemoveJudgementReindexAllReferencesSafely()
        {
            var original = MakeCustomDiscreteRuleset();
            // Original: tiers [0:Exact, 1:Close, 2:Rough, 3:Miss]
            // GhostTap=2, Overheld=2, Dropped=3, Lamps: [FC, AllClose(idx=2), AllExact(idx=1)]

            var dup = original.WithDuplicatedJudgement(1, "Close again");
            // New: [0:Exact, 1:Close, 2:Close again, 3:Rough, 4:Miss]
            Assert.That(dup.Judgements[2].Name, Is.EqualTo("Close again"));
            Assert.That(original.Judgements.Count, Is.EqualTo(4), "Mutator must not mutate original.");
            Assert.That(dup.Judgements.Count, Is.EqualTo(5));
            Assert.That(dup.Accuracy.PointsPerJudgement.Length, Is.EqualTo(5));
            Assert.That(dup.Accuracy.PointsPerJudgement[2], Is.EqualTo(75.0));
            Assert.That(dup.HoldMechanics.ReleaseWindows!.Length, Is.EqualTo(5));
            Assert.That(dup.HitMechanics.GhostTapJudgement, Is.EqualTo(3));
            Assert.That(dup.HoldMechanics.OverheldJudgement, Is.EqualTo(3));
            Assert.That(dup.HoldMechanics.DroppedJudgement, Is.EqualTo(4));
            Assert.That(dup.Lamps[1].JudgementIndex, Is.EqualTo(3));
            Assert.That(dup.Lamps[2].JudgementIndex, Is.EqualTo(1));
            Assert.That(dup.Validate().IsValid, Is.True);

            // Remove the GhostTap/Overheld tier (index 3 in dup -> Rough).
            var removed = dup.WithoutJudgement(3);
            Assert.That(removed.Judgements.Count, Is.EqualTo(4));
            Assert.That(removed.Accuracy.PointsPerJudgement.Length, Is.EqualTo(4));
            Assert.That(removed.HoldMechanics.ReleaseWindows!.Length, Is.EqualTo(4));
            Assert.That(removed.HitMechanics.GhostTapJudgement, Is.Null, "Removing ghost-tap tier clears GhostTapJudgement.");
            Assert.That(removed.HoldMechanics.OverheldJudgement, Is.EqualTo(3));
            Assert.That(removed.HoldMechanics.DroppedJudgement, Is.EqualTo(3));
            Assert.That(removed.Lamps[1].JudgementIndex, Is.EqualTo(3));
            Assert.That(removed.Lamps[2].JudgementIndex, Is.EqualTo(1));
            Assert.That(removed.Validate().IsValid, Is.True);

            // Removing down to 2 tiers succeeds, further removal throws.
            var twoTiers = removed.WithoutJudgement(2).WithoutJudgement(1);
            Assert.That(twoTiers.Judgements.Count, Is.EqualTo(2));
            Assert.That(twoTiers.Validate().IsValid, Is.True);
            Assert.Throws<InvalidOperationException>(() => twoTiers.WithoutJudgement(0));

            // WithSortedGradesAndLamps sorts grades ascending and lamps loosest-to-strictest.
            var unsorted = original.Clone();
            unsorted.Grades.Reverse();
            unsorted.Lamps.Reverse();
            var sorted = unsorted.WithSortedGradesAndLamps();
            Assert.That(sorted.Grades.Select(g => g.MinAccuracy).ToArray(), Is.EqualTo(new[] { 0.0, 80.0, 95.0 }));
            Assert.That(sorted.Lamps.Select(l => l.Name).ToArray(), Is.EqualTo(new[] { "FC", "AllClose", "AllExact" }));
        }

        [Test]
        public void FunctionalHashIgnoresCosmeticsAndDetectsBehavioralChanges()
        {
            var baseDef = MakeCustomDiscreteRuleset();
            string baseHash = baseDef.CalculateFunctionalHash();
            string baseShort = baseDef.CalculateShortFunctionalHash();
            Assert.That(baseHash.Length, Is.EqualTo(64));
            Assert.That(baseShort.Length, Is.EqualTo(12));
            Assert.That(baseHash.StartsWith(baseShort, StringComparison.Ordinal), Is.True);

            // Cosmetic edits ONLY -> exact same hash.
            var cosmetic = baseDef.Clone("Renamed Copy");
            cosmetic.Description = "Completely different description.";
            cosmetic.DecimalPlaces = 4;
            cosmetic.Judgements[0].Name = "Flawless";
            cosmetic.Judgements[0].ColorHex = "#123456";
            cosmetic.Grades[2].Name = "SS+";
            cosmetic.Grades[2].ColorHex = "#ABCDEF";
            cosmetic.Lamps[0].Name = "Full Combo";
            cosmetic.Lamps[0].ColorHex = "#00FF00";

            Assert.That(cosmetic.CalculateFunctionalHash(), Is.EqualTo(baseHash));
            Assert.That(cosmetic.CalculateShortFunctionalHash(), Is.EqualTo(baseShort));

            // JSON round-trip preserves identical hash.
            var roundTripped = CustomRulesetDefinition.FromJson(cosmetic.ToJson());
            Assert.That(roundTripped.CalculateFunctionalHash(), Is.EqualTo(baseHash));

            // Behavioral edits MUST change the hash.
            var changedWindow = baseDef.Clone();
            changedWindow.Judgements[0].TimingWindow = new TimingWindowBounds(-21.0, 25.0);
            Assert.That(changedWindow.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedComboBreak = baseDef.Clone();
            changedComboBreak.Judgements[2].BreaksCombo = true;
            Assert.That(changedComboBreak.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedPoints = baseDef.Clone();
            changedPoints.Accuracy.PointsPerJudgement[1] = 80.0;
            Assert.That(changedPoints.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedPriority = baseDef.Clone();
            changedPriority.HitMechanics.NotePriority = CustomNotePriority.Nearest;
            Assert.That(changedPriority.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedGhost = baseDef.Clone();
            changedGhost.HitMechanics.GhostTapJudgement = null;
            Assert.That(changedGhost.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedHold = baseDef.Clone();
            changedHold.HoldMechanics.OverheldJudgement = 3;
            Assert.That(changedHold.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedMine = baseDef.Clone();
            changedMine.MineMechanics.Enabled = false;
            Assert.That(changedMine.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedGrade = baseDef.Clone();
            changedGrade.Grades[2].MinAccuracy = 96.0;
            Assert.That(changedGrade.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            var changedLamp = baseDef.Clone();
            changedLamp.Lamps[0].Threshold = 1;
            Assert.That(changedLamp.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));
        }

        // ---------------------------------------------------------------- Session & Replay Parity

        [Test]
        public void SessionSupportsAsymmetricWindowsNotePriorityGhostTapsAndMines()
        {
            var ruleset = MakeCustomDiscreteRuleset();
            // Tap 0 @ 1000ms col 0, Tap 1 @ 1050ms col 0 (for priority test), Mine 2 @ 2000ms col 1.
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Tap, Ms(1000), Ms(1000)),
                new(1, 0, NoteType.Tap, Ms(1050), Ms(1050)),
                new(2, 1, NoteType.Mine, Ms(2000), Ms(2000))
            };
            var config = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000);

            // EarliestWithLock: pressing at 1040ms hits note 0 (+40ms -> Close tier 1).
            var earliest = new CustomRulesetSession(notes, ruleset, config);
            earliest.Press(0, Ms(1040));
            earliest.Release(0, Ms(1045));
            Assert.That(earliest.IsNoteJudged(0), Is.True);
            Assert.That(earliest.IsNoteJudged(1), Is.False);

            // Ghost tap on empty column 2 awards Rough (tier 2) and does not pollute MeanErrorMs/UR.
            earliest.Press(2, Ms(1500));
            earliest.Release(2, Ms(1520));
            // Mine hit on col 1 at 2010ms breaks combo and deducts penalty points.
            earliest.Press(1, Ms(2010));
            earliest.Release(1, Ms(2020));
            var eSummary = earliest.FinishCustom();

            Assert.That(eSummary.TierCounts[1], Is.EqualTo(1)); // Close on note 0
            Assert.That(eSummary.TierCounts[2], Is.EqualTo(1)); // Rough on ghost tap
            Assert.That(eSummary.TierCounts[3], Is.EqualTo(1)); // Miss on note 1
            Assert.That(eSummary.GhostTaps, Is.EqualTo(1));
            Assert.That(eSummary.BaseSummary.MineHits, Is.EqualTo(1));
            Assert.That(eSummary.BaseSummary.MeanErrorMs, Is.EqualTo(40.0).Within(1e-6));

            // Nearest: pressing at 1040ms picks note 1 (-10ms -> Exact tier 0) instead of note 0 (+40ms).
            var nearestDef = ruleset.Clone();
            nearestDef.HitMechanics.NotePriority = CustomNotePriority.Nearest;
            nearestDef.HitMechanics.GhostTapJudgement = null;
            nearestDef.MineMechanics.Enabled = false;
            var nearest = new CustomRulesetSession(notes, nearestDef, config);
            nearest.Press(0, Ms(1040));
            nearest.Release(0, Ms(1045));
            Assert.That(nearest.IsNoteJudged(1), Is.True);
            Assert.That(nearest.IsNoteJudged(0), Is.False);
            // Mine disabled: pressing col 1 at 2000ms does NOT trigger a mine hit.
            nearest.Press(1, Ms(2000));
            nearest.Release(1, Ms(2010));
            var nSummary = nearest.FinishCustom();
            Assert.That(nSummary.TierCounts[0], Is.EqualTo(1));
            Assert.That(nSummary.BaseSummary.MineHits, Is.EqualTo(0));
            Assert.That(nSummary.GhostTaps, Is.EqualTo(0));
        }

        [Test]
        public void SessionHandlesAllThreeHoldMechanicsAndDroppedRelitVisualState()
        {
            var notes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Hold, Ms(1000), Ms(2000)),
                new(1, 1, NoteType.Hold, Ms(3000), Ms(4000))
            };
            var config = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000);

            // 1. OnlyRequireHold: early drop -> Dropped -> re-press -> DroppedRelit; second hold held past end completes cleanly.
            var onlyHoldDef = CustomRulesetPresets.VsrgContinuous(4);
            var s1 = new CustomRulesetSession(notes, onlyHoldDef, config);
            s1.Press(0, Ms(1000));
            Assert.That(s1.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Active));
            s1.Release(0, Ms(1400)); // early drop (> 180ms before 2000)
            Assert.That(s1.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));
            s1.Press(0, Ms(1600)); // re-press triggers DroppedRelit visual state!
            Assert.That(s1.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            s1.Release(0, Ms(1900));
            Assert.That(s1.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));

            s1.Press(1, Ms(3000));
            s1.AdvanceTo(Ms(4500)); // holding past end completes without overhold penalty
            Assert.That(s1.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Completed));
            var sum1 = s1.FinishCustom();
            Assert.That(sum1.BaseSummary.HoldDrops, Is.EqualTo(1));
            Assert.That(sum1.TierCounts[0], Is.EqualTo(2)); // both heads Marvelous
            Assert.That(sum1.TierCounts[5], Is.EqualTo(1)); // one early drop miss

            // 2. HeadOrDropPenalty: clean release inside grace -> zero release judgment; overhold past end+grace -> OverheldJudgement.
            var headDropDef = MakeCustomDiscreteRuleset();
            headDropDef.HitMechanics.GhostTapJudgement = null;
            headDropDef.HoldMechanics = new CustomHoldMechanics
            {
                Kind = CustomHoldKind.HeadOrDropPenalty,
                ReleaseGraceMs = 100.0,
                DroppedJudgement = 3,  // Miss
                OverheldJudgement = 2  // Rough
            };
            var s2 = new CustomRulesetSession(notes, headDropDef, config);
            s2.Press(0, Ms(1000));
            s2.Release(0, Ms(2050)); // within [1900, 2100] -> clean complete, no extra judgement!
            Assert.That(s2.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Completed));
            s2.Press(1, Ms(3000));
            s2.AdvanceTo(Ms(4200)); // held past 4000 + 100ms grace -> OverheldJudgement (tier 2)
            Assert.That(s2.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));
            var sum2 = s2.FinishCustom();
            Assert.That(sum2.TierCounts[0], Is.EqualTo(2)); // 2 Exact heads
            Assert.That(sum2.TierCounts[2], Is.EqualTo(1)); // 1 Overheld Rough penalty
            Assert.That(sum2.TierCounts[3], Is.EqualTo(0));
            Assert.That(sum2.BaseSummary.HoldDrops, Is.EqualTo(1));

            // 3. JudgeReleasesSeparately: drop -> relight -> release inside window completes; second hold overheld -> OverheldJudgement.
            var sepDef = MakeCustomDiscreteRuleset();
            sepDef.HitMechanics.GhostTapJudgement = null;
            var s3 = new CustomRulesetSession(notes, sepDef, config);
            s3.Press(0, Ms(1000));
            s3.Release(0, Ms(1400)); // early drop
            Assert.That(s3.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));
            s3.Press(0, Ms(1600)); // relight
            Assert.That(s3.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            s3.Release(0, Ms(2010)); // +10ms inside Exact release window [-30, +35]
            Assert.That(s3.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Completed));

            s3.Press(1, Ms(3000));
            s3.AdvanceTo(Ms(4500)); // overheld past +140ms release window -> OverheldJudgement (tier 2)
            Assert.That(s3.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));
            var sum3 = s3.FinishCustom();
            Assert.That(sum3.TierCounts[0], Is.EqualTo(3)); // 2 Exact heads + 1 Exact release
            Assert.That(sum3.TierCounts[2], Is.EqualTo(1)); // 1 Overheld Rough
            Assert.That(sum3.BaseSummary.HoldDrops, Is.EqualTo(2));
        }

        [Test]
        public void LiveAndRescoreReplayMatchIdenticallyForVsrgAndTypingReplays()
        {
            // --- VSRG replay (4K, with pause, hold, tap, mine) rescored under ContinuousCurve AND DiscretePoints ---
            var vsrgNotes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Tap, Ms(1000), Ms(1000)),
                new(1, 1, NoteType.Hold, Ms(1500), Ms(2500)),
                new(2, 2, NoteType.Mine, Ms(3000), Ms(3000)),
                new(3, 3, NoteType.Tap, Ms(3500), Ms(3500))
            };
            var vsrgEvents = new List<OrtrEvent>
            {
                new(Ms(1005), 0, OrtrEventKind.Press),
                new(Ms(1050), 0, OrtrEventKind.Release),
                new(Ms(1510), 1, OrtrEventKind.Press),
                new(Ms(1800), 1, OrtrEventKind.Release), // inside pause -> suspended
                new(Ms(1820), 1, OrtrEventKind.Press),   // after resume -> resumed
                new(Ms(2515), 1, OrtrEventKind.Release),
                new(Ms(3535), 3, OrtrEventKind.Press),
                new(Ms(3580), 3, OrtrEventKind.Release)
            };
            var vsrgPauses = new List<OrtrPause>
            {
                new(Ms(1800), DurationMs: 500, StartEventIndex: 3, EndEventIndex: 4)
            };
            var vsrgReplay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetVsrgContinuous,
                RulesVersion = VsrgContinuousRuleset.Version,
                KeyCount = 4,
                RatePermille = 1200,
                AudioOffsetMs = 10,
                ReleaseOffsetMs = -5,
                Events = vsrgEvents,
                Pauses = vsrgPauses
            };

            foreach (var ruleset in new[]
            {
                CustomRulesetPresets.VsrgContinuous(6),
                CustomRulesetPresets.VsrgTimedOd(9.0),
                MakeCustomDiscreteRuleset()
            })
            {
                var config = new VsrgJudgeConfig(
                    keyCount: 4,
                    ratePermille: 1200,
                    judgeLevel: ruleset.Accuracy.JudgeLevel,
                    pressOffsetTicks: InputTiming.PressOffsetTicks(10, 1200),
                    releaseOffsetTicks: checked(-5L * 1200L * 10L));

                var live = new CustomRulesetSession(vsrgNotes, ruleset, config);
                live.Press(0, Ms(1005));
                live.Release(0, Ms(1050));
                live.Press(1, Ms(1510));
                live.Pause(Ms(1800));
                live.Release(1, Ms(1800));
                live.Resume(Ms(1800));
                live.Press(1, Ms(1820));
                live.Release(1, Ms(2515));
                live.Press(3, Ms(3535));
                live.Release(3, Ms(3580));
                var liveSummary = live.FinishCustom();

                var rescored = CustomRulesetSession.RescoreReplay(vsrgReplay, vsrgNotes, ruleset, 1200);

                Assert.That(rescored.BaseSummary.Score, Is.EqualTo(liveSummary.BaseSummary.Score));
                Assert.That(rescored.BaseSummary.AccuracyE5, Is.EqualTo(liveSummary.BaseSummary.AccuracyE5));
                Assert.That(rescored.TierCounts, Is.EqualTo(liveSummary.TierCounts));
                Assert.That(rescored.AchievedGrade, Is.EqualTo(liveSummary.AchievedGrade));
                Assert.That(rescored.AchievedLamp, Is.EqualTo(liveSummary.AchievedLamp));
                Assert.That(rescored.FunctionalHash, Is.EqualTo(ruleset.CalculateFunctionalHash()));
                Assert.That(rescored.CustomEvents.Count, Is.EqualTo(liveSummary.CustomEvents.Count));
            }

            // --- Typing replay (41 positional keys, RulesetOpenRt, key 40 = Space) ---
            var typingNotes = new List<VsrgNoteEntry>
            {
                new(0, 0, NoteType.Tap, Ms(500), Ms(500)),
                new(1, 25, NoteType.Tap, Ms(1000), Ms(1000)),
                new(2, FormatKeys.SpaceKey, NoteType.Hold, Ms(1500), Ms(2000))
            };
            var typingReplay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                KeyCount = null, // Typing replays have null KeyCount -> 41 keys
                RatePermille = 1000,
                Events = new List<OrtrEvent>
                {
                    new(Ms(502), 0, OrtrEventKind.Press),
                    new(Ms(540), 0, OrtrEventKind.Release),
                    new(Ms(1010), 25, OrtrEventKind.Press),
                    new(Ms(1060), 25, OrtrEventKind.Release),
                    new(Ms(1505), FormatKeys.SpaceKey, OrtrEventKind.Press),
                    new(Ms(2000), FormatKeys.SpaceKey, OrtrEventKind.Release)
                }
            };

            var typingStandard = CustomRulesetPresets.TypingStandard(4);
            var typingRescored = CustomRulesetSession.RescoreReplay(typingReplay, typingNotes, typingStandard, 1000);
            Assert.That(typingRescored.TierCounts[0], Is.EqualTo(3)); // All 3 Marvelous
            Assert.That(typingRescored.AchievedLamp, Is.EqualTo("MFC"));
            Assert.That(typingRescored.AchievedGrade, Is.EqualTo("AAAA").Or.EqualTo("AAA"));

            // Rescore the exact same Typing replay under strict J9 custom ruleset -> +10ms drops out of J9 Marvelous (4.5ms)!
            var typingStrict = CustomRulesetPresets.TypingStandard(9);
            var strictRescored = CustomRulesetSession.RescoreReplay(typingReplay, typingNotes, typingStrict, 1000);
            Assert.That(strictRescored.TierCounts[0], Is.EqualTo(1)); // Only +2ms is J9 Marvelous
            Assert.That(strictRescored.BaseSummary.AccuracyE5, Is.LessThan(typingRescored.BaseSummary.AccuracyE5));
        }

        // ---------------------------------------------------------------- RulesetLibrary

        [Test]
        public void RulesetLibraryEnforcesBuiltInImmutabilityCloneSaveDeleteHashLookupAndImportValidation()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "openrt-ruleset-lib-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var lib = new RulesetLibrary(tempRoot);
                var allInitial = lib.ListAll();
                Assert.That(allInitial.Count, Is.GreaterThanOrEqualTo(10));
                Assert.That(allInitial.All(e => e.IsBuiltIn), Is.True);

                // Built-in defaults cannot be overwritten or deleted.
                var exSave = Assert.Throws<InvalidOperationException>(() =>
                    lib.SaveCustom(RulesetLibrary.IdVsrgContinuousJ4, CustomRulesetPresets.VsrgContinuous(4)));
                Assert.That(exSave!.Message, Does.Contain("ERR_RULESET_BUILTIN_IMMUTABLE"));

                var exDel = Assert.Throws<InvalidOperationException>(() =>
                    lib.DeleteCustom(RulesetLibrary.IdTypingStandardJ4));
                Assert.That(exDel!.Message, Does.Contain("ERR_RULESET_BUILTIN_IMMUTABLE"));

                // Lookup by full and 12-char functional hash finds built-in preset.
                string j4Hash = CustomRulesetPresets.VsrgContinuous(4).CalculateFunctionalHash();
                Assert.That(lib.TryFindByFunctionalHash(j4Hash, out var foundFull), Is.True);
                Assert.That(foundFull.Id, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ4));
                Assert.That(lib.TryFindByFunctionalHash(j4Hash[..12].ToUpperInvariant(), out var foundShort), Is.True);
                Assert.That(foundShort.Id, Is.EqualTo(RulesetLibrary.IdVsrgContinuousJ4));

                // Clone built-in -> creates sanitized custom .ruleset file.
                var cloned = lib.Clone(RulesetLibrary.IdVsrgTimedOd9, "My Custom / OD 9* Test!");
                Assert.That(cloned.IsBuiltIn, Is.False);
                Assert.That(cloned.FilePath, Is.Not.Null.And.EndsWith(RulesetLibrary.FileExtension));
                Assert.That(File.Exists(cloned.FilePath!), Is.True);
                Assert.That(cloned.Id, Does.Not.Contain("/").And.Not.Contain("*"));

                // Modify cloned ruleset behavior and SaveCustom atomically.
                var edited = cloned.Definition.Clone();
                edited.HitMechanics.NotePriority = CustomNotePriority.Nearest;
                var saved = lib.SaveCustom(cloned.Id, edited);
                Assert.That(saved.FunctionalHash, Is.Not.EqualTo(cloned.FunctionalHash));
                Assert.That(lib.TryGetById(cloned.Id, out var reloaded), Is.True);
                Assert.That(reloaded.FunctionalHash, Is.EqualTo(saved.FunctionalHash));
                Assert.That(lib.TryFindByFunctionalHash(saved.FunctionalHash[..12], out var foundCustom), Is.True);
                Assert.That(foundCustom.Id, Is.EqualTo(cloned.Id));

                // SaveCustom rejects invalid definitions.
                var invalidDef = edited.Clone("");
                Assert.Throws<InvalidOperationException>(() => lib.SaveCustom(cloned.Id, invalidDef));

                // TryImportFile: valid file imports cleanly.
                string importDir = Path.Combine(tempRoot, "Imports");
                Directory.CreateDirectory(importDir);
                string goodFile = Path.Combine(importDir, "good.ruleset");
                File.WriteAllText(goodFile, MakeCustomDiscreteRuleset().ToJson(), new UTF8Encoding(false));
                var importOk = lib.TryImportFile(goodFile);
                Assert.That(importOk.Success, Is.True);
                Assert.That(importOk.Entry, Is.Not.Null);
                Assert.That(lib.TryGetById(importOk.Entry!.Id, out _), Is.True);

                // TryImportFile rejects path traversal segments.
                string traversalPath = Path.Combine(importDir, "..", "Imports", "good.ruleset");
                var traversalRes = lib.TryImportFile(traversalPath);
                Assert.That(traversalRes.Success, Is.False);
                Assert.That(traversalRes.ErrorCode, Is.EqualTo("ERR_RULESET_IMPORT_TRAVERSAL"));

                // TryImportFile rejects malformed JSON.
                string badJsonFile = Path.Combine(importDir, "broken.ruleset");
                File.WriteAllText(badJsonFile, "{ not valid json", new UTF8Encoding(false));
                var badJsonRes = lib.TryImportFile(badJsonFile);
                Assert.That(badJsonRes.Success, Is.False);
                Assert.That(badJsonRes.ErrorCode, Is.EqualTo("ERR_RULESET_IMPORT_INVALID_JSON"));

                // TryImportFile rejects invalid definition (Validate() failure).
                string invalidRulesetFile = Path.Combine(importDir, "invalid-def.ruleset");
                var badDef = MakeCustomDiscreteRuleset();
                badDef.Judgements[1].TimingWindow = new TimingWindowBounds(-5.0, 5.0); // non-monotonic
                File.WriteAllText(invalidRulesetFile, badDef.ToJson(), new UTF8Encoding(false));
                var badDefRes = lib.TryImportFile(invalidRulesetFile);
                Assert.That(badDefRes.Success, Is.False);
                Assert.That(badDefRes.ErrorCode, Is.EqualTo("ERR_RULESET_IMPORT_VALIDATION_FAILED"));

                // TryImportFile rejects files > 1 MiB.
                string hugeFile = Path.Combine(importDir, "huge.ruleset");
                File.WriteAllBytes(hugeFile, new byte[RulesetLibrary.MaxRulesetBytes + 1]);
                var hugeRes = lib.TryImportFile(hugeFile);
                Assert.That(hugeRes.Success, Is.False);
                Assert.That(hugeRes.ErrorCode, Is.EqualTo("ERR_RULESET_IMPORT_SIZE_INVALID"));

                // DeleteCustom removes custom file cleanly.
                Assert.That(lib.DeleteCustom(cloned.Id), Is.True);
                Assert.That(lib.TryGetById(cloned.Id, out _), Is.False);
                Assert.That(lib.DeleteCustom(cloned.Id), Is.False);
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }

        [Test]
        public void AbbreviationAndLevelsPreserveExistingJsonAndFunctionalHashesWhenNullOrEmpty()
        {
            var baseDef = MakeCustomDiscreteRuleset();
            string baseJson = baseDef.ToJson();
            string baseHash = baseDef.CalculateFunctionalHash();

            Assert.That(baseDef.Abbreviation, Is.Null);
            Assert.That(baseDef.Levels, Is.Null);
            Assert.That(baseJson, Does.Not.Contain("\"abbreviation\""));
            Assert.That(baseJson, Does.Not.Contain("\"levels\""));
            Assert.That(baseDef.EffectiveAbbreviation(), Is.EqualTo("ATR"));
            Assert.That(baseDef.FormatBadge(), Is.EqualTo("ATR"));

            // Setting empty string or empty list still omits fields byte-for-byte.
            var emptyMeta = baseDef.Clone();
            emptyMeta.Abbreviation = "";
            emptyMeta.Levels = Array.Empty<CustomRulesetLevel>();
            Assert.That(emptyMeta.ToJson(), Is.EqualTo(baseJson));
            Assert.That(emptyMeta.CalculateFunctionalHash(), Is.EqualTo(baseHash));

            // Single-word and punctuation-only fallback abbreviations.
            var singleWord = baseDef.Clone("Arcade");
            Assert.That(singleWord.EffectiveAbbreviation(), Is.EqualTo("ARC"));
            var symbolsOnly = baseDef.Clone("!!!");
            Assert.That(symbolsOnly.EffectiveAbbreviation(), Is.EqualTo("CR"));

            // Valid abbreviation and strictness levels round-trip cleanly and leave base functional hash unchanged.
            var withMeta = baseDef.Clone();
            withMeta.Abbreviation = "ts";
            withMeta.Levels = new[]
            {
                new CustomRulesetLevel("L1", 1.00),
                new CustomRulesetLevel("L2", 0.75)
            };
            Assert.That(withMeta.Validate().IsValid, Is.True);
            Assert.That(withMeta.EffectiveAbbreviation(), Is.EqualTo("TS"));
            Assert.That(withMeta.FormatBadge("L2"), Is.EqualTo("TS · L2"));
            Assert.That(withMeta.CalculateFunctionalHash(), Is.EqualTo(baseHash));

            var roundTrip = CustomRulesetDefinition.FromJson(withMeta.ToJson());
            Assert.That(roundTrip.Abbreviation, Is.EqualTo("ts"));
            Assert.That(roundTrip.Levels, Has.Count.EqualTo(2));
            Assert.That(roundTrip.Levels![1], Is.EqualTo(new CustomRulesetLevel("L2", 0.75)));

            // ApplyLevel scales both tap and release windows without mutating the source.
            var scaled = roundTrip.ApplyLevel("L2");
            Assert.That(scaled.Judgements[0].TimingWindow, Is.EqualTo(new TimingWindowBounds(-15.0, 18.75)));
            Assert.That(scaled.HoldMechanics.ReleaseWindows![0], Is.EqualTo(new TimingWindowBounds(-22.5, 26.25)));
            Assert.That(roundTrip.Judgements[0].TimingWindow, Is.EqualTo(new TimingWindowBounds(-20.0, 25.0)));
            Assert.That(scaled.CalculateFunctionalHash(), Is.Not.EqualTo(baseHash));

            // Invalid abbreviation (> 6 chars or whitespace) and invalid levels fail validation.
            var invalidMeta = baseDef.Clone();
            invalidMeta.Abbreviation = "TOOLONG";
            invalidMeta.Levels = new[]
            {
                new CustomRulesetLevel("L1", 1.0),
                new CustomRulesetLevel("l1", double.NaN),
                new CustomRulesetLevel("   ", 0.0)
            };
            var codes = invalidMeta.Validate().Errors.Select(e => e.Code).ToHashSet();
            Assert.That(codes, Does.Contain("ERR_RULESET_ABBREVIATION_INVALID"));
            Assert.That(codes, Does.Contain("ERR_RULESET_LEVEL_DUPLICATE"));
            Assert.That(codes, Does.Contain("ERR_RULESET_LEVEL_SCALE_INVALID"));
            Assert.That(codes, Does.Contain("ERR_RULESET_LEVEL_LABEL_INVALID"));
        }

        [Test]
        public void BuiltInPresetsExposeNaturalLabelsBriefDescriptionsAndAbbreviations()
        {
            var rt = CustomRulesetPresets.TypingStandard(4);
            Assert.That(rt.Name, Is.EqualTo("RhythmTyper"));
            Assert.That(rt.Description, Is.EqualTo("RhythmTyper standard scoring"));
            Assert.That(rt.EffectiveAbbreviation(), Is.EqualTo("RT"));
            Assert.That(rt.Levels, Has.Count.EqualTo(6));

            var et = CustomRulesetPresets.VsrgContinuous(4);
            Assert.That(et.Name, Is.EqualTo("Etterna Judge (J4)"));
            Assert.That(et.Description, Is.EqualTo("Etterna Judge scoring (J4–J9)"));
            Assert.That(et.EffectiveAbbreviation(), Is.EqualTo("ET"));
            Assert.That(et.Levels, Has.Count.EqualTo(6));

            var om = CustomRulesetPresets.VsrgTimedOd(9.0);
            Assert.That(om.Name, Is.EqualTo("osu!mania OD 9"));
            Assert.That(om.Description, Is.EqualTo("osu!mania OD scoring (0–10)"));
            Assert.That(om.EffectiveAbbreviation(), Is.EqualTo("OM"));
        }

        [Test]
        public void RulesetLibraryPersistsPinnedIdsInPinnedJsonAndCleansUpOnDelete()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "openrt-ruleset-pins-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                var lib = new RulesetLibrary(tempRoot);
                var custom = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Pinned Custom");

                Assert.That(lib.IsPinned(RulesetLibrary.IdVsrgContinuousJ4), Is.False);
                Assert.That(lib.TogglePinned(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
                Assert.That(lib.TogglePinned(custom.Id), Is.True);
                Assert.That(File.Exists(lib.PinnedFilePath), Is.True);
                Assert.That(Path.GetDirectoryName(lib.PinnedFilePath), Is.EqualTo(lib.RulesetsDirectory));

                // Reloading a fresh library reads pinned.json cleanly.
                var reloaded = new RulesetLibrary(tempRoot);
                Assert.That(reloaded.IsPinned(RulesetLibrary.IdVsrgContinuousJ4), Is.True);
                Assert.That(reloaded.IsPinned(custom.Id), Is.True);
                Assert.That(reloaded.PinnedIds, Has.Count.EqualTo(2));

                // Deleting a pinned custom ruleset removes it from pinned.json too.
                Assert.That(reloaded.DeleteCustom(custom.Id), Is.True);
                Assert.That(reloaded.IsPinned(custom.Id), Is.False);

                // Unpinning toggles cleanly and persists.
                Assert.That(reloaded.TogglePinned(RulesetLibrary.IdVsrgContinuousJ4), Is.False);
                var afterUnpin = new RulesetLibrary(tempRoot);
                Assert.That(afterUnpin.PinnedIds, Is.Empty);
            }
            finally
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }
}
