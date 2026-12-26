using System.Globalization;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Judge.CaseMaking
{
    /// <summary>
    /// Made-up charts and plays from a seed. Case <c>i</c> follows from the seed and <c>i</c> alone, so a longer run starts with
    /// the cases of a shorter one. The cases go round the kinds of play in turn; within a kind, the modes, levels, speeds,
    /// chart mods and offsets are each dealt like a shuffled deck, so that none comes up more than once more than another.
    /// </summary>
    internal static class SeededCases
    {
        public enum Kind
        {
            Perfect,
            Person,
            Wild,
            Edges,
            Retake,
            Pause,
            Typing,
            FreeTyping
        }

        private enum Deck : ulong
        {
            Mode,
            Level,
            Speed,
            Mods,
            Offsets,
            Contents
        }

        private sealed record Mode(string Name, int Lanes, ulong ScratchMask)
        {
            public bool IsRhythmTyper => Lanes == 0;
        }

        private static readonly Mode RhythmTyperMode = new("RhythmTyper", 0, 0);

        private static readonly Mode[] Modes =
        {
            new("4K", 4, 0), new("5K", 5, 0), new("6K", 6, 0), new("7K", 7, 0), new("8K", 8, 0), new("9K", 9, 0),
            new("7K+1", 8, 1), RhythmTyperMode
        };

        private static readonly string[][] ModSets =
        {
            System.Array.Empty<string>(), System.Array.Empty<string>(), new[] { "mirror" }, new[] { "random=" }, new[] { "no-ln" },
            new[] { "no-mines" }, new[] { "random=", "mirror" }, new[] { "no-ln", "no-mines" }
        };

        private static readonly string[] Texts = { "abc", "to be", "Hi, there!", "rhythm", "na\u00efve", "\u00e9", "a b" };

        private const int SpeedSteps = 10;
        private const long SpeedStep = 230;
        private const long SlowestPermille = 700;

        public static int Kinds => Enum.GetValues<Kind>().Length;

        public static CaseFiles Make(ulong seed, int index)
        {
            var kind = (Kind)(index % Kinds);
            int turn = index / Kinds;
            var random = CaseRandom.Of(seed, (ulong)Deck.Contents, (ulong)index);

            Mode mode = kind is Kind.Typing or Kind.FreeTyping
                ? RhythmTyperMode
                : Modes[Dealt(seed, Deck.Mode, kind, turn, Modes.Length)];
            var play = mode.IsRhythmTyper
                ? CaseBuilder.RhythmTyper(FourKeys(ref random))
                : CaseBuilder.Mania(mode.Lanes, mode.ScratchMask);

            play.Level = RhythmJudgeRules.MinLevel + Dealt(seed, Deck.Level, kind, turn, RhythmJudgeRules.MaxLevel);
            play.RatePermille = (int)(SlowestPermille + (Dealt(seed, Deck.Speed, kind, turn, SpeedSteps) * SpeedStep)
                + random.Between(0, SpeedStep));
            switch (Dealt(seed, Deck.Offsets, kind, turn, 4))
            {
                case 1:
                    play.AudioOffsetMs = (int)random.Between(-40, 40);
                    break;
                case 2:
                    play.AudioOffsetMs = (int)random.Between(-40, 40);
                    play.ReleaseOffsetMs = (int)random.Between(-30, 30);
                    break;
                case 3:
                    play.ReleaseOffsetMs = (int)random.Between(-30, 30);
                    break;
            }
            if (!mode.IsRhythmTyper)
            {
                foreach (string mod in ModSets[Dealt(seed, Deck.Mods, kind, turn, ModSets.Length)])
                {
                    play.Mods.Add(mod == "random=" ? VsrgChartTransforms.FormatRandomModId((int)random.Next()) : mod);
                }
            }

            var maker = new Maker(play, mode.IsRhythmTyper, kind, random);
            maker.Write();

            string mods = play.Mods.Count == 0 ? "no mods" : string.Join(" ", play.Mods);
            // Written the same on every system: some write a negative number with another minus sign.
            string purpose = string.Create(CultureInfo.InvariantCulture,
                $"{NameOf(kind)}: {mode.Name}, R{play.Level}, {play.RatePermille} permille, {mods}, offsets {play.AudioOffsetMs} and {play.ReleaseOffsetMs} ms");
            return play.Build($"s{index:00000}", NameOf(kind), purpose);
        }

        private static string NameOf(Kind kind) => kind switch
        {
            Kind.Perfect => "perfect",
            Kind.Person => "like a person",
            Kind.Wild => "wild",
            Kind.Edges => "edges",
            Kind.Retake => "holds taken up again",
            Kind.Pause => "pauses",
            Kind.Typing => "typing sections",
            Kind.FreeTyping => "free typing",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "ERR_JUDGE_INTERNAL: unknown kind of play")
        };

        // The value at place turn of a deck of 0 to count - 1 that is shuffled anew each time it has been dealt.
        private static int Dealt(ulong seed, Deck deck, Kind kind, int turn, int count)
        {
            var random = CaseRandom.Of(seed, (ulong)deck, (ulong)kind, (ulong)(turn / count));
            var cards = new int[count];
            for (int i = 0; i < count; i++) cards[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int other = random.Below(i + 1);
                (cards[i], cards[other]) = (cards[other], cards[i]);
            }
            return cards[turn % count];
        }

        private static byte[] FourKeys(ref CaseRandom random)
        {
            var keys = new List<byte>(4);
            while (keys.Count < 4)
            {
                byte key = (byte)random.Below(FormatKeys.KeyCount);
                if (!keys.Contains(key)) keys.Add(key);
            }
            return keys.ToArray();
        }

        // A note as a player meets it: in the column the chart mods move it to. Times are the judged ticks.
        private readonly record struct Aim(int Column, bool IsHold, bool IsMine, long Start, long End);

        // One input at its raw tick. Phase puts it before (0), in (1) or after (2) a pause at the same tick.
        private readonly record struct Input(long Raw, int Phase, int Column, bool IsRelease);

        private readonly record struct Typed(long Raw, OrtrTypingKind Kind, char Character);

        /// <summary>Writes one chart into a builder, then the play of it.</summary>
        private sealed class Maker
        {
            private readonly CaseBuilder play;
            private readonly bool rhythmTyper;
            private readonly Kind kind;
            private CaseRandom random;
            private readonly long pressOffset;
            private readonly long releaseOffsetTotal;
            private readonly long quietTicks;
            private readonly TickJudgeWindows press;
            private readonly TickJudgeWindows release;
            private readonly List<(int Column, OrtmNoteKind Kind, long Start, long End)> chart = new();
            private readonly List<TickJudgeTypingSection> sections = new();
            private readonly List<Input> inputs = new();
            private readonly List<Typed> typed = new();
            private readonly List<long> pauses = new();

            public Maker(CaseBuilder play, bool rhythmTyper, Kind kind, CaseRandom random)
            {
                this.play = play;
                this.rhythmTyper = rhythmTyper;
                this.kind = kind;
                this.random = random;
                pressOffset = (long)play.AudioOffsetMs * play.RatePermille * 10;
                releaseOffsetTotal = (long)(play.AudioOffsetMs + play.ReleaseOffsetMs) * play.RatePermille * 10;
                quietTicks = 500L * play.RatePermille * 10;
                press = RhythmJudgeRules.PressWindows(play.Level, play.RatePermille);
                release = RhythmJudgeRules.ReleaseWindows(play.Level, play.RatePermille);
            }

            // Chart ticks that last this many real milliseconds at the play's speed.
            private long Real(long milliseconds) => milliseconds * play.RatePermille * 10;

            private long Scattered(long low, long high) => Real(random.Between(low, high)) + random.Between(0, 9_999);

            public void Write()
            {
                if (kind == Kind.Edges) WriteEdges();
                else
                {
                    WriteChart();
                    WriteSections();
                    switch (kind)
                    {
                        case Kind.Wild:
                            PlayWild();
                            break;
                        case Kind.Retake:
                        case Kind.Pause:
                        case Kind.Perfect:
                        case Kind.Person:
                        case Kind.Typing:
                        case Kind.FreeTyping:
                            PlayNotes();
                            if (rhythmTyper) TypeSections();
                            if (kind == Kind.FreeTyping) ToggleFreeTyping();
                            break;
                        default:
                            throw new InvalidOperationException($"ERR_JUDGE_INTERNAL: no play for {kind}");
                    }
                }
                Store();
            }

            private void WriteChart()
            {
                long at = Scattered(-400, 800);
                int count = (int)random.Between(10, 18);
                int holds = kind is Kind.Retake or Kind.Pause ? 70 : 30;
                for (int i = 0; i < count; i++)
                {
                    if (i > 0 && !random.Chance(15)) at += Scattered(60, 260);
                    int column = random.Below(play.Columns);
                    int roll = random.Below(100);
                    if (roll < holds)
                        chart.Add((column, OrtmNoteKind.Hold, at, at + Scattered(150, 700)));
                    else if (roll < holds + 10 && !rhythmTyper)
                        chart.Add((column, OrtmNoteKind.Mine, at, at));
                    else if (roll < holds + 16)
                        chart.Add((column, random.Chance(50) ? OrtmNoteKind.Catch : OrtmNoteKind.Typing, at, at));
                    else
                        chart.Add((column, OrtmNoteKind.Tap, at, at));
                }
                AddChart();
            }

            private void AddChart()
            {
                foreach (var (column, noteKind, start, end) in chart)
                {
                    if (noteKind == OrtmNoteKind.Hold) play.Hold(column, start, end);
                    else play.Note(column, start, noteKind);
                }
            }

            private void WriteSections()
            {
                if (!rhythmTyper) return;

                int count = kind is Kind.Typing or Kind.FreeTyping ? (int)random.Between(2, 4) : random.Chance(25) ? 1 : 0;
                long at = Scattered(0, 600);
                for (int i = 0; i < count; i++)
                {
                    long end = at + Scattered(300, 1400);
                    string text = Texts[random.Below(Texts.Length)];
                    sections.Add(new TickJudgeTypingSection(at, end, text));
                    play.Section(at, end, text);
                    // Now and then the next section starts before this one ends, or right where it starts.
                    at = random.Chance(20) ? at + random.Between(0, end - at) : end + Scattered(100, 900);
                }
            }

            // The notes as the chart mods leave them, in the order a player meets them.
            private List<Aim> Aims()
            {
                var entries = new List<VsrgNoteEntry>(chart.Count);
                foreach (var (column, noteKind, start, end) in chart.OrderBy(note => note.Start))
                {
                    NoteType type = noteKind == OrtmNoteKind.Hold ? NoteType.Hold
                        : noteKind == OrtmNoteKind.Mine ? NoteType.Mine
                        : NoteType.Tap;
                    entries.Add(new VsrgNoteEntry(entries.Count, (byte)column, type, start, end));
                }

                IReadOnlyList<VsrgNoteEntry> moved = !rhythmTyper && VsrgChartTransforms.TryParseFromMods(play.Mods, out var options)
                    ? VsrgChartTransforms.ApplyToNoteEntries(entries, play.Columns, play.ScratchMask, options)
                    : entries;
                return moved
                    .Select(note => new Aim(note.Column, note.Type == NoteType.Hold, note.Type == NoteType.Mine, note.StartTicks, note.EndTicks))
                    .ToList();
            }

            private void Press(int column, long judged, int phase = 0) =>
                inputs.Add(new Input(judged + pressOffset, phase, column, IsRelease: false));

            private void Release(int column, long judged, int phase = 0) =>
                inputs.Add(new Input(judged + releaseOffsetTotal, phase, column, IsRelease: true));

            // How far off a player is: small far more often than large, at most a little past Bad.
            private long Error(TickJudgeWindows windows)
            {
                if (kind == Kind.Perfect) return 0;
                long most = windows.Bad + (windows.Bad / 4);
                long sum = random.Between(-most, most) + random.Between(-most, most);
                return sum / 2;
            }

            // The first start after this one in the same column, or the end of time.
            private static long NextStart(List<Aim> aims, int index)
            {
                for (int i = index + 1; i < aims.Count; i++)
                {
                    if (!aims[i].IsMine && aims[i].Column == aims[index].Column) return aims[i].Start;
                }
                return long.MaxValue;
            }

            private void PlayNotes()
            {
                List<Aim> aims = Aims();
                for (int i = 0; i < aims.Count; i++)
                {
                    Aim note = aims[i];
                    if (note.IsMine)
                    {
                        if (kind != Kind.Perfect && random.Chance(30))
                        {
                            long hit = note.Start + Scattered(-100, 100);
                            Press(note.Column, hit);
                            Release(note.Column, hit + Real(10));
                        }
                        continue;
                    }
                    if (kind != Kind.Perfect && random.Chance(6)) continue;

                    long next = NextStart(aims, i);
                    long down = note.Start + Error(press);
                    Press(note.Column, down);
                    if (!note.IsHold)
                    {
                        // The key comes up again before the next note of its column is due.
                        long up = down + Real(40);
                        if (next != long.MaxValue) up = Math.Min(up, Math.Max(down, next - 1 + pressOffset - releaseOffsetTotal));
                        Release(note.Column, up);
                    }
                    else if (kind == Kind.Retake)
                    {
                        Retake(note, down);
                    }
                    else if (kind == Kind.Pause && note.End - down > Real(20))
                    {
                        PauseIn(note, down);
                    }
                    else if (kind == Kind.Person && random.Chance(15) && note.End - down > Real(20))
                    {
                        Retake(note, down);
                    }
                    else
                    {
                        Release(note.Column, note.End + Error(release));
                    }

                    if (kind == Kind.Person && random.Chance(8))
                    {
                        int column = random.Below(play.Columns);
                        long extra = note.Start + Scattered(-200, 200);
                        Press(column, extra);
                        Release(column, extra + Real(30));
                    }
                }
                if (kind == Kind.Pause && random.Chance(50)) pauses.Add(aims[random.Below(aims.Count)].Start + pressOffset);
            }

            // Lets a hold go and takes it up again, at times around the limits of both.
            private void Retake(Aim note, long down)
            {
                long at = down;
                int times = (int)random.Between(1, 3);
                for (int i = 0; i < times; i++)
                {
                    long early = note.End - release.Bad;
                    long up = random.Chance(30)
                        ? early + random.Between(-1, 1)
                        : at + random.Between(0, Math.Max(0, early - at));
                    up = Math.Max(up, at);
                    Release(note.Column, up);
                    at = random.Chance(30)
                        ? note.End + (2 * release.Bad / 3) + random.Between(-1, 1)
                        : up + Scattered(5, 150);
                    at = Math.Max(at, up);
                    Press(note.Column, at);
                }
                if (random.Chance(85)) Release(note.Column, Math.Max(at, note.End + Error(release)));
            }

            // Pauses inside a hold, lets go in the pause and perhaps presses again, in time or not.
            private void PauseIn(Aim note, long down)
            {
                long at = down + random.Between(1, note.End - down);
                long raw = at + pressOffset;
                // Pauses come one after another; a hold that starts before the last one is played through.
                if (pauses.Count > 0 && raw <= pauses[^1])
                {
                    Release(note.Column, note.End + Error(release));
                    return;
                }

                pauses.Add(raw);
                inputs.Add(new Input(raw, 1, note.Column, IsRelease: true));
                if (random.Chance(20)) inputs.Add(new Input(raw, 1, note.Column, IsRelease: false));

                if (random.Chance(80))
                {
                    long back = random.Chance(50)
                        ? at + press.Bad + random.Between(-1, 1)
                        : at + random.Between(0, press.Bad);
                    inputs.Add(new Input(back + pressOffset, 2, note.Column, IsRelease: false));
                    if (random.Chance(80)) Release(note.Column, Math.Max(back, note.End + Error(release)), phase: 2);
                }
            }

            private void PlayWild()
            {
                long first = chart.Min(note => note.Start);
                long last = chart.Max(note => note.End);
                int count = (int)random.Between(20, 50);
                for (int i = 0; i < count; i++)
                {
                    long at = random.Between(first - Real(500), last + Real(800));
                    var input = new Input(at + pressOffset, 0, random.Below(play.Columns), random.Chance(45));
                    inputs.Add(input);
                    // Two inputs on one tick keep the order they were made in.
                    if (random.Chance(8)) inputs.Add(input with { Column = random.Below(play.Columns), IsRelease = !input.IsRelease });
                }
                if (!rhythmTyper) return;

                for (int i = random.Below(12); i > 0; i--)
                {
                    long at = random.Between(first - Real(500), last + Real(800)) + pressOffset;
                    var what = (OrtrTypingKind)random.Below(3);
                    char character = what == OrtrTypingKind.Char ? (char)random.Between(' ', '~') : '\0';
                    typed.Add(new Typed(at, what, character));
                }
            }

            private void TypeSections()
            {
                foreach (var section in TickJudge.PrepareTypingSections(sections))
                {
                    if (kind != Kind.Perfect && random.Chance(10)) continue;

                    long step = Math.Max(1, (section.DeadlineTicks - section.StartTicks) / (section.Text.Length + 2));
                    long at = section.StartTicks + random.Between(0, step);
                    int length = kind == Kind.Perfect || random.Chance(60) ? section.Text.Length : random.Below(section.Text.Length + 1);
                    for (int i = 0; i < length; i++)
                    {
                        if (kind != Kind.Perfect && random.Chance(12))
                        {
                            Type(at, OrtrTypingKind.Char, random.Chance(10) ? '\t' : '#');
                            at += step / 4;
                            if (random.Chance(70))
                            {
                                Type(at, OrtrTypingKind.Backspace);
                                at += step / 4;
                            }
                        }
                        if (kind != Kind.Perfect && random.Chance(5))
                        {
                            Type(at, OrtrTypingKind.Backspace);
                            at += step / 4;
                        }
                        Type(at, OrtrTypingKind.Char, section.Text[i]);
                        at += step;
                    }
                }
            }

            private void ToggleFreeTyping()
            {
                foreach (var section in TickJudge.PrepareTypingSections(sections))
                {
                    // Inside a section, and around the quiet window after it.
                    if (random.Chance(30)) Type(random.Between(section.StartTicks, section.DeadlineTicks - 1), OrtrTypingKind.FreeToggle);
                    if (random.Chance(70))
                    {
                        long open = section.DeadlineTicks + quietTicks + random.Between(-1, 1);
                        Type(open, OrtrTypingKind.FreeToggle);
                        Type(open + Real(5), OrtrTypingKind.Char, 'z');
                        if (random.Chance(50)) Type(open + Scattered(20, 400), OrtrTypingKind.FreeToggle);
                    }
                }
                Type(Scattered(-500, -100), OrtrTypingKind.FreeToggle);
            }

            private void Type(long judged, OrtrTypingKind what, char character = '\0') =>
                typed.Add(new Typed(judged + pressOffset, what, character));

            // A chart and play built around the edges: every group is far from the next, so that each shows one of them.
            private void WriteEdges()
            {
                long at = Real(1000);
                var groups = new List<(int Group, int Column, long At, long Gap)>();
                for (int i = 0; i < 12; i++)
                {
                    int group = random.Below(5);
                    int column = random.Below(play.Columns);
                    // A multiple of 10, so that seven tenths of the gap is a whole tick.
                    long gap = Real(random.Between(60, 120));
                    groups.Add((group, column, at, gap));
                    switch (group)
                    {
                        case 0:
                            chart.Add((column, OrtmNoteKind.Tap, at, at));
                            break;
                        case 1:
                        case 3:
                            chart.Add((column, OrtmNoteKind.Hold, at, at + Real(700)));
                            break;
                        case 2:
                            chart.Add((column, OrtmNoteKind.Tap, at, at));
                            chart.Add((column, OrtmNoteKind.Tap, at + gap, at + gap));
                            break;
                        default:
                            chart.Add((column, OrtmNoteKind.Tap, at, at));
                            chart.Add(((column + 1) % play.Columns, OrtmNoteKind.Tap, at, at));
                            break;
                    }
                    at += Real(1800);
                }
                AddChart();

                List<Aim> aims = Aims();
                int next = 0;
                foreach (var (group, _, start, gap) in groups)
                {
                    Aim note = aims[next];
                    int sign = random.Chance(50) ? 1 : -1;
                    long past = random.Between(-1, 1);
                    switch (group)
                    {
                        case 0:
                            long off = start + (sign * (Edge(press) + past));
                            Press(note.Column, off);
                            Release(note.Column, off + Real(30));
                            next++;
                            break;
                        case 1:
                            Press(note.Column, start);
                            Release(note.Column, note.End + (note.IsHold ? sign * (Edge(release) + past) : 0));
                            next++;
                            break;
                        case 2:
                            long border = start + (gap * 7 / 10) + past;
                            Press(note.Column, border);
                            Release(note.Column, border + Real(5));
                            Press(note.Column, start + gap + Real(10));
                            Release(note.Column, start + gap + Real(20));
                            next += 2;
                            break;
                        case 3:
                            // Let go early and taken up again around two thirds of the Bad release window past the end.
                            Press(note.Column, start);
                            Release(note.Column, start + Real(10));
                            long again = note.End + (2 * release.Bad / 3) + past;
                            Press(note.Column, note.IsHold ? again : start + Real(40));
                            Release(note.Column, (note.IsHold ? again : start + Real(40)) + Real(5));
                            next++;
                            break;
                        default:
                            // Two keys on one tick, on the edge of a window.
                            long together = start + (sign * (Edge(press) + past));
                            Press(note.Column, together);
                            Press(aims[next + 1].Column, together);
                            Release(note.Column, together + Real(20));
                            Release(aims[next + 1].Column, together + Real(20));
                            next += 2;
                            break;
                    }
                }
            }

            private long Edge(TickJudgeWindows windows) => random.Below(5) switch
            {
                0 => windows.Marvelous,
                1 => windows.Perfect,
                2 => windows.Great,
                3 => windows.Good,
                _ => windows.Bad
            };

            // Puts the inputs into the builder as a recorder stores them: by raw tick, and around the pauses of their tick.
            private void Store()
            {
                // OrderBy keeps the order of inputs with the same tick and phase.
                List<Input> ordered = inputs.OrderBy(input => input.Raw).ThenBy(input => input.Phase).ToList();
                pauses.Sort();

                int stored = 0;
                foreach (long pause in pauses.Distinct())
                {
                    while (stored < ordered.Count && (ordered[stored].Raw < pause || (ordered[stored].Raw == pause && ordered[stored].Phase == 0)))
                        Add(ordered[stored++]);
                    play.Pause(pause, () =>
                    {
                        while (stored < ordered.Count && ordered[stored].Raw == pause && ordered[stored].Phase == 1)
                            Add(ordered[stored++]);
                    });
                }
                while (stored < ordered.Count) Add(ordered[stored++]);

                foreach (Typed input in typed.OrderBy(input => input.Raw))
                {
                    switch (input.Kind)
                    {
                        case OrtrTypingKind.Char:
                            play.Char(input.Raw, input.Character);
                            break;
                        case OrtrTypingKind.Backspace:
                            play.Backspace(input.Raw);
                            break;
                        case OrtrTypingKind.FreeToggle:
                            play.Toggle(input.Raw);
                            break;
                        default:
                            throw new InvalidOperationException($"ERR_JUDGE_INTERNAL: unknown typing input {input.Kind}");
                    }
                }
            }

            private void Add(Input input)
            {
                if (input.IsRelease) play.Release(input.Column, input.Raw);
                else play.Press(input.Column, input.Raw);
            }
        }
    }
}
