using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;

namespace OpenRT.Tests.Gameplay
{
    [TestFixture]
    public class WatchReplayAdversarialTests
    {
        private const int ParityRuns = 400;
        private const int AdversarialHeaderRuns = 200;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 0x2026_1128_AD7E_5501UL;
        private const int ShrinkBudget = 180;

        private string root = "";
        private SkinManager skinManager = null!;
        private RecordingSamplePlayer samplePlayer = null!;
        private ScoreProcessor sharedScores = null!;
        private PlayfieldDrawable sharedPlayfield = null!;

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-watch-replay-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skinManager = new SkinManager(Path.Combine(root, "Skins"));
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

        private static PropertyFailure? SafeCheck<T>(Func<T, PropertyFailure?> check, T value)
        {
            try { return check(value); }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
            }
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

        private static PropertyFailure? VerifySummaryParity(TickJudgeSummary expected, ScoreProcessor actual, string stage)
        {
            if (actual.CountMarvelous != expected.Marvelous
                || actual.CountPerfect != expected.Perfect
                || actual.CountGreat != expected.Great
                || actual.CountGood != expected.Good
                || actual.CountBad != expected.Bad
                || actual.CountMiss != expected.Miss
                || actual.Score != expected.Score
                || actual.AccuracyE5 != expected.AccuracyE5
                || actual.MaxCombo != expected.MaxCombo)
            {
                return new PropertyFailure(
                    "SummaryMismatch",
                    $"{stage}: expected=([{expected.Marvelous},{expected.Perfect},{expected.Great},{expected.Good},{expected.Bad},{expected.Miss}],score={expected.Score},accE5={expected.AccuracyE5},mc={expected.MaxCombo}) " +
                    $"actual=([{actual.CountMarvelous},{actual.CountPerfect},{actual.CountGreat},{actual.CountGood},{actual.CountBad},{actual.CountMiss}],score={actual.Score},accE5={actual.AccuracyE5},mc={actual.MaxCombo})");
            }
            return Math.Abs(actual.Accuracy - expected.AccuracyE5 / 100_000.0) > 5.1e-6
                ? new PropertyFailure("AccuracyMismatch", $"{stage}: expectedE5={expected.AccuracyE5} actual={actual.Accuracy:R}")
                : null;
        }

        private static void AssertBitExactParity(TickJudgeSummary expected, ScoreProcessor actual, string stage)
        {
            var failure = VerifySummaryParity(expected, actual, stage);
            if (failure != null)
                Assert.Fail($"[{failure.Kind}] {failure.Detail}");
        }

        private static void StepFrameSlice(
            ReplayPlayer player,
            PlayfieldDrawable playfield,
            ReadOnlySpan<double> frames,
            bool updateBeforeAdvance)
        {
            if (frames.IsEmpty) return;
            double prev = frames[0];
            for (int i = 0; i < frames.Length; i++)
            {
                double t = frames[i];
                double dt = i == 0 ? 0.0 : Math.Max(0.0, t - prev);
                prev = t;
                playfield.CurrentTrackTime = t;
                if (updateBeforeAdvance)
                {
                    playfield.Update(t, dt);
                    player.AdvanceTo(t, playfield);
                }
                else
                {
                    player.AdvanceTo(t, playfield);
                    playfield.Update(t, dt);
                }
            }
        }

        private sealed record ParityCase(
            BeatmapDifficulty Difficulty,
            OrtrReplay Replay,
            double[] PreResetFrames,
            double[] FullFrames,
            bool UpdateBeforeAdvance,
            bool RoundTripPackage);

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void BoundedProperty_FrameJitterNegativeIntroMidSongResetAndDrain_MatchRejudgeBitForBit()
        {
            ForAll(
                propertyName: "WatchReplayFrameJitterAndMidSongResetParity",
                seedDomain: 301,
                cases: ParityRuns,
                generate: GenerateParityCase,
                check: CheckParityCase,
                shrinkCandidates: ShrinkParityCase,
                describe: DescribeParityCase);
        }

        private PropertyFailure? CheckParityCase(ParityCase sample)
        {
            OrtrReplay replay = sample.Replay;
            if (sample.RoundTripPackage)
            {
                using var ms = new MemoryStream();
                OrtrPackage.Write(ms, replay);
                ms.Position = 0;
                replay = OrtrPackage.Read(ms).Replay;
            }

            var expected = OrtrPackage.Rejudge(replay, sample.Difficulty).Summary;
            var player = new ReplayPlayer(replay);
            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.PlaybackRate = player.PlaybackRate;
            sharedPlayfield.ReplayHiddenOverride = player.HasHiddenMod;
            sharedPlayfield.LoadDifficulty(sample.Difficulty);

            if (sample.PreResetFrames.Length > 0)
            {
                StepFrameSlice(player, sharedPlayfield, sample.PreResetFrames, sample.UpdateBeforeAdvance);
                sharedPlayfield.Flush();
                player.Reset();
                if (player.ConsumedEventCount != 0 || (player.TotalEventCount > 0 && player.IsFinished))
                    return new PropertyFailure("ResetStreamDirty", $"consumed={player.ConsumedEventCount}, finished={player.IsFinished}");
                if (sharedScores.Score != 0 || sharedScores.Combo != 0 || !sharedScores.HasReplayOverride || sharedPlayfield.Typing.Free.IsOpen)
                    return new PropertyFailure("ResetPlayfieldDirty", $"score={sharedScores.Score}, combo={sharedScores.Combo}, freeOpen={sharedPlayfield.Typing.Free.IsOpen}");
            }

            StepFrameSlice(player, sharedPlayfield, sample.FullFrames, !sample.UpdateBeforeAdvance);
            player.FlushRemaining(sharedPlayfield);
            return !player.IsFinished
                ? new PropertyFailure("FlushIncomplete", $"consumed={player.ConsumedEventCount}/{player.TotalEventCount}")
                : VerifySummaryParity(expected, sharedScores, "PostResetFullPlay");
        }

