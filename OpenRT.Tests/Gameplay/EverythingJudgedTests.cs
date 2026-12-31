using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// Whether the judges know when a play is over. Small random plays are stopped at a random moment and then ended in every
    /// way a player still could: where the judge says that everything is judged none of them may change the result, and where
    /// it says that something is open one of them must.
    /// </summary>
    [TestFixture]
    public class EverythingJudgedTests
    {
        private const long Ms = 10_000;
        private const int Cases = 4000;

        private enum Do { Press, Release, Pause, Resume, Type }

        private readonly record struct Act(Do What, long Ticks, byte Key = 0)
        {
            public override string ToString() => $"{What}{(What is Do.Press or Do.Release ? $" {Key}" : "")} @{Ticks / (double)Ms}";
        }

        private sealed record Note(NoteType Type, byte Key, long Start, long End);

        // What a play is judged by, whatever the rules: it starts anew for every way to end it.
        private interface IPlay
        {
            void Give(Act act);

            bool Over(long ticks);

            object Result();
        }

        private sealed class Lanes : IPlay
        {
            private readonly IVsrgJudgeSession session;

            public Lanes(Setup setup, ulong ruleset)
            {
                Assert.That(VsrgRulesetRegistry.TryGet(ruleset, out var rules), Is.True);
                session = rules.CreateSession(
                    setup.Notes.Select((note, i) => new VsrgNoteEntry(i, note.Key, note.Type, note.Start, note.End)).ToArray(),
                    new VsrgJudgeConfig(2, ratePermille: setup.Rate, overallDifficulty: 8.0, pressOffsetTicks: setup.PressOffset, releaseOffsetTicks: setup.ReleaseOffset));
            }

            public void Give(Act act)
            {
                switch (act.What)
                {
                    case Do.Press: session.Press(act.Key, act.Ticks); break;
                    case Do.Release: session.Release(act.Key, act.Ticks); break;
                    case Do.Pause: session.Pause(act.Ticks); break;
                    case Do.Resume: session.Resume(act.Ticks); break;
                }
            }

            public bool Over(long ticks)
            {
                session.AdvanceTo(ticks);
                return session.EverythingJudged(ticks);
            }

            public object Result()
            {
                var end = session.Finish();
                return (end.Score, end.AccuracyE5, end.MaxCombo, (end.Marvelous, end.Perfect, end.Great, end.Good, end.Bad, end.Miss), end.MineHits, end.HoldDrops);
            }
        }

        private sealed class Keyboard : IPlay
        {
            private readonly TickJudge judge;
            private readonly Setup setup;
            private bool paused;
            private long pausedAt;

            public Keyboard(Setup setup, bool rhythmJudge)
            {
                this.setup = setup;
                judge = new TickJudge(
                    setup.Notes.Select(note => new TickJudgeNote(note.Start, note.End, note.Key, note.Type == NoteType.Hold)).ToArray(),
                    setup.Section is { } at ? new[] { new TickJudgeTypingSection(at, at + 300 * Ms, "ab") } : Array.Empty<TickJudgeTypingSection>(),
                    rhythmJudge ? RhythmJudgeRules.PressWindows(7, setup.Rate) : TickJudgeWindows.FromMilliseconds(20, 50, 80, 110, 140, 180),
                    setup.Rate)
                {
                    RhythmJudge = rhythmJudge ? new RhythmJudgeTickRules(7, RhythmJudgeRules.ReleaseWindows(7, setup.Rate)) : null,
                    ReleaseOffsetTicks = setup.ReleaseOffset
                };
            }

            public void Give(Act act)
            {
                long judged = act.Ticks - setup.PressOffset;
                switch (act.What)
                {
                    case Do.Press when paused: break;
                    case Do.Press: judge.ProcessPress(judged, act.Key); break;
                    case Do.Release: judge.ProcessRelease(judged, judged - setup.ReleaseOffset, act.Key, paused, pausedAt); break;
                    case Do.Pause: (paused, pausedAt) = (true, judged); break;
                    case Do.Resume: paused = false; break;
                    case Do.Type:
                        judge.ProcessTypingBackspace(judged);
                        judge.ProcessTypingBackspace(judged);
                        judge.ProcessTypingChar(judged, 'a');
                        judge.ProcessTypingChar(judged, 'b');
                        break;
                }
            }

            public bool Over(long ticks)
            {
                judge.AdvanceTo(ticks - setup.PressOffset);
                return judge.EverythingJudged(ticks - setup.PressOffset);
            }

            public object Result()
            {
                judge.DrainRemaining();
                return judge.GetSummary();
            }
        }

        private sealed record Setup(IReadOnlyList<Note> Notes, long? Section, int Rate, long PressOffset, long ReleaseOffset, IReadOnlyList<Act> Played, long Stop, bool Paused)
        {
            public override string ToString() =>
                $"{string.Join(", ", Notes.Select(n => $"{n.Type} {n.Key} {n.Start / (double)Ms}..{n.End / (double)Ms}"))}, text at {Section / (double)Ms}, rate {Rate}, "
                + $"offsets {PressOffset / Ms} and {ReleaseOffset / Ms}: {string.Join(", ", Played)}, stopped at {Stop / (double)Ms}{(Paused ? " in a pause" : "")}";
        }

        private static Setup Make(Random random, bool lanes)
        {
            long At(int from, int to) => random.Next(from * 10, to * 10) * (Ms / 10);
            var notes = new List<Note>();
            NoteType[] types = lanes
                ? new[] { NoteType.Tap, NoteType.Tap, NoteType.Hold, NoteType.Hold, NoteType.Mine, NoteType.Roll, NoteType.Roll }
                : new[] { NoteType.Tap, NoteType.Tap, NoteType.Hold, NoteType.Hold };
            int rate = random.Next(2) == 0 ? 1000 : 1500;
            // One key's notes follow each other.
            for (byte key = 0; key < 2; key++)
            {
                long next = At(200, 500);
                for (int left = random.Next(key == 0 ? 1 : 0, 3); left > 0; left--)
                {
                    var type = types[random.Next(types.Length)];
                    // A roll can need more presses than its head.
                    long end = type.HasLength() ? next + At(40, type == NoteType.Roll ? 1500 : 600) : next;
                    notes.Add(new Note(type, key, next, end));
                    next = end + At(60, 400);
                }
            }
            notes = notes.OrderBy(note => note.Start).ToList();
            int[] offsets = { -120, 0, 0, 90, 400 };
            long press = offsets[random.Next(offsets.Length)] * Ms, release = offsets[random.Next(4)] * Ms;
            long? section = !lanes && random.Next(4) == 0 ? notes.Max(note => note.End) + At(100, 400) : null;

            var played = new List<Act>();
            foreach (var note in notes)
            {
                if (note.Type == NoteType.Mine || random.Next(6) == 0) continue;
                int spread = random.Next(3) == 0 ? 200 : 40;
                long down = note.Start + press + At(-spread, spread);
                played.Add(new Act(Do.Press, down, note.Key));
                if (note.Type == NoteType.Roll)
                {
                    // Pressed again and again, up to its end or not that far.
                    played.Add(new Act(Do.Release, down + Ms, note.Key));
                    foreach (Act act in Rolling(note.Key, down + 300 * Ms, random.Next(3) == 0 ? At(0, 1500) + down : note.End + press))
                        played.Add(act);
                    continue;
                }
                if (random.Next(6) == 0) continue;
                played.Add(new Act(Do.Release, Math.Max(down + Ms, note.End + press + release + At(-2 * spread, 2 * spread)), note.Key));
            }
            if (section is { } text && random.Next(2) == 0) played.Add(new Act(Do.Type, text + press + At(0, 300)));

            // Near something of the last notes, where the windows close.
            var last = notes[^Math.Min(notes.Count, random.Next(1, 3))];
            long stop = Math.Max(0, (random.Next(3) == 0 ? last.Start : last.End) + press + (random.Next(2) == 0 ? release : 0) + At(-250, 350));
            var given = played.OrderBy(act => act.Ticks).TakeWhile(act => act.Ticks <= stop).ToList();
            bool paused = random.Next(4) == 0;
            if (paused)
            {
                given.Add(new Act(Do.Pause, stop));
                for (byte key = 0; key < 2; key++)
                {
                    if (random.Next(2) == 0) given.Add(new Act(Do.Release, stop, key));
                }
                // The player has gone on since, and may press again.
                if (random.Next(2) == 0)
                {
                    given.Add(new Act(Do.Resume, stop));
                    stop += At(0, 250);
                    paused = false;
                }
            }
            return new Setup(notes, section, rate, press, release, given, stop, paused);
        }

        // A key pressed every 300 ms of the chart, which keeps a roll alive at every speed here.
        private static IEnumerable<Act> Rolling(byte key, long from, long to)
        {
            for (long at = from; at <= to; at += 300 * Ms)
            {
                yield return new Act(Do.Press, at, key);
                yield return new Act(Do.Release, at + Ms, key);
            }
        }

        // Everything a player can still do that could matter: each key let go and pressed again, now or when something is due,
        // with a pause before it or without.
        private static IEnumerable<IReadOnlyList<Act>> Ways(Setup setup)
        {
            var due = new SortedSet<long> { setup.Stop };
            void Due(long ticks)
            {
                if (ticks > setup.Stop) due.Add(ticks);
            }
            foreach (var note in setup.Notes)
            {
                Due(note.Start + setup.PressOffset);
                Due(note.End + setup.PressOffset);
                Due(note.End + setup.PressOffset + setup.ReleaseOffset);
                Due(note.End + setup.PressOffset + setup.ReleaseOffset + 1000 * Ms);
            }
            var start = setup.Paused ? new[] { new Act(Do.Resume, setup.Stop) } : Array.Empty<Act>();
            foreach (long at in due)
            {
                if (setup.Section is { } text) yield return start.Append(new Act(Do.Type, Math.Max(at, text + setup.PressOffset))).ToArray();
                for (byte key = 0; key < 2; key++)
                {
                    var release = new Act(Do.Release, at, key);
                    yield return start.Append(release).ToArray();
                    if (setup.Paused) yield return new[] { new Act(Do.Release, setup.Stop, key), start[0] };
                    var pausing = start.Concat(new[] { new Act(Do.Pause, at), release, new Act(Do.Resume, at) }).ToArray();
                    yield return pausing;
                    if (setup.Notes.Any(note => note.Type == NoteType.Roll && note.Key == key))
                        yield return start.Append(release).Concat(Rolling(key, at, setup.Notes.Max(note => note.End) + setup.PressOffset)).ToArray();
                    foreach (long again in due)
                    {
                        if (again < at) continue;
                        var press = new Act(Do.Press, again, key);
                        yield return start.Append(release).Append(press).ToArray();
                        // The first press can take a hold up again, and only the second one is for the note.
                        yield return start.Append(release).Append(press).Append(release with { Ticks = again }).Append(press).ToArray();
                        // Let go in a pause, where the time is that of the press clock.
                        yield return start.Append(release).Append(press)
                            .Concat(new[] { new Act(Do.Pause, again), release with { Ticks = again }, new Act(Do.Resume, again) }).ToArray();
                        foreach (long end in due)
                        {
                            if (end < again) continue;
                            yield return start.Append(release).Append(press).Append(new Act(Do.Release, end, key)).ToArray();
                            yield return pausing.Append(press).Append(new Act(Do.Release, end, key)).ToArray();
                        }
                    }
                }
            }
        }

        // A roll that is kept and has not ended still adds to the combo under these rules. A judge may then call the play open
        // although nothing changes it, but never the other way round.
        private static bool MayStayOpen(Setup setup) =>
            setup.Notes.Any(note => note.Type == NoteType.Roll && note.End + setup.PressOffset >= setup.Stop);

        private static void Check(bool lanes, Func<Setup, IPlay> start, Func<Setup, bool>? mayStayOpen = null)
        {
            var random = new Random(2026_1227);
            int over = 0, open = 0;
            for (int i = 0; i < Cases; i++)
            {
                var setup = Make(random, lanes);
                IPlay Played()
                {
                    var play = start(setup);
                    foreach (var act in setup.Played) play.Give(act);
                    return play;
                }

                bool said = Played().Over(setup.Stop);
                object left = Played().Result();
                var change = Ways(setup).Select(way =>
                {
                    var play = Played();
                    foreach (var act in way) play.Give(act);
                    return (Way: way, Result: play.Result());
                }).FirstOrDefault(end => !end.Result.Equals(left));

                if (said) over++;
                else open++;
                if (said && change.Way != null)
                    Assert.Fail($"Case {i} is said to be over, but {string.Join(", ", change.Way)} makes {change.Result} of {left}. {setup}");
                if (!said && change.Way == null && mayStayOpen?.Invoke(setup) != true)
                    Assert.Fail($"Case {i} is said to be open, but nothing changes {left}. {setup}");
            }
            TestContext.Out.WriteLine($"{over} plays over, {open} open");
            Assert.That(Math.Min(over, open), Is.GreaterThan(Cases / 10), "the cases hold enough plays of both kinds");
        }

        [TestCase(OrtrReplay.RulesetVsrgContinuous)]
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void InManiaAPlayIsOverExactlyWhenNothingChangesItAnyMore(ulong ruleset) => Check(lanes: true, setup => new Lanes(setup, ruleset),
            ruleset == OrtrReplay.RulesetVsrgContinuous ? null : MayStayOpen);

        // A roll from 1 to 1.8 s, whose head is pressed on time.
        [TestCase(OrtrReplay.RulesetVsrgTimedOd)]
        [TestCase(OrtrReplay.RulesetRhythmJudgeLanes)]
        public void APlayIsOverOnceItsLastRollNeedsNoMorePresses(ulong ruleset)
        {
            Assert.That(VsrgRulesetRegistry.TryGet(ruleset, out var rules), Is.True);
            var session = rules.CreateSession(new[] { new VsrgNoteEntry(0, 0, NoteType.Roll, 1000 * Ms, 1800 * Ms) }, new VsrgJudgeConfig(1, overallDifficulty: 8.0));

            bool OverAt(long ticks)
            {
                session.AdvanceTo(ticks);
                return session.EverythingJudged(ticks);
            }

            session.Press(0, 1000 * Ms);
            session.Release(0, 1010 * Ms);
            Assert.That(OverAt(1100 * Ms), Is.False, "it is dropped at 1.5 s unless it is pressed again");
            session.Press(0, 1290 * Ms);
            Assert.That(OverAt(1295 * Ms), Is.False, "10 ms short of the end");
            session.Release(0, 1296 * Ms);
            session.Press(0, 1300 * Ms);
            Assert.That(OverAt(1300 * Ms), Is.True, "alive up to its end, whatever the player does");
        }

        [Test]
        public void InRhythmTyperAPlayIsOverExactlyWhenNothingChangesItAnyMore([Values] bool rhythmJudge) =>
            Check(lanes: false, setup => new Keyboard(setup, rhythmJudge));
    }
}
