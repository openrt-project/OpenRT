using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Gameplay.Typing;
using OpenRT.Skinning;
using OpenRT.Storyboards;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class ReplayPlayerTests
    {
        private const int PropertyIterations = 1000;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261128UL;
        private const int ShrinkBudget = 200;

        private string root = "";
        private SkinManager skinManager = null!;
        private RecordingSamplePlayer samplePlayer = null!;
        private ScoreProcessor sharedScores = null!;
        private PlayfieldDrawable sharedPlayfield = null!;

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-replay-player-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skinManager = new SkinManager(Path.Combine(root, "skins"));
            samplePlayer = new RecordingSamplePlayer();
            sharedScores = new ScoreProcessor();
            sharedPlayfield = new PlayfieldDrawable(skinManager, samplePlayer, sharedScores);
        }

        [TearDown]
        public void TearDown()
        {
            sharedPlayfield.Dispose();
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        private static Random CreateRng(int run, int domainTag)
        {
            ulong mixed = SplitMix64(BaseSeed ^ ((ulong)(uint)domainTag << 32) ^ (uint)run);
            return new Random(unchecked((int)(mixed ^ (mixed >> 32))));
        }

        private static void ForAll<T>(
            string propertyName,
            int seedDomain,
            int cases,
            Func<Random, int, T> generate,
            Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrinkCandidates,
            Func<T, string> describe) where T : notnull
        {
            var sw = Stopwatch.StartNew();
            var ct = TestContext.CurrentContext.CancellationToken;
            for (int i = 0; i < cases; i++)
            {
                if (ct.IsCancellationRequested || sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                    Assert.Fail(HangGuard.Message($"{propertyName} to finish; it stopped at case {i}/{cases}"));

                T sample = generate(CreateRng(i, seedDomain), i);
                var failure = SafeCheck(check, sample);
                if (failure != null)
                {
                    var (minSample, minFailure, replays) = Shrink(sample, failure, check, shrinkCandidates, sw);
                    Assert.Fail(
                        $"{propertyName} failed at case {i} (domain {seedDomain}, shrunk in {replays} replay(s)).\n" +
                        $"Minimal counterexample: {describe(minSample)}\n" +
                        $"Failure: [{minFailure.Kind}] {minFailure.Detail}");
                }
            }
        }

        private static PropertyFailure? SafeCheck<T>(Func<T, PropertyFailure?> check, T value)
        {
            try { return check(value); }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
            }
        }

        private static (T Value, PropertyFailure Failure, int Replays) Shrink<T>(
            T value,
            PropertyFailure failure,
            Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrinkCandidates,
            Stopwatch sw)
        {
            int replays = 0;
            bool improved = true;
            while (improved && replays < ShrinkBudget && sw.ElapsedMilliseconds < TimeoutBudgetMs)
            {
                improved = false;
                foreach (var cand in shrinkCandidates(value))
                {
                    if (++replays > ShrinkBudget || sw.ElapsedMilliseconds >= TimeoutBudgetMs) break;
                    var f = SafeCheck(check, cand);
                    if (f != null && f.Kind == failure.Kind)
                    {
                        value = cand;
                        failure = f;
                        improved = true;
                        break;
                    }
                }
            }
            return (value, failure, replays);
        }

        private static void AssertBitExactParity(TickJudgeSummary expected, ScoreProcessor actual, string context)
        {
            Assert.That(actual.Score, Is.EqualTo(expected.Score), $"{context}: Score");
            Assert.That(actual.MaxCombo, Is.EqualTo((int)expected.MaxCombo), $"{context}: MaxCombo");
            Assert.That(actual.CountMarvelous, Is.EqualTo((int)expected.Marvelous), $"{context}: Marvelous");
            Assert.That(actual.CountPerfect, Is.EqualTo((int)expected.Perfect), $"{context}: Perfect");
            Assert.That(actual.CountGreat, Is.EqualTo((int)expected.Great), $"{context}: Great");
            Assert.That(actual.CountGood, Is.EqualTo((int)expected.Good), $"{context}: Good");
            Assert.That(actual.CountBad, Is.EqualTo((int)expected.Bad), $"{context}: Bad");
            Assert.That(actual.CountMiss, Is.EqualTo((int)expected.Miss), $"{context}: Miss");
            Assert.That(actual.AccuracyE5, Is.EqualTo(expected.AccuracyE5), $"{context}: AccuracyE5");
            Assert.That(actual.Accuracy, Is.EqualTo(expected.AccuracyE5 / 100_000.0).Within(5.1e-6), $"{context}: Accuracy");
        }

        private static void StepReplayFrames(
            ReplayPlayer player,
            PlayfieldDrawable playfield,
            double startMs,
            double endMs,
            double fps,
            Random? jitterRng = null,
            bool updateBeforeAdvance = false)
        {
            double currentMs = startMs;
            double nominalStepMs = fps > 0.0 ? (1000.0 / fps) * player.PlaybackRate : 10.0;
            while (currentMs <= endMs)
            {
                double dtWallMs = jitterRng != null
                    ? 0.25 + jitterRng.NextDouble() * 88.0
                    : (fps > 0.0 ? 1000.0 / fps : 10.0);
                double dtChartMs = jitterRng != null ? dtWallMs * player.PlaybackRate : nominalStepMs;

                playfield.CurrentTrackTime = currentMs;
                if (updateBeforeAdvance)
                {
                    playfield.Update(currentMs, dtWallMs);
                    player.AdvanceTo(currentMs, playfield);
                }
                else
                {
                    player.AdvanceTo(currentMs, playfield);
                    playfield.Update(currentMs, dtWallMs);
                }
                currentMs += Math.Max(0.1, dtChartMs);
            }

            player.FlushRemaining(playfield);
        }

        [TestCase(15.0, 23, -14, 1500, "double-time", TestName = "Parity_15fps_PosAudio_NegRelease_DT")]
        [TestCase(60.0, -19, 31, 1500, "nightcore,hidden", TestName = "Parity_60fps_NegAudio_PosRelease_NC_HD")]
        [TestCase(144.0, 17, 22, 1000, "od-override=9.2,hidden", TestName = "Parity_144fps_PosAudio_PosRelease_OdOverride_HD")]
        [TestCase(1000.0, -35, -18, 750, "daycore", TestName = "Parity_1000fps_NegAudio_NegRelease_DC")]
        [TestCase(-1.0, 41, 27, 1250, "hidden", TestName = "Parity_RandomJitter_PosOffsets_CustomRate")]
        [TestCase(-2.0, -28, 39, 1000, "", TestName = "Parity_RandomJitter_UpdateBeforeAdvance_NegAudio_PosRelease")]
        public void FrameRatesJitterOffsetsModsPausesAndTyping_MatchOrtrRejudgeBitForBit(
            double fpsMode,
            int audioOffsetMs,
            int releaseOffsetMs,
            int ratePermille,
            string modsCsv)
        {
            var (diff, replay) = BuildRichScenarioReplay(audioOffsetMs, releaseOffsetMs, ratePermille, modsCsv);
            using var stream = new MemoryStream();
            OrtrPackage.Write(stream, replay);
            stream.Position = 0;
            var decoded = OrtrPackage.Read(stream);
            var expected = OrtrPackage.Rejudge(decoded.Replay, diff);

            sharedScores.JudgeLevel = 6;
            sharedScores.OverallDifficulty = 4.2;
            sharedScores.SpeedMultiplier = 1.0;

            var player = new ReplayPlayer(decoded.Replay);
            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.ReplayHiddenOverride = player.HasHiddenMod;
            sharedPlayfield.PlaybackRate = player.PlaybackRate;
            sharedPlayfield.ScoreHUD.ReplayBadgeText = player.BadgeText;
            sharedPlayfield.LoadDifficulty(diff);

            Random? jitter = fpsMode < 0.0 ? new Random(0x51CE0001 + ratePermille) : null;
            bool updateFirst = fpsMode <= -2.0;
            StepReplayFrames(player, sharedPlayfield, -500.0, 9500.0, fpsMode, jitter, updateFirst);

            Assert.That(player.IsFinished, Is.True);
            AssertBitExactParity(expected.Summary, sharedScores, $"fps={fpsMode},audio={audioOffsetMs},rel={releaseOffsetMs}");
        }

        [TestCase(15.0)]
        [TestCase(60.0)]
        [TestCase(144.0)]
        [TestCase(1000.0)]
        public void PositiveReleaseOffset_ExpiresTypingBeforeHoldEarlyReleaseMiss_MatchesRejudge(double fps)
        {
            // releaseOffsetMs = +60 shifts judgedReleaseTicks 60ms behind judgedPressTicks (s).
            // Typing section "abcd" (1000..2000ms) has 3/4 chars typed (Good) and expires at deadline 2000ms.
            // Hold A (1200..2500ms) is released at raw 2030ms (s = 2030ms >= 2000ms, releaseTicks = 1970ms < 2500 - 150ms).
            // AdvanceTo(s) must judge typing Good (combo 2 -> 3) BEFORE HoldEarlyRelease Miss resets combo to 0.
            var diff = new BeatmapDifficulty
            {
                Name = "ReleaseBoundary",
                OverallDifficulty = 6.0,
                IsLoaded = true,
                Notes = new List<HitNote>
                {
                    new() { Key = "K", StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(1200), EndTime = ChartTime.FromMilliseconds(2500), TypeString = "hold" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(1400), EndTime = ChartTime.FromMilliseconds(2000), Text = "abcd" }
                }
            };
            diff.Summarize();

            long Ticks(long ms) => ms * InputTiming.TicksPerMillisecond;
            var replay = new OrtrReplay
            {
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                AudioOffsetMs = 0,
                ReleaseOffsetMs = 60,
                WindowsTicks = new long[] { 180_000, 450_000, 750_000, 1_050_000, 1_300_000, 1_500_000 },
                Events = new List<OrtrEvent>
                {
                    new(Ticks(500), FormatKeys.FromPlayfield("K"), OrtrEventKind.Press),
                    new(Ticks(550), FormatKeys.FromPlayfield("K"), OrtrEventKind.Release),
                    new(Ticks(1200), FormatKeys.FromPlayfield("A"), OrtrEventKind.Press),
                    new(Ticks(2030), FormatKeys.FromPlayfield("A"), OrtrEventKind.Release)
                },
                Typing = new List<OrtrTypingInput>
                {
                    new(Ticks(1500), OrtrTypingKind.Char, 'a'),
                    new(Ticks(1600), OrtrTypingKind.Char, 'b'),
                    new(Ticks(1700), OrtrTypingKind.Char, 'c')
                }
            };

            var expected = OrtrPackage.Rejudge(replay, diff).Summary;
            Assert.That(expected.MaxCombo, Is.EqualTo(3));

            var player = new ReplayPlayer(replay);
            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.PlaybackRate = player.PlaybackRate;
            sharedPlayfield.LoadDifficulty(diff);

            StepReplayFrames(player, sharedPlayfield, 0.0, 2800.0, fps);
            AssertBitExactParity(expected, sharedScores, $"ReleaseBoundary@{fps}fps");
        }

        [Test]
        public void DuplicateKeyPressesNonBmpRunesEqualTickMergeAndSideEffects_MatchRejudge()
        {
            skinManager.ParticlesEnabled.Value = true;
            skinManager.ShowMarvelousJudgments.Value = true;
            skinManager.JudgmentPosition.Value = JudgmentPosition.OnEachNote;
            samplePlayer.Played.Clear();

            var diff = new BeatmapDifficulty
            {
                Name = "SideEffectsAndDuplicates",
                OverallDifficulty = 5.5,
                IsLoaded = true,
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(500), TypeString = "tap" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(2200), TypeString = "tap" },
                    new() { Key = "SPACE", StartTime = ChartTime.FromMilliseconds(3000), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(2500), Text = "hi" }
                }
            };
            diff.Summarize();

            long Ticks(long ms) => ms * InputTiming.TicksPerMillisecond;
            var replay = new OrtrReplay
            {
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
                Events = new List<OrtrEvent>
                {
                    new(Ticks(200), FormatKeys.FromPlayfield("Z"), OrtrEventKind.Press),    // NoTarget -> typesound
                    new(Ticks(250), FormatKeys.FromPlayfield("Z"), OrtrEventKind.Release),
                    new(Ticks(500), FormatKeys.FromPlayfield("A"), OrtrEventKind.Press),    // Hit A
                    new(Ticks(1800), FormatKeys.FromPlayfield("A"), OrtrEventKind.Press),   // Duplicate held press -> advances TickJudge!
                    new(Ticks(1850), FormatKeys.FromPlayfield("A"), OrtrEventKind.Release),
                    new(Ticks(1860), FormatKeys.FromPlayfield("A"), OrtrEventKind.Release), // Stray release ignored
                    new(Ticks(2200), FormatKeys.FromPlayfield("J"), OrtrEventKind.Press),   // Equal tick with 'i' completion -> Typing runs first, so J hits!
                    new(Ticks(2260), FormatKeys.FromPlayfield("J"), OrtrEventKind.Release),
                    new(Ticks(2900), FormatKeys.SpaceKey, OrtrEventKind.Press)              // Suppressed by free typing opened at equal tick 2900!
                },
                Typing = new List<OrtrTypingInput>
                {
                    new(Ticks(1200), OrtrTypingKind.Char, 'h'),
                    new(Ticks(1300), OrtrTypingKind.Char, 0x1F600),                         // Non-BMP Rune wrong char
                    new(Ticks(1400), OrtrTypingKind.Backspace, 0),                          // Single backspace clears non-BMP wrong char
                    new(Ticks(2200), OrtrTypingKind.Char, 'i'),                             // Completes section at 2200 BEFORE key J press!
                    new(Ticks(2900), OrtrTypingKind.FreeToggle, 0),                         // Opens free typing at 2900 BEFORE Space press!
                    new(Ticks(2950), OrtrTypingKind.Char, 0x1F680),                         // Non-BMP Rune in free typing
                    new(Ticks(2960), OrtrTypingKind.Backspace, 0)
                }
            };

            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay);
            ms.Position = 0;
            var read = OrtrPackage.Read(ms);
            Assert.That(read.Warnings.Any(w => w.Code == "WARN_ORTR_DUPLICATE_KEY_STATE"), Is.True);

            var sbLog = new StoryboardInputLog();
            sharedPlayfield.StoryboardInputLog = sbLog;
            var player = new ReplayPlayer(read.Replay);
            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.LoadDifficulty(diff);

            player.AdvanceTo(2260.0, sharedPlayfield);
            Assert.That(sharedPlayfield.PopupCount, Is.GreaterThan(0));
            Assert.That(sharedPlayfield.ParticleCount, Is.GreaterThan(0));
            Assert.That(sharedPlayfield.URBar.TickCount, Is.EqualTo(2));

            player.FlushRemaining(sharedPlayfield);
            var expected = OrtrPackage.Rejudge(read.Replay, diff).Summary;
            AssertBitExactParity(expected, sharedScores, "SideEffectsAndDuplicates");

            Assert.That(samplePlayer.Count("hitsound"), Is.EqualTo(2));
            Assert.That(samplePlayer.Count(TypingPlay.CorrectSample), Is.EqualTo(1));
            Assert.That(samplePlayer.Count(TypingPlay.TypeSample), Is.GreaterThanOrEqualTo(4));
            Assert.That(sharedPlayfield.Typing.Free.State.Text, Is.EqualTo(""));
            Assert.That(sbLog.LiveEventCount, Is.GreaterThanOrEqualTo(6));
            sharedPlayfield.StoryboardInputLog = null;
        }

        [Test]
        public void Reset_RewindsStreamAndRepeatsBitExactAcrossFrameRatesAndEarlyFlush()
        {
            var (diff, replay) = BuildRichScenarioReplay(audioOffsetMs: 14, releaseOffsetMs: -21, ratePermille: 1500, modsCsv: "nightcore,hidden");
            var expected = OrtrPackage.Rejudge(replay, diff).Summary;

            var player = new ReplayPlayer(replay);
            Assert.That(player.IsFinished, Is.False);
            Assert.That(player.ConsumedEventCount, Is.EqualTo(0));
            Assert.That(player.TotalEventCount, Is.EqualTo(replay.Events.Count + replay.Typing.Count));

            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.PlaybackRate = player.PlaybackRate;
            sharedPlayfield.ReplayHiddenOverride = player.HasHiddenMod;
            sharedPlayfield.LoadDifficulty(diff);

            // Run 1: 60 fps full playback.
            StepReplayFrames(player, sharedPlayfield, -300.0, 9500.0, 60.0);
            Assert.That(player.IsFinished, Is.True);
            Assert.That(player.ConsumedEventCount, Is.EqualTo(player.TotalEventCount));
            AssertBitExactParity(expected, sharedScores, "Run1_60fps");

            // Restart via Flush + Reset without clearing ScoreProcessor replay override.
            sharedPlayfield.Flush();
            player.Reset();
            Assert.That(player.IsFinished, Is.False);
            Assert.That(player.ConsumedEventCount, Is.EqualTo(0));
            Assert.That(sharedScores.HasReplayOverride, Is.True);

            // Run 2: 15 fps coarse frames.
            StepReplayFrames(player, sharedPlayfield, -300.0, 9500.0, 15.0);
            Assert.That(player.IsFinished, Is.True);
            AssertBitExactParity(expected, sharedScores, "Run2_15fps_AfterReset");

            // Run 3: early music stop at 3200ms drained via FlushRemaining.
            sharedPlayfield.Flush();
            player.Reset();
            StepReplayFrames(player, sharedPlayfield, -300.0, 3200.0, 144.0);
            Assert.That(player.IsFinished, Is.True);
            AssertBitExactParity(expected, sharedScores, "Run3_EarlyDrain_AfterReset");
        }

        [Test]
        public void OverridesBadgesAndModProperties_PreserveUserSettingsAndHandleOrigin1()
        {
            var processor = new ScoreProcessor
            {
                OverallDifficulty = 7.3,
                MaxOverallDifficulty = OdOverrideMod.Max,
                SpeedMultiplier = 0.75,
                JudgeLevel = 8
            };
            var baselineWindows = processor.TickWindows;

            // Odd tick values verify TickWindows returns exact replay ticks without float roundtrip floor drift.
            var customWindows = new TickJudgeWindows(194_999, 489_997, 819_993, 1_119_991, 1_359_989, 1_729_987);
            processor.SetReplayOverride(customWindows, ratePermille: 1333);

            Assert.That(processor.HasReplayOverride, Is.True);
            Assert.That(processor.TickWindows, Is.EqualTo(customWindows));
            Assert.That(processor.RatePermille, Is.EqualTo(1333));
            Assert.That(processor.WindowMarvelous, Is.EqualTo(InputTiming.TicksToMilliseconds(194_999)));
            Assert.That(processor.WindowBad, Is.EqualTo(InputTiming.TicksToMilliseconds(1_359_989)));
            Assert.That(processor.WindowMiss, Is.EqualTo(InputTiming.TicksToMilliseconds(1_729_987)));
            Assert.That(processor.JudgeLevel, Is.EqualTo(8));
            Assert.That(processor.OverallDifficulty, Is.EqualTo(7.3));
            Assert.That(processor.MaxOverallDifficulty, Is.EqualTo(OdOverrideMod.Max));
            Assert.That(processor.SpeedMultiplier, Is.EqualTo(0.75));

            processor.ClearReplayOverride();
            Assert.That(processor.HasReplayOverride, Is.False);
            Assert.That(processor.TickWindows, Is.EqualTo(baselineWindows));
            Assert.That(processor.RatePermille, Is.EqualTo(750));

            skinManager.HiddenApproach.Value = false;
            sharedPlayfield.ReplayHiddenOverride = true;
            Assert.That(skinManager.HiddenApproach.Value, Is.False);
            sharedPlayfield.ReplayHiddenOverride = null;

            var anonReplay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = new List<string> { "double-time", "HD" },
                RatePermille = 1500,
                WindowsTicks = new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 },
                ReleaseWindowsTicks = new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 }
            };
            var anonPlayer = new ReplayPlayer(anonReplay, displayPlayerName: "  \t\r\n  ");
            Assert.That(anonPlayer.BadgeText, Is.EqualTo(Texts.Play.ReplayBadge()));
            Assert.That(anonPlayer.PreservesPitch, Is.True);
            Assert.That(anonPlayer.HasHiddenMod, Is.True);
            Assert.That(anonPlayer.PlaybackRate, Is.EqualTo(1.5));
            Assert.That(anonPlayer.IsFinished, Is.True);

            var namedReplay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Mods = new List<string> { "nightcore" },
                RatePermille = 1500,
                WindowsTicks = new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 },
                ReleaseWindowsTicks = new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 }
            };
            var namedPlayer = new ReplayPlayer(namedReplay, displayPlayerName: "  Mira\u0007 ");
            Assert.That(namedPlayer.BadgeText, Is.EqualTo(Texts.Play.ReplayBadgePlayer("Mira")));
            Assert.That(namedPlayer.PreservesPitch, Is.True, "pitch is not derived from legacy speed mod names; replays keep pitch by default");
            Assert.That(namedPlayer.HasHiddenMod, Is.False);
            sharedPlayfield.ScoreHUD.ReplayBadgeText = namedPlayer.BadgeText;
            Assert.That(sharedPlayfield.ScoreHUD.ReplayBadgeText, Is.EqualTo(Texts.Play.ReplayBadgePlayer("Mira")));
        }

        [Test]
        public void Validation_RejectsInvalidOriginRulesWindowsRateOverflowAndPauses()
        {
            static OrtrReplay ValidBase() => new()
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = 1000,
                WindowsTicks = new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 }
            };

            Assert.That(() => new ReplayPlayer(null!), Throws.TypeOf<ArgumentNullException>());

            var badOrigin = ValidBase();
            badOrigin.Origin = 2;
            Assert.That(() => new ReplayPlayer(badOrigin), Throws.TypeOf<InvalidDataException>());

            var badRuleset = ValidBase();
            badRuleset.Ruleset = 99;
            Assert.That(() => new ReplayPlayer(badRuleset), Throws.TypeOf<NotSupportedException>());

            var badRulesVer = ValidBase();
            badRulesVer.RulesVersion = "2099-01-01";
            Assert.That(() => new ReplayPlayer(badRulesVer), Throws.TypeOf<NotSupportedException>());

            var badWinLen = ValidBase();
            badWinLen.WindowsTicks = new long[] { 100_000, 200_000 };
            Assert.That(() => new ReplayPlayer(badWinLen), Throws.TypeOf<InvalidDataException>());

            var decreasingWin = ValidBase();
            decreasingWin.WindowsTicks = new long[] { 200_000, 100_000, 300_000, 400_000, 500_000, 600_000 };
            Assert.That(() => new ReplayPlayer(decreasingWin), Throws.TypeOf<InvalidDataException>());

            var zeroRate = ValidBase();
            zeroRate.RatePermille = 0;
            Assert.That(() => new ReplayPlayer(zeroRate), Throws.TypeOf<InvalidDataException>());

            var productOverflow = ValidBase();
            productOverflow.RatePermille = int.MaxValue;
            productOverflow.AudioOffsetMs = int.MaxValue;
            Assert.That(() => new ReplayPlayer(productOverflow), Throws.TypeOf<InvalidDataException>());

            var badPauseSlice = ValidBase();
            badPauseSlice.Events.Add(new OrtrEvent(1_000_000, 0, OrtrEventKind.Press));
            badPauseSlice.Pauses.Add(new OrtrPause(1_000_000, 500, 0, 2));
            Assert.That(() => new ReplayPlayer(badPauseSlice), Throws.TypeOf<InvalidDataException>());

            var overlappingPauses = ValidBase();
            overlappingPauses.Events.Add(new OrtrEvent(1_000_000, 0, OrtrEventKind.Press));
            overlappingPauses.Events.Add(new OrtrEvent(2_000_000, 0, OrtrEventKind.Release));
            overlappingPauses.Pauses.Add(new OrtrPause(1_000_000, 100, 0, 2));
            overlappingPauses.Pauses.Add(new OrtrPause(1_500_000, 100, 1, 2));
            Assert.That(() => new ReplayPlayer(overlappingPauses), Throws.TypeOf<InvalidDataException>());

            var rhythmJudgeTypingNoRelease = ValidBase();
            rhythmJudgeTypingNoRelease.Ruleset = OrtrReplay.RulesetRhythmJudgeTyping;
            rhythmJudgeTypingNoRelease.RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel;
            rhythmJudgeTypingNoRelease.ReleaseWindowsTicks = null;
            Assert.That(() => new ReplayPlayer(rhythmJudgeTypingNoRelease),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_ORTR_FIELD_INVALID"));

            var rhythmJudgeLanesNoRelease = ValidBase();
            rhythmJudgeLanesNoRelease.Ruleset = OrtrReplay.RulesetRhythmJudgeLanes;
            rhythmJudgeLanesNoRelease.KeyCount = 4;
            rhythmJudgeLanesNoRelease.RhythmJudgeLevel = RhythmJudgeRules.DefaultLevel;
            rhythmJudgeLanesNoRelease.ReleaseWindowsTicks = null;
            Assert.That(() => new ReplayPlayer(rhythmJudgeLanesNoRelease),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("ERR_ORTR_FIELD_INVALID"));

            Assert.That(() => sharedScores.SetReplayOverride(new TickJudgeWindows(10, 20, 30, 40, 50, 60), 0), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        private sealed record FuzzCase(
            BeatmapDifficulty Difficulty,
            OrtrReplay Replay,
            double[] FrameTimesMs,
            bool UpdateBeforeAdvance);

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void BoundedPropertyFuzz_RandomChartsOffsetsPausesTypingAndJitteredFrames_MatchRejudgeBitForBit()
        {
            ForAll(
                propertyName: "ReplayPlayerBitExactParity",
                seedDomain: 77,
                cases: PropertyIterations,
                generate: GenerateFuzzCase,
                check: sample =>
                {
                    var expected = OrtrPackage.Rejudge(sample.Replay, sample.Difficulty).Summary;
                    var player = new ReplayPlayer(sample.Replay);
                    sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
                    sharedPlayfield.PlaybackRate = player.PlaybackRate;
                    sharedPlayfield.ReplayHiddenOverride = player.HasHiddenMod;
                    sharedPlayfield.LoadDifficulty(sample.Difficulty);

                    double prev = sample.FrameTimesMs.Length > 0 ? sample.FrameTimesMs[0] - 16.0 : 0.0;
                    for (int i = 0; i < sample.FrameTimesMs.Length; i++)
                    {
                        double t = sample.FrameTimesMs[i];
                        double dt = Math.Max(0.1, t - prev);
                        prev = t;
                        sharedPlayfield.CurrentTrackTime = t;
                        if (sample.UpdateBeforeAdvance)
                        {
                            sharedPlayfield.Update(t, dt);
                            player.AdvanceTo(t, sharedPlayfield);
                        }
                        else
                        {
                            player.AdvanceTo(t, sharedPlayfield);
                            sharedPlayfield.Update(t, dt);
                        }
                    }

                    player.FlushRemaining(sharedPlayfield);

                    if (sharedScores.Score != expected.Score
                        || sharedScores.MaxCombo != expected.MaxCombo
                        || sharedScores.AccuracyE5 != expected.AccuracyE5
                        || sharedScores.CountMarvelous != expected.Marvelous
                        || sharedScores.CountPerfect != expected.Perfect
                        || sharedScores.CountGreat != expected.Great
                        || sharedScores.CountGood != expected.Good
                        || sharedScores.CountBad != expected.Bad
                        || sharedScores.CountMiss != expected.Miss)
                    {
                        return new PropertyFailure(
                            "SummaryMismatch",
                            $"expected=({expected.Score},mc={expected.MaxCombo},acc={expected.AccuracyE5},[{expected.Marvelous},{expected.Perfect},{expected.Great},{expected.Good},{expected.Bad},{expected.Miss}]) " +
                            $"actual=({sharedScores.Score},mc={sharedScores.MaxCombo},acc={sharedScores.AccuracyE5},[{sharedScores.CountMarvelous},{sharedScores.CountPerfect},{sharedScores.CountGreat},{sharedScores.CountGood},{sharedScores.CountBad},{sharedScores.CountMiss}])");
                    }

                    if (Math.Abs(sharedScores.Accuracy - expected.AccuracyE5 / 100_000.0) > 5.1e-6)
                        return new PropertyFailure("AccuracyMismatch", $"expectedE5={expected.AccuracyE5} actual={sharedScores.Accuracy:R}");

                    return null;
                },
                shrinkCandidates: ShrinkFuzzCase,
                describe: DescribeFuzzCase);
        }

        private static (BeatmapDifficulty Diff, OrtrReplay Replay) BuildRichScenarioReplay(
            int audioOffsetMs,
            int releaseOffsetMs,
            int ratePermille,
            string modsCsv)
        {
            var diff = new BeatmapDifficulty
            {
                Name = "RichReplayScenario",
                OverallDifficulty = 6.8,
                IsLoaded = true,
                Notes = new List<HitNote>
                {
                    new() { Key = "A", StartTime = ChartTime.FromMilliseconds(800), TypeString = "tap" },
                    new() { Key = "D", StartTime = ChartTime.FromMilliseconds(1200), EndTime = ChartTime.FromMilliseconds(2600), TypeString = "hold" },
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(1300), EndTime = ChartTime.FromMilliseconds(2800), TypeString = "hold" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(1400), EndTime = ChartTime.FromMilliseconds(2900), TypeString = "hold" },
                    new() { Key = "K", StartTime = ChartTime.FromMilliseconds(5600), TypeString = "tap" },
                    new() { Key = "L", StartTime = ChartTime.FromMilliseconds(6400), TypeString = "tap" },
                    new() { Key = "SPACE", StartTime = ChartTime.FromMilliseconds(8200), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(3300), EndTime = ChartTime.FromMilliseconds(4600), Text = "open" },
                    new() { StartTime = ChartTime.FromMilliseconds(4700), EndTime = ChartTime.FromMilliseconds(5100), Text = "rt!" }
                }
            };
            diff.Summarize();

            long pressOffset = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);
            long RawPress(long judgedMs) => judgedMs * InputTiming.TicksPerMillisecond + pressOffset;

            var mods = string.IsNullOrWhiteSpace(modsCsv)
                ? new List<string>()
                : modsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            var sp = new ScoreProcessor
            {
                OverallDifficulty = ReplayRecorder.ExtractOdOverride(mods) ?? diff.OverallDifficulty,
                MaxOverallDifficulty = ReplayRecorder.ExtractOdOverride(mods).HasValue ? OdOverrideMod.Max : ScoreProcessor.ChartMaxOverallDifficulty,
                SpeedMultiplier = ratePermille / (double)InputTiming.RatePermilleScale
            };
            var w = sp.TickWindows;

            long afterSecondTimeoutRaw = RawPress(5100) + InputTiming.FreeTypingQuietTicks(ratePermille) + 50_000;
            diff.Notes[4].StartTime = TimeSpan.FromTicks((afterSecondTimeoutRaw + 100_000) - pressOffset);
            diff.Summarize();

            var events = new List<OrtrEvent>
            {
                new(RawPress(806), FormatKeys.FromPlayfield("A"), OrtrEventKind.Press),
                new(RawPress(830), FormatKeys.FromPlayfield("A"), OrtrEventKind.Press), // Duplicate press while held
                new(RawPress(860), FormatKeys.FromPlayfield("A"), OrtrEventKind.Release),
                new(RawPress(1205), FormatKeys.FromPlayfield("D"), OrtrEventKind.Press),
                new(RawPress(1312), FormatKeys.FromPlayfield("F"), OrtrEventKind.Press),
                new(RawPress(1395), FormatKeys.FromPlayfield("J"), OrtrEventKind.Press),
                // Pause at 1800ms: release D and J during pause; resume and re-press D within window, let J expire as suspended miss!
                new(RawPress(1800), FormatKeys.FromPlayfield("D"), OrtrEventKind.Release),
                new(RawPress(1800), FormatKeys.FromPlayfield("J"), OrtrEventKind.Release),
                new(RawPress(1830), FormatKeys.FromPlayfield("D"), OrtrEventKind.Press),
                new(RawPress(2050), FormatKeys.FromPlayfield("F"), OrtrEventKind.Release), // Early release miss on F
                new(Math.Max(RawPress(2050), 2580L * InputTiming.TicksPerMillisecond + releaseOffsetTotal), FormatKeys.FromPlayfield("D"), OrtrEventKind.Release),
                new(afterSecondTimeoutRaw + 100_000, FormatKeys.FromPlayfield("K"), OrtrEventKind.Press), // Suppressed by free typing!
                new(afterSecondTimeoutRaw + 300_000, FormatKeys.FromPlayfield("K"), OrtrEventKind.Release),
                new(RawPress(6435), FormatKeys.FromPlayfield("L"), OrtrEventKind.Press),
                new(RawPress(6500), FormatKeys.FromPlayfield("L"), OrtrEventKind.Release)
                // SPACE at 8200ms left unpressed -> expires on drain!
            };

            var typing = new List<OrtrTypingInput>
            {
                new(RawPress(3400), OrtrTypingKind.Char, 'o'),
                new(RawPress(3500), OrtrTypingKind.Char, 'p'),
                new(RawPress(3600), OrtrTypingKind.Char, 'z'),
                new(RawPress(3700), OrtrTypingKind.Backspace, 0),
                new(RawPress(3820), OrtrTypingKind.Char, 'e'),
                new(RawPress(3950), OrtrTypingKind.Char, 'n'),
                new(RawPress(4780), OrtrTypingKind.Char, 'r'),
                new(RawPress(4880), OrtrTypingKind.Char, 't'),
                new(afterSecondTimeoutRaw, OrtrTypingKind.FreeToggle, 0),
                new(afterSecondTimeoutRaw + 50_000, OrtrTypingKind.Char, 'q'),
                new(afterSecondTimeoutRaw + 450_000, OrtrTypingKind.FreeToggle, 0)
            };

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                ProfileId = "0123456789abcdef0123456789abcdef",
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = mods,
                RatePermille = (ulong)ratePermille,
                AudioOffsetMs = audioOffsetMs,
                VisualOffsetMs = 8,
                ReleaseOffsetMs = releaseOffsetMs,
                WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                ReleaseWindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss },
                Events = events,
                Typing = typing,
                Pauses = new List<OrtrPause> { new(RawPress(1800), 1400UL, 6, 8) }
            };
            return (diff, replay);
        }

        private static FuzzCase GenerateFuzzCase(Random rng, int caseIndex)
        {
            string[] keyPool = { "A", "S", "D", "F", "J", "K", "L", ";", "SPACE", "1" };
            int[] ratePool = { 750, 1000, 1250, 1500 };
            int ratePermille = ratePool[rng.Next(ratePool.Length)];
            int audioOffsetMs = rng.Next(-60, 61);
            int releaseOffsetMs = rng.Next(-60, 61);

            var notes = new List<HitNote>();
            int noteCount = rng.Next(2, 10);
            long cursorMs = 400;
            for (int i = 0; i < noteCount; i++)
            {
                cursorMs += rng.Next(90, 420);
                string key = keyPool[rng.Next(keyPool.Length)];
                bool isHold = rng.Next(3) == 0;
                int durMs = isHold ? rng.Next(150, 700) : 0;
                notes.Add(new HitNote
                {
                    Key = key,
                    StartTime = ChartTime.FromMilliseconds(cursorMs),
                    EndTime = isHold ? ChartTime.FromMilliseconds(cursorMs + durMs) : TimeSpan.Zero,
                    TypeString = isHold ? "hold" : "tap"
                });
            }

            var sections = new List<TypingSection>();
            if (rng.Next(2) == 0)
            {
                long secStart = cursorMs + rng.Next(120, 350);
                long secEnd = secStart + rng.Next(450, 950);
                sections.Add(new TypingSection
                {
                    StartTime = ChartTime.FromMilliseconds(secStart),
                    EndTime = ChartTime.FromMilliseconds(secEnd),
                    Text = rng.Next(2) == 0 ? "rt" : "code"
                });
                cursorMs = secEnd;
            }

            var diff = new BeatmapDifficulty
            {
                Name = $"Fuzz_{caseIndex}",
                OverallDifficulty = 4.0 + rng.NextDouble() * 5.5,
                IsLoaded = true,
                Notes = notes,
                TypingSections = sections
            };
            diff.Summarize();

            long w0 = rng.Next(120_000, 220_000);
            long w1 = w0 + rng.Next(150_000, 300_000);
            long w2 = w1 + rng.Next(150_000, 300_000);
            long w3 = w2 + rng.Next(150_000, 300_000);
            long w4 = w3 + rng.Next(150_000, 260_000);
            long w5 = w4 + rng.Next(0, 350_000);

            var events = new List<OrtrEvent>();
            var typing = new List<OrtrTypingInput>();
            var pauses = new List<OrtrPause>();

            long evTick = -1_000_000;
            int evOps = rng.Next(4, 24);
            bool inPause = false;
            int pauseStartIdx = 0;
            long pauseStartTick = 0;
            for (int i = 0; i < evOps; i++)
            {
                evTick += rng.Next(0, 3_200_000);
                if (!inPause && rng.Next(8) == 0)
                {
                    inPause = true;
                    pauseStartIdx = events.Count;
                    pauseStartTick = evTick;
                }

                byte key = FormatKeys.FromPlayfield(keyPool[rng.Next(keyPool.Length)]);
                var kind = inPause ? OrtrEventKind.Release : (rng.Next(2) == 0 ? OrtrEventKind.Press : OrtrEventKind.Release);
                events.Add(new OrtrEvent(evTick, key, kind));

                if (inPause && rng.Next(2) == 0)
                {
                    pauses.Add(new OrtrPause(pauseStartTick, (ulong)rng.Next(50, 1500), pauseStartIdx, events.Count));
                    inPause = false;
                }
            }
            if (inPause)
                pauses.Add(new OrtrPause(pauseStartTick, 250UL, pauseStartIdx, events.Count));

            long tyTick = 0;
            int tyOps = rng.Next(0, 12);
            char[] charPool = { 'r', 't', 'c', 'o', 'd', 'e', 'x' };
            for (int i = 0; i < tyOps; i++)
            {
                tyTick += rng.Next(0, 4_000_000);
                int roll = rng.Next(6);
                if (roll == 0)
                    typing.Add(new OrtrTypingInput(tyTick, OrtrTypingKind.Backspace, 0));
                else if (roll == 1)
                    typing.Add(new OrtrTypingInput(tyTick, OrtrTypingKind.FreeToggle, 0));
                else if (roll == 2)
                    typing.Add(new OrtrTypingInput(tyTick, OrtrTypingKind.Char, 0x1F600));
                else
                    typing.Add(new OrtrTypingInput(tyTick, OrtrTypingKind.Char, charPool[rng.Next(charPool.Length)]));
            }

            var frames = new List<double>();
            double fMs = rng.Next(-400, 1200); // Includes skip-intro style positive start jumps
            int fSteps = rng.Next(5, 65);
            for (int i = 0; i < fSteps; i++)
            {
                frames.Add(fMs);
                fMs += 0.3 + rng.NextDouble() * 110.0;
            }

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = rng.Next(2) == 0 ? new List<string> { "hidden" } : new List<string>(),
                RatePermille = (ulong)ratePermille,
                AudioOffsetMs = audioOffsetMs,
                ReleaseOffsetMs = releaseOffsetMs,
                WindowsTicks = new[] { w0, w1, w2, w3, w4, w5 },
                ReleaseWindowsTicks = new[] { w0, w1, w2, w3, w4, w5 },
                Events = events,
                Typing = typing,
                Pauses = pauses
            };

            return new FuzzCase(diff, replay, frames.ToArray(), UpdateBeforeAdvance: rng.Next(2) == 0);
        }

        private static IEnumerable<FuzzCase> ShrinkFuzzCase(FuzzCase sample)
        {
            if (sample.FrameTimesMs.Length > 1)
                yield return sample with { FrameTimesMs = sample.FrameTimesMs.Take(sample.FrameTimesMs.Length / 2).ToArray() };
            if (sample.Replay.Typing.Count > 0)
            {
                var copy = CloneReplay(sample.Replay);
                copy.Typing = copy.Typing.Take(copy.Typing.Count / 2).ToList();
                yield return sample with { Replay = copy };
            }
            if (sample.Replay.Pauses.Count > 0)
            {
                var copy = CloneReplay(sample.Replay);
                copy.Pauses = new List<OrtrPause>();
                yield return sample with { Replay = copy };
            }
            if (sample.Replay.Events.Count > 1 && sample.Replay.Pauses.Count == 0)
            {
                var copy = CloneReplay(sample.Replay);
                copy.Events = copy.Events.Take(copy.Events.Count / 2).ToList();
                yield return sample with { Replay = copy };
            }
        }

        private static OrtrReplay CloneReplay(OrtrReplay src) => new()
        {
            Origin = src.Origin,
            ChartHash = src.ChartHash?.ToArray(),
            Ruleset = src.Ruleset,
            RulesVersion = src.RulesVersion,
            Mods = new List<string>(src.Mods),
            RatePermille = src.RatePermille,
            AudioOffsetMs = src.AudioOffsetMs,
            VisualOffsetMs = src.VisualOffsetMs,
            ReleaseOffsetMs = src.ReleaseOffsetMs,
            WindowsTicks = src.WindowsTicks?.ToArray(),
            Events = new List<OrtrEvent>(src.Events),
            Typing = new List<OrtrTypingInput>(src.Typing),
            Pauses = new List<OrtrPause>(src.Pauses)
        };

        private static string DescribeFuzzCase(FuzzCase sample) =>
            $"notes={sample.Difficulty.Notes.Count}, sections={sample.Difficulty.TypingSections.Count}, " +
            $"rate={sample.Replay.RatePermille}, audio={sample.Replay.AudioOffsetMs}, rel={sample.Replay.ReleaseOffsetMs}, " +
            $"events={sample.Replay.Events.Count}, typing={sample.Replay.Typing.Count}, pauses={sample.Replay.Pauses.Count}, " +
            $"frames={sample.FrameTimesMs.Length}, updateFirst={sample.UpdateBeforeAdvance}";
    }
}
