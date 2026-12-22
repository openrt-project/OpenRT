using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Cbor;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Timing;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class OrtrAdversarialPropertyTests
    {
        private const int PropertyIterations = 1000;
        private const int TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261123UL;
        private const int ShrinkBudget = 260;

        private string root = "";
        private SkinManager skinManager = null!;
        private ScoreProcessor sharedScores = null!;
        private PlayfieldDrawable sharedPlayfield = null!;

        private sealed class NullSamplePlayer : ISamplePlayer
        {
            public void PlaySample(string key, float volumeScale = 1.0f) { }
        }

        private sealed record PropertyFailure(string Kind, string Detail);

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-ortr-adv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            skinManager = new SkinManager(Path.Combine(root, "skins"));
            sharedScores = new ScoreProcessor();
            sharedPlayfield = new PlayfieldDrawable(skinManager, new NullSamplePlayer(), sharedScores);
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

        private readonly record struct DiffNote(long StartTicks, long EndTicks, byte Key, string TypeString);
        private readonly record struct DiffTyping(long StartTicks, long EndTicks, string Text);

        private enum DiffActionKind : byte { Press, Release, PauseStart, PauseEnd, TypeChar, Backspace, FreeToggle, FrameUpdate }

        private readonly record struct DiffAction(long RawTicks, DiffActionKind Kind, byte Key = 0, char Char = '\0', ulong PauseDurationMs = 0);

        private sealed record DiffScenario(
            int RatePermille,
            int AudioOffsetMs,
            int ReleaseOffsetMs,
            double OverallDifficulty,
            int? JudgeLevel,
            List<DiffNote> Notes,
            List<DiffTyping> TypingSections,
            List<DiffAction> Actions);

        private static DiffScenario GenerateDiffScenario(Random rng, bool allowReleaseOffset)
        {
            int[] rates = { 750, 1000, 1500 };
            int rate = rates[rng.Next(rates.Length)];
            int audioOffset = rng.Next(-60, 61);
            int releaseOffset = allowReleaseOffset ? rng.Next(-60, 61) : 0;
            double od = rng.Next(0, 11);
            int? judgeLevel = rng.Next(3) == 0 ? rng.Next(1, 10) : null;

            string[] noteTypes = { "tap", "hold", "catch", "typing" };
            int noteCount = rng.Next(2, 18);
            var notes = new List<DiffNote>(noteCount);
            long cursorMs = rng.Next(-200, 300);
            for (int i = 0; i < noteCount; i++)
            {
                if (rng.Next(4) != 0) cursorMs += rng.Next(30, 260);
                byte key = (byte)rng.Next(0, FormatKeys.KeyCount);
                string type = noteTypes[rng.Next(noteTypes.Length)];
                long start = cursorMs * TimeSpan.TicksPerMillisecond;
                long end = type == "hold" ? start + rng.Next(150, 900) * TimeSpan.TicksPerMillisecond : start;
                notes.Add(new DiffNote(start, end, key, type));
            }

            int secCount = rng.Next(0, 4);
            var sections = new List<DiffTyping>(secCount);
            long secMs = rng.Next(100, 500);
            for (int i = 0; i < secCount; i++)
            {
                long start = secMs * TimeSpan.TicksPerMillisecond;
                long durMs = rng.Next(5) == 0 ? 0 : rng.Next(120, 700);
                long end = (secMs + durMs) * TimeSpan.TicksPerMillisecond;
                string text = rng.Next(6) == 0 ? "\t\n" : RandomTypingText(rng);
                sections.Add(new DiffTyping(start, end, text));
                secMs += rng.Next(100, 800);
            }

            var actions = new List<DiffAction>();
            long pressOffset = InputTiming.PressOffsetTicks(audioOffset, rate);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(audioOffset, releaseOffset, rate);

            foreach (var n in notes)
            {
                if (rng.Next(6) == 0) continue;
                long errTicks = rng.Next(-190, 191) * TimeSpan.TicksPerMillisecond;
                long pressRaw = n.StartTicks + pressOffset + errTicks;
                actions.Add(new DiffAction(pressRaw, DiffActionKind.Press, n.Key));
                if (rng.Next(5) == 0)
                    actions.Add(new DiffAction(pressRaw + 5 * TimeSpan.TicksPerMillisecond, DiffActionKind.Press, n.Key));
                long relRaw = n.TypeString == "hold"
                    ? (rng.Next(2) == 0 ? n.StartTicks + (n.EndTicks - n.StartTicks) / 2 : n.EndTicks) + releaseOffsetTotal + rng.Next(-120, 121) * TimeSpan.TicksPerMillisecond
                    : pressRaw + rng.Next(20, 120) * TimeSpan.TicksPerMillisecond;
                if (relRaw < pressRaw) relRaw = pressRaw;
                actions.Add(new DiffAction(relRaw, DiffActionKind.Release, n.Key));
                if (rng.Next(6) == 0)
                    actions.Add(new DiffAction(relRaw + 5 * TimeSpan.TicksPerMillisecond, DiffActionKind.Release, n.Key));
            }

            foreach (var sec in sections)
            {
                if (sec.EndTicks <= sec.StartTicks) continue;
                long t = sec.StartTicks + pressOffset + rng.Next(0, 40) * TimeSpan.TicksPerMillisecond;
                foreach (char c in sec.Text)
                {
                    if (rng.Next(4) == 0)
                    {
                        actions.Add(new DiffAction(t, DiffActionKind.TypeChar, Char: 'z'));
                        t += 10 * TimeSpan.TicksPerMillisecond;
                        actions.Add(new DiffAction(t, DiffActionKind.Backspace));
                        t += 10 * TimeSpan.TicksPerMillisecond;
                    }
                    actions.Add(new DiffAction(t, DiffActionKind.TypeChar, Char: c));
                    t += rng.Next(15, 60) * TimeSpan.TicksPerMillisecond;
                }
                actions.Add(new DiffAction(t + rng.Next(50, 700) * TimeSpan.TicksPerMillisecond, DiffActionKind.FreeToggle));
                actions.Add(new DiffAction(t + rng.Next(720, 900) * TimeSpan.TicksPerMillisecond, DiffActionKind.FreeToggle));
            }

            actions.Sort((a, b) => a.RawTicks.CompareTo(b.RawTicks));
            InjectPausesAndUpdates(rng, actions, notes, pressOffset);
            return new DiffScenario(rate, audioOffset, releaseOffset, od, judgeLevel, notes, sections, actions);
        }

        private static string RandomTypingText(Random rng)
        {
            const string pool = "abcde123 ";
            int len = rng.Next(1, 6);
            var sb = new StringBuilder(len);
            for (int i = 0; i < len; i++) sb.Append(pool[rng.Next(pool.Length)]);
            return sb.ToString();
        }

        private static void InjectPausesAndUpdates(Random rng, List<DiffAction> actions, List<DiffNote> notes, long pressOffset)
        {
            var holds = notes.Where(n => n.TypeString == "hold" && n.EndTicks > n.StartTicks + 80 * TimeSpan.TicksPerMillisecond).ToList();
            if (holds.Count > 0 && rng.Next(2) == 0)
            {
                var h = holds[rng.Next(holds.Count)];
                long pauseRaw = h.StartTicks + (h.EndTicks - h.StartTicks) / 3 + pressOffset;
                int insertAt = actions.FindIndex(a => a.RawTicks >= pauseRaw);
                if (insertAt < 0) insertAt = actions.Count;
                long clampedRaw = insertAt > 0 ? Math.Max(pauseRaw, actions[insertAt - 1].RawTicks) : pauseRaw;
                if (insertAt < actions.Count && clampedRaw > actions[insertAt].RawTicks)
                    clampedRaw = actions[insertAt].RawTicks;
                if (insertAt == 0 || clampedRaw >= actions[insertAt - 1].RawTicks)
                {
                    var injected = new List<DiffAction>
                    {
                        new(clampedRaw, DiffActionKind.PauseStart, PauseDurationMs: (ulong)rng.Next(100, 3000)),
                        new(clampedRaw, DiffActionKind.Release, Key: h.Key),
                        new(clampedRaw, DiffActionKind.PauseEnd)
                    };
                    actions.InsertRange(insertAt, injected);
                    if (rng.Next(2) == 0)
                    {
                        long resumePressRaw = clampedRaw + rng.Next(10, 140) * TimeSpan.TicksPerMillisecond;
                        int rPos = actions.FindIndex(insertAt + injected.Count, a => a.RawTicks > resumePressRaw);
                        if (rPos < 0) rPos = actions.Count;
                        actions.Insert(rPos, new DiffAction(resumePressRaw, DiffActionKind.Press, Key: h.Key));
                    }
                }
            }

            if (actions.Count > 2 && rng.Next(2) == 0)
            {
                int mid = rng.Next(1, actions.Count);
                long t = actions[mid - 1].RawTicks;
                if (actions[mid].Kind != DiffActionKind.PauseEnd && actions[mid - 1].Kind != DiffActionKind.PauseStart)
                    actions.Insert(mid, new DiffAction(t, DiffActionKind.FrameUpdate));
            }
        }

        private PropertyFailure? RunDifferentialCheck(DiffScenario s)
        {
            var diff = new BeatmapDifficulty { Name = "Diff", OverallDifficulty = s.OverallDifficulty };
            foreach (var n in s.Notes)
            {
                diff.Notes.Add(new HitNote
                {
                    Key = FormatKeys.ToPlayfieldKey(n.Key),
                    StartTime = TimeSpan.FromTicks(n.StartTicks),
                    EndTime = TimeSpan.FromTicks(n.EndTicks),
                    TypeString = n.TypeString
                });
            }
            foreach (var ts in s.TypingSections)
            {
                diff.TypingSections.Add(new TypingSection
                {
                    StartTime = TimeSpan.FromTicks(ts.StartTicks),
                    EndTime = TimeSpan.FromTicks(ts.EndTicks),
                    Text = ts.Text
                });
            }

            double rate = s.RatePermille / 1000.0;
            sharedScores.OverallDifficulty = s.OverallDifficulty;
            sharedScores.JudgeLevel = s.JudgeLevel;
            sharedScores.SpeedMultiplier = rate;
            sharedPlayfield.PlaybackRate = rate;
            sharedPlayfield.JudgementOffsetMs = InputTiming.JudgementOffset(s.AudioOffsetMs, rate);
            sharedPlayfield.RenderOffsetMs = sharedPlayfield.JudgementOffsetMs;
            sharedPlayfield.LoadDifficulty(diff);

            long pressOffset = InputTiming.PressOffsetTicks(s.AudioOffsetMs, s.RatePermille);
            long releaseOffsetTotal = InputTiming.ReleaseOffsetTotalTicks(s.AudioOffsetMs, s.ReleaseOffsetMs, s.RatePermille);
            var replayEvents = new List<OrtrEvent>();
            var replayTyping = new List<OrtrTypingInput>();
            var replayPauses = new List<OrtrPause>();
            bool paused = false;
            long pauseTime = 0;
            ulong pauseDur = 0;
            int pauseStartIdx = 0;

            var orderedActions = OrderActionsCanonical(s.Actions);
            foreach (var a in orderedActions)
            {
                double pressMs = InputTiming.TicksToMilliseconds(a.RawTicks - pressOffset);
                double releaseMs = InputTiming.TicksToMilliseconds(a.RawTicks - releaseOffsetTotal);
                switch (a.Kind)
                {
                    case DiffActionKind.PauseStart:
                        if (!paused)
                        {
                            paused = true;
                            pauseTime = a.RawTicks;
                            pauseDur = a.PauseDurationMs;
                            pauseStartIdx = replayEvents.Count;
                            sharedPlayfield.PauseHolds(pressMs);
                        }
                        break;
                    case DiffActionKind.PauseEnd:
                        if (paused)
                        {
                            paused = false;
                            replayPauses.Add(new OrtrPause(pauseTime, pauseDur, pauseStartIdx, replayEvents.Count));
                            sharedPlayfield.ResumeHolds();
                        }
                        break;
                    case DiffActionKind.Press:
                        sharedPlayfield.HandleKeyDown(FormatKeys.ToPlayfieldKey(a.Key), pressMs);
                        replayEvents.Add(new OrtrEvent(a.RawTicks, a.Key, OrtrEventKind.Press));
                        break;
                    case DiffActionKind.Release:
                        sharedPlayfield.HandleKeyUp(FormatKeys.ToPlayfieldKey(a.Key), pressMs, releaseMs);
                        replayEvents.Add(new OrtrEvent(a.RawTicks, a.Key, OrtrEventKind.Release));
                        break;
                    case DiffActionKind.TypeChar:
                        sharedPlayfield.HandleText(a.Char, pressMs);
                        replayTyping.Add(new OrtrTypingInput(a.RawTicks, OrtrTypingKind.Char, a.Char));
                        break;
                    case DiffActionKind.Backspace:
                        sharedPlayfield.HandleBackspace(pressMs);
                        replayTyping.Add(new OrtrTypingInput(a.RawTicks, OrtrTypingKind.Backspace, 0));
                        break;
                    case DiffActionKind.FreeToggle:
                        sharedPlayfield.ToggleFreeTyping(pressMs);
                        replayTyping.Add(new OrtrTypingInput(a.RawTicks, OrtrTypingKind.FreeToggle, 0));
                        break;
                    case DiffActionKind.FrameUpdate:
                        if (!paused) sharedPlayfield.Update(InputTiming.TicksToMilliseconds(a.RawTicks), 16.0);
                        break;
                }
            }
            if (paused)
            {
                replayPauses.Add(new OrtrPause(pauseTime, pauseDur, pauseStartIdx, replayEvents.Count));
                sharedPlayfield.ResumeHolds();
            }
            sharedPlayfield.MissUnjudged(1_000_000.0);

            var tw = sharedScores.TickWindows;
            var replay = new OrtrReplay
            {
                Origin = OrtrReplay.OriginOpenRt,
                ChartHash = new byte[32],
                Ruleset = OrtrReplay.RulesetOpenRt,
                RulesVersion = 1,
                RatePermille = (ulong)s.RatePermille,
                AudioOffsetMs = s.AudioOffsetMs,
                VisualOffsetMs = 0,
                ReleaseOffsetMs = s.ReleaseOffsetMs,
                WindowsTicks = new[] { tw.Marvelous, tw.Perfect, tw.Great, tw.Good, tw.Bad, tw.Miss },
                Events = replayEvents,
                Typing = replayTyping,
                Pauses = replayPauses,
                Results = new OrtrResults
                {
                    Counts = new[]
                    {
                        (ulong)sharedScores.CountMarvelous, (ulong)sharedScores.CountPerfect,
                        (ulong)sharedScores.CountGreat, (ulong)sharedScores.CountGood,
                        (ulong)sharedScores.CountBad, (ulong)sharedScores.CountMiss
                    },
                    Score = (ulong)sharedScores.Score,
                    Accuracy = (ulong)sharedScores.AccuracyE5,
                    MaxCombo = (ulong)sharedScores.MaxCombo
                }
            };

            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay);
            ms.Position = 0;
            var read = OrtrPackage.Read(ms);
            var rejudged = OrtrPackage.Rejudge(read.Replay, diff);
            var sum = rejudged.Summary;
            if (!rejudged.MatchesStoredResults ||
                sum.Marvelous != sharedScores.CountMarvelous || sum.Perfect != sharedScores.CountPerfect ||
                sum.Great != sharedScores.CountGreat || sum.Good != sharedScores.CountGood ||
                sum.Bad != sharedScores.CountBad || sum.Miss != sharedScores.CountMiss ||
                sum.Score != sharedScores.Score || sum.AccuracyE5 != sharedScores.AccuracyE5 ||
                sum.MaxCombo != sharedScores.MaxCombo)
            {
                return new PropertyFailure(
                    "LiveVsRejudgeMismatch",
                    $"live=[{sharedScores.CountMarvelous},{sharedScores.CountPerfect},{sharedScores.CountGreat},{sharedScores.CountGood},{sharedScores.CountBad},{sharedScores.CountMiss}] " +
                    $"score={sharedScores.Score} accE5={sharedScores.AccuracyE5} maxCombo={sharedScores.MaxCombo} vs " +
                    $"rejudge=[{sum.Marvelous},{sum.Perfect},{sum.Great},{sum.Good},{sum.Bad},{sum.Miss}] " +
                    $"score={sum.Score} accE5={sum.AccuracyE5} maxCombo={sum.MaxCombo} ({rejudged.MismatchDetail})");
            }
            return null;
        }

        private static List<DiffAction> OrderActionsCanonical(List<DiffAction> actions)
        {
            var indexed = actions.Select((a, idx) => (Action: a, Index: idx)).ToList();
            indexed.Sort((x, y) =>
            {
                int t = x.Action.RawTicks.CompareTo(y.Action.RawTicks);
                if (t != 0) return t;
                int px = Priority(x.Action.Kind);
                int py = Priority(y.Action.Kind);
                return px != py ? px.CompareTo(py) : x.Index.CompareTo(y.Index);
            });
            return indexed.Select(i => i.Action).ToList();

            static int Priority(DiffActionKind k) => k switch
            {
                DiffActionKind.TypeChar or DiffActionKind.Backspace or DiffActionKind.FreeToggle => 0,
                DiffActionKind.PauseStart => 1,
                DiffActionKind.Press or DiffActionKind.Release => 2,
                DiffActionKind.PauseEnd => 3,
                _ => 4
            };
        }

        private static IEnumerable<DiffScenario> ShrinkDiffScenario(DiffScenario s)
        {
            if (s.JudgeLevel != null) yield return s with { JudgeLevel = null };
            if (s.AudioOffsetMs != 0) yield return s with { AudioOffsetMs = 0 };
            if (s.ReleaseOffsetMs != 0) yield return s with { ReleaseOffsetMs = 0 };
            if (s.RatePermille != 1000) yield return s with { RatePermille = 1000 };
            if (s.TypingSections.Count > 0)
            {
                yield return s with { TypingSections = new List<DiffTyping>() };
                for (int i = 0; i < s.TypingSections.Count; i++)
                {
                    var next = new List<DiffTyping>(s.TypingSections);
                    next.RemoveAt(i);
                    yield return s with { TypingSections = next };
                }
            }
            for (int i = 0; i < s.Notes.Count; i++)
            {
                var next = new List<DiffNote>(s.Notes);
                next.RemoveAt(i);
                yield return s with { Notes = next };
            }
            if (s.Actions.Count >= 4)
            {
                int mid = s.Actions.Count / 2;
                yield return s with { Actions = s.Actions.GetRange(0, mid) };
                yield return s with { Actions = s.Actions.GetRange(mid, s.Actions.Count - mid) };
            }
            for (int i = 0; i < s.Actions.Count; i++)
            {
                var next = new List<DiffAction>(s.Actions);
                next.RemoveAt(i);
                yield return s with { Actions = next };
            }
        }

        private static string DescribeDiffScenario(DiffScenario s)
        {
            string notes = string.Join(", ", s.Notes.Select(n => $"{n.TypeString}(k={n.Key},[{n.StartTicks},{n.EndTicks}])"));
            string secs = string.Join(", ", s.TypingSections.Select(t => $"[{t.StartTicks},{t.EndTicks}]\"{t.Text}\""));
            string acts = string.Join(", ", OrderActionsCanonical(s.Actions).Select(a => $"{a.Kind}(t={a.RawTicks},k={a.Key},c='{(a.Char == '\0' ? "" : a.Char)}')"));
            return $"rate={s.RatePermille} audioOff={s.AudioOffsetMs} relOff={s.ReleaseOffsetMs} od={s.OverallDifficulty} jl={s.JudgeLevel} notes=[{notes}] typing=[{secs}] actions=[{acts}]";
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void DifferentialLivePlayVsRejudge_ZeroReleaseOffset_BitExact()
        {
            ForAll(
                nameof(DifferentialLivePlayVsRejudge_ZeroReleaseOffset_BitExact),
                seedDomain: 101,
                cases: PropertyIterations,
                generate: (rng, _) => GenerateDiffScenario(rng, allowReleaseOffset: false),
                check: RunDifferentialCheck,
                shrinkCandidates: ShrinkDiffScenario,
                describe: DescribeDiffScenario);
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void DifferentialLivePlayVsRejudge_VariedReleaseOffset_BitExact()
        {
            ForAll(
                nameof(DifferentialLivePlayVsRejudge_VariedReleaseOffset_BitExact),
                seedDomain: 102,
                cases: PropertyIterations,
                generate: (rng, _) => GenerateDiffScenario(rng, allowReleaseOffset: true),
                check: RunDifferentialCheck,
                shrinkCandidates: ShrinkDiffScenario,
                describe: DescribeDiffScenario);
        }

        private sealed record ReplayCase(OrtrReplay Replay, Dictionary<string, byte[]> ExtraZipEntries);

        private static string RandomText(Random rng, int minLen, int maxLen)
        {
            const string ascii = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-./";
            string[] unicode = { "é", "日", "♪", "Ω", "\U0001F3B5" };
            int len = rng.Next(minLen, maxLen + 1);
            var sb = new StringBuilder(len * 2);
            for (int i = 0; i < len; i++)
                sb.Append(rng.Next(6) == 0 ? unicode[rng.Next(unicode.Length)] : ascii[rng.Next(ascii.Length)]);
            return sb.ToString();
        }

        private static byte[] RandomCanonicalCborNoFloats(Random rng, int depth)
        {
            int pick = rng.Next(depth <= 0 ? 6 : 8);
            return DeterministicCbor.Encode(w =>
            {
                switch (pick)
                {
                    case 0: w.WriteUInt64((ulong)rng.Next(0, 100_000)); break;
                    case 1: w.WriteInt64(rng.Next(-50_000, 50_000)); break;
                    case 2: w.WriteBoolean(rng.Next(2) == 0); break;
                    case 3: w.WriteNull(); break;
                    case 4: w.WriteTextString(RandomText(rng, 0, 12)); break;
                    case 5:
                        byte[] bytes = new byte[rng.Next(0, 8)];
                        rng.NextBytes(bytes);
                        w.WriteByteString(bytes);
                        break;
                    case 6:
                        int n = rng.Next(0, 4);
                        w.WriteStartArray(n);
                        for (int i = 0; i < n; i++) w.WriteEncodedValue(RandomCanonicalCborNoFloats(rng, depth - 1));
                        w.WriteEndArray();
                        break;
                    default:
                        int m = rng.Next(0, 3);
                        w.WriteStartMap(m);
                        for (int i = 0; i < m; i++)
                        {
                            w.WriteUInt64((ulong)(100 + i));
                            w.WriteEncodedValue(RandomCanonicalCborNoFloats(rng, depth - 1));
                        }
                        w.WriteEndMap();
                        break;
                }
            });
        }

        private static OrtrCborValue RandomMetadataValue(Random rng, int depth)
        {
            int pick = rng.Next(depth <= 0 ? 7 : 9);
            switch (pick)
            {
                case 0: return OrtrCborValue.Null;
                case 1: return OrtrCborValue.FromBoolean(rng.Next(2) == 0);
                case 2: return OrtrCborValue.FromInteger(rng.Next(-100_000, 100_000));
                case 3: return OrtrCborValue.FromUnsignedInteger((ulong)long.MaxValue + (ulong)rng.Next(1, 5000));
                case 4:
                    double[] specials = { -0.0, 0.0, 0.5, -12.25, 3.141592653589793, 1e-12, -1e18 };
                    return OrtrCborValue.FromFloat(rng.Next(2) == 0 ? specials[rng.Next(specials.Length)] : (rng.NextDouble() - 0.5) * 1e6);
                case 5: return OrtrCborValue.FromString(RandomText(rng, 0, 20));
                case 6:
                    byte[] raw = new byte[rng.Next(0, 10)];
                    rng.NextBytes(raw);
                    return OrtrCborValue.FromBytes(raw);
                case 7:
                    int count = rng.Next(0, 4);
                    var arr = new OrtrCborValue[count];
                    for (int i = 0; i < count; i++) arr[i] = RandomMetadataValue(rng, depth - 1);
                    return OrtrCborValue.FromArray(arr);
                default:
                    int mapCount = rng.Next(0, 4);
                    var pairs = new List<KeyValuePair<string, OrtrCborValue>>(mapCount);
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < mapCount; i++)
                    {
                        string k = $"k{i}_{RandomText(rng, 1, 6)}";
                        if (seen.Add(k)) pairs.Add(new KeyValuePair<string, OrtrCborValue>(k, RandomMetadataValue(rng, depth - 1)));
                    }
                    return OrtrCborValue.FromMap(pairs);
            }
        }

        private static ReplayCase GenerateReplayCase(Random rng, int _)
        {
            byte origin = (byte)rng.Next(2);
            byte[]? hash = origin == 0 || rng.Next(2) == 0 ? new byte[32] : null;
            if (hash != null) rng.NextBytes(hash);

            ulong ruleset = origin == 0 ? OrtrReplay.RulesetOpenRt : OrtrReplay.RulesetRhythmTyper;
            int[] rates = { 500, 750, 1000, 1250, 1500, 2000 };
            ulong rate = (ulong)rates[rng.Next(rates.Length)];

            var events = new List<OrtrEvent>();
            long evTime = rng.Next(-5_000_000, 500_000);
            int evCount = rng.Next(0, 14);
            for (int i = 0; i < evCount; i++)
            {
                if (i > 0) evTime += rng.Next(0, 400_000);
                events.Add(new OrtrEvent(evTime, (byte)rng.Next(0, FormatKeys.KeyCount), (OrtrEventKind)rng.Next(2)));
            }

            var typing = new List<OrtrTypingInput>();
            if (rng.Next(2) == 0)
            {
                long tTime = rng.Next(-2_000_000, 500_000);
                int tCount = rng.Next(1, 6);
                for (int i = 0; i < tCount; i++)
                {
                    if (i > 0) tTime += rng.Next(0, 200_000);
                    var kind = (OrtrTypingKind)rng.Next(3);
                    int scalar = kind == OrtrTypingKind.Char ? (rng.Next(3) == 0 ? 0x1F3B5 : rng.Next(0x20, 0x7F)) : 0;
                    typing.Add(new OrtrTypingInput(tTime, kind, scalar));
                }
            }

            var pauses = new List<OrtrPause>();
            if (rng.Next(2) == 0)
            {
                long pTime = rng.Next(-1_000_000, 500_000);
                int cursor = 0;
                int pCount = rng.Next(1, 4);
                for (int i = 0; i < pCount; i++)
                {
                    if (i > 0) pTime += rng.Next(0, 200_000);
                    int start = rng.Next(cursor, events.Count + 1);
                    int end = rng.Next(start, events.Count + 1);
                    cursor = end;
                    pauses.Add(new OrtrPause(pTime, (ulong)rng.Next(0, 10_000), start, end));
                }
            }

            long[]? windows = null;
            if (ruleset == OrtrReplay.RulesetOpenRt)
            {
                windows = new long[6];
                long w = rng.Next(0, 100_000);
                for (int i = 0; i < 6; i++) { w += rng.Next(0, 250_000); windows[i] = w; }
            }

            OrtrImport? imp = null;
            if (origin == OrtrReplay.OriginRhythmTyper)
            {
                var others = new List<OrtrOtherInput>();
                int pos = rng.Next(0, 3);
                int oc = rng.Next(0, 4);
                for (int i = 0; i < oc; i++)
                {
                    others.Add(new OrtrOtherInput(pos, rng.Next(-1000, 50000), i % 2 == 0 ? "freeType" : "keydown", "Shift", rng.Next(2) == 0 ? null : "S"));
                    pos += rng.Next(1, 4);
                }
                imp = new OrtrImport
                {
                    Judgments = rng.Next(2) == 0 ? new ulong[] { 10, 2, 1, 0, 3, 1 } : null,
                    Accuracy = rng.Next(2) == 0 ? "98.76" : null,
                    IsFailed = rng.Next(3) == 0 ? null : rng.Next(2) == 0,
                    ClientVersion = rng.Next(2) == 0 ? "1.4.2" : null,
                    AttemptsDropped = (ulong)rng.Next(0, 10),
                    OtherInputs = others,
                    Metadata = rng.Next(2) == 0 ? RandomMetadataValue(rng, 2) : null
                };
                if (rng.Next(2) == 0) imp.UnknownKeys[99] = RandomCanonicalCborNoFloats(rng, 1);
            }

            var replay = new OrtrReplay
            {
                MajorVersion = 1, MinorVersion = rng.Next(0, 3), Origin = origin, ChartHash = hash,
                MapId = rng.Next(2) == 0 ? RandomText(rng, 1, 10) : null,
                ChartId = rng.Next(2) == 0 ? RandomText(rng, 1, 10) : null,
                ChartName = rng.Next(2) == 0 ? RandomText(rng, 1, 12) : null,
                Player = rng.Next(2) == 0 ? RandomText(rng, 1, 12) : null,
                PlayedAtUnixSeconds = rng.Next(2) == 0 ? (ulong)rng.Next(0, int.MaxValue) : null,
                GameVersion = "0.9.0-test", Ruleset = ruleset, RulesVersion = (ulong)rng.Next(1, 3),
                Mods = rng.Next(2) == 0 ? new List<string> { "double-time", "no-fail" } : new List<string>(),
                RatePermille = rate, AudioOffsetMs = rng.Next(-200, 201), VisualOffsetMs = rng.Next(-200, 201),
                ReleaseOffsetMs = rng.Next(-200, 201), WindowsTicks = windows, Events = events,
                Results = rng.Next(2) == 0 ? new OrtrResults { Counts = new ulong[] { 1, 2, 3, 4, 5, 6 }, Score = 12345, Accuracy = 9500000, MaxCombo = 10 } : null,
                Import = imp, Typing = typing, Pauses = pauses,
                StoryboardVisuals = rng.Next(3) switch { 0 => null, 1 => true, _ => false }
            };
            if (rng.Next(2) == 0) replay.UnknownTopKeys[(ulong)rng.Next(23, 200)] = RandomCanonicalCborNoFloats(rng, 2);
            if (rng.Next(2) == 0) replay.UnknownEventsKeys[50] = RandomCanonicalCborNoFloats(rng, 1);
            if (typing.Count > 0 && rng.Next(2) == 0) replay.UnknownTypingKeys[51] = RandomCanonicalCborNoFloats(rng, 1);
            if (pauses.Count > 0 && rng.Next(2) == 0) replay.UnknownPausesKeys[52] = RandomCanonicalCborNoFloats(rng, 1);
            if (replay.Results != null && rng.Next(2) == 0) replay.Results.UnknownKeys[53] = RandomCanonicalCborNoFloats(rng, 1);

            var extras = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (rng.Next(2) == 0)
            {
                byte[] payload = new byte[rng.Next(1, 40)];
                rng.NextBytes(payload);
                extras["extra/meta-" + rng.Next(100) + ".bin"] = payload;
            }
            return new ReplayCase(replay, extras);
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void CanonicalOrtrRoundTrip_AndUnknownPreservation_ByteIdentical()
        {
            ForAll(
                nameof(CanonicalOrtrRoundTrip_AndUnknownPreservation_ByteIdentical),
                seedDomain: 201,
                cases: PropertyIterations,
                generate: GenerateReplayCase,
                check: CheckCanonicalOrtrRoundTrip,
                shrinkCandidates: ShrinkReplayCase,
                describe: c => $"origin={c.Replay.Origin} ruleset={c.Replay.Ruleset} events={c.Replay.Events.Count} typing={c.Replay.Typing.Count} pauses={c.Replay.Pauses.Count} unknownTop={c.Replay.UnknownTopKeys.Count} extraZip={c.ExtraZipEntries.Count}");
        }

        private static PropertyFailure? CheckCanonicalOrtrRoundTrip(ReplayCase rc)
        {
            byte[] cbor0 = OrtrPackage.EncodeReplayCbor(rc.Replay);
            string expectedHash = OrtrPackage.ComputeReplaySha256(cbor0);

            using var basePkg = PackageArchive.Create();
            foreach (var (name, bytes) in rc.ExtraZipEntries)
                basePkg.SetEntry(name, bytes, CompressionLevel.Optimal);

            using var ms1 = new MemoryStream();
            OrtrPackage.Write(ms1, rc.Replay, preserveEntries: basePkg);
            ms1.Position = 0;

            using var pkg1 = PackageArchive.Open(ms1, leaveOpen: true);
            byte[] cbor1 = pkg1.ReadAllBytes(OrtrPackage.ReplayEntryName);
            string sha1 = pkg1.ReadText(OrtrPackage.HashEntryName);
            var read1 = OrtrPackage.Read(pkg1);

            if (!cbor0.AsSpan().SequenceEqual(cbor1))
                return new PropertyFailure("CborMismatch1", $"Encode ({cbor0.Length}B) != Write1 ({cbor1.Length}B)");
            if (sha1 != expectedHash || read1.ReplaySha256 != expectedHash)
                return new PropertyFailure("ShaMismatch1", $"sha1={sha1} read1={read1.ReplaySha256} expected={expectedHash}");

            using var ms2 = new MemoryStream();
            OrtrPackage.Write(ms2, read1.Replay, preserveEntries: pkg1);
            ms2.Position = 0;

            using var pkg2 = PackageArchive.Open(ms2, leaveOpen: true);
            byte[] cbor2 = pkg2.ReadAllBytes(OrtrPackage.ReplayEntryName);
            string sha2 = pkg2.ReadText(OrtrPackage.HashEntryName);
            var read2 = OrtrPackage.Read(pkg2);

            if (!cbor1.AsSpan().SequenceEqual(cbor2))
                return new PropertyFailure("CborMismatch2", $"Write1 ({cbor1.Length}B) != Write2 ({cbor2.Length}B)");
            if (sha2 != expectedHash || read2.ReplaySha256 != expectedHash)
                return new PropertyFailure("ShaMismatch2", $"sha2={sha2} read2={read2.ReplaySha256} expected={expectedHash}");

            foreach (var (name, bytes) in rc.ExtraZipEntries)
            {
                if (!pkg2.Contains(name) || !pkg2.ReadAllBytes(name).AsSpan().SequenceEqual(bytes))
                    return new PropertyFailure("ExtraZipLost", $"extra entry '{name}' not preserved identically");
            }
            foreach (var (k, v) in rc.Replay.UnknownTopKeys)
            {
                if (!read2.Replay.UnknownTopKeys.TryGetValue(k, out var got) || !got.AsSpan().SequenceEqual(v))
                    return new PropertyFailure("UnknownTopKeyLost", $"unknown top key {k} not preserved");
            }
            return null;
        }

        private static IEnumerable<ReplayCase> ShrinkReplayCase(ReplayCase rc)
        {
            if (rc.ExtraZipEntries.Count > 0)
                yield return rc with { ExtraZipEntries = new Dictionary<string, byte[]>(StringComparer.Ordinal) };
            if (rc.Replay.UnknownTopKeys.Count > 0)
            {
                var copy = CloneMinimal(rc.Replay);
                copy.UnknownTopKeys.Clear();
                yield return rc with { Replay = copy };
            }
            if (rc.Replay.Pauses.Count > 0)
            {
                var copy = CloneMinimal(rc.Replay);
                copy.Pauses.Clear();
                yield return rc with { Replay = copy };
            }
            if (rc.Replay.Typing.Count > 0)
            {
                var copy = CloneMinimal(rc.Replay);
                copy.Typing.Clear();
                yield return rc with { Replay = copy };
            }
        }

        private static OrtrReplay CloneMinimal(OrtrReplay r) => new()
        {
            MajorVersion = r.MajorVersion, MinorVersion = r.MinorVersion, Origin = r.Origin, ChartHash = r.ChartHash,
            MapId = r.MapId, ChartId = r.ChartId, ChartName = r.ChartName, Player = r.Player,
            PlayedAtUnixSeconds = r.PlayedAtUnixSeconds, GameVersion = r.GameVersion, Ruleset = r.Ruleset,
            RulesVersion = r.RulesVersion, Mods = new List<string>(r.Mods), RatePermille = r.RatePermille,
            AudioOffsetMs = r.AudioOffsetMs, VisualOffsetMs = r.VisualOffsetMs, ReleaseOffsetMs = r.ReleaseOffsetMs,
            WindowsTicks = r.WindowsTicks, Events = new List<OrtrEvent>(r.Events), Results = r.Results,
            Import = r.Import, Typing = new List<OrtrTypingInput>(r.Typing), Pauses = new List<OrtrPause>(r.Pauses),
            StoryboardVisuals = r.StoryboardVisuals,
            UnknownTopKeys = new Dictionary<ulong, byte[]>(r.UnknownTopKeys),
            UnknownEventsKeys = new Dictionary<ulong, byte[]>(r.UnknownEventsKeys),
            UnknownTypingKeys = new Dictionary<ulong, byte[]>(r.UnknownTypingKeys),
            UnknownPausesKeys = new Dictionary<ulong, byte[]>(r.UnknownPausesKeys)
        };

        private static MemoryStream PackRawOrtr(byte[]? cborBytes, byte[]? hashBytes = null, bool omitHash = false)
        {
            var ms = new MemoryStream();
            using var pkg = PackageArchive.Create();
            if (cborBytes != null)
                pkg.SetEntry(OrtrPackage.ReplayEntryName, cborBytes, CompressionLevel.Optimal);
            if (!omitHash)
            {
                byte[] hash = hashBytes ?? Encoding.ASCII.GetBytes(OrtrPackage.ComputeReplaySha256(cborBytes ?? Array.Empty<byte>()));
                pkg.SetEntry(OrtrPackage.HashEntryName, hash, CompressionLevel.NoCompression);
            }
            pkg.Save(ms);
            ms.Position = 0;
            return ms;
        }

        private static byte[] EncodeMapWithOverride(OrtrReplay baseReplay, ulong overrideKey, Action<CborWriter> writeOverrideValue)
        {
            byte[] valid = OrtrPackage.EncodeReplayCbor(baseReplay);
            var reader = DeterministicCbor.CreateReader(valid, requireCanonical: false);
            int count = reader.ReadStartMap()!.Value;
            var entries = new Dictionary<ulong, byte[]>();
            for (int i = 0; i < count; i++)
            {
                ulong k = reader.ReadUInt64();
                entries[k] = reader.ReadEncodedValue().ToArray();
            }
            reader.ReadEndMap();
            var w = new CborWriter(CborConformanceMode.Lax, convertIndefiniteLengthEncodings: false, allowMultipleRootLevelValues: false);
            entries.Remove(overrideKey);
            w.WriteStartMap(entries.Count + 1);
            foreach (var (k, v) in entries) { w.WriteUInt64(k); w.WriteEncodedValue(v); }
            w.WriteUInt64(overrideKey);
            writeOverrideValue(w);
            w.WriteEndMap();
            return w.Encode();
        }

        private static OrtrReplay MinimalValidOpenRtReplay() => new()
        {
            Origin = OrtrReplay.OriginOpenRt,
            ChartHash = new byte[32],
            GameVersion = "0.9.0",
            Ruleset = OrtrReplay.RulesetOpenRt,
            RulesVersion = 1,
            RatePermille = 1000,
            WindowsTicks = new long[] { 195_000, 495_000, 825_000, 1_125_000, 1_365_000, 1_735_000 },
            Events = new List<OrtrEvent> { new(100_000, 12, OrtrEventKind.Press), new(200_000, 12, OrtrEventKind.Release) }
        };

        private static PropertyFailure? ExpectOrtrError(Action action, string requiredPrefix = "ERR_ORTR_")
        {
            try
            {
                action();
                return new PropertyFailure("UnexpectedSuccess", $"Expected {requiredPrefix}* failure but succeeded.");
            }
            catch (InvalidDataException ex)
            {
                if (!ex.Message.StartsWith(requiredPrefix, StringComparison.Ordinal))
                    return new PropertyFailure("WrongErrorCode", $"Expected '{requiredPrefix}*' but got: {ex.Message}");
                return null;
            }
            catch (Exception ex) when (ex is not AssertionException)
            {
                return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
            }
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialHashCorruption_RejectsWithErrOrtrHashMismatch()
        {
            byte[] validCbor = OrtrPackage.EncodeReplayCbor(MinimalValidOpenRtReplay());
            string validHex = OrtrPackage.ComputeReplaySha256(validCbor);

            using (var withLf = PackRawOrtr(validCbor, Encoding.ASCII.GetBytes(validHex + "\n")))
                Assert.That(OrtrPackage.Read(withLf).ReplaySha256, Is.EqualTo(validHex));

            ForAll(
                nameof(AdversarialHashCorruption_RejectsWithErrOrtrHashMismatch),
                seedDomain: 301,
                cases: PropertyIterations,
                generate: (rng, idx) => idx % 8,
                check: kind =>
                {
                    MemoryStream ms = kind switch
                    {
                        0 => PackRawOrtr(validCbor, omitHash: true),
                        1 => PackRawOrtr(validCbor, Encoding.ASCII.GetBytes(validHex.ToUpperInvariant())),
                        2 => PackRawOrtr(validCbor, Encoding.ASCII.GetBytes(validHex[..63])),
                        3 => PackRawOrtr(validCbor, Encoding.ASCII.GetBytes(validHex + "\r\n")),
                        4 => PackRawOrtr(validCbor, Encoding.ASCII.GetBytes(validHex + "0")),
                        5 => PackRawOrtr(validCbor, new byte[1200]),
                        6 => PackRawOrtr(validCbor, Encoding.ASCII.GetBytes((validHex[0] == 'a' ? 'b' : 'a') + validHex[1..])),
                        _ => PackRawOrtr(FlipByte(validCbor, 0), Encoding.ASCII.GetBytes(validHex))
                    };
                    using (ms) return ExpectOrtrError(() => OrtrPackage.Read(ms), "ERR_ORTR_HASH_MISMATCH");
                },
                shrinkCandidates: _ => Array.Empty<int>(),
                describe: k => $"hashCorruptionKind={k}");
        }

        private static byte[] FlipByte(byte[] src, int idx)
        {
            byte[] copy = src.ToArray();
            copy[idx % copy.Length] ^= 0x01;
            return copy;
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialCborVectors_RejectWithDeterministicErrOrtr()
        {
            var baseR = MinimalValidOpenRtReplay();
            var impR = new OrtrReplay
            {
                Origin = OrtrReplay.OriginRhythmTyper, GameVersion = "0.9.0", Ruleset = OrtrReplay.RulesetRhythmTyper,
                RulesVersion = 1, RatePermille = 1000, Import = new OrtrImport()
            };

            var cases = new (string Name, byte[] Cbor, string Prefix)[]
            {
                ("floatInUnknownTopKey", EncodeMapWithOverride(baseR, 99, w => w.WriteDouble(1.5)), "ERR_ORTR_CBOR_INVALID"),
                ("tag1FloatPlayedAt", EncodeMapWithOverride(baseR, 7, w => { w.WriteTag(CborTag.UnixTimeSeconds); w.WriteDouble(1700000000.5); }), "ERR_ORTR_CBOR_INVALID"),
                ("tag1NegIntPlayedAt", EncodeMapWithOverride(baseR, 7, w => { w.WriteTag(CborTag.UnixTimeSeconds); w.WriteInt64(-5); }), "ERR_ORTR_FIELD_INVALID"),
                ("nanInImportMetadata", EncodeMapWithOverride(impR, 19, w => { w.WriteStartMap(3); w.WriteUInt64(4); w.WriteUInt64(0); w.WriteUInt64(5); w.WriteStartArray(0); w.WriteEndArray(); w.WriteUInt64(6); w.WriteDouble(double.NaN); w.WriteEndMap(); }), "ERR_ORTR_CBOR_INVALID"),
                ("oversizedTextInImportMetadata", EncodeMapWithOverride(impR, 19, w => { w.WriteStartMap(3); w.WriteUInt64(4); w.WriteUInt64(0); w.WriteUInt64(5); w.WriteStartArray(0); w.WriteEndArray(); w.WriteUInt64(6); w.WriteTextString(new string('x', OrtrPackage.MaxTextBytes + 1)); w.WriteEndMap(); }), "ERR_ORTR_"),
                ("overflowAudioOffsetProduct", EncodeMapWithOverride(baseR, 13, w => w.WriteInt64(long.MaxValue / 100)), "ERR_ORTR_FIELD_INVALID"),
                ("overflow500RateProduct", EncodeMapWithOverride(baseR, 12, w => w.WriteUInt64((ulong)long.MaxValue / 1000)), "ERR_ORTR_FIELD_INVALID"),
                ("negativeEventDelta", EncodeMapWithOverride(baseR, 17, w => { w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteInt64(100); w.WriteInt64(-1); w.WriteEndArray(); w.WriteUInt64(1); w.WriteStartArray(2); w.WriteUInt64(0); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(2); w.WriteStartArray(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteEndArray(); w.WriteEndMap(); }), "ERR_ORTR_EVENTS_INVALID"),
                ("surrogateTypingCodepoint", EncodeMapWithOverride(baseR, 20, w => { w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(100); w.WriteEndArray(); w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0xD800); w.WriteEndArray(); w.WriteEndMap(); }), "ERR_ORTR_TYPING_INVALID"),
                ("outOfRangeTypingCodepoint", EncodeMapWithOverride(baseR, 20, w => { w.WriteStartMap(3); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(100); w.WriteEndArray(); w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0x110000); w.WriteEndArray(); w.WriteEndMap(); }), "ERR_ORTR_TYPING_INVALID"),
                ("overlappingPauses", EncodeMapWithOverride(baseR, 21, w => { w.WriteStartMap(4); w.WriteUInt64(0); w.WriteStartArray(2); w.WriteInt64(100); w.WriteUInt64(10); w.WriteEndArray(); w.WriteUInt64(1); w.WriteStartArray(2); w.WriteUInt64(50); w.WriteUInt64(50); w.WriteEndArray(); w.WriteUInt64(2); w.WriteStartArray(2); w.WriteUInt64(0); w.WriteUInt64(1); w.WriteEndArray(); w.WriteUInt64(3); w.WriteStartArray(2); w.WriteUInt64(2); w.WriteUInt64(2); w.WriteEndArray(); w.WriteEndMap(); }), "ERR_ORTR_PAUSES_INVALID"),
                ("outOfBoundsPause", EncodeMapWithOverride(baseR, 21, w => { w.WriteStartMap(4); w.WriteUInt64(0); w.WriteStartArray(1); w.WriteInt64(100); w.WriteEndArray(); w.WriteUInt64(1); w.WriteStartArray(1); w.WriteUInt64(50); w.WriteEndArray(); w.WriteUInt64(2); w.WriteStartArray(1); w.WriteUInt64(0); w.WriteEndArray(); w.WriteUInt64(3); w.WriteStartArray(1); w.WriteUInt64(3); w.WriteEndArray(); w.WriteEndMap(); }), "ERR_ORTR_PAUSES_INVALID")
            };

            var failures = new List<string>();
            foreach (var (name, cbor, prefix) in cases)
            {
                using var ms = PackRawOrtr(cbor);
                var failure = ExpectOrtrError(() => OrtrPackage.Read(ms), prefix);
                if (failure != null)
                    failures.Add($"Vector '{name}': [{failure.Kind}] {failure.Detail}");
            }
            if (failures.Count > 0)
                Assert.Fail(string.Join("\n", failures));
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialCborByteFuzzing_DeterministicOrtrErrorsOnly()
        {
            byte[] seedCbor = OrtrPackage.EncodeReplayCbor(MinimalValidOpenRtReplay());
            ForAll(
                nameof(AdversarialCborByteFuzzing_DeterministicOrtrErrorsOnly),
                seedDomain: 302,
                cases: PropertyIterations,
                generate: (rng, i) =>
                {
                    int mode = i % 4;
                    if (mode == 0) return seedCbor[..rng.Next(0, seedCbor.Length)];
                    if (mode == 1) return seedCbor.Concat(new byte[] { (byte)rng.Next(256) }).ToArray();
                    if (mode == 2)
                    {
                        byte[] copy = seedCbor.ToArray();
                        int flips = rng.Next(1, 5);
                        for (int f = 0; f < flips; f++) copy[rng.Next(copy.Length)] ^= (byte)(1 << rng.Next(8));
                        return copy;
                    }
                    byte[] rand = new byte[rng.Next(1, 64)];
                    rng.NextBytes(rand);
                    return rand;
                },
                check: bytes =>
                {
                    using var ms = PackRawOrtr(bytes);
                    try
                    {
                        OrtrPackage.Read(ms);
                        return null;
                    }
                    catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_ORTR_", StringComparison.Ordinal))
                    {
                        return null;
                    }
                    catch (Exception ex) when (ex is not AssertionException)
                    {
                        return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
                    }
                },
                shrinkCandidates: b => b.Length > 1 ? new[] { b[..(b.Length / 2)], b[..^1] } : Array.Empty<byte[]>(),
                describe: b => $"len={b.Length} hex={Convert.ToHexStringLower(b.AsSpan(0, Math.Min(32, b.Length)))}");
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialValidReplayExtremeOffsets_RejudgeNeverThrowsUnhandledOverflow()
        {
            var replay = MinimalValidOpenRtReplay();
            replay.RatePermille = 1_000_000_000;
            replay.AudioOffsetMs = 900_000_000;
            replay.ReleaseOffsetMs = 0;
            replay.Events = new List<OrtrEvent> { new(-OrtrPackage.MaxTimeMagnitudeTicks, 12, OrtrEventKind.Press) };

            using var ms = new MemoryStream();
            OrtrPackage.Write(ms, replay);
            ms.Position = 0;
            var read = OrtrPackage.Read(ms);

            var chart = new BeatmapDifficulty { Name = "Extreme" };
            chart.Notes.Add(new HitNote { Key = "D", StartTime = TimeSpan.Zero, TypeString = "tap" });

            var failure = ExpectOrtrError(() => OrtrPackage.Rejudge(read.Replay, chart), "ERR_ORTR_");
            if (failure != null && failure.Kind != "UnexpectedSuccess")
                Assert.Fail($"Valid .ortr with extreme offsets broke Rejudge: [{failure.Kind}] {failure.Detail}");
        }

        private readonly record struct RtrInputSpec(long TimestampMs, string Type, string Key, string? ActualChar);

        private sealed record RtrCase(
            int WrapMode,
            List<string> Mods,
            int Attempts,
            List<RtrInputSpec> AllInputs,
            List<RtrInputSpec> LastAttemptInputs,
            ulong[]? Judgments,
            string? Accuracy,
            bool? IsFailed,
            string? ClientVersion);

        private static RtrCase GenerateRtrCase(Random rng, int _)
        {
            int wrapMode = rng.Next(3);
            string[] knownMods = { "DT", "NC", "HT", "DC", "NF", "SD", "PF", "AT" };
            var mods = new List<string>();
            if (rng.Next(2) == 0) mods.Add(knownMods[rng.Next(knownMods.Length)]);
            if (rng.Next(3) == 0) mods.Add("NF");

            int attempts = rng.Next(1, 5);
            var all = new List<RtrInputSpec>();
            var last = new List<RtrInputSpec>();

            for (int a = 0; a < attempts; a++)
            {
                long t = a == 0 ? rng.Next(500, 10_000) : rng.Next(-5000, 200);
                if (a > 0 && all.Count > 0 && all[^1].TimestampMs - t <= 200)
                    t = all[^1].TimestampMs - rng.Next(201, 50_000);
                int count = rng.Next(2, 10);
                var current = new List<RtrInputSpec>(count);
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) t += rng.Next(0, 500);
                    int kindPick = rng.Next(4);
                    RtrInputSpec item;
                    if (kindPick == 0)
                    {
                        item = new RtrInputSpec(t, "freeType", "a", rng.Next(2) == 0 ? "a" : null);
                    }
                    else if (kindPick == 1)
                    {
                        string[] nonChart = { "Shift", "Enter", "Tab", "F1", "Control" };
                        string nk = nonChart[rng.Next(nonChart.Length)];
                        item = new RtrInputSpec(t, rng.Next(2) == 0 ? "keydown" : "keyup", nk, rng.Next(2) == 0 ? null : nk);
                    }
                    else
                    {
                        byte k = (byte)rng.Next(0, FormatKeys.KeyCount);
                        string rtrKey = FormatKeys.ToRtrKey(k);
                        item = new RtrInputSpec(t, kindPick == 2 ? "keydown" : "keyup", rtrKey, rtrKey);
                    }
                    all.Add(item);
                    current.Add(item);
                }
                if (a == attempts - 1) last = current;
            }

            ulong[]? judgments = rng.Next(2) == 0
                ? new[] { (ulong)rng.Next(50), (ulong)rng.Next(20), (ulong)rng.Next(10), (ulong)rng.Next(10), (ulong)rng.Next(5), (ulong)rng.Next(5) }
                : null;
            string? acc = rng.Next(2) == 0 ? "97.25" : null;
            bool? isFailed = rng.Next(3) switch { 0 => null, 1 => true, _ => false };
            string? cv = rng.Next(2) == 0 ? "2.0.1" : null;
            return new RtrCase(wrapMode, mods.Distinct().ToList(), attempts, all, last, judgments, acc, isFailed, cv);
        }

        private static string SerializeRtrCase(RtrCase c)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                if (c.WrapMode == 1) { w.WriteStartObject(); w.WritePropertyName("replay"); }
                else if (c.WrapMode == 2) { w.WriteStartObject(); w.WritePropertyName("replayData"); }
                w.WriteStartObject();
                w.WriteString("mapsetId", "m1");
                w.WriteString("difficultyId", "d1");
                w.WriteString("difficultyName", "Hard");
                w.WriteStartArray("mods");
                foreach (var m in c.Mods) w.WriteStringValue(m);
                w.WriteEndArray();
                w.WriteStartArray("inputs");
                foreach (var inp in c.AllInputs)
                {
                    w.WriteStartObject();
                    w.WriteNumber("timestamp", inp.TimestampMs);
                    w.WriteString("type", inp.Type);
                    w.WriteString("key", inp.Key);
                    if (inp.ActualChar != null) w.WriteString("actualChar", inp.ActualChar);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (c.Judgments != null)
                {
                    w.WriteStartObject("judgments");
                    w.WriteNumber("perfect", c.Judgments[0]); w.WriteNumber("good", c.Judgments[1]);
                    w.WriteNumber("ok", c.Judgments[2]); w.WriteNumber("miss", c.Judgments[3]);
                    w.WriteNumber("caught", c.Judgments[4]); w.WriteNumber("catchMiss", c.Judgments[5]);
                    w.WriteEndObject();
                }
                if (c.Accuracy != null) w.WriteString("accuracy", c.Accuracy);
                if (c.IsFailed.HasValue) w.WriteBoolean("isFailed", c.IsFailed.Value);
                if (c.ClientVersion != null) w.WriteString("clientVersion", c.ClientVersion);
                w.WritePropertyName("metadata");
                w.WriteStartObject(); w.WriteNumber("ratio", 1.25); w.WriteString("tag", "adv"); w.WriteEndObject();
                w.WriteEndObject();
                if (c.WrapMode != 0) w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void RtrRoundTrip_MultiAttemptAndInterleavedOtherInputs_Lossless()
        {
            ForAll(
                nameof(RtrRoundTrip_MultiAttemptAndInterleavedOtherInputs_Lossless),
                seedDomain: 401,
                cases: PropertyIterations,
                generate: GenerateRtrCase,
                check: c =>
                {
                    string json = SerializeRtrCase(c);
                    var imported1 = OrtrConverter.ImportRtr(json);
                    if (imported1.Import is null)
                        return new PropertyFailure("MissingImport", "Origin=1 replay missing Import section.");
                    if (imported1.Import.AttemptsDropped != (ulong)(c.Attempts - 1))
                        return new PropertyFailure("AttemptsDroppedMismatch", $"expected {c.Attempts - 1}, got {imported1.Import.AttemptsDropped}");

                    using var ms = new MemoryStream();
                    OrtrPackage.Write(ms, imported1);
                    ms.Position = 0;
                    var read = OrtrPackage.Read(ms);

                    string exportedJson = OrtrConverter.ExportRtr(read.Replay);
                    using var doc = JsonDocument.Parse(exportedJson);
                    var inputsEl = doc.RootElement.GetProperty("inputs");
                    if (inputsEl.GetArrayLength() != c.LastAttemptInputs.Count)
                        return new PropertyFailure("InputCountMismatch", $"expected {c.LastAttemptInputs.Count}, got {inputsEl.GetArrayLength()}");

                    int idx = 0;
                    foreach (var el in inputsEl.EnumerateArray())
                    {
                        var exp = c.LastAttemptInputs[idx];
                        long gotTs = el.GetProperty("timestamp").GetInt64();
                        string gotType = el.GetProperty("type").GetString() ?? "";
                        string gotKey = el.GetProperty("key").GetString() ?? "";
                        string? gotChar = el.TryGetProperty("actualChar", out var ac) && ac.ValueKind == JsonValueKind.String ? ac.GetString() : null;
                        if (gotTs != exp.TimestampMs || gotType != exp.Type || gotKey != exp.Key || gotChar != exp.ActualChar)
                            return new PropertyFailure("InputItemMismatch", $"at[{idx}] expected ({exp.TimestampMs},{exp.Type},{exp.Key},{exp.ActualChar ?? "null"}) got ({gotTs},{gotType},{gotKey},{gotChar ?? "null"})");
                        idx++;
                    }

                    var imported2 = OrtrConverter.ImportRtr(exportedJson);
                    if (imported2.Import!.AttemptsDropped != 0)
                        return new PropertyFailure("SecondImportDropped", $"expected 0 dropped on re-import, got {imported2.Import.AttemptsDropped}");
                    if (imported2.Events.Count != read.Replay.Events.Count || imported2.Import.OtherInputs.Count != read.Replay.Import!.OtherInputs.Count)
                        return new PropertyFailure("ReImportCountMismatch", "Event/OtherInputs count drifted on second import.");
                    return null;
                },
                shrinkCandidates: c => c.Attempts > 1 ? new[] { c with { Attempts = 1, AllInputs = c.LastAttemptInputs } } : Array.Empty<RtrCase>(),
                describe: c => $"wrap={c.WrapMode} attempts={c.Attempts} all={c.AllInputs.Count} last={c.LastAttemptInputs.Count}");
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialRtrJsonChaos_MalformedAndBoundaryInputs_DeterministicErrOrtr()
        {
            string[] targetedBad =
            {
                "", "null", "[]", "123", "{", "{\"inputs\":123}", "{\"inputs\":[null]}",
                "{\"inputs\":[{\"timestamp\":\"bad\",\"type\":\"keydown\",\"key\":\"a\"}]}",
                "{\"inputs\":[{\"timestamp\":1e308,\"type\":\"keydown\",\"key\":\"a\"}]}",
                "{\"inputs\":[{\"timestamp\":9223372036854775808,\"type\":\"freeType\",\"key\":\"Shift\"}]}",
                "{\"inputs\":[{\"timestamp\":9223372036854775808.0,\"type\":\"freeType\",\"key\":\"Shift\"}]}",
                "{\"mods\":123}", "{\"judgments\":[-1,0,0,0,0,0]}", "{\"judgments\":[1,2,3]}",
                "{\"accuracy\":true}", "{\"isFailed\":\"yes\"}",
                "{\"metadata\":" + new string('[', 12) + "1" + new string(']', 12) + "}",
                "{\"metadata\":{\"x\":1e999}}"
            };
            var failures = new List<string>();
            for (int i = 0; i < targetedBad.Length; i++)
            {
                string payload = targetedBad[i];
                var failure = ExpectOrtrError(() => OrtrConverter.ImportRtr(payload), "ERR_ORTR_IMPORT_INVALID");
                if (failure != null)
                    failures.Add($"Targeted bad .rtr[{i}] ('{payload}'): [{failure.Kind}] {failure.Detail}");
            }
            if (failures.Count > 0)
                Assert.Fail(string.Join("\n", failures));
        }

        [Test, CancelAfter(TimeoutBudgetMs)]
        public void AdversarialRtrJsonFuzzing_TruncatedAndMalformed_DeterministicErrOrtr()
        {
            string seedValid = SerializeRtrCase(GenerateRtrCase(CreateRng(0, 402), 0));
            ForAll(
                nameof(AdversarialRtrJsonChaos_MalformedAndBoundaryInputs_DeterministicErrOrtr),
                seedDomain: 402,
                cases: PropertyIterations,
                generate: (rng, i) =>
                {
                    int mode = i % 3;
                    if (mode == 0) return seedValid[..rng.Next(0, Math.Max(1, seedValid.Length - 1))];
                    if (mode == 1)
                    {
                        var chars = seedValid.ToCharArray();
                        chars[rng.Next(chars.Length)] = (char)rng.Next(0, 128);
                        return new string(chars);
                    }
                    return "{\"inputs\":[{\"timestamp\":" + rng.Next(-1000, 1000) + ",\"type\":123}]}";
                },
                check: json =>
                {
                    try
                    {
                        var r = OrtrConverter.ImportRtr(json);
                        OrtrPackage.EncodeReplayCbor(r);
                        return null;
                    }
                    catch (InvalidDataException ex) when (ex.Message.StartsWith("ERR_ORTR_", StringComparison.Ordinal))
                    {
                        return null;
                    }
                    catch (Exception ex) when (ex is not AssertionException)
                    {
                        return new PropertyFailure("Unhandled:" + ex.GetType().Name, ex.Message);
                    }
                },
                shrinkCandidates: s => s.Length > 2 ? new[] { s[..(s.Length / 2)], s[..^1] } : Array.Empty<string>(),
                describe: s => s.Length <= 120 ? s : s[..120] + "...");
        }
    }
}
