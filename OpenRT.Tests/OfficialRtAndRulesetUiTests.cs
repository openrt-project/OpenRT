using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Rating;
using OpenRT.Rating.Official;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class OfficialRtAndRulesetUiTests
    {
        private static long Ms(double ms) => InputTiming.MillisecondsToTicks(ms);

        private static BeatmapDifficulty MakeTypingChart(double od = 8.0) => new()
        {
            Name = "Official RT Test",
            Mode = GameMode.Typing,
            KeyCount = FormatKeys.KeyCount,
            OverallDifficulty = od,
            Notes = new List<HitNote>
            {
                new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(1000) },
                new() { Key = "s", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(1500) },
                new() { Key = "d", TypeString = "hold", StartTime = TimeSpan.FromMilliseconds(2000), EndTime = TimeSpan.FromMilliseconds(2500) },
                new() { Key = "f", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(3000) }
            }
        };

        private static OrtrReplay MakeTypingReplay(double od = 8.0, int ratePermille = 1000, bool speedScalesOd = true)
        {
            var press = OfficialRtRules.PressWindows(od, ratePermille, speedScalesOd);
            var release = OfficialRtRules.ScaleReleaseWindows(press);
            long[] windows = { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss };
            long[] releaseWindows = { release.Marvelous, release.Perfect, release.Great, release.Good, release.Bad, release.Miss };
            return new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = (ulong)ratePermille,
                WindowsTicks = windows,
                ReleaseWindowsTicks = releaseWindows,
                Events = new List<OrtrEvent>
                {
                    // Exact 0 ms hit on 'a' -> must be Perfect, NEVER Marvelous.
                    new(Ms(1000), FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Press),
                    new(Ms(1050), FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Release),
                    // +50 ms hit on 's' -> at OD 8 (Perfect 32, Good 76, OK 120) -> Good.
                    new(Ms(1550), FormatKeys.FromRhythmTyper("s"), OrtrEventKind.Press),
                    new(Ms(1600), FormatKeys.FromRhythmTyper("s"), OrtrEventKind.Release),
                    // Hold 'd': press +10 ms (Perfect), release +90 ms (within 1.5*76=114ms Good release window, excluded from UR).
                    new(Ms(2010), FormatKeys.FromRhythmTyper("d"), OrtrEventKind.Press),
                    new(Ms(2590), FormatKeys.FromRhythmTyper("d"), OrtrEventKind.Release),
                    // +95 ms hit on 'f' -> at OD 8 -> OK (HitResult.Bad).
                    new(Ms(3095), FormatKeys.FromRhythmTyper("f"), OrtrEventKind.Press),
                    new(Ms(3140), FormatKeys.FromRhythmTyper("f"), OrtrEventKind.Release)
                }
            };
        }

        [Test]
        public void OfficialRtWindowsMatchFormulaAndProduceZeroMarvelous()
        {
            Assert.That(OfficialRtRules.RealTimeWindowsMs(0.0), Is.EqualTo((80.0, 140.0, 200.0)));
            Assert.That(OfficialRtRules.RealTimeWindowsMs(5.0), Is.EqualTo((50.0, 100.0, 150.0)));
            Assert.That(OfficialRtRules.RealTimeWindowsMs(10.0), Is.EqualTo((20.0, 60.0, 100.0)));

            var sp = new ScoreProcessor
            {
                OfficialRtMode = true,
                SpeedScalesOd = true,
                OverallDifficulty = 8.0,
                SpeedMultiplier = 1.0
            };

            Assert.That(sp.ActiveOfficialRtMode, Is.True);
            Assert.That(sp.WindowMarvelous, Is.EqualTo(0.0));
            Assert.That(sp.WindowPerfect, Is.EqualTo(32.0).Within(1e-6));
            Assert.That(sp.WindowGood, Is.EqualTo(76.0).Within(1e-6));
            Assert.That(sp.WindowBad, Is.EqualTo(120.0).Within(1e-6));
            Assert.That(sp.WindowMiss, Is.EqualTo(120.0).Within(1e-6));

            // Zero error must judge as Perfect, never Marvelous; no Great tier is produced.
            Assert.That(sp.JudgeOffset(0.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(sp.JudgeOffset(32.0), Is.EqualTo(HitResult.Perfect));
            Assert.That(sp.JudgeOffset(33.0), Is.EqualTo(HitResult.Good));
            Assert.That(sp.JudgeOffset(76.0), Is.EqualTo(HitResult.Good));
            Assert.That(sp.JudgeOffset(77.0), Is.EqualTo(HitResult.Bad));
            Assert.That(sp.JudgeOffset(120.0), Is.EqualTo(HitResult.Bad));
            Assert.That(sp.JudgeOffset(121.0), Is.EqualTo(HitResult.Miss));
        }

        [Test]
        public void OfficialRtSpeedScalesOdByDefaultAndCanBeToggledOff()
        {
            // Default: SpeedScalesOd = true -> song-time windows stay unscaled so DT (1.5x) tightens real-time windows.
            var scaled = new ScoreProcessor
            {
                OfficialRtMode = true,
                SpeedScalesOd = true,
                OverallDifficulty = 5.0,
                SpeedMultiplier = 1.5
            };
            Assert.That(scaled.WindowPerfect, Is.EqualTo(50.0).Within(1e-6));
            Assert.That(scaled.WindowPerfect / 1.5, Is.EqualTo(50.0 / 1.5).Within(1e-6));
            Assert.That(
                OfficialRtRules.EffectiveOd(5.0, 1.5, speedScalesOd: true),
                Is.EqualTo(OfficialModTransforms.TransformOverallDifficultyAtRate(5.0, 1.5)).Within(1e-9));

            // Toggled off: song-time windows multiply by speed so real-time windows stay constant.
            var unscaled = new ScoreProcessor
            {
                OfficialRtMode = true,
                SpeedScalesOd = false,
                OverallDifficulty = 5.0,
                SpeedMultiplier = 1.5
            };
            Assert.That(unscaled.WindowPerfect, Is.EqualTo(75.0).Within(1e-6));
            Assert.That(unscaled.WindowPerfect / 1.5, Is.EqualTo(50.0).Within(1e-6));
            Assert.That(OfficialRtRules.EffectiveOd(5.0, 1.5, speedScalesOd: false), Is.EqualTo(5.0));

            // HT (0.75x) widens real-time windows when SpeedScalesOd is true and keeps them constant when false.
            var htScaled = new ScoreProcessor
            {
                OfficialRtMode = true,
                SpeedScalesOd = true,
                OverallDifficulty = 5.0,
                SpeedMultiplier = 0.75
            };
            Assert.That(htScaled.WindowPerfect, Is.EqualTo(50.0).Within(1e-6));
            Assert.That(htScaled.WindowPerfect / 0.75, Is.EqualTo(50.0 / 0.75).Within(1e-6));
            Assert.That(
                OfficialRtRules.EffectiveOd(5.0, 0.75, speedScalesOd: true),
                Is.EqualTo(OfficialModTransforms.TransformOverallDifficultyAtRate(5.0, 0.75)).Within(1e-9));

            var htUnscaled = new ScoreProcessor
            {
                OfficialRtMode = true,
                SpeedScalesOd = false,
                OverallDifficulty = 5.0,
                SpeedMultiplier = 0.75
            };
            Assert.That(htUnscaled.WindowPerfect, Is.EqualTo(37.5).Within(1e-6));
            Assert.That(htUnscaled.WindowPerfect / 0.75, Is.EqualTo(50.0).Within(1e-6));
            Assert.That(OfficialRtRules.EffectiveOd(5.0, 0.75, speedScalesOd: false), Is.EqualTo(5.0));
        }

        [Test]
        public void OfficialRtDiscreteAccuracyScoreHoldReleasesAndReplayParityMatch()
        {
            var chart = MakeTypingChart(8.0);
            var replay = MakeTypingReplay(8.0);

            var eval = PlayEvaluator.EvaluateDetailed(replay, "official-rt.ortr", new string('a', 64), 100, 1, null, chart);
            Assert.That(eval.Rejudged, Is.True);
            Assert.That(eval.Record.Marvelous, Is.EqualTo(0));
            Assert.That(eval.Record.Great, Is.EqualTo(0));
            // 2 Perfects ('a', 'd' head), 2 Goods ('s', 'd' release at +90ms within 114ms), 1 OK ('f'), 0 Miss.
            Assert.That(eval.Record.Perfect, Is.EqualTo(2));
            Assert.That(eval.Record.Good, Is.EqualTo(2));
            Assert.That(eval.Record.Bad, Is.EqualTo(1));
            Assert.That(eval.Record.Miss, Is.EqualTo(0));

            // Discrete accuracy: (2*100 + 2*50 + 1*25) / 5 = 325 / 5 = 65.00%.
            Assert.That(eval.Record.Accuracy, Is.EqualTo(65.0).Within(1e-6));

            // Score: comboBefore 0->300, 1->round(100*1.001)=100, 2->round(300*1.002)=301, 3->round(100*1.003)=100, 4->round(50*1.004)=50 => 851.
            long expectedScore = OfficialRtRules.ScoreDelta(HitResult.Perfect, 0)
                + OfficialRtRules.ScoreDelta(HitResult.Good, 1)
                + OfficialRtRules.ScoreDelta(HitResult.Perfect, 2)
                + OfficialRtRules.ScoreDelta(HitResult.Good, 3)
                + OfficialRtRules.ScoreDelta(HitResult.Bad, 4);
            Assert.That(eval.Record.Score, Is.EqualTo(expectedScore));

            // Hold release error (+90ms) must NOT enter HitErrorsMs (only the 4 presses: 0, +50, +10, +95).
            Assert.That(eval.HitErrorsMs, Has.Count.EqualTo(4));
            Assert.That(eval.HitErrorsMs, Is.EqualTo(new[] { 0.0, 50.0, 10.0, 95.0 }).Within(1e-6));

            // Live ScoreProcessor matches TickJudge summary 1:1.
            var sp = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
            sp.ApplyJudgment(HitResult.Perfect, 0.0, 1000, "a");
            sp.ApplyJudgment(HitResult.Good, 50.0, 1550, "s");
            sp.ApplyJudgment(HitResult.Perfect, 10.0, 2010, "d");
            sp.ApplyJudgment(HitResult.Good, 90.0, 2590, "d", isRelease: true);
            sp.ApplyJudgment(HitResult.Bad, 95.0, 3095, "f");
            Assert.That(sp.CountMarvelous, Is.EqualTo(0));
            Assert.That(sp.Score, Is.EqualTo(expectedScore));
            Assert.That(sp.Accuracy, Is.EqualTo(65.0).Within(1e-6));

            // OfficialPerformance.Calculate receives exact discrete accuracy and non-negative pp.
            double pp = OfficialPerformance.Calculate(
                chart,
                eval.Record.Accuracy,
                PlayRating.ToOfficial(new JudgmentCounts(0, eval.Record.Perfect, 0, eval.Record.Good, eval.Record.Bad, eval.Record.Miss)),
                OfficialMods.None);
            Assert.That(pp, Is.GreaterThanOrEqualTo(0.0));
            Assert.That(eval.Record.Pp, Is.EqualTo(pp));
        }

        [Test]
        public void OfficialRtTypingSectionCompletionEmitsPerfectNeverMarvelous()
        {
            var sections = new[] { new TickJudgeTypingSection(Ms(1000), Ms(5000), "hi") };
            var typingEvents = new[]
            {
                new TickJudgeTypingEvent(Ms(1200), TickJudge.TypingKindChar, 'h'),
                new TickJudgeTypingEvent(Ms(1400), TickJudge.TypingKindChar, 'i')
            };
            var press = OfficialRtRules.PressWindows(8.0, 1000, speedScalesOd: true);
            var summary = TickJudge.Rejudge(
                Array.Empty<TickJudgeNote>(),
                sections,
                press,
                1000,
                0,
                0,
                Array.Empty<TickJudgeKeyEvent>(),
                typingEvents);

            Assert.That(summary.Marvelous, Is.EqualTo(0));
            Assert.That(summary.Perfect, Is.EqualTo(1));
            Assert.That(summary.AccuracyE5, Is.EqualTo(10_000_000L));
        }

        [Test]
        public void LiveUrBarHudAndPopupsHideMarvelousOnOfficialRtAndShowOnRhythmJudge()
        {
            var officialSp = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
            var officialBands = TimingWindowBarRenderer.BuildBands(officialSp);
            Assert.That(officialBands, Has.Count.EqualTo(3));
            Assert.That(officialBands[0].Name, Is.EqualTo("Perfect"));
            Assert.That(officialBands.Any(b => b.Name.Equals("Marvelous", StringComparison.OrdinalIgnoreCase)), Is.False);

            var rjSp = new ScoreProcessor { RhythmJudgeLevel = 7 };
            var rjBands = TimingWindowBarRenderer.BuildBands(rjSp);
            Assert.That(rjBands[0].Name, Is.EqualTo("Marvelous"));

            string skinsDir = Path.Combine(Path.GetTempPath(), "openrt-skins-" + Guid.NewGuid().ToString("N"));
            var skins = new SkinManager(skinsDir);
            var urBar = new URBarDrawable(officialSp, skins);
            Assert.That(urBar.GetActiveBands(), Has.Count.EqualTo(3));
            Assert.That(urBar.TickColour(HitResult.Marvelous), Is.EqualTo(urBar.TickColour(HitResult.Perfect)));

            var countLine = new CountLine();
            string officialHudCounts = countLine.OfOfficial(10, 2, 1, 0).ToString();
            Assert.That(officialHudCounts, Does.Not.Contain("Marv"));
            Assert.That(officialHudCounts, Does.Not.Contain("Great"));
            Assert.That(officialHudCounts, Does.Contain("Perf: 10"));
            Assert.That(officialHudCounts, Does.Contain("Good: 2"));
            Assert.That(officialHudCounts, Does.Contain("OK: 1"));
            Assert.That(officialHudCounts, Does.Contain("Miss: 0"));

            Assert.That(JudgmentIndicator.Text(HitResult.Marvelous, officialRt: true), Is.Empty);
            Assert.That(JudgmentIndicator.Text(HitResult.Bad, officialRt: true), Is.EqualTo(Texts.Play.OfficialOkPopup()));
            Assert.That(JudgmentIndicator.Text(HitResult.Marvelous, officialRt: false), Is.EqualTo(Texts.Play.FirstTierPopup()));
        }

        [Test]
        public void CustomRulesetTimingStatsAndRescoreExcludeHoldReleases()
        {
            var chart = new BeatmapDifficulty
            {
                Name = "4K Hold Test",
                Mode = GameMode.Vsrg,
                KeyCount = 4,
                OverallDifficulty = 8.0,
                Notes = new List<HitNote>
                {
                    new() { Column = 0, TypeString = "hold", StartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(1500) },
                    new() { Column = 1, TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(2000) }
                }
            };
            var replay = new OrtrReplay
            {
                Ruleset = OrtrReplay.RulesetVsrgTimedOd,
                RulesVersion = VsrgTimedOdRuleset.Version,
                KeyCount = 4,
                RatePermille = 1000,
                Events = new List<OrtrEvent>
                {
                    // Hold head pressed at +10 ms, released at +60 ms (within 1.5x release window -> judged, not missed).
                    new(Ms(1010), 0, OrtrEventKind.Press),
                    new(Ms(1560), 0, OrtrEventKind.Release),
                    // Tap pressed at +10 ms.
                    new(Ms(2010), 1, OrtrEventKind.Press),
                    new(Ms(2050), 1, OrtrEventKind.Release)
                }
            };

            var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart, replay.Mods);
            var osuDef = CustomRulesetPresets.VsrgTimedOd(8.0);
            var summary = CustomRulesetSession.RescoreReplay(replay, notes, osuDef);

            // Both presses are +10 ms; release (+60 ms) MUST be excluded so Mean == 10.0 and UR == 0.0.
            Assert.That(summary.BaseSummary.MeanErrorMs, Is.EqualTo(10.0).Within(1e-6));
            Assert.That(summary.BaseSummary.UnstableRate, Is.EqualTo(0.0).Within(1e-6));

            var entry = new RulesetEntry(RulesetLibrary.IdVsrgTimedOd8, true, null, osuDef.CalculateFunctionalHash(), osuDef);
            var rescoreView = ResultsLiveRescoreSession.RescoreToView(replay, notes, entry, chart);
            Assert.That(rescoreView.HitErrors, Has.Count.EqualTo(2));
            Assert.That(rescoreView.MeanErrorMs, Is.EqualTo(10.0).Within(1e-6));
            Assert.That(rescoreView.UnstableRate, Is.EqualTo(0.0).Within(1e-6));
        }

        [Test]
        public void ResultsLiveRescoreSupportsDirectOfficialRtOdConversionAndRhythmJudge()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-official-rescore-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var library = new RulesetLibrary(tempDir);
                var typingRulesets = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Typing).ToList();
                var chart = MakeTypingChart(8.0);
                var replay = MakeTypingReplay(8.0);
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart);

                var session = new ResultsLiveRescoreSession();
                session.Configure(replay, notes, typingRulesets, null, "Official", chart);
                Assert.That(session.IsAvailable, Is.True);

                // Direct Official RT OD 0 vs OD 10 conversion.
                Assert.That(session.TrySelectOfficialRt(0.0, speedScalesOd: true, out var od0Preview, out _), Is.True);
                Assert.That(od0Preview, Is.Not.Null);
                Assert.That(od0Preview!.Judgements, Has.Count.EqualTo(4));
                Assert.That(od0Preview.Judgements.Any(j => j.Name == Texts.Common.FirstTier()), Is.False);

                Assert.That(session.TrySelectOfficialRt(10.0, speedScalesOd: true, out var od10Preview, out _), Is.True);
                Assert.That(od10Preview, Is.Not.Null);
                Assert.That(od10Preview!.Accuracy, Is.LessThan(od0Preview.Accuracy));
                Assert.That(od10Preview.Judgements, Has.Count.EqualTo(4));

                // Direct Rhythm Judge R13 preview shows all 6 rows (including Marvelous).
                Assert.That(session.TrySelectRhythmJudge(13, out var rj13Preview, out _), Is.True);
                Assert.That(rj13Preview, Is.Not.Null);
                Assert.That(rj13Preview!.Judgements, Has.Count.EqualTo(6));
                Assert.That(rj13Preview.Judgements[0].Name, Is.EqualTo(Texts.Common.FirstTier()));

                // One-click Reset clears preview cleanly.
                Assert.That(session.TryReset(out _), Is.True);
                Assert.That(session.IsPreviewing, Is.False);
                Assert.That(session.CurrentPreview, Is.Null);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void SongSelectPopoverTabSanitizationAndOfficialBarScaleWithSpeed()
        {
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.OfficialRt, isRhythmTyperMode: true), Is.EqualTo(ScoringPopoverTab.OfficialRt));
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.RhythmJudge, isRhythmTyperMode: true), Is.EqualTo(ScoringPopoverTab.RhythmJudge));
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.Etterna, isRhythmTyperMode: true), Is.EqualTo(ScoringPopoverTab.RhythmJudge));
            Assert.That(ScoringPopoverView.SanitizeTab(ScoringPopoverTab.OfficialRt, isRhythmTyperMode: false), Is.EqualTo(ScoringPopoverTab.RhythmJudge));

            Assert.That(SongSelectHit.IsScoringPopoverAction(SongSelectHit.ScoringOfficialAutoOdAction), Is.True);
            Assert.That(SongSelectHit.IsScoringPopoverAction(SongSelectHit.ScoringOfficialOdAction), Is.True);
            Assert.That(SongSelectHit.IsScoringPopoverAction(SongSelectHit.ScoringOfficialSpeedScalesOdAction), Is.True);

            var normalBar = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: true,
                isTimedOd: false,
                effectiveOd: 5.0,
                rhythmJudgeLevel: null,
                activeDefinition: null,
                isOfficialRt: true,
                playbackSpeed: 1.0,
                speedScalesOd: true);
            var dtBar = ScoringPopoverView.ResolveBarDefinition(
                isRhythmTyperMode: true,
                isTimedOd: false,
                effectiveOd: 5.0,
                rhythmJudgeLevel: null,
                activeDefinition: null,
                isOfficialRt: true,
                playbackSpeed: 1.5,
                speedScalesOd: true);

            Assert.That(normalBar, Is.Not.Null);
            Assert.That(dtBar, Is.Not.Null);
            Assert.That(normalBar!.Judgements, Has.Count.EqualTo(4));
            Assert.That(dtBar!.Judgements[0].TimingWindow!.Value.LateMs, Is.LessThan(normalBar.Judgements[0].TimingWindow!.Value.LateMs));
        }

        [Test]
        public void ResultsControlsRecognizeDirectPickerActions()
        {
            Assert.That(ResultsControls.IsRescoreAction(PlayResult.RescoreTogglePickerAction), Is.True);
            Assert.That(ResultsControls.IsRescoreAction(PlayResult.RescoreOfficialChartOdAction), Is.True);
            Assert.That(ResultsControls.IsRescoreAction($"{PlayResult.RescoreOfficialOdPrefix}8"), Is.True);
            Assert.That(ResultsControls.IsRescoreAction($"{PlayResult.RescoreRhythmJudgePrefix}7"), Is.True);
            Assert.That(ResultsControls.IsRescoreAction($"{PlayResult.RescoreEtternaPrefix}6"), Is.True);
            Assert.That(ResultsControls.IsRescoreAction(PlayResult.RescoreOsuChartOdAction), Is.True);
            Assert.That(ResultsControls.IsRescoreAction($"{PlayResult.RescoreOsuOdPrefix}9"), Is.True);
            Assert.That(ResultsControls.IsRescoreAction($"{PlayResult.RescoreCustomPrefix}my-custom"), Is.True);
            Assert.That(ResultsControls.IsRescoreAction(PlayResult.DoneAction), Is.False);
        }

        [TestCase(OpenRT.UI.Kit.ThemeMode.Light)]
        [TestCase(OpenRT.UI.Kit.ThemeMode.Dark)]
        public void SongSelectOfficialRtPopoverAndResultsPickerRenderCleanlyWithoutOverlapOrMarvelous(OpenRT.UI.Kit.ThemeMode mode)
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null)
                Assert.Ignore("Headless Vulkan device unavailable.");

            var theme = PreviewTheme.For(canvas.Shipped, new OpenRT.UI.Kit.UiPreferences { Mode = mode });

            // 1. Song Select Typing Scoring Popover on Official RT tab (with 1.50x speed showing scaled OD).
            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.RhythmJudge);
            var officialPop = baseView.ScoringPopover! with
            {
                IsOpen = true,
                ActiveTab = ScoringPopoverTab.OfficialRt,
                IsRhythmTyperMode = true,
                UseChartOd = true,
                ChartOd = 8.0,
                SpeedScalesOd = true,
                PlaybackSpeed = 1.5
            };
            var typingView = baseView with { ScoringPopover = officialPop };
            IReadOnlyList<SongSelectHit>? ssHits = null;
            var (ssAudit, ssTexts) = canvas.DrawAndRecord("song-select-official-rt-popover", r =>
            {
                ssHits = PreviewScreens.SongSelect(r, theme, typingView, canvas.Images, UiCapture.Width, UiCapture.Height);
            });
            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            Assert.That(ssAudit.Findings.Where(f => f.Severity == OpenRT.UI.Audit.UiSeverity.Fail && !ratingChips.Contains(f.Text)), Is.Empty);
            Assert.That(ssHits!.Any(h => h.Action == SongSelectHit.ScoringOfficialSpeedScalesOdAction), Is.True);
            Assert.That(ssHits!.Count(h => h.Action == SongSelectHit.ScoringOfficialOdAction), Is.EqualTo(11));
            Assert.That(ssTexts.Any(t => t.Text.Contains("Speed scales OD", StringComparison.Ordinal)), Is.True);

            // 2. Results screen on Official RT play: omits Marvelous row, keeps Mean & UR steady across preview, and renders direct picker.
            var chart = charts[0];
            var rawErrors = new double[] { -12.0, -4.0, 6.0, 14.0 };
            var officialResult = new PlayResult(
                "S", 125_000, 96.25, 42,
                Marvelous: null, Perfect: 38, Great: 0, Good: 3, Bad: 1, Miss: 0,
                RatingLabelWords: Texts.Results.RhythmTyperPoints(),
                RatingTextWords: "184.50",
                HitErrors: rawErrors,
                TimingRangeMs: 120.0,
                PerfectWindowMs: 32.0,
                GreatWindowMs: 76.0,
                ModsLabelWords: null,
                PlayedTextWords: Texts.Results.FinishedNow(),
                HasReplay: true,
                GoodWindowMs: 120.0,
                ActiveRulesetWords: "Official RT (OD 8)",
                AvailableRulesetNames: new[] { "Official RT (OD 8)", "Rhythm Judge (R7)" },
                IsOfficialRt: true,
                RulesetPicker: new ResultsRulesetPickerView(
                    IsOpen: true,
                    IsRhythmTyperMode: true,
                    ChartOd: 8.0,
                    ActiveSelectionKey: "official:chart",
                    CustomRulesets: Array.Empty<ResultsCustomRulesetItem>()));

            IReadOnlyList<(string Action, RectangleF Rect)>? resButtons = null;
            var (resAudit, resTexts) = canvas.DrawAndRecord("results-official-rt-picker", r =>
            {
                resButtons = PreviewScreens.Results(r, theme, chart, officialResult, canvas.Images, UiCapture.Width, UiCapture.Height);
            });
            Assert.That(resAudit.Findings.Where(f => f.Severity == OpenRT.UI.Audit.UiSeverity.Fail), Is.Empty);
            Assert.That(resTexts.Any(t => t.Text == Texts.Common.FirstTier()), Is.False, "Official RT Results must hide Marvelous row");
            Assert.That(resTexts.Any(t => t.Text == Texts.Common.OfficialOkTier()), Is.True, "Official RT Results must show OK row");
            Assert.That(resButtons!.Any(b => b.Action == PlayResult.RescoreTogglePickerAction), Is.True);
            Assert.That(resButtons!.Any(b => b.Action == PlayResult.RescoreOfficialChartOdAction), Is.True);
            Assert.That(resButtons!.Count(b => b.Action.StartsWith(PlayResult.RescoreOfficialOdPrefix, StringComparison.Ordinal)), Is.EqualTo(11));
            Assert.That(resButtons!.Count(b => b.Action.StartsWith(PlayResult.RescoreRhythmJudgePrefix, StringComparison.Ordinal)), Is.EqualTo(13));
            Assert.That(resButtons!.Any(b => b.Action is PlayResult.RescorePreviousAction or PlayResult.RescoreNextAction), Is.False);

            // Switching to a preview with different rescore Mean/UR must NOT change the displayed Mean/UR tiles.
            var previewWithDifferentStats = new PlayResultRescoreView(
                "builtin:typing-rhythm-judge",
                "Rhythm Judge (R7)",
                "A", 99_000, 91.50, 2, 30, null,
                new PlayResultJudgementRow[]
                {
                    new(Texts.Common.FirstTier(), 10, DefaultColours.Marvelous),
                    new(Texts.Common.SecondTier(), 20, DefaultColours.Perfect),
                    new(Texts.Common.ThirdTier(), 8, DefaultColours.Great),
                    new(Texts.Common.FourthTier(), 3, DefaultColours.Good),
                    new(Texts.Common.FifthTier(), 1, DefaultColours.Bad),
                    new(Texts.Common.SixthTier(), 0, DefaultColours.Miss)
                },
                HitErrors: new[] { 99.0, -99.0 },
                MeanErrorMs: 88.8,
                UnstableRate: 999.9,
                TimingRangeMs: 180.0,
                PerfectWindowMs: 45.0,
                GreatWindowMs: 90.0,
                GoodWindowMs: 135.0,
                BuiltIn: true);

            var previewingResult = officialResult with
            {
                TemporaryRescore = previewWithDifferentStats,
                RulesetPicker = officialResult.RulesetPicker! with { IsOpen = false }
            };
            IReadOnlyList<(string Action, RectangleF Rect)>? prevButtons = null;
            var (_, prevTexts) = canvas.DrawAndRecord("results-previewing-steady-timing", r =>
            {
                prevButtons = PreviewScreens.Results(r, theme, chart, previewingResult, canvas.Images, UiCapture.Width, UiCapture.Height);
            });
            // Displayed Mean/UR must still be the original raw-press stats, NOT 88.8 / 999.9!
            Assert.That(prevTexts.Any(t => t.Text.Contains("999.9", StringComparison.Ordinal)), Is.False);
            Assert.That(prevTexts.Any(t => t.Text.Contains("88.8", StringComparison.Ordinal)), Is.False);
            Assert.That(prevTexts.Any(t => t.Text == Texts.Common.FirstTier()), Is.True, "Rhythm Judge preview shows Marvelous row");
            Assert.That(prevButtons!.Any(b => b.Action == PlayResult.RescoreResetAction), Is.True, "One-click Reset button shown beside trigger");
        }

        [Test]
        public void NarrowResultsActionBarWithResetDoesNotThrowClampException()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null)
                Assert.Ignore("Headless Vulkan device unavailable.");

            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            var rescoreView = new PlayResultRescoreView(
                "builtin:official-rt-od8",
                "Official RT (OD 8)",
                "S", 125_000, 96.25, 2, 42, null,
                new PlayResultJudgementRow[]
                {
                    new(Texts.Common.SecondTier(), 38, DefaultColours.Perfect),
                    new(Texts.Common.FourthTier(), 3, DefaultColours.Good),
                    new(Texts.Common.OfficialOkTier(), 1, DefaultColours.Bad),
                    new(Texts.Common.SixthTier(), 0, DefaultColours.Miss)
                },
                HitErrors: new[] { -5.0, 5.0 },
                MeanErrorMs: 0.0,
                UnstableRate: 50.0,
                TimingRangeMs: 120.0,
                PerfectWindowMs: 32.0,
                GreatWindowMs: 32.0,
                GoodWindowMs: 76.0,
                BuiltIn: false);
            var result = new PlayResult(
                "S", 125_000, 96.25, 42,
                Marvelous: null, Perfect: 38, Great: 0, Good: 3, Bad: 1, Miss: 0,
                RatingLabelWords: Texts.Results.RhythmTyperPoints(),
                RatingTextWords: "184.50",
                HitErrors: new[] { -5.0, 5.0 },
                TimingRangeMs: 120.0,
                PerfectWindowMs: 32.0,
                GreatWindowMs: 32.0,
                ModsLabelWords: null,
                PlayedTextWords: Texts.Results.FinishedNow(),
                HasReplay: true,
                GoodWindowMs: 76.0,
                CanExport: true,
                CanWatchReplay: true,
                PrimaryActionLabel: PlayResult.PlayAction,
                ActiveRulesetWords: "Official RT (OD 8)",
                AvailableRulesetNames: new[] { "Official RT (OD 8)", "Rhythm Judge (R7)" },
                TemporaryRescore: rescoreView,
                IsOfficialRt: true,
                RulesetPicker: new ResultsRulesetPickerView(false, true, 8.0, "official:od:8", Array.Empty<ResultsCustomRulesetItem>()));

            foreach (int narrowWidth in new[] { 920, 1000, 1080, 1140, 1200 })
            {
                IReadOnlyList<(string Action, RectangleF Rect)>? buttons = null;
                Assert.DoesNotThrow(() => canvas.DrawAndRecord($"results-narrow-{narrowWidth}", r =>
                {
                    buttons = PreviewScreens.Results(r, theme, chart, result, canvas.Images, narrowWidth, 1080);
                }));
                var picker = buttons!.Where(b => b.Action == PlayResult.RescoreTogglePickerAction).ToList();
                var reset = buttons!.Where(b => b.Action == PlayResult.RescoreResetAction).ToList();
                if (picker.Count > 0)
                    Assert.That(picker[0].Rect.Width, Is.GreaterThanOrEqualTo(180f));
                if (picker.Count > 0 && reset.Count > 0)
                    Assert.That(picker[0].Rect.Right, Is.LessThanOrEqualTo(reset[0].Rect.X));
            }
        }

        [Test]
        public void TypingBoxViewOfficialRtDrawsPerfectColorAndOkLabel()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null)
                Assert.Ignore("Headless Vulkan device unavailable.");

            var theme = PreviewTheme.For(canvas.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var skin = theme(UiCapture.BuildVsrgSampleCharts()[0]);
            var view = new TypingBoxView();
            var skinColours = new SkinColors();

            static TypingSectionPlay MakeJudged(HitResult result)
            {
                var section = new TypingSection { Text = "hi", StartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(2000) };
                var play = new TypingSectionPlay(section, "hi", 2000.0);
                play.Type('h');
                if (result == HitResult.Perfect) play.Type('i');
                play.Judge(result, 1500.0, result == HitResult.Perfect ? 90 : null);
                return play;
            }

            var perfectSection = MakeJudged(HitResult.Perfect);
            var (_, perfectTexts) = canvas.DrawAndRecord("typing-box-official-rt-perfect", r =>
            {
                view.Draw(r, () => skin, skinColours, TypingBoxLayout.DefaultKeyboardTop, new[] { perfectSection },
                    timeMs: 1550.0, fadeChartMs: 0.0, playbackRate: 1.0,
                    showMarvelous: true, hidePerfect: false, latestNoteJudgedMs: JudgmentStream.None,
                    officialRt: true);
            });
            string perfectWord = JudgmentIndicator.Text(HitResult.Perfect, officialRt: true);
            var perfectDraws = perfectTexts.Where(t => t.Text == perfectWord).ToList();
            Assert.That(perfectDraws, Is.Not.Empty);
            Colour4 expectedPerfect = TypingBoxView.JudgmentColour(skinColours, HitResult.Perfect, officialJudgmentColours: true);
            Colour4 missColour = TypingBoxView.JudgmentColour(skinColours, HitResult.Miss, officialJudgmentColours: true);
            Assert.That(perfectDraws.Any(t =>
                MathF.Abs(t.Colour.R - expectedPerfect.R) < 0.02f
                && MathF.Abs(t.Colour.G - expectedPerfect.G) < 0.02f
                && MathF.Abs(t.Colour.B - expectedPerfect.B) < 0.02f), Is.True, "Perfect typing judgment must use Perfect colour");
            Assert.That(perfectDraws.Any(t =>
                MathF.Abs(t.Colour.R - missColour.R) < 0.02f
                && MathF.Abs(t.Colour.G - missColour.G) < 0.02f
                && MathF.Abs(t.Colour.B - missColour.B) < 0.02f), Is.False, "Perfect typing judgment must not fall back to Miss colour");

            var okSection = MakeJudged(HitResult.Bad);
            var (_, okTexts) = canvas.DrawAndRecord("typing-box-official-rt-ok", r =>
            {
                view.Draw(r, () => skin, skinColours, TypingBoxLayout.DefaultKeyboardTop, new[] { okSection },
                    timeMs: 1550.0, fadeChartMs: 0.0, playbackRate: 1.0,
                    showMarvelous: true, hidePerfect: false, latestNoteJudgedMs: JudgmentStream.None,
                    officialRt: true);
            });
            Assert.That(okTexts.Any(t => t.Text == Texts.Play.OfficialOkPopup()), Is.True, "Official RT Bad typing judgment must show OK");
            Assert.That(okTexts.Any(t => t.Text == Texts.Play.FifthTierPopup()), Is.False, "Official RT Bad typing judgment must not show BAD");

            var (_, standardBadTexts) = canvas.DrawAndRecord("typing-box-standard-bad", r =>
            {
                view.Draw(r, () => skin, skinColours, TypingBoxLayout.DefaultKeyboardTop, new[] { okSection },
                    timeMs: 1550.0, fadeChartMs: 0.0, playbackRate: 1.0,
                    showMarvelous: true, hidePerfect: false, latestNoteJudgedMs: JudgmentStream.None,
                    officialRt: false);
            });
            Assert.That(standardBadTexts.Any(t => t.Text == Texts.Play.FifthTierPopup()), Is.True, "Non-Official RT Bad typing judgment keeps BAD");
        }

        [TestCase(1000)]
        [TestCase(1500)]
        public void OfficialRtRescoreViewCollapsesGreatWindowToPerfectForErrorGraph(int ratePermille)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-rescore-graph-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var library = new RulesetLibrary(tempDir);
                var typingRulesets = library.ListAll().Where(r => r.Definition.TargetMode == GameMode.Typing).ToList();
                var chart = MakeTypingChart(8.0);
                var replay = MakeTypingReplay(8.0, ratePermille: ratePermille, speedScalesOd: true);
                var notes = ResultsLiveRescoreSession.BuildNoteEntries(chart);

                var session = new ResultsLiveRescoreSession();
                session.Configure(replay, notes, typingRulesets, null, "Official", chart);
                Assert.That(session.TrySelectOfficialRt(8.0, speedScalesOd: true, out var preview, out _), Is.True);
                Assert.That(preview, Is.Not.Null);

                double rate = ratePermille / (double)InputTiming.RatePermilleScale;
                var (perfectMs, goodMs, okMs) = OfficialRtRules.RealTimeWindowsMs(8.0, rate, speedScalesOd: true);
                Assert.That(preview!.TimingRangeMs, Is.EqualTo(Math.Max(1.0, Math.Round(okMs))).Within(1e-6));
                Assert.That(preview.PerfectWindowMs, Is.EqualTo(perfectMs).Within(1e-6));
                Assert.That(preview.GreatWindowMs, Is.EqualTo(perfectMs).Within(1e-6), "Great window collapses to Perfect so Good/OK graph colors match live Official RT");
                Assert.That(preview.GoodWindowMs, Is.EqualTo(goodMs).Within(1e-6));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void LegacySixTierReplayAndHasOnlyR7RecordAreNotMisclassifiedAsOfficialRt()
        {
            var now = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);

            // 1. HasOnlyR7 record is never classified as Official RT, even with Marvelous == 0 and Great == 0.
            var onlyR7Record = new PlayRecord
            {
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                JudgeLevel = null,
                OverallDifficulty = 8.0,
                Grade = "",
                Marvelous = 0,
                Great = 0,
                R7Grade = "A",
                R7Score = 50_000,
                R7Accuracy = 92.5,
                R7Marvelous = 12,
                R7Perfect = 8,
                R7Great = 2,
                R7Good = 1,
                R7Bad = 0,
                R7Miss = 0,
                ReplayPath = "only-r7.ortr"
            };
            Assert.That(onlyR7Record.HasOnlyR7, Is.True);
            var onlyR7Pre = Game.BuildPastPlayResult(onlyR7Record, preferR7: false, canExport: true, now);
            Assert.That(onlyR7Pre.IsOfficialRt, Is.False);
            Assert.That(onlyR7Pre.Marvelous, Is.EqualTo(12));

            // 2. Genuine Official RT record uses Official RT pre-hydration windows.
            var officialRecord = new PlayRecord
            {
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                JudgeLevel = null,
                OverallDifficulty = 8.0,
                Grade = "S",
                Score = 1200,
                Accuracy = 95.0,
                Marvelous = 0,
                Perfect = 3,
                Great = 0,
                Good = 1,
                Bad = 0,
                Miss = 0
            };
            var officialPre = Game.BuildPastPlayResult(officialRecord, preferR7: false, canExport: false, now);
            Assert.That(officialPre.IsOfficialRt, Is.True);
            Assert.That(officialPre.Marvelous, Is.Null);
            Assert.That(officialPre.PerfectWindowMs, Is.EqualTo(32.0).Within(1e-6));
            Assert.That(officialPre.GreatWindowMs, Is.EqualTo(32.0).Within(1e-6));
            Assert.That(officialPre.GoodWindowMs, Is.EqualTo(76.0).Within(1e-6));
            Assert.That(officialPre.TimingRangeMs, Is.EqualTo(120.0).Within(1e-6));

            // 3. Legacy 6-tier Ruleset 0 replay override disables ActiveOfficialRtMode even if OfficialRtMode is enabled.
            var legacySp = new ScoreProcessor { OfficialRtMode = false, OverallDifficulty = 8.0 };
            var legacyWindows = legacySp.TickWindows;
            var activeSp = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
            activeSp.SetReplayOverride(legacyWindows, 1000);
            Assert.That(activeSp.ActiveOfficialRtMode, Is.False);

            // 4. HydratePastPlayTiming clears false-positive Official RT guess on legacy 6-tier replay and preserves HasOnlyR7.
            using var rig = new ScreenRig();
            string replaysDir = ChartLibrary.ReplaysDirectory(rig.Root);
            Directory.CreateDirectory(replaysDir);

            var chart = MakeTypingChart(8.0);
            var set = rig.Sets[0];
            byte[] chartHashBytes = Enumerable.Repeat((byte)0x5A, NotesIdentity.DigestByteLength).ToArray();
            string chartHashHex = Convert.ToHexString(chartHashBytes).ToLowerInvariant();
            chart.ChartHash = chartHashHex;

            long[] legacyWinArr = { legacyWindows.Marvelous, legacyWindows.Perfect, legacyWindows.Great, legacyWindows.Good, legacyWindows.Bad, legacyWindows.Miss };
            var legacyReplay = new OrtrReplay
            {
                ChartHash = chartHashBytes,
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = legacyWinArr,
                ReleaseWindowsTicks = legacyWinArr,
                Events = new List<OrtrEvent>
                {
                    new(Ms(1030), FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Press),
                    new(Ms(1080), FormatKeys.FromRhythmTyper("a"), OrtrEventKind.Release)
                }
            };
            string legacyRel = Path.GetRelativePath(rig.Root, Path.Combine(replaysDir, "legacy-six-tier.ortr")).Replace('\\', '/');
            OrtrPackage.Write(Path.Combine(replaysDir, "legacy-six-tier.ortr"), legacyReplay);
            var legacyRec = officialRecord with { ReplayPath = legacyRel, ChartHash = chartHashHex };
            int gen1 = rig.Get<int>("resultsGeneration") + 1;
            rig.Set("resultsGeneration", gen1);
            rig.Set("playResult", Game.BuildPastPlayResult(legacyRec, preferR7: false, canExport: true, now));
            rig.Call("HydratePastPlayTiming", gen1, legacyRec, set, chart);
            var hydratedLegacy = rig.Get<PlayResult>("playResult");
            Assert.That(hydratedLegacy.TimingStatusText, Is.Null, "Legacy 6-tier replay should hydrate and rejudge cleanly");
            Assert.That(hydratedLegacy.IsOfficialRt, Is.False, "6-tier replay windows must clear false-positive Official RT flag");
            Assert.That(hydratedLegacy.Marvelous, Is.EqualTo(0), "6-tier replay must restore Marvelous row");

            string onlyR7Rel = Path.GetRelativePath(rig.Root, Path.Combine(replaysDir, "only-r7.ortr")).Replace('\\', '/');
            var onlyR7Replay = MakeTypingReplay(8.0);
            onlyR7Replay.ChartHash = chartHashBytes;
            OrtrPackage.Write(Path.Combine(replaysDir, "only-r7.ortr"), onlyR7Replay);
            var onlyR7HydrateRec = onlyR7Record with { ReplayPath = onlyR7Rel, ChartHash = chartHashHex };
            int gen2 = gen1 + 1;
            rig.Set("resultsGeneration", gen2);
            rig.Set("playResult", Game.BuildPastPlayResult(onlyR7HydrateRec, preferR7: false, canExport: true, now));
            rig.Call("HydratePastPlayTiming", gen2, onlyR7HydrateRec, set, chart);
            var hydratedOnlyR7 = rig.Get<PlayResult>("playResult");
            Assert.That(hydratedOnlyR7.TimingStatusText, Is.Null, "HasOnlyR7 replay should hydrate and rejudge cleanly");
            Assert.That(hydratedOnlyR7.IsOfficialRt, Is.False, "HasOnlyR7 record must stay non-Official RT after hydration");
            Assert.That(hydratedOnlyR7.Marvelous, Is.EqualTo(12), "HasOnlyR7 record must keep its R7 Marvelous count");
        }

        [Test]
        public void OfficialRtAutoplayEmitsHoldHeadAndReleaseJudgments()
        {
            var scores = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
            var samples = new RecordingSamplePlayer();
            using var audio = new AudioManager();
            using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(Path.GetTempPath(), "openrt-auto-" + Guid.NewGuid().ToString("N"))), samples, scores);
            var autoplay = new AutoplayEngine(playfield, audio, scores);

            var chart = new BeatmapDifficulty
            {
                Name = "Official RT Autoplay Hold",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 8.0,
                Notes = new List<HitNote>
                {
                    new() { Key = "a", TypeString = "tap", StartTime = TimeSpan.FromMilliseconds(1000) },
                    new() { Key = "s", TypeString = "hold", StartTime = TimeSpan.FromMilliseconds(1500), EndTime = TimeSpan.FromMilliseconds(2200) }
                }
            };
            playfield.LoadDifficulty(chart);
            autoplay.SetDifficulty(chart);

            for (double time = 0; time <= 3000; time += 16)
            {
                playfield.CurrentTrackTime = time;
                playfield.Update(time, 16);
                autoplay.Update(time);
            }
            playfield.MissUnjudged(3000);

            Assert.That(scores.CountMiss, Is.Zero);
            Assert.That(scores.CountMarvelous, Is.Zero);
            Assert.That(scores.CountPerfect, Is.EqualTo(3), "1 tap + 1 hold head + 1 hold release");
            Assert.That(scores.Judgments.Where(j => j.IsRelease).Select(j => j.Result), Is.EqualTo(new[] { HitResult.Perfect }));
            Assert.That(scores.Accuracy, Is.EqualTo(100.0).Within(1e-6));
        }

        [Test]
        public void OfficialRtEarlyHoldReleaseDoesNotAddUrBarTick()
        {
            var scores = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
            var samples = new RecordingSamplePlayer();
            using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(Path.GetTempPath(), "openrt-ur-" + Guid.NewGuid().ToString("N"))), samples, scores);

            var chart = new BeatmapDifficulty
            {
                Name = "Official RT Early Hold Release",
                Mode = GameMode.Typing,
                KeyCount = FormatKeys.KeyCount,
                OverallDifficulty = 8.0,
                Notes = new List<HitNote>
                {
                    new() { Key = "a", TypeString = "hold", StartTime = TimeSpan.FromMilliseconds(1000), EndTime = TimeSpan.FromMilliseconds(2000) }
                }
            };
            playfield.LoadDifficulty(chart);

            playfield.HandleKeyDown("A", 1000);
            Assert.That(scores.CountPerfect, Is.EqualTo(1));
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(1));

            playfield.HandleKeyUp("A", 1200);
            Assert.That(scores.CountMiss, Is.EqualTo(1));
            Assert.That(scores.Judgments.Last().IsRelease, Is.True);
            Assert.That(playfield.URBar.TickCount, Is.EqualTo(1), "Early hold release miss must not push a tick onto the live UR bar");
        }

        [Test]
        public void SongSelectMouseWheelDismissesOpenScoringPopoverWithoutScrollingLists()
        {
            using var rig = new ScreenRig();
            rig.Screen = ScreenState.SongSelect;
            var manySets = Enumerable.Range(0, 20).Select(_ => rig.Sets[0]).ToList();
            rig.Charts.PopulateBeatmaps(manySets);
            var scoreRows = Enumerable.Range(0, 6)
                .Select(i => new ScoreRow("S", 9_000_000 - i * 10_000, 99.0 - i * 0.1, 500 - i, "", "just now", $"Replays/2026-07/r{i}.ortr", "J7"))
                .ToArray();
            rig.SongSelect.SyncScores(scoreRows, ScoreListState.Ready, r7Mode: false, chartKey: "c1", viewportHeight: 160f);
            rig.ShowSongSelectControls(
                new[]
                {
                    new SongSelectHit(SongSelectHit.ScoresAreaAction, -1, new RectangleF(40f, 700f, 900f, 160f)),
                    new SongSelectHit(SongSelectHit.ListAction, -1, new RectangleF(1100f, 200f, 780f, 780f))
                },
                rig.Charts.Items);

            var scroll = (SongListScroll)ScreenRig.Peek(rig.SongSelect, "scroll")!;
            float listBefore = scroll.Target;
            float scoresBefore = rig.SongSelect.ScoreScrollOffset;
            SongSelectFocus focusBefore = rig.SongSelect.FocusedStop;

            rig.Set("rulesetMenuOpen", true);
            rig.Press(Key.Tab);
            Assert.That(rig.Get<bool>("rulesetMenuOpen"), Is.True, "Tab is consumed while scoring popover is open");
            Assert.That(rig.SongSelect.FocusedStop, Is.EqualTo(focusBefore), "Tab must not move Song Select focus behind the popover");

            // Wheel over scores area dismisses popover without scrolling scores or list.
            rig.Wheel(-2f, new Vector2(250f, 750f));
            Assert.That(rig.Get<bool>("rulesetMenuOpen"), Is.False, "Wheel over scores must dismiss open scoring popover");
            Assert.That(rig.SongSelect.ScoreScrollOffset, Is.EqualTo(scoresBefore), "Wheel dismissing popover must not scroll local scores");
            Assert.That(scroll.Target, Is.EqualTo(listBefore), "Wheel dismissing popover must not scroll chart list");

            // Wheel over chart list area also dismisses popover without scrolling list.
            rig.Set("rulesetMenuOpen", true);
            rig.Wheel(-2f, new Vector2(1200f, 400f));
            Assert.That(rig.Get<bool>("rulesetMenuOpen"), Is.False, "Wheel over list must dismiss open scoring popover");
            Assert.That(scroll.Target, Is.EqualTo(listBefore), "Wheel dismissing popover over list must not scroll chart list");

            // Confirm scrolling works normally once the popover is closed.
            rig.Wheel(-1f, new Vector2(250f, 750f));
            Assert.That(rig.SongSelect.ScoreScrollOffset, Is.GreaterThan(scoresBefore));
            rig.Wheel(-1f, new Vector2(1200f, 400f));
            Assert.That(scroll.Target, Is.GreaterThan(listBefore));
        }

        [Test]
        public void OfficialRtReplayRecorderAndTypingModeRecordScaledReleaseWindowsAndForwardPlayerName()
        {
            var chart = MakeTypingChart(8.0);
            var set = new BeatmapSet { Meta = new BeatmapMeta { SongName = "Official RT Test" } };
            chart.ParentSet = set;
            set.Difficulties.Add(chart);

            var press = OfficialRtRules.PressWindows(8.0, 1000, speedScalesOd: true);
            var expectedRelease = OfficialRtRules.ScaleReleaseWindows(press);
            long[] expectedPressTicks = { press.Marvelous, press.Perfect, press.Great, press.Good, press.Bad, press.Miss };
            long[] expectedReleaseTicks = { expectedRelease.Marvelous, expectedRelease.Perfect, expectedRelease.Great, expectedRelease.Good, expectedRelease.Bad, expectedRelease.Miss };

            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-offrt-rec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // Default ReplayRecorder fallback scales Official RT release windows to 1.5x and persists them to .ortr.
                var directScores = new ScoreProcessor { OfficialRtMode = true, OverallDifficulty = 8.0 };
                var directRecorder = new ReplayRecorder();
                Assert.That(directRecorder.Start(set, chart, directScores.TickWindows, 1.0, 0, 0, 0), Is.True);
                OrtrReplay directReplay = directRecorder.Finish(directScores)!;
                Assert.That(directReplay.WindowsTicks, Is.EqualTo(expectedPressTicks));
                Assert.That(directReplay.ReleaseWindowsTicks, Is.EqualTo(expectedReleaseTicks));

                string directPath = Path.Combine(tempDir, "direct.ortr");
                OrtrPackage.Write(directPath, directReplay);
                OrtrReplay directRead = OrtrPackage.Read(directPath).Replay;
                Assert.That(directRead.ReleaseWindowsTicks, Is.EqualTo(expectedReleaseTicks));

                // TypingGameMode.BeginSession passes scaled release windows and forwards PlayerName without storing it in .ortr.
                var scores = new ScoreProcessor();
                var samples = new RecordingSamplePlayer();
                using var audio = new AudioManager();
                using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(tempDir, "Skins")), samples, scores);
                var modeRecorder = new ReplayRecorder();
                var mode = new TypingGameMode(playfield, new AutoplayEngine(playfield, audio, scores), scores, modeRecorder);

                mode.BeginSession(new GameModeSessionConfig
                {
                    Set = set,
                    Difficulty = chart,
                    OfficialMode = true,
                    RecordReplay = true,
                    ProfileId = "  0123456789ABCDEF0123456789ABCDEF  ",
                    PlayerName = "  Kira  "
                });

                Assert.That(modeRecorder.ActivePlayerName, Is.EqualTo("Kira"));
                OrtrReplay modeReplay = mode.Finish(4000, 0)!;
                Assert.That(modeRecorder.LastFinishedPlayerName, Is.EqualTo("Kira"));
                Assert.That(modeReplay.ProfileId, Is.EqualTo("0123456789abcdef0123456789abcdef"));
                Assert.That(modeReplay.ReleaseWindowsTicks, Is.EqualTo(expectedReleaseTicks));

                string modePath = Path.Combine(tempDir, "mode.ortr");
                OrtrPackage.Write(modePath, modeReplay);
                OrtrReplay modeRead = OrtrPackage.Read(modePath).Replay;
                Assert.That(modeRead.ReleaseWindowsTicks, Is.EqualTo(expectedReleaseTicks));
                Assert.That(modeRead.UnknownTopKeys, Is.Empty);
                Assert.That(System.Text.Encoding.UTF8.GetString(OrtrPackage.EncodeReplayCbor(modeReplay)), Does.Not.Contain("Kira"));

                // In-memory Official RT replay omitting ReleaseWindowsTicks still falls back to 1.5x in ReplayPlayer.
                modeReplay.ReleaseWindowsTicks = null;
                var player = new ReplayPlayer(modeReplay);
                Assert.That(player.ReleaseWindows, Is.EqualTo(expectedRelease));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Test]
        public void OfficialRtTickJudgeHonorsExplicitReleaseWindowsOverride()
        {
            byte keyA = FormatKeys.FromRhythmTyper("a");
            var notes = new[] { new TickJudgeNote(Ms(1000), Ms(2000), keyA, IsHold: true) };
            var press = OfficialRtRules.PressWindows(8.0, 1000, speedScalesOd: true);
            var tighterRelease = TickJudgeWindows.FromMilliseconds(0.0, 20.0, 20.0, 50.0, 80.0, 80.0);

            // At OD 8, default 1.5x release Good window is 114 ms; +90 ms and -90 ms releases are Good by default,
            // but both become Miss when an explicit tighter release window (80 ms max) is supplied.
            var lateEvents = new[]
            {
                new TickJudgeKeyEvent(Ms(1000), keyA, IsRelease: false),
                new TickJudgeKeyEvent(Ms(2090), keyA, IsRelease: true)
            };
            var lateDefault = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), press, 1000, 0, 0, lateEvents);
            var lateTight = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), press, 1000, 0, 0, lateEvents, releaseWindows: tighterRelease);
            Assert.That((lateDefault.Perfect, lateDefault.Good, lateDefault.Miss), Is.EqualTo((1L, 1L, 0L)));
            Assert.That((lateTight.Perfect, lateTight.Good, lateTight.Miss), Is.EqualTo((1L, 0L, 1L)));

            var earlyEvents = new[]
            {
                new TickJudgeKeyEvent(Ms(1000), keyA, IsRelease: false),
                new TickJudgeKeyEvent(Ms(1910), keyA, IsRelease: true)
            };
            var earlyDefault = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), press, 1000, 0, 0, earlyEvents);
            var earlyTight = TickJudge.Rejudge(notes, Array.Empty<TickJudgeTypingSection>(), press, 1000, 0, 0, earlyEvents, releaseWindows: tighterRelease);
            Assert.That((earlyDefault.Perfect, earlyDefault.Good, earlyDefault.Miss), Is.EqualTo((1L, 1L, 0L)));
            Assert.That((earlyTight.Perfect, earlyTight.Good, earlyTight.Miss), Is.EqualTo((1L, 0L, 1L)));

            // Stored replay ReleaseWindowsTicks flow through PlayEvaluator and ScoreProcessor.ReplayReleaseWindowsOverride.
            var chart = MakeTypingChart(8.0);
            var replay = MakeTypingReplay(8.0);
            replay.ReleaseWindowsTicks = new[]
            {
                tighterRelease.Marvelous, tighterRelease.Perfect, tighterRelease.Great,
                tighterRelease.Good, tighterRelease.Bad, tighterRelease.Miss
            };

            var eval = PlayEvaluator.EvaluateDetailed(replay, "tight-release.ortr", new string('b', 64), 100, 1, null, chart);
            Assert.That(eval.Record.Miss, Is.EqualTo(1), "Hold 'd' release at +90 ms must miss under 80 ms release window override");

            string tempDir = Path.Combine(Path.GetTempPath(), "openrt-offrt-override-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var replayPlayer = new ReplayPlayer(replay);
                var scores = new ScoreProcessor();
                scores.SetReplayOverride(replayPlayer.Windows, replayPlayer.RatePermille, replayPlayer.Replay.RhythmJudgeLevel, replayPlayer.ReleaseWindows);
                var samples = new RecordingSamplePlayer();
                using var playfield = new PlayfieldDrawable(new SkinManager(Path.Combine(tempDir, "Skins")), samples, scores);
                playfield.LoadDifficulty(chart);
                replayPlayer.Reset();
                replayPlayer.AdvanceTo(4000.0, playfield);
                playfield.MissUnjudged(4000.0);

                Assert.That(scores.ActiveOfficialRtMode, Is.True);
                Assert.That(scores.CountMiss, Is.EqualTo(1));
                Assert.That(scores.Score, Is.EqualTo(eval.Record.Score));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
