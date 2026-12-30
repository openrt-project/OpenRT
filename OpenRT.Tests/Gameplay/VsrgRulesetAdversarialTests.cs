using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class VsrgRulesetAdversarialTests
    {
        private static readonly byte[] SyntheticChartHash = Enumerable.Range(0, 32).Select(i => (byte)(0x40 + i)).ToArray();

        [Test]
        public void RegistryResolvesBuiltInVsrgRulesetsAndRejectsUnknownIds()
        {
            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetVsrgContinuous, out var cont), Is.True);
            Assert.That(cont, Is.TypeOf<VsrgContinuousRuleset>());
            Assert.That(cont.RulesetId, Is.EqualTo(2UL));
            Assert.That(cont.RulesVersion, Is.EqualTo(VsrgContinuousRuleset.Version));

            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetVsrgTimedOd, out var timed), Is.True);
            Assert.That(timed, Is.TypeOf<VsrgTimedOdRuleset>());
            Assert.That(timed.RulesetId, Is.EqualTo(3UL));
            Assert.That(timed.RulesVersion, Is.EqualTo(VsrgTimedOdRuleset.Version));

            Assert.That(VsrgRulesetRegistry.TryGet(OrtrReplay.RulesetOpenRt, out _), Is.False);
            Assert.That(VsrgRulesetRegistry.TryGet(99UL, out _), Is.False);
        }

        [Test]
        public void ContinuousRuleset_HoldLifecycle_DropAndDroppedRelightHaveZeroScoreOrComboRestore()
        {
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Tap, 1_000_000, 1_000_000),
                new VsrgNoteEntry(1, 1, NoteType.Hold, 2_000_000, 10_000_000),
                new VsrgNoteEntry(2, 2, NoteType.Hold, 15_000_000, 22_000_000)
            };
            var config = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, judgeLevel: 4);
            var ruleset = new VsrgContinuousRuleset();
            var session = ruleset.CreateSession(notes, config);

            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Pending));
            Assert.That(session.IsNoteJudged(0), Is.False);

            // Hit tap 0 cleanly -> combo 1.
            session.Press(0, 1_000_000);
            session.Release(0, 1_200_000);
            Assert.That(session.IsNoteJudged(0), Is.True);
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(1));

            // Hit hold 1 head cleanly -> Active, combo 2.
            session.Press(1, 2_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Active));
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(2));

            // Drop hold 1 early (well before EndTicks - 180ms = 8_200_000).
            session.Release(1, 4_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));
            var afterDrop = session.GetCurrentSummary();
            Assert.That(afterDrop.Combo, Is.EqualTo(0));
            Assert.That(afterDrop.HoldDrops, Is.EqualTo(1));
            Assert.That(afterDrop.Miss, Is.EqualTo(1));
            Assert.That(afterDrop.Score, Is.LessThan(1_000_000));

            // Re-press while body still crosses receptor (< 10_000_000) -> DroppedRelit with ZERO score/combo/event gain.
            session.Press(1, 6_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            var afterRelight = session.GetCurrentSummary();
            Assert.That(afterRelight.Combo, Is.EqualTo(0));
            Assert.That(afterRelight.Score, Is.EqualTo(afterDrop.Score));
            Assert.That(afterRelight.AccuracyE5, Is.EqualTo(afterDrop.AccuracyE5));
            Assert.That(afterRelight.Events.Count, Is.EqualTo(afterDrop.Events.Count));

            // Releasing returns to Dropped.
            session.Release(1, 7_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));

            // Miss hold 2 head completely, then relight its body before EndTicks.
            session.AdvanceTo(17_000_000);
            Assert.That(session.IsNoteJudged(2), Is.True);
            Assert.That(session.GetHoldState(2), Is.EqualTo(VsrgHoldVisualState.Dropped));
            session.Press(2, 18_000_000);
            Assert.That(session.GetHoldState(2), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));

            // Advancing past EndTicks returns DroppedRelit to Dropped (never Completed).
            session.AdvanceTo(22_500_000);
            Assert.That(session.GetHoldState(2), Is.EqualTo(VsrgHoldVisualState.Dropped));
            session.Release(2, 23_000_000);

            var finalSummary = session.Finish();
            var secondFinish = session.Finish();
            Assert.That(secondFinish.Score, Is.EqualTo(finalSummary.Score));
            Assert.That(secondFinish.AccuracyE5, Is.EqualTo(finalSummary.AccuracyE5));
            Assert.That(secondFinish.Events, Is.EqualTo(finalSummary.Events));
        }

        [Test]
        public void ContinuousRuleset_Mines_PassThroughSafe_HitPenalizes_AndTapPriorityWins()
        {
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Tap, 10_000_000, 10_000_000),
                new VsrgNoteEntry(1, 0, NoteType.Mine, 10_400_000, 10_400_000), // 40ms after tap
                new VsrgNoteEntry(2, 1, NoteType.Mine, 20_000_000, 20_000_000), // untouched mine
                new VsrgNoteEntry(3, 2, NoteType.Mine, 30_000_000, 30_000_000), // hit mine
                new VsrgNoteEntry(4, 3, NoteType.Tap, 40_000_000, 40_000_000)
            };
            // Rate 1.5x -> mine window is +/-135ms = +/-1_350_000 ticks.
            var config = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1500, judgeLevel: 4);
            var session = new VsrgContinuousRuleset().CreateSession(notes, config);

            // Press at 10_200_000 (20ms late on tap 0, 20ms early on mine 1): tap 0 is earlier so tap wins, mine untouched!
            session.Press(0, 10_200_000);
            session.Release(0, 10_300_000);
            Assert.That(session.IsNoteJudged(0), Is.True);
            Assert.That(session.IsNoteJudged(1), Is.False);
            Assert.That(session.GetCurrentSummary().MineHits, Is.EqualTo(0));
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(1));

            // Let mine 2 pass completely untouched -> zero miss, zero mine hit, combo preserved.
            session.AdvanceTo(25_000_000);
            Assert.That(session.IsNoteJudged(2), Is.False);
            Assert.That(session.GetCurrentSummary().MineHits, Is.EqualTo(0));
            Assert.That(session.GetCurrentSummary().Miss, Is.EqualTo(0));
            Assert.That(session.GetCurrentSummary().Combo, Is.EqualTo(1));

            // Hit mine 3 within +/-135ms at 1.5x rate (+120ms = +1_200_000 ticks, outside 1.0x +/-90ms!).
            session.Press(2, 31_200_000);
            session.Release(2, 31_400_000);
            Assert.That(session.IsNoteJudged(3), Is.True);
            var afterMine = session.GetCurrentSummary();
            Assert.That(afterMine.MineHits, Is.EqualTo(1));
            Assert.That(afterMine.Combo, Is.EqualTo(0));
            Assert.That(afterMine.AccuracyPercent, Is.EqualTo(0.0)); // 2.0 - 7.0 clamped to >= 0%
            Assert.That(afterMine.Events[^1].IsMineHit, Is.True);

            // Hit tap 4 cleanly.
            session.Press(3, 40_000_000);
            session.Release(3, 40_200_000);
            var summary = session.Finish();
            Assert.That(summary.MineHits, Is.EqualTo(1));
            Assert.That(summary.Miss, Is.EqualTo(0));
            Assert.That(summary.AccuracyE5, Is.GreaterThanOrEqualTo(0L));
            Assert.That(summary.Score, Is.InRange(0, 1_000_000));
        }

        [Test]
        public void TimedOdRuleset_WindowsScalePreservingFullMiss_AndRescueNeverOutscoresCleanHold()
        {
            var cfgFull = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, overallDifficulty: 8.0, windowScale: 1.0);
            var cfgTight = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, overallDifficulty: 8.0, windowScale: 0.5);

            var wFull = VsrgTimedOdRuleset.ComputeWindows(cfgFull);
            var wTight = VsrgTimedOdRuleset.ComputeWindows(cfgTight);
            var relFull = VsrgTimedOdRuleset.ComputeReleaseWindows(cfgFull);

            Assert.That(wFull.Marvelous, Is.EqualTo(160_000L));
            Assert.That(wFull.Perfect, Is.EqualTo(400_000L));
            Assert.That(wFull.Great, Is.EqualTo(730_000L));
            Assert.That(wFull.Good, Is.EqualTo(1_030_000L));
            Assert.That(wFull.Bad, Is.EqualTo(1_270_000L));
            Assert.That(wFull.Miss, Is.EqualTo(1_640_000L));

            // Shrinking WindowScale < 1.0 shrinks hit windows while preserving full Miss window!
            Assert.That(wTight.Marvelous, Is.EqualTo(80_000L));
            Assert.That(wTight.Perfect, Is.EqualTo(200_000L));
            Assert.That(wTight.Miss, Is.EqualTo(wFull.Miss));

            // Release window is 1.5x tap window.
            Assert.That(relFull.Marvelous, Is.EqualTo(240_000L));
            Assert.That(relFull.Miss, Is.EqualTo(2_460_000L));

            // Compare clean hold vs dropped-and-rescued hold with identical head and release timing.
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Tap, 1_000_000, 1_000_000),
                new VsrgNoteEntry(1, 1, NoteType.Hold, 2_000_000, 10_000_000)
            };
            var ruleset = new VsrgTimedOdRuleset();

            // Clean play: tap Marv + hold head Marv + hold release Marv.
            var clean = ruleset.CreateSession(notes, cfgFull);
            clean.Press(0, 1_000_000);
            clean.Release(0, 1_200_000);
            clean.Press(1, 2_000_000);
            clean.Release(1, 10_000_000);
            var cleanSum = clean.Finish();
            Assert.That(clean.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Completed));
            Assert.That(cleanSum.Score, Is.EqualTo(1_000_000));
            Assert.That(cleanSum.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
            Assert.That(cleanSum.MaxCombo, Is.EqualTo(3));

            // Rescued play: tap Marv + hold head Marv + early drop at 5_000_000 + relight at 6_000_000 + exact release at 10_000_000.
            var rescue = ruleset.CreateSession(notes, cfgFull);
            rescue.Press(0, 1_000_000);
            rescue.Release(0, 1_200_000);
            rescue.Press(1, 2_000_000);
            rescue.Release(1, 5_000_000);
            Assert.That(rescue.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));
            Assert.That(rescue.GetCurrentSummary().Combo, Is.EqualTo(0));
            Assert.That(rescue.GetCurrentSummary().HoldDrops, Is.EqualTo(1));

            rescue.Press(1, 6_000_000);
            Assert.That(rescue.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            rescue.Release(1, 10_000_000);
            Assert.That(rescue.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Completed));

            var rescueSum = rescue.Finish();
            Assert.That(rescueSum.Good, Is.EqualTo(1)); // Rescued release capped at Good!
            Assert.That(rescueSum.Marvelous, Is.EqualTo(2));
            Assert.That(rescueSum.MaxCombo, Is.EqualTo(2)); // Broken head combo never restored!
            Assert.That(rescueSum.Score, Is.LessThan(cleanSum.Score));
            Assert.That(rescueSum.AccuracyE5, Is.LessThan(cleanSum.AccuracyE5));

            // Weighted accuracy exact check: (305 + 305 + 100) / (305 * 3) = 710 / 915.
            long expectedE5 = (long)((2L * 710L * 10_000_000L + 915L) / (2L * 915L));
            Assert.That(rescueSum.AccuracyE5, Is.EqualTo(expectedE5));
        }

        [Test]
        public void TimedOdRuleset_OverholdLateMiss_HeadMissRescue_AndMineCountsAsMissWeight()
        {
            var cfg = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, overallDifficulty: 5.0);
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Hold, 1_000_000, 5_000_000),  // overheld past End + 1.5*173ms
                new VsrgNoteEntry(1, 1, NoteType.Hold, 10_000_000, 18_000_000), // head missed, then relit & rescued
                new VsrgNoteEntry(2, 2, NoteType.Mine, 22_000_000, 22_000_000), // hit mine
                new VsrgNoteEntry(3, 3, NoteType.Mine, 26_000_000, 26_000_000)  // untouched mine
            };

            var session = new VsrgTimedOdRuleset().CreateSession(notes, cfg);

            // Press hold 0 cleanly, never release until way past End + 1.5*173ms (5_000_000 + 2_595_000 = 7_595_000).
            session.Press(0, 1_000_000);
            session.AdvanceTo(8_000_000);
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Dropped));
            Assert.That(session.GetCurrentSummary().HoldDrops, Is.EqualTo(1));
            Assert.That(session.GetCurrentSummary().Miss, Is.EqualTo(1));
            session.Release(0, 8_500_000);

            // Let hold 1 head miss (> 10_000_000 + 1_730_000 = 11_730_000), then relight at 13_000_000 and catch release at 18_000_000.
            session.AdvanceTo(12_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Dropped));
            session.Press(1, 13_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.DroppedRelit));
            session.Release(1, 18_000_000);
            Assert.That(session.GetHoldState(1), Is.EqualTo(VsrgHoldVisualState.Completed));

            // Hit mine 2 cleanly; leave mine 3 untouched.
            session.Press(2, 22_000_000);
            session.Release(2, 22_200_000);

            var summary = session.Finish();
            // Judgments: hold0 head Marv (305), hold0 tail late Miss (0), hold1 head Miss (0), hold1 tail rescue Good (100), mine2 hit (0).
            Assert.That(summary.Marvelous, Is.EqualTo(1));
            Assert.That(summary.Good, Is.EqualTo(1));
            Assert.That(summary.Miss, Is.EqualTo(2));
            Assert.That(summary.MineHits, Is.EqualTo(1));
            Assert.That(summary.Combo, Is.EqualTo(0));
            Assert.That(session.IsNoteJudged(3), Is.False); // mine 3 pass-through safe

            long expectedE5 = (long)((2L * (305L + 100L) * 10_000_000L + (305L * 5L)) / (2L * 305L * 5L));
            Assert.That(summary.AccuracyE5, Is.EqualTo(expectedE5));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        public void PauseAndResumeSuspendsActiveHoldWithoutBreakingComboWhenRepressed(ulong rulesetId)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(rulesetId, out var ruleset), Is.True);
            var cfg = new VsrgJudgeConfig(keyCount: 4, ratePermille: 1000, overallDifficulty: 5.0, judgeLevel: 4);
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Hold, 1_000_000, 10_000_000),
                new VsrgNoteEntry(1, 1, NoteType.Tap, 12_000_000, 12_000_000)
            };

            var session = ruleset.CreateSession(notes, cfg);
            session.Press(0, 1_000_000);
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Active));

            // Pause at 4_000_000, release key 0 while paused, resume, re-press key 0 within miss window.
            session.Pause(4_000_000);
            session.Release(0, 4_000_000);
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Active));
            session.Resume(4_000_000);

            session.Press(0, 4_500_000); // +50ms after pause -> inside miss window, resumes hold cleanly!
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Active));
            Assert.That(session.GetCurrentSummary().HoldDrops, Is.EqualTo(0));

            session.Release(0, 10_000_000);
            Assert.That(session.GetHoldState(0), Is.EqualTo(VsrgHoldVisualState.Completed));

            session.Press(1, 12_000_000);
            session.Release(1, 12_200_000);

            var summary = session.Finish();
            Assert.That(summary.Miss, Is.EqualTo(0));
            Assert.That(summary.HoldDrops, Is.EqualTo(0));
            Assert.That(summary.Score, Is.EqualTo(1_000_000));
            Assert.That(summary.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [CancelAfter(HangGuard.LimitMs)]
        public void BoundedProperty_LiveVsOrtrRejudgeAndPlayEvaluator_BitForBitParity_300Seeds(ulong rulesetId)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(rulesetId, out var ruleset), Is.True);

            int[] keyCounts = { 4, 5, 7, 8, 10 };
            int[] rates = { 750, 1000, 1250, 1500 };
            double[] windowScales = { 0.7, 1.0, 1.2 };

            for (int seed = 1; seed <= 300; seed++)
            {
                var rng = new Random(seed * 7919 + (int)rulesetId * 104729);
                int keyCount = keyCounts[rng.Next(keyCounts.Length)];
                ulong scratchMask = keyCount == 8 ? 1UL : 0UL;
                int ratePermille = rates[rng.Next(rates.Length)];
                double od = Math.Round(rng.NextDouble() * 10.0, 1);
                int judgeLevel = JudgeLevels.Min + rng.Next(JudgeLevels.Max - JudgeLevels.Min + 1);
                double windowScale = windowScales[rng.Next(windowScales.Length)];
                int audioOffsetMs = rng.Next(-40, 41);
                int releaseOffsetMs = rng.Next(-25, 26);

                long pressOffsetTicks = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
                long releaseOffsetTicks = checked((long)releaseOffsetMs * ratePermille * 10L);

                var config = new VsrgJudgeConfig(
                    keyCount,
                    scratchMask,
                    ratePermille,
                    od,
                    judgeLevel,
                    windowScale,
                    pressOffsetTicks,
                    releaseOffsetTicks);

                var tickWindows = rulesetId == OrtrReplay.RulesetVsrgContinuous
                    ? VsrgContinuousRuleset.ComputeWindows(config)
                    : VsrgTimedOdRuleset.ComputeWindows(config);

                var (vsrgNotes, ortmChart, difficulty) = GenerateChart(rng, keyCount, scratchMask, od);
                var (events, pauses) = GenerateAdversarialInputs(rng, vsrgNotes, keyCount, pressOffsetTicks, releaseOffsetTicks);

                // Drive live session with randomized frame-jitter AdvanceTo calls between events.
                var liveSession = ruleset.CreateSession(vsrgNotes, config);
                int pauseIdx = 0;
                bool pauseOpen = false;
                long cursorRaw = -5_000_000L;

                for (int i = 0; i < events.Count; i++)
                {
                    while (pauseIdx < pauses.Count && i >= pauses[pauseIdx].EndEventIndex)
                    {
                        if (pauseOpen)
                        {
                            liveSession.Resume(pauses[pauseIdx].TimeTicks);
                            pauseOpen = false;
                        }
                        pauseIdx++;
                    }

                    if (!pauseOpen && pauseIdx < pauses.Count
                        && i >= pauses[pauseIdx].StartEventIndex
                        && i < pauses[pauseIdx].EndEventIndex)
                    {
                        liveSession.Pause(pauses[pauseIdx].TimeTicks);
                        pauseOpen = true;
                    }

                    var ev = events[i];
                    if (!pauseOpen && ev.TimeTicks > cursorRaw)
                    {
                        // Inject 1..3 jittered frame ticks before the event.
                        int frames = 1 + rng.Next(3);
                        for (int f = 1; f <= frames; f++)
                        {
                            long frameTick = cursorRaw + ((ev.TimeTicks - cursorRaw) * f) / (frames + 1);
                            liveSession.AdvanceTo(frameTick);
                        }
                        cursorRaw = ev.TimeTicks;
                    }

                    if (ev.Kind == OrtrEventKind.Press)
                        liveSession.Press(ev.Key, ev.TimeTicks);
                    else
                        liveSession.Release(ev.Key, ev.TimeTicks);
                }

                if (pauseOpen && pauseIdx < pauses.Count)
                    liveSession.Resume(pauses[pauseIdx].TimeTicks);

                var liveSummary = liveSession.Finish();
                AssertSummaryInvariants(liveSummary, seed, rulesetId);

                // Serialize to .ortr in memory, read back, and re-judge against OrtmChart, BeatmapDifficulty, and PlayEvaluator.
                var releaseWindows = ruleset.ReleaseWindowsFor(config);
                var replay = new OrtrReplay
                {
                    Version = OrtrPackage.Version,
                    ChartHash = SyntheticChartHash,
                    Ruleset = rulesetId,
                    RulesVersion = ruleset.RulesVersion,
                    KeyCount = keyCount,
                    ScratchMask = scratchMask == 0UL ? null : scratchMask,
                    RatePermille = (ulong)ratePermille,
                    AudioOffsetMs = audioOffsetMs,
                    ReleaseOffsetMs = releaseOffsetMs,
                    WindowsTicks = new[]
                    {
                        tickWindows.Marvelous,
                        tickWindows.Perfect,
                        tickWindows.Great,
                        tickWindows.Good,
                        tickWindows.Bad,
                        tickWindows.Miss
                    },
                    ReleaseWindowsTicks = new[]
                    {
                        releaseWindows.Marvelous,
                        releaseWindows.Perfect,
                        releaseWindows.Great,
                        releaseWindows.Good,
                        releaseWindows.Bad,
                        releaseWindows.Miss
                    },
                    Events = events,
                    Pauses = pauses,
                    Results = new OrtrResults
                    {
                        Counts = new[]
                        {
                            (ulong)liveSummary.Marvelous,
                            (ulong)liveSummary.Perfect,
                            (ulong)liveSummary.Great,
                            (ulong)liveSummary.Good,
                            (ulong)liveSummary.Bad,
                            (ulong)liveSummary.Miss
                        },
                        Score = (ulong)liveSummary.Score,
                        Accuracy = (ulong)liveSummary.AccuracyE5,
                        MaxCombo = (ulong)liveSummary.MaxCombo
                    }
                };

                using var ms = new MemoryStream();
                OrtrPackage.Write(ms, replay);
                ms.Position = 0;
                var readBack = OrtrPackage.Read(ms);

                var (ortmVsrg, viaOrtm) = OrtrPackage.RejudgeVsrg(readBack.Replay, ortmChart);
                var viaDiff = OrtrPackage.Rejudge(readBack.Replay, difficulty);
                var eval = PlayEvaluator.EvaluateDetailed(
                    readBack.Replay,
                    $"Replays/seed-{rulesetId}-{seed}.ortr",
                    readBack.ReplaySha256,
                    ms.Length,
                    12345L,
                    difficulty: difficulty);

                string ctx = $"seed={seed} ruleset={rulesetId} keys={keyCount} rate={ratePermille} od={od} j={judgeLevel} ws={windowScale} off=({audioOffsetMs},{releaseOffsetMs}) ev={events.Count} p={pauses.Count}";
                if (!viaOrtm.MatchesStoredResults)
                {
                    string liveW = $"{tickWindows.Marvelous},{tickWindows.Perfect},{tickWindows.Great},{tickWindows.Good},{tickWindows.Bad},{tickWindows.Miss}";
                    string rbW = readBack.Replay.WindowsTicks == null ? "null" : string.Join(",", readBack.Replay.WindowsTicks);
                    string liveEvs = string.Join(", ", liveSummary.Events.Select(e => $"n{e.NoteIndex}:{e.Judgement}(rel={e.IsRelease},mine={e.IsMineHit},t={e.ChartTicks})"));
                    string rejEvs = string.Join(", ", ortmVsrg.Events.Select(e => $"n{e.NoteIndex}:{e.Judgement}(rel={e.IsRelease},mine={e.IsMineHit},t={e.ChartTicks})"));
                    Assert.Fail($"{ctx}: {viaOrtm.MismatchDetail}\nLIVE_W={liveW} RB_W={rbW} OD_CHART={ortmChart.OverallDifficulty}\nLIVE: {liveEvs}\nREJ : {rejEvs}");
                }
                Assert.That(viaDiff, Is.EqualTo(viaOrtm), $"{ctx}: Ortm vs Difficulty rejudge diverged");
                Assert.That(eval.Rejudged, Is.True, $"{ctx}: PlayEvaluator did not rejudge");
                Assert.That(eval.MatchesStoredResults, Is.True, $"{ctx}: PlayEvaluator mismatch: {eval.MismatchDetail}");
                Assert.That(eval.Record.Mode, Is.EqualTo(GameMode.Vsrg), ctx);
                Assert.That(eval.Record.KeyCount, Is.EqualTo(keyCount), ctx);
                Assert.That(eval.Record.ScratchMask, Is.EqualTo(scratchMask), ctx);
                Assert.That(eval.Record.Score, Is.EqualTo(liveSummary.Score), ctx);
                Assert.That(eval.Record.AccuracyE5, Is.EqualTo(liveSummary.AccuracyE5), ctx);
                Assert.That(eval.Record.MaxCombo, Is.EqualTo(liveSummary.MaxCombo), ctx);
                Assert.That(eval.Record.Marvelous, Is.EqualTo(liveSummary.Marvelous), ctx);
                Assert.That(eval.Record.Perfect, Is.EqualTo(liveSummary.Perfect), ctx);
                Assert.That(eval.Record.Great, Is.EqualTo(liveSummary.Great), ctx);
                Assert.That(eval.Record.Good, Is.EqualTo(liveSummary.Good), ctx);
                Assert.That(eval.Record.Bad, Is.EqualTo(liveSummary.Bad), ctx);
                Assert.That(eval.Record.Miss, Is.EqualTo(liveSummary.Miss), ctx);
            }
        }

        [Test]
        public void OrtrRejudgeAndPlayEvaluator_DetectTamperedStoredResults_AndPersistVsrgFields()
        {
            var notes = new[]
            {
                new VsrgNoteEntry(0, 0, NoteType.Tap, 1_000_000, 1_000_000),
                new VsrgNoteEntry(1, 7, NoteType.Hold, 2_000_000, 6_000_000),
                new VsrgNoteEntry(2, 3, NoteType.Mine, 8_000_000, 8_000_000)
            };
            var difficulty = new BeatmapDifficulty
            {
                Name = "7K+1 Test",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                OverallDifficulty = 7.5,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, TypeString = "tap", Time = TimeSpan.FromTicks(1_000_000) },
                    new() { Column = 7, TypeString = "hold", RawStartTime = TimeSpan.FromTicks(2_000_000), EndTime = TimeSpan.FromTicks(6_000_000) },
                    new() { Column = 3, TypeString = "mine", Time = TimeSpan.FromTicks(8_000_000) }
                }
            };

            var timedCfg = new VsrgJudgeConfig(8, 1UL, 1000, difficulty.OverallDifficulty);
            var timedWin = VsrgTimedOdRuleset.ComputeWindows(timedCfg);
            var timedRel = VsrgTimedOdRuleset.ComputeReleaseWindows(timedCfg);
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                ChartHash = SyntheticChartHash,
                Ruleset = OrtrReplay.RulesetVsrgTimedOd,
                RulesVersion = VsrgTimedOdRuleset.Version,
                KeyCount = 8,
                ScratchMask = 1UL,
                RatePermille = 1000,
                WindowsTicks = new[] { timedWin.Marvelous, timedWin.Perfect, timedWin.Great, timedWin.Good, timedWin.Bad, timedWin.Miss },
                ReleaseWindowsTicks = new[] { timedRel.Marvelous, timedRel.Perfect, timedRel.Great, timedRel.Good, timedRel.Bad, timedRel.Miss },
                Events = new List<OrtrEvent>
                {
                    new(1_000_000, 0, OrtrEventKind.Press),
                    new(1_200_000, 0, OrtrEventKind.Release),
                    new(2_000_000, 7, OrtrEventKind.Press),
                    new(6_000_000, 7, OrtrEventKind.Release)
                },
                Results = new OrtrResults
                {
                    Counts = new ulong[] { 1, 2, 0, 0, 0, 0 }, // tampered counts
                    Score = 500_000UL,
                    Accuracy = 5_000_000UL,
                    MaxCombo = 1UL
                }
            };

            var rejudged = OrtrPackage.Rejudge(replay, difficulty);
            Assert.That(rejudged.MatchesStoredResults, Is.False);
            Assert.That(rejudged.MismatchDetail, Does.Contain("counts").And.Contain("score").And.Contain("accuracy").And.Contain("maxCombo"));
            Assert.That(rejudged.Summary.Marvelous, Is.EqualTo(3));
            Assert.That(rejudged.Summary.Score, Is.EqualTo(1_000_000));
            Assert.That(rejudged.Summary.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));

            var eval = PlayEvaluator.EvaluateDetailed(replay, "Replays/tampered-vsrg.ortr", "abc", 1024, 999L, difficulty: difficulty);
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.MatchesStoredResults, Is.False);
            Assert.That(eval.Record.Mode, Is.EqualTo(GameMode.Vsrg));
            Assert.That(eval.Record.KeyCount, Is.EqualTo(8));
            Assert.That(eval.Record.ScratchMask, Is.EqualTo(1UL));
            Assert.That(eval.Record.Score, Is.EqualTo(1_000_000L));
            Assert.That(eval.Record.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
            Assert.That(eval.Record.MaxCombo, Is.EqualTo(3));
            Assert.That(eval.Record.Marvelous, Is.EqualTo(3));
            Assert.That(eval.Record.Miss, Is.EqualTo(0));
            Assert.That(notes.Length, Is.EqualTo(3));
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous, new[] { "mirror" }, 5)]
        [TestCase(OrtrReplay.RulesetVsrgContinuous, new[] { "no-ln" }, 4)]
        [TestCase(OrtrReplay.RulesetVsrgContinuous, new[] { "no-mines" }, 6)]
        [TestCase(OrtrReplay.RulesetVsrgContinuous, new[] { "random=774123" }, 5)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, new[] { "mirror" }, 4)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, new[] { "no-ln" }, 4)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, new[] { "no-mines" }, 4)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, new[] { "random=991823" }, 4)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd, new[] { "random=424242", "no-ln", "no-mines" }, 4)]
        public void OrtrRejudgeVsrgAndPlayEvaluator_ApplyChartTransformMods_AgainstUntransformedSourceChart(
            ulong rulesetId,
            string[] modIds,
            int judgeLevel)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(rulesetId, out var ruleset), Is.True);

            // 8K (7K+1 scratch on lane 0) untransformed source chart containing scratch, non-scratch taps, holds, and mines.
            var sourceDiff = new BeatmapDifficulty
            {
                Name = "7K+1 Mod Source",
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                OverallDifficulty = 7.0,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, TypeString = "tap", Time = TimeSpan.FromTicks(1_000_000) },
                    new() { Column = 1, TypeString = "tap", Time = TimeSpan.FromTicks(3_000_000) },
                    new() { Column = 2, TypeString = "hold", RawStartTime = TimeSpan.FromTicks(5_000_000), EndTime = TimeSpan.FromTicks(11_000_000) },
                    new() { Column = 5, TypeString = "mine", Time = TimeSpan.FromTicks(14_000_000) },
                    new() { Column = 7, TypeString = "hold", RawStartTime = TimeSpan.FromTicks(17_000_000), EndTime = TimeSpan.FromTicks(22_000_000) }
                }
            };
            sourceDiff.Summarize();

            var sourceOrtm = new OrtmChart
            {
                Name = sourceDiff.Name,
                Mode = GameMode.Vsrg,
                KeyCount = 8,
                ScratchMask = 1UL,
                OverallDifficulty = 7.0,
                Notes = new List<OrtmNote>
                {
                    new(1_000_000, 0, OrtmNoteKind.Tap),
                    new(3_000_000, 1, OrtmNoteKind.Tap),
                    new(5_000_000, 2, OrtmNoteKind.Hold, HoldLengthTicks: 6_000_000),
                    new(14_000_000, 5, OrtmNoteKind.Mine),
                    new(17_000_000, 7, OrtmNoteKind.Hold, HoldLengthTicks: 5_000_000)
                }
            };

            Assert.That(VsrgChartTransforms.TryParseFromMods(modIds, out var options), Is.True);
            BeatmapDifficulty transformedDiff = VsrgChartTransforms.Apply(sourceDiff, options);

            var liveNotes = new VsrgNoteEntry[transformedDiff.Notes.Count];
            for (int i = 0; i < transformedDiff.Notes.Count; i++)
            {
                var n = transformedDiff.Notes[i];
                liveNotes[i] = new VsrgNoteEntry(i, n.Column, n.Type, n.StartTime.Ticks, n.EffectiveEndTime.Ticks);
            }

            var config = new VsrgJudgeConfig(8, 1UL, 1000, 7.0, judgeLevel, 1.0);
            var windows = rulesetId == OrtrReplay.RulesetVsrgContinuous
                ? VsrgContinuousRuleset.ComputeWindows(config)
                : VsrgTimedOdRuleset.ComputeWindows(config);

            // Generate inputs targeting every transformed non-mine note, plus a press at the original mine tick when NoMines is active.
            var rawEvents = new List<OrtrEvent>();
            foreach (var n in liveNotes)
            {
                if (n.Type == NoteType.Mine) continue;
                rawEvents.Add(new OrtrEvent(n.StartTicks, n.Column, OrtrEventKind.Press));
                long relTicks = n.Type == NoteType.Hold ? n.EndTicks : n.StartTicks + 200_000L;
                rawEvents.Add(new OrtrEvent(relTicks, n.Column, OrtrEventKind.Release));
            }
            if (options.NoMines)
            {
                // Pressing on the removed mine's mapped column at 14_000_000 must stay clean (0 mine hits).
                byte[] colMap = VsrgChartTransforms.BuildColumnMap(8, 1UL, options);
                rawEvents.Add(new OrtrEvent(14_000_000, colMap[5], OrtrEventKind.Press));
                rawEvents.Add(new OrtrEvent(14_200_000, colMap[5], OrtrEventKind.Release));
            }
            rawEvents.Sort((a, b) => a.TimeTicks.CompareTo(b.TimeTicks));

            var liveSession = ruleset.CreateSession(liveNotes, config);
            foreach (var ev in rawEvents)
            {
                if (ev.Kind == OrtrEventKind.Press) liveSession.Press(ev.Key, ev.TimeTicks);
                else liveSession.Release(ev.Key, ev.TimeTicks);
            }
            var liveSummary = liveSession.Finish();
            Assert.That(liveSummary.Score, Is.EqualTo(1_000_000));
            Assert.That(liveSummary.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
            Assert.That(liveSummary.Miss, Is.EqualTo(0));
            Assert.That(liveSummary.MineHits, Is.EqualTo(0));

            var relWindows = ruleset.ReleaseWindowsFor(config);
            var replay = new OrtrReplay
            {
                Version = OrtrPackage.Version,
                ChartHash = SyntheticChartHash,
                Ruleset = rulesetId,
                RulesVersion = ruleset.RulesVersion,
                KeyCount = 8,
                ScratchMask = 1UL,
                Mods = new List<string>(modIds),
                RatePermille = 1000,
                WindowsTicks = new[] { windows.Marvelous, windows.Perfect, windows.Great, windows.Good, windows.Bad, windows.Miss },
                ReleaseWindowsTicks = new[] { relWindows.Marvelous, relWindows.Perfect, relWindows.Great, relWindows.Good, relWindows.Bad, relWindows.Miss },
                Events = rawEvents,
                Results = new OrtrResults
                {
                    Counts = new[] { (ulong)liveSummary.Marvelous, (ulong)liveSummary.Perfect, (ulong)liveSummary.Great, (ulong)liveSummary.Good, (ulong)liveSummary.Bad, (ulong)liveSummary.Miss },
                    Score = (ulong)liveSummary.Score,
                    Accuracy = (ulong)liveSummary.AccuracyE5,
                    MaxCombo = (ulong)liveSummary.MaxCombo
                }
            };

            // Re-judge against the UNTRANSFORMED source chart (both BeatmapDifficulty and OrtmChart) and PlayEvaluator.
            var (rejudgedDiffSummary, rejudgedDiff) = OrtrPackage.RejudgeVsrg(replay, sourceDiff);
            var rejudgedOrtm = OrtrPackage.Rejudge(replay, sourceOrtm);
            var eval = PlayEvaluator.EvaluateDetailed(replay, "Replays/mod-parity.ortr", "sha-mod", 512L, 100L, difficulty: sourceDiff);

            Assert.That(rejudgedDiff.MatchesStoredResults, Is.True, $"BeatmapDifficulty mismatch: {rejudgedDiff.MismatchDetail}");
            Assert.That(rejudgedOrtm.MatchesStoredResults, Is.True, $"OrtmChart mismatch: {rejudgedOrtm.MismatchDetail}");
            Assert.That(rejudgedOrtm, Is.EqualTo(rejudgedDiff));
            Assert.That(rejudgedDiffSummary.MineHits, Is.EqualTo(0));
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.MatchesStoredResults, Is.True, $"PlayEvaluator mismatch: {eval.MismatchDetail}");
            Assert.That(eval.Record.Score, Is.EqualTo(1_000_000L));
            Assert.That(eval.Record.AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
            Assert.That(eval.Record.Miss, Is.EqualTo(0));
            if (rulesetId == OrtrReplay.RulesetVsrgContinuous)
            {
                // Verifies J4 secondary pass also applies replay.Mods!
                Assert.That(eval.Record.R7Score, Is.EqualTo(1_000_000L));
                Assert.That(eval.Record.R7AccuracyE5, Is.EqualTo(TimingAccuracy.MaxAccuracyE5));
                Assert.That(eval.Record.R7Miss, Is.EqualTo(0));
            }
        }

        private static void AssertSummaryInvariants(VsrgJudgeSummary s, int seed, ulong rulesetId)
        {
            Assert.That(s.Score, Is.InRange(0, 1_000_000), $"seed={seed} r={rulesetId}: Score out of range");
            Assert.That(s.AccuracyE5, Is.InRange(0L, TimingAccuracy.MaxAccuracyE5), $"seed={seed} r={rulesetId}: AccuracyE5 out of range");
            Assert.That(s.AccuracyPercent, Is.InRange(0.0, 100.0), $"seed={seed} r={rulesetId}: AccuracyPercent out of range");
            Assert.That(s.MaxCombo, Is.GreaterThanOrEqualTo(s.Combo), $"seed={seed} r={rulesetId}: MaxCombo < Combo");
            Assert.That(double.IsFinite(s.MeanErrorMs), Is.True, $"seed={seed} r={rulesetId}: MeanErrorMs non-finite");
            Assert.That(double.IsFinite(s.UnstableRate) && s.UnstableRate >= 0.0, Is.True, $"seed={seed} r={rulesetId}: UR invalid");
            Assert.That(s.TotalJudged, Is.EqualTo(s.Marvelous + s.Perfect + s.Great + s.Good + s.Bad + s.Miss + s.MineHits));
        }

        private static (List<VsrgNoteEntry> Notes, OrtmChart Chart, BeatmapDifficulty Diff) GenerateChart(
            Random rng,
            int keyCount,
            ulong scratchMask,
            double od)
        {
            int count = 6 + rng.Next(18);
            var rawNotes = new List<(byte Col, NoteType Type, long Start, long End)>(count);
            long[] laneFreeAt = new long[keyCount];
            long t = 2_000_000L;

            for (int i = 0; i < count; i++)
            {
                // Advance time or emit simultaneous chord on distinct lanes.
                if (i == 0 || rng.NextDouble() < 0.72)
                    t += rng.Next(2_200_000, 6_500_000);

                byte col = (byte)rng.Next(keyCount);
                if (t < laneFreeAt[col]) continue;

                double roll = rng.NextDouble();
                if (roll < 0.18)
                {
                    rawNotes.Add((col, NoteType.Mine, t, t));
                    laneFreeAt[col] = t + 1_500_000L;
                }
                else if (roll < 0.52)
                {
                    long len = rng.Next(2_000_000, 8_000_000);
                    rawNotes.Add((col, NoteType.Hold, t, t + len));
                    laneFreeAt[col] = t + len + 3_000_000L;
                }
                else
                {
                    rawNotes.Add((col, NoteType.Tap, t, t));
                    laneFreeAt[col] = t + 1_500_000L;
                }
            }

            // Shuffle note order occasionally to verify unsorted-note determinism.
            if (rng.NextDouble() < 0.5)
            {
                for (int i = rawNotes.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (rawNotes[i], rawNotes[j]) = (rawNotes[j], rawNotes[i]);
                }
            }

            var vsrgNotes = new List<VsrgNoteEntry>(rawNotes.Count);
            var ortmNotes = new List<OrtmNote>(rawNotes.Count);
            var hitNotes = new List<HitNote>(rawNotes.Count);

            for (int i = 0; i < rawNotes.Count; i++)
            {
                var (col, type, start, end) = rawNotes[i];
                vsrgNotes.Add(new VsrgNoteEntry(i, col, type, start, end));
                OrtmNoteKind kind = type switch
                {
                    NoteType.Hold => OrtmNoteKind.Hold,
                    NoteType.Mine => OrtmNoteKind.Mine,
                    _ => OrtmNoteKind.Tap
                };
                ortmNotes.Add(new OrtmNote(start, col, kind, type == NoteType.Hold ? end - start : 0L));
                hitNotes.Add(new HitNote
                {
                    Column = col,
                    TypeString = type switch { NoteType.Hold => "hold", NoteType.Mine => "mine", _ => "tap" },
                    RawStartTime = TimeSpan.FromTicks(start),
                    EndTime = type == NoteType.Hold ? TimeSpan.FromTicks(end) : null
                });
            }

            var ortmChart = new OrtmChart
            {
                Name = "Fuzz",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = od,
                Notes = ortmNotes
            };
            var diff = new BeatmapDifficulty
            {
                Name = "Fuzz",
                Mode = GameMode.Vsrg,
                KeyCount = keyCount,
                ScratchMask = scratchMask,
                OverallDifficulty = od,
                Notes = hitNotes
            };
            diff.Summarize();
            return (vsrgNotes, ortmChart, diff);
        }

        private static (List<OrtrEvent> Events, List<OrtrPause> Pauses) GenerateAdversarialInputs(
            Random rng,
            List<VsrgNoteEntry> notes,
            int keyCount,
            long pressOffsetTicks,
            long releaseOffsetTicks)
        {
            var rawEvents = new List<(long Time, byte Col, OrtrEventKind Kind, bool PauseMarker)>();
            long releaseTotal = pressOffsetTicks + releaseOffsetTicks;

            foreach (var n in notes)
            {
                double action = rng.NextDouble();
                if (n.Type == NoteType.Mine)
                {
                    // 35% hit mine intentionally, 65% pass untouched.
                    if (action < 0.35)
                    {
                        long pt = n.StartTicks + pressOffsetTicks + rng.Next(-600_000, 600_001);
                        rawEvents.Add((pt, n.Column, OrtrEventKind.Press, false));
                        rawEvents.Add((pt + 300_000L, n.Column, OrtrEventKind.Release, false));
                    }
                    continue;
                }

                if (action < 0.12) continue; // full miss

                long pressErr = rng.Next(-1_900_000, 1_900_001);
                long pressRaw = n.StartTicks + pressOffsetTicks + pressErr;
                rawEvents.Add((pressRaw, n.Column, OrtrEventKind.Press, false));

                // Occasionally inject hostile duplicate press right after.
                if (rng.NextDouble() < 0.1)
                    rawEvents.Add((pressRaw + 50_000L, n.Column, OrtrEventKind.Press, false));

                if (n.Type == NoteType.Hold)
                {
                    double holdBehavior = rng.NextDouble();
                    if (holdBehavior < 0.25)
                    {
                        // Early drop + relight rescue attempt.
                        long mid = n.StartTicks + (n.EndTicks - n.StartTicks) / 3;
                        long dropRaw = Math.Max(pressRaw + 100_000L, mid + releaseTotal);
                        rawEvents.Add((dropRaw, n.Column, OrtrEventKind.Release, false));
                        long relightRaw = dropRaw + 350_000L;
                        rawEvents.Add((relightRaw, n.Column, OrtrEventKind.Press, false));
                        long tailRaw = Math.Max(relightRaw + 100_000L, n.EndTicks + releaseTotal + rng.Next(-800_000, 800_001));
                        rawEvents.Add((tailRaw, n.Column, OrtrEventKind.Release, false));
                    }
                    else if (holdBehavior < 0.40)
                    {
                        // Overhold past tail.
                        long lateRaw = Math.Max(pressRaw + 100_000L, n.EndTicks + releaseTotal + 4_500_000L);
                        rawEvents.Add((lateRaw, n.Column, OrtrEventKind.Release, false));
                    }
                    else
                    {
                        long relRaw = Math.Max(pressRaw + 100_000L, n.EndTicks + releaseTotal + rng.Next(-1_200_000, 1_200_001));
                        rawEvents.Add((relRaw, n.Column, OrtrEventKind.Release, false));
                    }
                }
                else
                {
                    rawEvents.Add((pressRaw + rng.Next(150_000, 600_000), n.Column, OrtrEventKind.Release, false));
                }
            }

            // Inject 1..3 ghost/noise presses & stray releases.
            int noise = rng.Next(1, 4);
            for (int k = 0; k < noise; k++)
            {
                byte col = (byte)rng.Next(keyCount);
                long nt = rng.Next(-1_000_000, 35_000_000);
                rawEvents.Add((nt, col, rng.NextDouble() < 0.5 ? OrtrEventKind.Press : OrtrEventKind.Release, false));
            }

            rawEvents.Sort((a, b) => a.Time.CompareTo(b.Time));
            var events = new List<OrtrEvent>(rawEvents.Count);
            for (int i = 0; i < rawEvents.Count; i++)
                events.Add(new OrtrEvent(rawEvents[i].Time, rawEvents[i].Col, rawEvents[i].Kind));

            // Inject a realistic mid-play pause on ~35% of runs covering 0..2 release events.
            var pauses = new List<OrtrPause>();
            if (events.Count >= 4 && rng.NextDouble() < 0.35)
            {
                int startIdx = rng.Next(1, events.Count - 2);
                int endIdx = startIdx;
                long pauseTick = events[startIdx].TimeTicks;
                while (endIdx < events.Count && endIdx < startIdx + 2 && events[endIdx].TimeTicks == pauseTick)
                    endIdx++;
                pauses.Add(new OrtrPause(pauseTick, 500UL, startIdx, endIdx));
            }

            return (events, pauses);
        }
    }
}