        private static ParityCase GenerateParityCase(Random rng, int caseIndex)
        {
            string[] keys = { "A", "S", "D", "F", "J", "K", "L", ";", "SPACE", "1", "9" };
            int[] rates = { 500, 750, 1000, 1125, 1337, 1500, 2000 };
            int ratePermille = rates[rng.Next(rates.Length)];
            int audioOffsetMs = rng.Next(-120, 121);
            int releaseOffsetMs = rng.Next(-120, 121);
            long pressOff = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long relOff = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);

            long w0 = rng.Next(110_000, 220_000) | 1L;
            long w1 = w0 + rng.Next(140_000, 290_000);
            long w2 = w1 + rng.Next(140_000, 290_000);
            long w3 = w2 + rng.Next(140_000, 280_000);
            long w4 = w3 + rng.Next(120_000, 260_000);
            long w5 = rng.Next(3) == 0 ? w4 : w4 + rng.Next(50_000, 360_000);

            var notes = new List<HitNote>();
            int noteCount = rng.Next(2, 9);
            long cursorMs = 350;
            for (int i = 0; i < noteCount; i++)
            {
                cursorMs += rng.Next(85, 380);
                bool isHold = rng.Next(3) != 0;
                int holdDurMs = isHold ? rng.Next(160, 680) : 0;
                notes.Add(new HitNote
                {
                    Key = keys[rng.Next(keys.Length)],
                    StartTime = ChartTime.FromMilliseconds(cursorMs),
                    EndTime = isHold ? ChartTime.FromMilliseconds(cursorMs + holdDurMs) : TimeSpan.Zero,
                    TypeString = isHold ? "hold" : "tap"
                });
            }

            var sections = new List<TypingSection>();
            int secCount = rng.Next(0, 3);
            string[] texts = { "rt", "open!", "hi\u00A9" };
            for (int s = 0; s < secCount; s++)
            {
                long startMs = cursorMs + (s == 0 ? rng.Next(100, 320) : rng.Next(-80, 220));
                startMs = Math.Max(200, startMs);
                long endMs = startMs + rng.Next(420, 900);
                sections.Add(new TypingSection
                {
                    StartTime = ChartTime.FromMilliseconds(startMs),
                    EndTime = ChartTime.FromMilliseconds(endMs),
                    Text = texts[rng.Next(texts.Length)]
                });
                cursorMs = Math.Max(cursorMs, endMs);
            }

            var rawEvents = new List<OrtrEvent>();
            long[] boundaryOffsets = { 0L, w0, -w0, w0 + 1, -(w0 + 1), w4, -w4, w5, -w5, w5 + 5_000 };
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                byte keyByte = FormatKeys.FromPlayfield(n.Key);
                if (rng.Next(5) == 0) continue; // Leave unpressed to expire as miss or drain.

                long err = boundaryOffsets[rng.Next(boundaryOffsets.Length)];
                long pressRaw = n.StartTime.Ticks + err + pressOff;
                rawEvents.Add(new OrtrEvent(pressRaw, keyByte, OrtrEventKind.Press));
                if (rng.Next(4) == 0)
                    rawEvents.Add(new OrtrEvent(pressRaw + rng.Next(0, 40_000), keyByte, OrtrEventKind.Press));

                if (n.Type == NoteType.Hold)
                {
                    int holdMode = rng.Next(4);
                    long endTicks = n.EffectiveEndTime.Ticks;
                    if (holdMode == 0)
                        rawEvents.Add(new OrtrEvent(Math.Max(pressRaw + 10_000, endTicks - w5 - 25_000 + relOff), keyByte, OrtrEventKind.Release));
                    else if (holdMode == 1)
                    {
                        long midRaw = pressRaw + 50_000;
                        rawEvents.Add(new OrtrEvent(midRaw, keyByte, OrtrEventKind.Release));
                        rawEvents.Add(new OrtrEvent(midRaw + (rng.Next(2) == 0 ? w5 / 2 : w5 + 30_000), keyByte, OrtrEventKind.Press));
                        rawEvents.Add(new OrtrEvent(Math.Max(midRaw + w5 + 60_000, endTicks + relOff), keyByte, OrtrEventKind.Release));
                    }
                    else
                        rawEvents.Add(new OrtrEvent(Math.Max(pressRaw + 10_000, endTicks - w5 / 2 + relOff), keyByte, OrtrEventKind.Release));
                }
                else
                {
                    rawEvents.Add(new OrtrEvent(pressRaw + rng.Next(0, 90_000), keyByte, OrtrEventKind.Release));
                    if (rng.Next(5) == 0)
                        rawEvents.Add(new OrtrEvent(pressRaw + rng.Next(90_000, 140_000), keyByte, OrtrEventKind.Release));
                }
            }

            var sortedEvents = rawEvents.OrderBy(e => e.TimeTicks).ToList();
            var pauses = new List<OrtrPause>();
            int prevPauseEnd = 0;
            long lastPauseTick = long.MinValue;
            for (int i = 0; i < sortedEvents.Count; i++)
            {
                if (i < prevPauseEnd || sortedEvents[i].Kind != OrtrEventKind.Release || rng.Next(3) != 0)
                    continue;
                long pauseTick = Math.Max(lastPauseTick, sortedEvents[i].TimeTicks - rng.Next(0, 30_000));
                int endIdx = i + 1 < sortedEvents.Count && sortedEvents[i + 1].Kind == OrtrEventKind.Release && rng.Next(2) == 0 ? i + 2 : i + 1;
                pauses.Add(new OrtrPause(pauseTick, (ulong)rng.Next(25, 1200), i, endIdx));
                prevPauseEnd = endIdx;
                lastPauseTick = pauseTick;
            }

