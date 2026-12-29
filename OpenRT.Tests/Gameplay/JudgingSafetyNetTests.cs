using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Replay;
using OpenRT.Gameplay.Scoring;
using OpenRT.Storage;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Holds judging rules 0 to 3 to the results they have given so far. Thousands of plays are made up from fixed seeds,
    /// judged, and every result goes into one hash per ruleset; a second hash holds the bytes each replay is written as.
    /// A changed value means that a stored play would now be judged or written differently, which needs a new rules
    /// version, not a new value here, unless that version is still a draft (<c>docs/versions/README.md</c>).
    /// </summary>
    [TestFixture]
    public class JudgingSafetyNetTests
    {
        private const int PlaysPerRuleset = 1500;
        private const long TicksPerMs = 10_000;

        private static readonly int[] Rates = { 500, 750, 900, 1000, 1000, 1000, 1337, 1500, 2000 };
        private static readonly byte[] ChartHash = Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + 3)).ToArray();

        private static readonly Dictionary<ulong, (string Results, string Bytes)> Expected = new()
        {
            [OrtrReplay.RulesetOpenRt] = (
                "dc6eefad559d572010e4307df64521e2b9328e75c5a4163ca102b745999d826e",
                "5c223752f02ce3ed9e6cae34f83c2d0017c09ed7ae608cbcc3dd17fdaba725b2"),
            [OrtrReplay.RulesetRhythmTyper] = (
                "593d9bae3c5063952085e262141322285d7a6f307967bb1444fdcbf7c0c0f421",
                "aac313055e247e9191d19d0542d489d7b8d0742334f07cc4661421cea5328628"),
            [OrtrReplay.RulesetVsrgContinuous] = (
                "b27dd46b4b432269db96c4d2db1dc9f8bc78881fdb11f9a55620784c3a2e8ce0",
                "a07371ddbbc03f6a59cd0e9f785e211313132bebabeef284e3dad9af072742b8"),
            [OrtrReplay.RulesetVsrgTimedOd] = (
                "38df2e1a97c884924387d85808f38c947d1d34f674a420729b0f69a783832a11",
                "8e483e97ed74b13399dbdb0932ae49999dfca54f71c745b8b4ce87c87ee874cb")
        };

        // SplitMix64: its sequence is fixed by its definition, on every system and runtime.
        private sealed class Rng
        {
            private ulong state;

            public Rng(ulong seed) => state = seed;

            private ulong NextBits()
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }

            /// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>, both included.</summary>
            public long Range(long min, long max) => min + (long)(NextBits() % (ulong)(max - min + 1));

            public int Int(int min, int max) => (int)Range(min, max);

            public bool Chance(int percent) => Int(1, 100) <= percent;
        }

        private sealed class Totals
        {
            public long Marvelous, Perfect, Great, Good, Bad, Miss, Mines, Drops, Pauses, Releases;

            public void Add(long marvelous, long perfect, long great, long good, long bad, long miss)
            {
                Marvelous += marvelous;
                Perfect += perfect;
                Great += great;
                Good += good;
                Bad += bad;
                Miss += miss;
            }
        }

        [TestCase(0UL)]
        [TestCase(1UL)]
        [TestCase(2UL)]
        [TestCase(3UL)]
        public void MadeUpPlaysAreJudgedAndWrittenAsBefore(ulong ruleset)
        {
            using var results = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var bytes = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var totals = new Totals();

            for (int play = 0; play < PlaysPerRuleset; play++)
            {
                var rng = new Rng((ruleset + 1UL) * 1_000_003UL + (ulong)play);
                var line = new StringBuilder();
                OrtrReplay replay = ruleset switch
                {
                    OrtrReplay.RulesetOpenRt => TypingPlay(rng, line, totals),
                    OrtrReplay.RulesetRhythmTyper => RhythmTyperPlay(rng, line, totals),
                    _ => LanePlay(rng, ruleset, line, totals)
                };

                AppendStoredRecord(line, replay);
                results.AppendData(Encoding.UTF8.GetBytes(line.ToString()));

                byte[] encoded = OrtrPackage.EncodeReplayCbor(replay);
                bytes.AppendData(encoded);
                using var package = new MemoryStream();
                OrtrPackage.Write(package, replay);
                package.Position = 0;
                byte[] again = OrtrPackage.EncodeReplayCbor(OrtrPackage.Read(package).Replay);
                Assert.That(again, Is.EqualTo(encoded), $"play {play} of ruleset {ruleset} changed when read and written again");
            }

            string resultHash = Convert.ToHexStringLower(results.GetHashAndReset());
            string byteHash = Convert.ToHexStringLower(bytes.GetHashAndReset());
            TestContext.Progress.WriteLine($"[SAFETY] ruleset {ruleset}: results {resultHash} bytes {byteHash}");

            Assert.Multiple(() =>
            {
                Assert.That(resultHash, Is.EqualTo(Expected[ruleset].Results), $"ruleset {ruleset}: judged results");
                Assert.That(byteHash, Is.EqualTo(Expected[ruleset].Bytes), $"ruleset {ruleset}: written bytes");

                // The hashes are worth something only if the plays reach every kind of outcome.
                Assert.That(new[] { totals.Marvelous, totals.Perfect, totals.Great, totals.Good, totals.Bad, totals.Miss }, Has.All.GreaterThan(100));
                Assert.That(totals.Releases, Is.GreaterThan(1000));
                Assert.That(totals.Pauses, Is.GreaterThan(100));
                if (ruleset is OrtrReplay.RulesetVsrgContinuous or OrtrReplay.RulesetVsrgTimedOd)
                {
                    Assert.That(totals.Mines, Is.GreaterThan(100));
                    Assert.That(totals.Drops, Is.GreaterThan(100));
                }
            });
        }

        private static OrtrReplay NewReplay(Rng rng, ulong ruleset)
        {
            var replay = new OrtrReplay
            {
                ChartHash = ChartHash.ToArray(),
                GameVersion = "0.1.0",
                Ruleset = ruleset,
                RulesVersion = 1,
                RatePermille = (ulong)Rates[rng.Int(0, Rates.Length - 1)],
                AudioOffsetMs = rng.Int(-120, 120),
                VisualOffsetMs = rng.Int(-50, 50),
                ReleaseOffsetMs = rng.Int(-100, 100),
                PlayedAtUnixSeconds = (ulong)rng.Range(1_700_000_000, 1_900_000_000)
            };
            if (rng.Chance(50)) replay.Player = "Mira";
            if (rng.Chance(50)) replay.ChartName = "Expert";
            if (rng.Chance(20)) replay.MapId = "map-" + rng.Int(1, 999).ToString(CultureInfo.InvariantCulture);
            if (rng.Chance(20)) replay.ChartId = "chart-" + rng.Int(1, 999).ToString(CultureInfo.InvariantCulture);
            if (rng.Chance(30)) replay.StoryboardVisuals = rng.Chance(50);

            // Keys no version of this ruleset defines must be written back as they were.
            if (rng.Chance(10)) replay.UnknownTopKeys[25] = new byte[] { 0x18, 0x2A };
            if (rng.Chance(10)) replay.UnknownTopKeys[26] = new byte[] { 0x07 };
            if (rng.Chance(10)) replay.UnknownTopKeys[40] = new byte[] { 0x61, 0x78 };
            return replay;
        }

        private static long Jitter(Rng rng)
        {
            int spread = rng.Int(1, 100) switch
            {
                <= 35 => 22,
                <= 60 => 60,
                <= 80 => 130,
                <= 95 => 220,
                _ => 700
            };
            return rng.Range(-spread * TicksPerMs, spread * TicksPerMs);
        }

        // Random errors almost never land on the edge of a window, so some are put on its last tick and some one past it.
        private static long ErrorTicks(Rng rng, long rate, long[]? windows)
        {
            if (windows != null && rng.Chance(20))
            {
                long error = windows[rng.Int(0, windows.Length - 1)] + rng.Int(0, 1);
                return rng.Chance(50) ? error : -error;
            }
            return Jitter(rng) * rate / 1000;
        }

        // Presses and releases for one note. Errors and offsets are real milliseconds, so they stretch with the speed.
        private static void PlayNote(
            Rng rng, List<OrtrEvent> events, OrtrReplay replay, byte key, long start, long end, bool isHold, long[]? releaseWindows = null)
        {
            long rate = (long)replay.RatePermille;
            long pressShift = replay.AudioOffsetMs * rate * 10;
            long releaseShift = (replay.AudioOffsetMs + replay.ReleaseOffsetMs) * rate * 10;
            long Real(long ticks) => ticks * rate / 1000;

            long press = start + pressShift + ErrorTicks(rng, rate, replay.WindowsTicks);
            events.Add(new OrtrEvent(press, key, OrtrEventKind.Press));
            if (!isHold)
            {
                events.Add(new OrtrEvent(press + rng.Range(5, 120) * TicksPerMs, key, OrtrEventKind.Release));
                return;
            }

            long release = Math.Max(press + 1, end + releaseShift + ErrorTicks(rng, rate, releaseWindows));
            int way = rng.Int(1, 100);
            if (way <= 20)
            {
                // Let go early and stay up.
                release = press + rng.Range(1, Math.Max(2, end - start));
            }
            else if (way <= 45)
            {
                // Break the hold, and press it again.
                long up = press + rng.Range(1, Math.Max(2, (end - start) * 3 / 4));
                long down = up + Real(rng.Range(1, 260) * TicksPerMs);
                events.Add(new OrtrEvent(up, key, OrtrEventKind.Release));
                events.Add(new OrtrEvent(down, key, OrtrEventKind.Press));
                release = Math.Max(down + 1, release);
            }
            else if (way <= 50)
            {
                release = end + rng.Range(200, 900) * TicksPerMs;
            }
            events.Add(new OrtrEvent(release, key, OrtrEventKind.Release));
        }

        private static void AddPauses(Rng rng, OrtrReplay replay, Totals totals)
        {
            var events = replay.Events;
            if (events.Count == 0 || !rng.Chance(35)) return;

            int next = rng.Int(0, events.Count - 1);
            long lastTime = long.MinValue;
            for (int i = rng.Int(1, 3); i > 0 && next < events.Count; i--)
            {
                int start = next;
                int end = Math.Min(events.Count, start + rng.Int(0, 4));
                long time = Math.Max(lastTime, events[start].TimeTicks);

                // Events recorded while paused never precede the pause.
                if (end > start && time > events[start].TimeTicks) break;
                replay.Pauses.Add(new OrtrPause(time, (ulong)rng.Int(0, 5000), start, end));
                totals.Pauses++;
                lastTime = time;
                next = end + rng.Int(1, 12);
            }
        }

        private static OrtrReplay TypingPlay(Rng rng, StringBuilder line, Totals totals)
        {
            OrtrReplay replay = NewReplay(rng, OrtrReplay.RulesetOpenRt);
            long rate = (long)replay.RatePermille;

            if (rng.Chance(70))
            {
                var w = JudgeLevels.WindowsOf(rng.Int(JudgeLevels.Min, JudgeLevels.Max));
                double speed = rate / 1000.0;
                var ticks = TickJudgeWindows.FromMilliseconds(
                    w.Marvelous * speed, w.Perfect * speed, w.Great * speed, w.Good * speed, w.Bad * speed, w.Bad * speed);
                replay.WindowsTicks = new[] { ticks.Marvelous, ticks.Perfect, ticks.Great, ticks.Good, ticks.Bad, ticks.Miss };
            }
            else
            {
                var windows = new long[6];
                long at = 0;
                for (int i = 0; i < 6; i++)
                {
                    at += rng.Range(0, 60 * TicksPerMs);
                    windows[i] = at;
                }
                replay.WindowsTicks = windows;
            }

            // A few keys, so that notes on one key crowd each other.
            var keys = Enumerable.Range(0, rng.Int(2, 8)).Select(_ => (byte)rng.Int(0, 40)).ToArray();
            var chart = new OrtmChart();
            var events = new List<OrtrEvent>();
            long time = rng.Range(-500, 1500) * TicksPerMs;
            for (int i = rng.Int(4, 40); i > 0; i--)
            {
                if (!rng.Chance(12)) time += rng.Range(20, 450) * TicksPerMs + rng.Range(0, TicksPerMs);
                byte key = keys[rng.Int(0, keys.Length - 1)];
                var kind = (OrtmNoteKind)(rng.Chance(30) ? 1 : new[] { 0, 0, 0, 2, 3 }[rng.Int(0, 4)]);
                long length = kind == OrtmNoteKind.Hold ? rng.Range(0, 1500) * TicksPerMs : 0;
                var flags = kind == OrtmNoteKind.Hold ? (OrtmHoldFlags)rng.Int(0, 3) : OrtmHoldFlags.None;
                chart.Notes.Add(new OrtmNote(time, key, kind, length, flags));
                if (rng.Chance(93))
                    PlayNote(rng, events, replay, key, time, time + length, kind == OrtmNoteKind.Hold);
                if (rng.Chance(10))
                {
                    long ghost = time + rng.Range(-300, 300) * TicksPerMs;
                    byte other = (byte)rng.Int(0, 40);
                    events.Add(new OrtrEvent(ghost, other, OrtrEventKind.Press));
                    events.Add(new OrtrEvent(ghost + rng.Range(5, 90) * TicksPerMs, other, OrtrEventKind.Release));
                }
            }

            var typing = new List<OrtrTypingInput>();
            if (rng.Chance(40))
            {
                long sectionStart = rng.Range(0, 4000) * TicksPerMs;
                for (int s = rng.Int(1, 3); s > 0; s--)
                {
                    const string letters = "abc xyz,é";
                    var text = new StringBuilder();
                    for (int c = rng.Int(1, 8); c > 0; c--) text.Append(letters[rng.Int(0, letters.Length - 1)]);
                    long length = rng.Range(300, 3000) * TicksPerMs;
                    chart.TypingSections.Add(new OrtmTypingSection(sectionStart, length, text.ToString()));

                    long at = sectionStart + rng.Range(-200, 400) * TicksPerMs;
                    foreach (char c in text.ToString())
                    {
                        if (rng.Chance(8)) break;
                        if (rng.Chance(10))
                        {
                            typing.Add(new OrtrTypingInput(at, OrtrTypingKind.Char, 'q'));
                            typing.Add(new OrtrTypingInput(at + TicksPerMs, OrtrTypingKind.Backspace));
                        }
                        typing.Add(new OrtrTypingInput(at + 2 * TicksPerMs, OrtrTypingKind.Char, c));
                        at += rng.Range(20, 300) * TicksPerMs;
                    }
                    if (rng.Chance(30)) typing.Add(new OrtrTypingInput(at + rng.Range(0, 1500) * TicksPerMs, OrtrTypingKind.FreeToggle));
                    sectionStart += rng.Range(200, 3500) * TicksPerMs;
                }
            }

            replay.Events = events.OrderBy(e => e.TimeTicks).ToList();
            replay.Typing = typing.OrderBy(t => t.TimeTicks).ToList();
            AddPauses(rng, replay, totals);
            replay.Results = new OrtrResults { Counts = new ulong[6], Score = (ulong)rng.Int(0, 9999) };
            totals.Releases += replay.Events.Count(e => e.Kind == OrtrEventKind.Release);

            TickJudgeSummary summary = OrtrPackage.Rejudge(replay, chart).Summary;
            totals.Add(summary.Marvelous, summary.Perfect, summary.Great, summary.Good, summary.Bad, summary.Miss);
            line.Append(CultureInfo.InvariantCulture,
                $"{summary.Marvelous},{summary.Perfect},{summary.Great},{summary.Good},{summary.Bad},{summary.Miss},{summary.Score},{summary.AccuracyE5},{summary.MaxCombo};");

            var player = new ReplayPlayer(replay);
            line.Append(CultureInfo.InvariantCulture, $"{player.Windows};");
            return replay;
        }

        private static OrtrReplay RhythmTyperPlay(Rng rng, StringBuilder line, Totals totals)
        {
            OrtrReplay replay = NewReplay(rng, OrtrReplay.RulesetRhythmTyper);
            var events = new List<OrtrEvent>();
            long time = rng.Range(0, 2000) * TicksPerMs;
            for (int i = rng.Int(2, 20); i > 0; i--)
            {
                time += rng.Range(30, 400) * TicksPerMs;
                byte key = (byte)rng.Int(0, 40);
                bool hold = rng.Chance(30);
                PlayNote(rng, events, replay, key, time, time + rng.Range(50, 900) * TicksPerMs, hold);
            }
            replay.Events = events.OrderBy(e => e.TimeTicks).ToList();
            AddPauses(rng, replay, totals);
            totals.Releases += replay.Events.Count(e => e.Kind == OrtrEventKind.Release);

            var counts = new ulong[6];
            for (int i = 0; i < 6; i++) counts[i] = (ulong)rng.Int(0, i == 5 ? 30 : 200);
            if (rng.Chance(85))
            {
                replay.Results = new OrtrResults
                {
                    Counts = counts,
                    Score = (ulong)rng.Range(0, 2_000_000),
                    Accuracy = rng.Chance(30) ? 0UL : (ulong)rng.Range(1, 10_000_000),
                    MaxCombo = (ulong)rng.Int(0, 900)
                };
                totals.Add((long)counts[0], (long)counts[1], (long)counts[2], (long)counts[3], (long)counts[4], (long)counts[5]);
            }
            if (rng.Chance(50))
            {
                replay.Origin = OrtrReplay.OriginRhythmTyper;
                replay.Import = new OrtrImport
                {
                    Accuracy = "98.5",
                    AttemptsDropped = (ulong)rng.Int(0, 3),
                    OtherInputs = new List<OrtrOtherInput> { new(rng.Int(0, 40), rng.Range(-50, 5000), "freeType", "a", "a") }
                };
            }

            var refusal = Assert.Throws<NotSupportedException>(() => OrtrPackage.Rejudge(replay, new OrtmChart()));
            line.Append(refusal!.Message.StartsWith("ERR_ORTR_RULESET_UNSUPPORTED", StringComparison.Ordinal) ? "refused;" : "other;");
            return replay;
        }

        private static OrtrReplay LanePlay(Rng rng, ulong ruleset, StringBuilder line, Totals totals)
        {
            OrtrReplay replay = NewReplay(rng, ruleset);
            replay.MajorVersion = 2;
            int keyCount = rng.Chance(80) ? rng.Int(4, 8) : rng.Int(1, 18);
            ulong scratchMask = rng.Chance(20) ? 1UL << rng.Int(0, keyCount - 1) : 0UL;
            replay.KeyCount = keyCount;
            replay.ScratchMask = scratchMask == 0UL ? null : scratchMask;

            var chart = new OrtmChart { Mode = GameMode.Vsrg, KeyCount = keyCount, ScratchMask = scratchMask };
            chart.OverallDifficulty = rng.Int(0, 100) / 10.0;
            if (rng.Chance(15)) replay.Mods.Add("mirror");
            if (rng.Chance(8)) replay.Mods.Add("no-ln");
            if (rng.Chance(8)) replay.Mods.Add("no-mines");
            if (rng.Chance(8)) replay.Mods.Add("random=" + rng.Int(1, 100_000).ToString(CultureInfo.InvariantCulture));
            double od = chart.OverallDifficulty;
            if (ruleset == OrtrReplay.RulesetVsrgTimedOd && rng.Chance(25))
            {
                od = rng.Int(0, 10);
                replay.Mods.Add("od-override=" + od.ToString(CultureInfo.InvariantCulture));
            }

            long[]? releaseWindows = null;
            if (rng.Chance(80))
            {
                int level = rng.Int(JudgeLevels.Min, JudgeLevels.Max);
                double scale = rng.Chance(20) ? rng.Int(50, 200) / 100.0 : 1.0;
                var config = new VsrgJudgeConfig(keyCount, scratchMask, (int)replay.RatePermille, od, level, scale);
                TickJudgeWindows w = ruleset == OrtrReplay.RulesetVsrgTimedOd
                    ? VsrgTimedOdRuleset.ComputeWindows(config)
                    : VsrgContinuousRuleset.ComputeWindows(config);
                replay.WindowsTicks = new[] { w.Marvelous, w.Perfect, w.Great, w.Good, w.Bad, w.Miss };
                if (ruleset == OrtrReplay.RulesetVsrgTimedOd)
                {
                    TickJudgeWindows r = VsrgTimedOdRuleset.ComputeReleaseWindows(config);
                    releaseWindows = new[] { r.Marvelous, r.Perfect, r.Great, r.Good, r.Bad, r.Miss };
                }
            }

            var events = new List<OrtrEvent>();
            var freeAt = new long[keyCount];
            long time = rng.Range(-500, 1500) * TicksPerMs;
            for (int i = rng.Int(4, 60); i > 0; i--)
            {
                if (!rng.Chance(20)) time += rng.Range(15, 300) * TicksPerMs + rng.Range(0, TicksPerMs);
                byte column = (byte)rng.Int(0, keyCount - 1);
                if (time < freeAt[column]) continue;

                int pick = rng.Int(1, 100);
                OrtmNoteKind kind = pick <= 50 ? OrtmNoteKind.Tap
                    : pick <= 80 ? OrtmNoteKind.Hold
                    : pick <= 92 ? OrtmNoteKind.Mine
                    : pick <= 96 ? OrtmNoteKind.Catch
                    : OrtmNoteKind.Typing;
                long length = kind == OrtmNoteKind.Hold ? rng.Range(0, 1200) * TicksPerMs : 0;
                chart.Notes.Add(new OrtmNote(time, column, kind, length));
                freeAt[column] = time + length + 1;

                if (rng.Chance(kind == OrtmNoteKind.Mine ? 45 : 93))
                    PlayNote(rng, events, replay, column, time, time + length, kind == OrtmNoteKind.Hold, releaseWindows);
            }

            replay.Events = events.OrderBy(e => e.TimeTicks).ToList();
            AddPauses(rng, replay, totals);
            replay.Results = new OrtrResults { Counts = new ulong[6], Score = (ulong)rng.Int(0, 9999) };
            totals.Releases += replay.Events.Count(e => e.Kind == OrtrEventKind.Release);

            VsrgJudgeSummary summary = OrtrPackage.RejudgeVsrg(replay, chart).Summary;
            totals.Add(summary.Marvelous, summary.Perfect, summary.Great, summary.Good, summary.Bad, summary.Miss);
            totals.Mines += summary.MineHits;
            totals.Drops += summary.HoldDrops;
            AppendLaneSummary(line, summary);

            // The same play under a level the caller forces, which is how a stored J4 score is worked out.
            var entries = chart.Notes
                .Select((n, index) => new VsrgNoteEntry(index, n.Key, KindOf(n.Kind), n.StartTicks, n.EndTicks))
                .ToArray();
            AppendLaneSummary(line, OrtrPackage.RejudgeVsrgCore(replay, entries, chart.OverallDifficulty, null, JudgeLevels.Standard).Summary);

            var player = new ReplayPlayer(replay);
            line.Append(CultureInfo.InvariantCulture, $"{player.Windows};");
            return replay;
        }

        private static NoteType KindOf(OrtmNoteKind kind) => kind switch
        {
            OrtmNoteKind.Hold => NoteType.Hold,
            OrtmNoteKind.Catch => NoteType.Catch,
            OrtmNoteKind.Typing => NoteType.Typing,
            OrtmNoteKind.Mine => NoteType.Mine,
            _ => NoteType.Tap
        };

        private static void AppendLaneSummary(StringBuilder line, VsrgJudgeSummary s)
        {
            line.Append(CultureInfo.InvariantCulture,
                $"{s.Score},{s.AccuracyE5},{s.Combo},{s.MaxCombo},{s.Marvelous},{s.Perfect},{s.Great},{s.Good},{s.Bad},{s.Miss},");
            line.Append(CultureInfo.InvariantCulture,
                $"{s.MineHits},{s.HoldDrops},{s.TotalJudged},{s.MeanErrorMs:F6},{s.UnstableRate:F6};");
            foreach (var e in s.Events)
            {
                line.Append(CultureInfo.InvariantCulture,
                    $"{e.NoteIndex}:{e.Column}:{(int)e.Judgement}:{e.ErrorTicks}:{(e.IsRelease ? 1 : 0)}:{(e.IsMineHit ? 1 : 0)}:{e.ChartTicks} ");
            }
        }

        // What the library keeps for a replay whose chart is not there.
        private static void AppendStoredRecord(StringBuilder line, OrtrReplay replay)
        {
            PlayRecord r = PlayEvaluator.Evaluate(replay, "Replays/made-up.ortr", new string('0', 64), 0, 0);
            line.Append(CultureInfo.InvariantCulture,
                $"{(int)r.Mode},{r.KeyCount},{r.ScratchMask},{r.Ruleset},{r.RulesVersion},{r.Score},{r.AccuracyE5},{r.MaxCombo},{r.Grade},");
            // A play without its chart has no R7 result. The line keeps the place of three columns that repeated the stored
            // results of a play made at Judge 4, so that the hash stays what it was.
            bool j4 = r.JudgeLevel == JudgeLevels.Standard && replay.Results != null;
            Assert.That(r.R7Version, Is.Zero);
            line.Append(CultureInfo.InvariantCulture,
                $"{r.Marvelous},{r.Perfect},{r.Great},{r.Good},{r.Bad},{r.Miss},{r.JudgeLevel},{r.OdOverride},{(j4 ? r.Score : 0)},{(j4 ? r.AccuracyE5 : 0)},{(j4 ? r.Grade : "")}\n");
        }
    }
}