            int[] nonBmpRunes = { 0x1F600, 0x1F680, 0x10FFFF };
            var rawTyping = new List<OrtrTypingInput>();
            long quietTicks = InputTiming.FreeTypingQuietTicks(ratePermille);
            foreach (var sec in sections)
            {
                string ascii = new string(sec.Text.Where(c => c is >= ' ' and <= '~').ToArray());
                long tTick = sec.StartTime.Ticks + pressOff + 15_000;
                int limit = rng.Next(0, ascii.Length + 1);
                for (int c = 0; c < limit; c++)
                {
                    rawTyping.Add(new OrtrTypingInput(tTick, OrtrTypingKind.Char, ascii[c]));
                    tTick += 25_000;
                    if (c == 0 && rng.Next(2) == 0)
                    {
                        rawTyping.Add(new OrtrTypingInput(tTick, OrtrTypingKind.Char, nonBmpRunes[rng.Next(nonBmpRunes.Length)]));
                        tTick += 15_000;
                        if (rng.Next(4) != 0)
                        {
                            rawTyping.Add(new OrtrTypingInput(tTick, OrtrTypingKind.Backspace, 0));
                            tTick += 15_000;
                        }
                    }
                }
                long secEndRaw = sec.EndTime.Ticks + pressOff;
                rawTyping.Add(new OrtrTypingInput(secEndRaw + quietTicks / 3, OrtrTypingKind.FreeToggle, 0));
                if (rng.Next(2) == 0)
                {
                    long afterQuiet = secEndRaw + quietTicks + 30_000;
                    rawTyping.Add(new OrtrTypingInput(afterQuiet, OrtrTypingKind.FreeToggle, 0));
                    rawTyping.Add(new OrtrTypingInput(afterQuiet + 10_000, OrtrTypingKind.Char, nonBmpRunes[rng.Next(nonBmpRunes.Length)]));
                    rawTyping.Add(new OrtrTypingInput(afterQuiet + 20_000, OrtrTypingKind.Backspace, 0));
                    if (rng.Next(2) == 0)
                        rawTyping.Add(new OrtrTypingInput(afterQuiet + 30_000, OrtrTypingKind.FreeToggle, 0));
                }
            }
            if (sortedEvents.Count > 0 && rng.Next(2) == 0)
            {
                long tieTick = sortedEvents[rng.Next(sortedEvents.Count)].TimeTicks;
                rawTyping.Add(new OrtrTypingInput(tieTick, rng.Next(2) == 0 ? OrtrTypingKind.FreeToggle : OrtrTypingKind.Char, rng.Next(2) == 0 ? 0 : 'x'));
                if (rawTyping[^1].Kind != OrtrTypingKind.Char && rawTyping[^1].CharScalar != 0)
                    rawTyping[^1] = new OrtrTypingInput(tieTick, OrtrTypingKind.FreeToggle, 0);
            }
            for (int i = 0; i < rawTyping.Count; i++)
            {
                if (rawTyping[i].Kind != OrtrTypingKind.Char && rawTyping[i].CharScalar != 0)
                    rawTyping[i] = new OrtrTypingInput(rawTyping[i].TimeTicks, rawTyping[i].Kind, 0);
            }
            var sortedTyping = rawTyping.OrderBy(t => t.TimeTicks).ToList();

            var diff = new BeatmapDifficulty
            {
                Name = $"Adv_{caseIndex}",
                OverallDifficulty = 3.5 + rng.NextDouble() * 6.5,
                IsLoaded = true,
                Notes = notes,
                TypingSections = sections
            };
            diff.Summarize();

            double endTargetMs = rng.Next(5) == 0 ? cursorMs * 0.55 : cursorMs + 450.0;
            var fullFrames = new List<double>(256);
            double fMs = -rng.Next(200, 2001);
            for (int f = 0; f < 360 && fMs <= endTargetMs; f++)
            {
                fullFrames.Add(fMs);
                int stepKind = rng.Next(10);
                if (stepKind < 2)
                    continue; // Stagnant frame (dt = 0)
                if (stepKind < 4)
                    fMs += 0.1 + rng.NextDouble() * 1.4;
                else if (stepKind == 4 && fMs < 100.0)
                    fMs += 250.0 + rng.NextDouble() * 650.0;
                else
                    fMs += 2.0 + rng.NextDouble() * 81.0; // Up to 83 ms frame drop
            }

            int preResetLen = fullFrames.Count > 2 ? rng.Next(1, fullFrames.Count) : 0;
            double[] preReset = preResetLen > 0 ? fullFrames.Take(preResetLen).ToArray() : Array.Empty<double>();

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[NotesIdentity.DigestByteLength],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                Mods = rng.Next(2) == 0 ? new List<string> { "hidden" } : new List<string>(),
                RatePermille = (ulong)ratePermille,
                AudioOffsetMs = audioOffsetMs,
                VisualOffsetMs = rng.Next(-40, 41),
                ReleaseOffsetMs = releaseOffsetMs,
                WindowsTicks = new[] { w0, w1, w2, w3, w4, w5 },
                ReleaseWindowsTicks = new[] { w0, w1, w2, w3, w4, w5 },
                Events = sortedEvents,
                Typing = sortedTyping,
                Pauses = pauses
            };

            return new ParityCase(
                diff,
                replay,
                preReset,
                fullFrames.ToArray(),
                UpdateBeforeAdvance: rng.Next(2) == 0,
                RoundTripPackage: caseIndex % 3 == 0);
        }

        private static IEnumerable<ParityCase> ShrinkParityCase(ParityCase sample)
        {
            if (sample.RoundTripPackage)
                yield return sample with { RoundTripPackage = false };
            if (sample.PreResetFrames.Length > 0)
                yield return sample with { PreResetFrames = Array.Empty<double>() };
            if (sample.FullFrames.Length > 1)
                yield return sample with { FullFrames = sample.FullFrames.Take(sample.FullFrames.Length / 2).ToArray() };
            if (sample.Replay.Typing.Count > 0)
            {
                var r = CloneReplay(sample.Replay);
                r.Typing = r.Typing.Take(r.Typing.Count / 2).ToList();
                yield return sample with { Replay = r };
            }
            if (sample.Replay.Pauses.Count > 0)
            {
                var r = CloneReplay(sample.Replay);
                r.Pauses = new List<OrtrPause>();
                yield return sample with { Replay = r };
            }
            if (sample.Replay.Events.Count > 1 && sample.Replay.Pauses.Count == 0)
            {
                var r = CloneReplay(sample.Replay);
                r.Events = r.Events.Take(r.Events.Count / 2).ToList();
                yield return sample with { Replay = r };
            }
            if (sample.Difficulty.Notes.Count > 1)
                yield return sample with { Difficulty = CloneDifficulty(sample.Difficulty, sample.Difficulty.Notes.Count / 2) };
        }

        private static BeatmapDifficulty CloneDifficulty(BeatmapDifficulty src, int takeNotes)
        {
            var copy = new BeatmapDifficulty
            {
                Name = src.Name,
                OverallDifficulty = src.OverallDifficulty,
                IsLoaded = true,
                Notes = src.Notes.Take(takeNotes).Select(n => new HitNote
                {
                    Key = n.Key,
                    StartTime = n.StartTime,
                    EndTime = n.EndTime,
                    TypeString = n.TypeString
                }).ToList(),
                TypingSections = src.TypingSections.Select(s => new TypingSection
                {
                    StartTime = s.StartTime,
                    EndTime = s.EndTime,
                    Text = s.Text
                }).ToList()
            };
            copy.Summarize();
            return copy;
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
            ReleaseWindowsTicks = src.ReleaseWindowsTicks?.ToArray(),
            Events = new List<OrtrEvent>(src.Events),
            Typing = new List<OrtrTypingInput>(src.Typing),
            Pauses = new List<OrtrPause>(src.Pauses)
        };

        private static string DescribeParityCase(ParityCase s) =>
            $"notes={s.Difficulty.Notes.Count}, sections={s.Difficulty.TypingSections.Count}, rate={s.Replay.RatePermille}, " +
            $"audio={s.Replay.AudioOffsetMs}, rel={s.Replay.ReleaseOffsetMs}, events={s.Replay.Events.Count}, " +
            $"typing={s.Replay.Typing.Count}, pauses={s.Replay.Pauses.Count}, preReset={s.PreResetFrames.Length}, " +
            $"full={s.FullFrames.Length}, updateFirst={s.UpdateBeforeAdvance}, roundTrip={s.RoundTripPackage}";

        [Test]
        public void NegativeIntroStagnantFramesSkipJumpAndMidHoldReset_LeaveZeroResidualStateAndMatchRejudge()
        {
            var diff = new BeatmapDifficulty
            {
                Name = "MidHoldAndNonBmpReset",
                OverallDifficulty = 6.5,
                IsLoaded = true,
                Notes = new List<HitNote>
                {
                    new() { Key = "D", StartTime = ChartTime.FromMilliseconds(1000), EndTime = ChartTime.FromMilliseconds(2600), TypeString = "hold" },
                    new() { Key = "F", StartTime = ChartTime.FromMilliseconds(1100), EndTime = ChartTime.FromMilliseconds(2700), TypeString = "hold" },
                    new() { Key = "J", StartTime = ChartTime.FromMilliseconds(4500), TypeString = "tap" }
                },
                TypingSections = new List<TypingSection>
                {
                    new() { StartTime = ChartTime.FromMilliseconds(2900), EndTime = ChartTime.FromMilliseconds(3900), Text = "go!" }
                }
            };
            diff.Summarize();

            const int ratePermille = 1337;
            const int audioOffsetMs = -37;
            const int releaseOffsetMs = 43;
            long pressOff = InputTiming.PressOffsetTicks(audioOffsetMs, ratePermille);
            long relOff = InputTiming.ReleaseOffsetTotalTicks(audioOffsetMs, releaseOffsetMs, ratePermille);
            long RawPress(long judgedMs) => judgedMs * InputTiming.TicksPerMillisecond + pressOff;
            long dReleaseRaw = Math.Max(RawPress(1710), 2580L * InputTiming.TicksPerMillisecond + relOff);

            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[NotesIdentity.DigestByteLength],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
                RatePermille = (ulong)ratePermille,
                AudioOffsetMs = audioOffsetMs,
                ReleaseOffsetMs = releaseOffsetMs,
                WindowsTicks = new long[] { 180_000, 450_000, 760_000, 1_050_000, 1_300_000, 1_600_000 },
                Events = new List<OrtrEvent>
                {
                    new(RawPress(1000), FormatKeys.FromPlayfield("D"), OrtrEventKind.Press),
                    new(RawPress(1020), FormatKeys.FromPlayfield("D"), OrtrEventKind.Press),
                    new(RawPress(1100), FormatKeys.FromPlayfield("F"), OrtrEventKind.Press),
                    new(RawPress(1500), FormatKeys.FromPlayfield("D"), OrtrEventKind.Release),
                    new(RawPress(1540), FormatKeys.FromPlayfield("D"), OrtrEventKind.Press),
                    new(RawPress(1700), FormatKeys.FromPlayfield("F"), OrtrEventKind.Release),
                    new(dReleaseRaw, FormatKeys.FromPlayfield("D"), OrtrEventKind.Release),
                    new(RawPress(2700), FormatKeys.FromPlayfield("D"), OrtrEventKind.Release),
                    new(RawPress(4500), FormatKeys.FromPlayfield("J"), OrtrEventKind.Press),
                    new(RawPress(4550), FormatKeys.FromPlayfield("J"), OrtrEventKind.Release)
                },
                Typing = new List<OrtrTypingInput>
                {
                    new(RawPress(3000), OrtrTypingKind.Char, 'g'),
                    new(RawPress(3100), OrtrTypingKind.Char, 0x1F600),
                    new(RawPress(3200), OrtrTypingKind.Backspace, 0),
                    new(RawPress(3300), OrtrTypingKind.Char, 'o'),
                    new(RawPress(3400), OrtrTypingKind.Char, '!'),
                    new(RawPress(4500), OrtrTypingKind.FreeToggle, 0),
                    new(RawPress(4510), OrtrTypingKind.Char, 0x10FFFF),
                    new(RawPress(4520), OrtrTypingKind.Backspace, 0)
                },
                Pauses = new List<OrtrPause> { new(RawPress(1500), 800UL, 3, 4) }
            };

            var expected = OrtrPackage.Rejudge(replay, diff).Summary;
            var player = new ReplayPlayer(replay);
            sharedScores.SetReplayOverride(player.Windows, player.RatePermille);
            sharedPlayfield.PlaybackRate = player.PlaybackRate;
            sharedPlayfield.LoadDifficulty(diff);

            // Abort 1: mid-song while D is pause-suspended and F is actively held.
            StepFrameSlice(player, sharedPlayfield, new[] { -2000.0, -2000.0, -850.0, 1460.0 }, updateBeforeAdvance: false);
            sharedPlayfield.Flush();
            player.Reset();

            // Abort 2: mid-typing while section holds a non-BMP wrong char.
            StepFrameSlice(player, sharedPlayfield, new[] { -2000.0, 960.0, 3080.0 }, updateBeforeAdvance: true);
            sharedPlayfield.Flush();
            player.Reset();

            player.AdvanceTo(double.NaN, sharedPlayfield);
            player.AdvanceTo(double.NegativeInfinity, sharedPlayfield);
            Assert.That(player.ConsumedEventCount, Is.EqualTo(0));

            var full = new List<double> { -2000.0, -2000.0, -1999.9, -1999.9, 920.0 };
            for (double t = 920.1; t <= 4750.0; t += 83.0)
            {
                full.Add(t);
                if (((int)t & 1) == 0) full.Add(t); // Stagnant dt = 0 frame
            }
            StepFrameSlice(player, sharedPlayfield, full.ToArray(), updateBeforeAdvance: false);
            player.FlushRemaining(sharedPlayfield);
            AssertBitExactParity(expected, sharedScores, "AfterDoubleMidStateReset");
            Assert.That(sharedPlayfield.Typing.Free.State.Text, Is.EqualTo(""));

            // PositiveInfinity fast-forwards remaining events and drains identically.
            sharedPlayfield.Flush();
            player.Reset();
            player.AdvanceTo(double.PositiveInfinity, sharedPlayfield);
            AssertBitExactParity(expected, sharedScores, "PositiveInfinityDrain");
        }

        private static OrtrReplay BaseValidReplay(byte hashFill = 0x4A) => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = Enumerable.Repeat(hashFill, NotesIdentity.DigestByteLength).ToArray(),
            ProfileId = "0123456789abcdef0123456789abcdef",
            GameVersion = "0.1.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = OrtrPackage.SupportedOpenRtRulesVersion,
            RatePermille = 1000,
            WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
            ReleaseWindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 }
        };

        [Test]
        public void TryLoadReplayForPlayback_RejectsTraversalRootedBadExtensionsMismatchAndSymlinkEscapes()
        {
            string dataDir = Path.Combine(root, "data");
            string outsideDir = Path.Combine(root, "outside");
            string siblingDir = Path.Combine(root, "data-sibling");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(outsideDir);
            Directory.CreateDirectory(siblingDir);

            var valid = ReplayPath.WriteAtomic(dataDir, BaseValidReplay(0x4A), "Prism");
            string outsideOrtr = Path.Combine(outsideDir, "outside.ortr");
            string siblingOrtr = Path.Combine(siblingDir, "sibling.ortr");
            File.Copy(valid.FullPath, outsideOrtr);
            File.Copy(valid.FullPath, siblingOrtr);

            Assert.That(Game.TryLoadReplayForPlayback("", valid.RelativePath, null).ErrorCode, Is.EqualTo("ERR_REPLAY_PATH_INVALID"));
            Assert.That(Game.TryLoadReplayForPlayback(dataDir + "\0x", valid.RelativePath, null).ErrorCode, Is.EqualTo("ERR_REPLAY_PATH_INVALID"));

            string rootPrefix = Path.GetPathRoot(root) ?? Path.DirectorySeparatorChar.ToString();
            foreach (string badPath in new[]
                     {
                         "../outside/outside.ortr",
                         "Replays/2026-07/../../../outside/outside.ortr",
                         "Replays\\..\\..\\outside\\outside.ortr",
                         "../data-sibling/sibling.ortr",
                         valid.FullPath,
                         outsideOrtr,
                         Path.Combine(rootPrefix, "etc", "escape.ortr")
                     })
            {
                var res = Game.TryLoadReplayForPlayback(dataDir, badPath, null);
                Assert.That(res.Succeeded, Is.False, badPath);
                Assert.That(res.ErrorCode, Is.EqualTo("ERR_REPLAY_PATH_ESCAPE"), badPath);
            }

            string monthDir = Path.GetDirectoryName(valid.FullPath)!;
            foreach (string ext in new[] { ".txt", ".json", ".rtr", ".ortm", ".ortb", ".orts", ".ortr.bak" })
            {
                string nonOrtrFull = Path.Combine(monthDir, "disguised" + ext);
                File.Copy(valid.FullPath, nonOrtrFull);
                string rel = ReplayPath.NormalizeRelativePath(dataDir, nonOrtrFull);
                var res = Game.TryLoadReplayForPlayback(dataDir, rel, null);
                Assert.That(res.Succeeded, Is.False, rel);
                Assert.That(res.ErrorCode, Is.EqualTo("ERR_REPLAY_PATH_ESCAPE"), rel);
            }
            Directory.CreateDirectory(Path.Combine(monthDir, "folder.ortr"));
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, Path.Combine(monthDir, "folder.ortr")), null).Succeeded, Is.False);

            string exactHash = Convert.ToHexStringLower(Enumerable.Repeat((byte)0x4A, NotesIdentity.DigestByteLength).ToArray());
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, valid.RelativePath, exactHash.ToUpperInvariant()).Succeeded, Is.True);
            foreach (int flipPos in new[] { 0, 31, 63 })
            {
                char[] chars = exactHash.ToCharArray();
                chars[flipPos] = chars[flipPos] == 'a' ? 'b' : 'a';
                var mismatch = Game.TryLoadReplayForPlayback(dataDir, valid.RelativePath, new string(chars));
                Assert.That((mismatch.Succeeded, mismatch.ErrorCode), Is.EqualTo((false, "ERR_REPLAY_CHART_MISMATCH")));
            }

            VerifySymlinkBoundaries(dataDir, monthDir, valid.FullPath, outsideDir, outsideOrtr, exactHash);
        }

        private static void VerifySymlinkBoundaries(
            string dataDir,
            string monthDir,
            string validFullPath,
            string outsideDir,
            string outsideOrtr,
            string exactHash)
        {
            string replaysDir = Path.Combine(dataDir, "Replays");
            string absLeaf = Path.Combine(monthDir, "abs-escape.ortr");
            string relLeaf = Path.Combine(monthDir, "rel-escape.ortr");
            string hop2 = Path.Combine(monthDir, "hop2.ortr");
            string hop1 = Path.Combine(monthDir, "hop1.ortr");
            string loopA = Path.Combine(monthDir, "loop-a.ortr");
            string loopB = Path.Combine(monthDir, "loop-b.ortr");
            string absDirLink = Path.Combine(replaysDir, "abs-dir-escape");
            string relDirLink = Path.Combine(replaysDir, "rel-dir-escape");
            string inLeaf = Path.Combine(monthDir, "internal-rel.ortr");
            string inDirLink = Path.Combine(replaysDir, "internal-dir");
            try
            {
                File.CreateSymbolicLink(absLeaf, outsideOrtr);
                File.CreateSymbolicLink(relLeaf, Path.GetRelativePath(monthDir, outsideOrtr));
                File.CreateSymbolicLink(hop2, outsideOrtr);
                File.CreateSymbolicLink(hop1, hop2);
                File.CreateSymbolicLink(loopA, loopB);
                File.CreateSymbolicLink(loopB, loopA);
                Directory.CreateSymbolicLink(absDirLink, outsideDir);
                Directory.CreateSymbolicLink(relDirLink, Path.GetRelativePath(replaysDir, outsideDir));
                File.CreateSymbolicLink(inLeaf, Path.GetFileName(validFullPath));
                Directory.CreateSymbolicLink(inDirLink, Path.GetRelativePath(replaysDir, monthDir));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                return;
            }

            foreach (string escapeRel in new[]
                     {
                         ReplayPath.NormalizeRelativePath(dataDir, absLeaf),
                         ReplayPath.NormalizeRelativePath(dataDir, relLeaf),
                         ReplayPath.NormalizeRelativePath(dataDir, hop1),
                         "Replays/abs-dir-escape/outside.ortr",
                         "Replays/rel-dir-escape/outside.ortr"
                     })
            {
                var res = Game.TryLoadReplayForPlayback(dataDir, escapeRel, null);
                Assert.That((res.Succeeded, res.ErrorCode), Is.EqualTo((false, "ERR_REPLAY_PATH_ESCAPE")), escapeRel);
            }

            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, loopA), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, inLeaf), exactHash).Succeeded, Is.True);
            string viaDirRel = $"Replays/internal-dir/{Path.GetFileName(validFullPath)}";
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, viaDirRel, exactHash).Succeeded, Is.True);
        }

        private static string WriteRawOrtrPackage(string dataDir, string fileName, byte[] cborBytes, string? overrideShaHex = null)
        {
            string fullPath = Path.Combine(dataDir, "Replays", "2026-07", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            using var archive = PackageArchive.Create();
            archive.SetEntry(OrtrPackage.ReplayEntryName, cborBytes, CompressionLevel.Optimal);
            archive.SetText(OrtrPackage.HashEntryName, overrideShaHex ?? OrtrPackage.ComputeReplaySha256(cborBytes), CompressionLevel.NoCompression);
            archive.Save(fullPath);
            return ReplayPath.NormalizeRelativePath(dataDir, fullPath);
        }

        private static byte[] EncodeCustomCbor(
            int? numberedMajorVersion = null,
            string? version = null,
            ulong ruleset = OrtrReplay.RulesetOpenRt,
            string? rulesVersion = null,
            ulong ratePermille = 1000,
            long audioOffsetMs = 0,
            long visualOffsetMs = 0,
            long releaseOffsetMs = 0,
            long[]? windowsTicks = null)
        {
            long[]? win = windowsTicks ?? new long[] { 100_000, 200_000, 300_000, 400_000, 500_000, 600_000 };
            return DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(win != null ? 14 : 12);
                w.WriteUInt64(0);
                if (numberedMajorVersion.HasValue)
                {
                    w.WriteStartArray(2); w.WriteUInt64((ulong)numberedMajorVersion.Value); w.WriteUInt64(0); w.WriteEndArray();
                }
                else
                {
                    w.WriteTextString(version ?? OrtrPackage.Version);
                }
                w.WriteUInt64(1); w.WriteUInt64(OrtrReplay.OriginOpenRt);
                w.WriteUInt64(2); w.WriteByteString(new byte[NotesIdentity.DigestByteLength]);
                w.WriteUInt64(8); w.WriteTextString("0.1.0");
                w.WriteUInt64(9); w.WriteUInt64(ruleset);
                w.WriteUInt64(10); w.WriteTextString(rulesVersion ?? OrtrPackage.SupportedOpenRtRulesVersion);
                w.WriteUInt64(11); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(12); w.WriteUInt64(ratePermille);
                w.WriteUInt64(13); w.WriteInt64(audioOffsetMs);
                w.WriteUInt64(14); w.WriteInt64(visualOffsetMs);
                w.WriteUInt64(15); w.WriteInt64(releaseOffsetMs);
                if (win != null)
                {
                    w.WriteUInt64(16);
                    w.WriteStartArray(win.Length);
                    for (int i = 0; i < win.Length; i++) w.WriteInt64(win[i]);
                    w.WriteEndArray();
                }
                w.WriteUInt64(17);
                w.WriteStartMap(3);
                w.WriteUInt64(0); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteUInt64(2); w.WriteStartArray(0); w.WriteEndArray();
                w.WriteEndMap();
                if (win != null)
                {
                    w.WriteUInt64(25);
                    w.WriteStartArray(win.Length);
                    for (int i = 0; i < win.Length; i++) w.WriteInt64(win[i]);
                    w.WriteEndArray();
                }
                w.WriteEndMap();
            });
        }

        [Test]
        public void CorruptZipCborRulesetsMalformedWindowsRatesAndInt64TickBoundaries_FailCleanly()
        {
            string dataDir = Path.Combine(root, "corrupt-data");
            Directory.CreateDirectory(Path.Combine(dataDir, "Replays", "2026-07"));
            var validWritten = ReplayPath.WriteAtomic(dataDir, BaseValidReplay(0x2B), "Signal");
            byte[] validArchiveBytes = File.ReadAllBytes(validWritten.FullPath);
            byte[] validCborBytes = OrtrPackage.EncodeReplayCbor(BaseValidReplay(0x2B));

            foreach (int cut in new[] { 0, 1, 10, 21, validArchiveBytes.Length / 2, validArchiveBytes.Length - 1 })
            {
                string full = Path.Combine(dataDir, "Replays", "2026-07", $"trunc-{cut}.ortr");
                File.WriteAllBytes(full, validArchiveBytes.AsSpan(0, cut).ToArray());
                Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, full), null).Succeeded, Is.False);
            }

            string noCbor = Path.Combine(dataDir, "Replays", "2026-07", "no-cbor.ortr");
            using (var a = PackageArchive.Create()) { a.SetText(OrtrPackage.HashEntryName, new string('0', 64)); a.Save(noCbor); }
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, noCbor), null).Succeeded, Is.False);

            string noSha = Path.Combine(dataDir, "Replays", "2026-07", "no-sha.ortr");
            using (var a = PackageArchive.Create()) { a.SetEntry(OrtrPackage.ReplayEntryName, validCborBytes); a.Save(noSha); }
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, ReplayPath.NormalizeRelativePath(dataDir, noSha), null).Succeeded, Is.False);

            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "bad-sha.ortr", validCborBytes, new string('f', 64)), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "upper-sha.ortr", validCborBytes, OrtrPackage.ComputeReplaySha256(validCborBytes).ToUpperInvariant()), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "empty-cbor.ortr", Array.Empty<byte>()), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "trunc-cbor.ortr", validCborBytes[..(validCborBytes.Length / 2)]), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "trail-cbor.ortr", validCborBytes.Concat(new byte[] { 0x00 }).ToArray()), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "ver3.ortr", EncodeCustomCbor(numberedMajorVersion: 3)), null).Succeeded, Is.False);
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "ver-future.ortr", EncodeCustomCbor(version: "2099-01-01")), null).Succeeded, Is.False);

            var floatWriter = new CborWriter(CborConformanceMode.Lax);
            floatWriter.WriteStartMap(1); floatWriter.WriteUInt64(13); floatWriter.WriteDouble(1.25); floatWriter.WriteEndMap();
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "float-cbor.ortr", floatWriter.Encode()), null).Succeeded, Is.False);

            var textKeyWriter = new CborWriter(CborConformanceMode.Lax);
            textKeyWriter.WriteStartMap(1); textKeyWriter.WriteTextString("ruleset"); textKeyWriter.WriteUInt64(0); textKeyWriter.WriteEndMap();
            Assert.That(Game.TryLoadReplayForPlayback(dataDir, WriteRawOrtrPackage(dataDir, "textkey-cbor.ortr", textKeyWriter.Encode()), null).Succeeded, Is.False);

            foreach (var (rs, rv) in new[] { (1UL, "2026-12-31"), (99UL, "2026-12-31"), (0UL, "2099-01-01"), (0UL, "unknown-rules") })
            {
                string rel = WriteRawOrtrPackage(dataDir, $"rs-{rs}-rv-{rv}.ortr", EncodeCustomCbor(ruleset: rs, rulesVersion: rv));
                var load = Game.TryLoadReplayForPlayback(dataDir, rel, null);
                Assert.That((load.Succeeded, load.ErrorCode), Is.EqualTo((false, "ERR_ORTR_RULESET_UNSUPPORTED")));
                var inMem = BaseValidReplay(); inMem.Ruleset = rs; inMem.RulesVersion = rv;
                Assert.That(() => new ReplayPlayer(inMem), Throws.TypeOf<NotSupportedException>());
            }

            var badWindows = new List<long[]?>
            {
                Array.Empty<long>(),
                new long[] { 10, 20, 30, 40, 50 },
                new long[] { 10, 20, 30, 40, 50, 60, 70 },
                new long[] { -1, 10, 20, 30, 40, 50 },
                new long[] { long.MinValue, 0, 0, 0, 0, 0 },
                new long[] { 0, 0, 0, 0, 0, OrtrPackage.MaxTimeMagnitudeTicks + 1 },
                new long[] { 0, 0, 0, 0, 0, long.MaxValue }
            };
            for (int k = 1; k < 6; k++)
            {
                long[] dec = { 100, 200, 300, 400, 500, 600 };
                dec[k] = dec[k - 1] - 1;
                badWindows.Add(dec);
            }
            for (int idx = 0; idx < badWindows.Count; idx++)
            {
                long[] win = badWindows[idx]!;
                string rel = WriteRawOrtrPackage(dataDir, $"win-{idx}.ortr", EncodeCustomCbor(windowsTicks: win));
                Assert.That(Game.TryLoadReplayForPlayback(dataDir, rel, null).Succeeded, Is.False);
                var inMem = BaseValidReplay(); inMem.WindowsTicks = win;
                Assert.That(() => new ReplayPlayer(inMem), Throws.TypeOf<InvalidDataException>());
            }
            var nullWin = BaseValidReplay(); nullWin.WindowsTicks = null;
            Assert.That(() => new ReplayPlayer(nullWin), Throws.TypeOf<InvalidDataException>());

            foreach (ulong badRate in new[] { 0UL, (ulong)int.MaxValue + 1UL, ulong.MaxValue })
            {
                string rel = WriteRawOrtrPackage(dataDir, $"rate-{badRate}.ortr", EncodeCustomCbor(ratePermille: badRate));
                Assert.That(Game.TryLoadReplayForPlayback(dataDir, rel, null).Succeeded, Is.False);
                var inMem = BaseValidReplay(); inMem.RatePermille = badRate;
                Assert.That(() => new ReplayPlayer(inMem), Throws.TypeOf<InvalidDataException>());
            }

            VerifyInt64OffsetAndJudgedTickOverflows(dataDir);
        }

        private static void VerifyInt64OffsetAndJudgedTickOverflows(string dataDir)
        {
            var offsetCases = new (long Audio, long Release, long Visual, ulong Rate)[]
            {
                (long.MaxValue, 0L, 0L, 1000UL),
                (long.MinValue, 0L, 0L, 1000UL),
                ((long)int.MaxValue + 1L, 0L, 0L, 1UL),
                ((long)int.MinValue - 1L, 0L, 0L, 1UL),
                (0L, long.MaxValue, 0L, 1000UL),
                (0L, long.MinValue, 0L, 1000UL),
                (0L, (long)int.MinValue - 1L, 0L, 1UL),
                (0L, 0L, long.MaxValue, 1000UL),
                (0L, 0L, long.MinValue, 1000UL),
                (300_000_000L, 300_000_000L, 0L, (ulong)int.MaxValue),
                (-300_000_000L, -300_000_000L, 0L, (ulong)int.MaxValue)
            };
            for (int i = 0; i < offsetCases.Length; i++)
            {
                var c = offsetCases[i];
                string rel = WriteRawOrtrPackage(dataDir, $"off-{i}.ortr", EncodeCustomCbor(ratePermille: c.Rate, audioOffsetMs: c.Audio, visualOffsetMs: c.Visual, releaseOffsetMs: c.Release));
                Assert.That(Game.TryLoadReplayForPlayback(dataDir, rel, null).Succeeded, Is.False);
                var inMem = BaseValidReplay();
                inMem.RatePermille = c.Rate; inMem.AudioOffsetMs = c.Audio; inMem.VisualOffsetMs = c.Visual; inMem.ReleaseOffsetMs = c.Release;
                Assert.That(() => new ReplayPlayer(inMem), Throws.TypeOf<InvalidDataException>());
            }

            foreach (var (audio, tick) in new[] { (-400_000_000L, OrtrPackage.MaxTimeMagnitudeTicks), (400_000_000L, -OrtrPackage.MaxTimeMagnitudeTicks) })
            {
                var overflowReplay = BaseValidReplay();
                overflowReplay.RatePermille = 2_000_000_000UL;
                overflowReplay.AudioOffsetMs = audio;
                overflowReplay.Events.Add(new OrtrEvent(tick, 0, OrtrEventKind.Release));
                Assert.That(() => new ReplayPlayer(overflowReplay), Throws.TypeOf<InvalidDataException>());
                var written = ReplayPath.WriteAtomic(dataDir, overflowReplay, "TickOverflow");
                var res = Game.TryLoadReplayForPlayback(dataDir, written.RelativePath, null);
                Assert.That((res.Succeeded, res.ErrorCode), Is.EqualTo((false, "ERR_REPLAY_LOAD_FAILED")));
            }
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void BoundedProperty_CorruptPackagesAndInvalidHeaders_AlwaysFailGracefullyInTryLoad()
        {
            string dataDir = Path.Combine(root, "fuzz-pkg");
            string monthDir = Path.Combine(dataDir, "Replays", "2026-07");
            Directory.CreateDirectory(monthDir);
            var validWritten = ReplayPath.WriteAtomic(dataDir, BaseValidReplay(0x6C), "Noise");
            byte[] validArchive = File.ReadAllBytes(validWritten.FullPath);
            byte[] validCbor = OrtrPackage.EncodeReplayCbor(BaseValidReplay(0x6C));
            string probeFull = Path.Combine(monthDir, "probe.ortr");
            string probeRel = ReplayPath.NormalizeRelativePath(dataDir, probeFull);

            ForAll(
                propertyName: "CorruptOrtrGracefulRejection",
                seedDomain: 602,
                cases: AdversarialHeaderRuns,
                generate: (rng, _) => BuildGuaranteedInvalidOrtrBytes(rng, validArchive, validCbor),
                check: payload =>
                {
                    File.WriteAllBytes(probeFull, payload);
                    var res = Game.TryLoadReplayForPlayback(dataDir, probeRel, null);
                    return res.Succeeded || res.Player != null || string.IsNullOrEmpty(res.ErrorCode) || !res.ErrorCode.StartsWith("ERR_", StringComparison.Ordinal)
                        ? new PropertyFailure("UnexpectedAcceptOrBadError", $"ok={res.Succeeded}, code={res.ErrorCode}")
                        : null;
                },
                shrinkCandidates: bytes => bytes.Length > 1 ? new[] { bytes[..(bytes.Length / 2)] } : Array.Empty<byte[]>(),
                describe: bytes => $"len={bytes.Length}, hex={Convert.ToHexStringLower(bytes.AsSpan(0, Math.Min(24, bytes.Length)))}");
        }

        private static byte[] BuildGuaranteedInvalidOrtrBytes(Random rng, byte[] validArchive, byte[] validCbor)
        {
            switch (rng.Next(4))
            {
                case 0:
                    byte[] noise = new byte[rng.Next(0, 96)];
                    rng.NextBytes(noise);
                    for (int b = 0; b < noise.Length; b++)
                    {
                        if (noise[b] == 0x50) noise[b] = 0x51;
                    }
                    return noise;
                case 1:
                    return validArchive.AsSpan(0, rng.Next(0, validArchive.Length)).ToArray();
                case 2:
                    byte[] badHeader = rng.Next(4) switch
                    {
                        0 => EncodeCustomCbor(ruleset: (ulong)rng.Next(1, 10)),
                        1 => EncodeCustomCbor(ratePermille: rng.Next(2) == 0 ? 0UL : (ulong)int.MaxValue + (ulong)rng.Next(1, 5000)),
                        2 => EncodeCustomCbor(audioOffsetMs: rng.Next(2) == 0 ? long.MaxValue : long.MinValue),
                        _ => EncodeCustomCbor(windowsTicks: new long[] { 300_000, 100_000, 400_000, 500_000, 600_000, 700_000 })
                    };
                    return PackInMemoryOrtr(badHeader, OrtrPackage.ComputeReplaySha256(badHeader));
                default:
                    byte[] brokenCbor = rng.Next(2) == 0 ? validCbor[..rng.Next(1, validCbor.Length)] : validCbor;
                    string sha = brokenCbor.Length == validCbor.Length ? new string('0', 64) : OrtrPackage.ComputeReplaySha256(brokenCbor);
                    return PackInMemoryOrtr(brokenCbor, sha);
            }
        }

        private static byte[] PackInMemoryOrtr(byte[] cborBytes, string shaHex)
        {
            using var ms = new MemoryStream();
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry(OrtrPackage.ReplayEntryName, cborBytes, CompressionLevel.Optimal);
                pkg.SetText(OrtrPackage.HashEntryName, shaHex, CompressionLevel.NoCompression);
                pkg.Save(ms);
            }
            return ms.ToArray();
        }
    }
}
