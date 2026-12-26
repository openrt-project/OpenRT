using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// The identity against random charts. What is judged of a chart is worked out here a second time, in the plainest way,
    /// and two charts have one identity exactly when that is the same.
    /// </summary>
    [TestFixture]
    public class NotesIdentityPropertyTests
    {
        private const int Charts = 2_000;

        // The first kinds are those of the keyboard; mines and rolls are for lanes only.
        private const int KeyboardKinds = 4, LaneKinds = 6;

        // Few times, lanes and texts, so that chords, equal notes and equal starts are common.
        private static readonly string[] Texts = { "go", "g o", "go\u00e9", "\u3042", "", "3:a b", "0 typing end=1 text=1:a", "\t~\n", "12" };

        private sealed record Judged(long Start, long End, int Lane, string Kind, bool CatchStart, bool CatchEnd, string Text);

        private static Random Seeded(int chart, int property) => new(unchecked(chart * 397 ^ property));

        private static JudgedChart RandomChart(Random random)
        {
            bool keyboard = random.Next(2) == 0;
            int keyCount = keyboard ? FormatKeys.KeyCount : random.Next(KeymodeKey.MinVsrgKeyCount, KeymodeKey.MaxVsrgKeyCount + 1);
            int kinds = keyboard ? KeyboardKinds : LaneKinds;
            int lanesUsed = Math.Min(random.Next(1, 5), keyCount);
            int shift = random.Next(-20, 20);

            var notes = new JudgedNote[random.Next(12)];
            for (int i = 0; i < notes.Length; i++)
            {
                // Two notes of one lane at one time that differ in one thing are what the order of the lines is for.
                if (i > 0 && random.Next(4) == 0)
                {
                    JudgedNote like = notes[random.Next(i)];
                    notes[i] = random.Next(3) switch
                    {
                        0 => like with { EndTicks = like.StartTicks + random.Next(12) },
                        1 => like with { HoldFlags = (OrtmHoldFlags)random.Next(4) },
                        _ => like with { Kind = (OrtmNoteKind)random.Next(kinds) }
                    };
                    continue;
                }

                long start = shift + random.Next(15);
                notes[i] = new JudgedNote(
                    start,
                    keyCount - 1 - random.Next(lanesUsed),
                    (OrtmNoteKind)random.Next(kinds),
                    // An end on a note without a length and flags on one that is no hold mean nothing.
                    start + random.Next(12),
                    (OrtmHoldFlags)random.Next(4));
            }

            var sections = new TickJudgeTypingSection[random.Next(5)];
            for (int i = 0; i < sections.Length; i++)
            {
                long start = shift + random.Next(15);
                sections[i] = new TickJudgeTypingSection(start, start + random.Next(-2, 10), Texts[random.Next(Texts.Length)]);
            }
            return new JudgedChart(keyboard ? GameMode.Typing : GameMode.Vsrg, keyCount, notes, sections);
        }

        private static (string Lanes, List<Judged> Content) JudgedOf(JudgedChart chart)
        {
            bool keyboard = chart.Mode == GameMode.Typing;
            string lanes = keyboard ? "keyboard" : "lanes " + chart.KeyCount;
            var content = new List<Judged>();
            foreach (JudgedNote note in chart.Notes)
            {
                bool hold = note.Kind == OrtmNoteKind.Hold;
                bool isLong = hold || note.Kind == OrtmNoteKind.Roll;
                string kind = note.Kind switch
                {
                    OrtmNoteKind.Hold => "hold",
                    OrtmNoteKind.Catch => "catch",
                    OrtmNoteKind.Typing => "typed-tap",
                    OrtmNoteKind.Mine => "mine",
                    OrtmNoteKind.Roll => "roll",
                    _ => "tap"
                };
                content.Add(new Judged(note.StartTicks, isLong ? note.EndTicks : note.StartTicks, note.Lane, kind,
                    hold && ((int)note.HoldFlags & 1) != 0, hold && ((int)note.HoldFlags & 2) != 0, ""));
            }

            var typed = chart.TypingSections
                .Select(section => section with { Text = string.Concat(section.Text.Where(c => c >= 0x20 && c <= 0x7e)) })
                .Where(section => keyboard && section.Text.Length > 0)
                .ToList();
            for (int i = 0; i < typed.Count; i++)
            {
                long end = typed[i].EndTicks;
                for (int j = 0; j < typed.Count; j++)
                {
                    if (typed[j].StartTicks > typed[i].StartTicks || (typed[j].StartTicks == typed[i].StartTicks && j > i))
                        end = Math.Min(end, typed[j].StartTicks);
                }
                if (end > typed[i].StartTicks)
                    content.Add(new Judged(typed[i].StartTicks, end, -1, "typing", false, false, typed[i].Text));
            }

            long first = content.Count == 0 ? 0 : content.Min(item => item.Start);
            return (lanes, InOneOrder(content.Select(item => item with { Start = item.Start - first, End = item.End - first })));
        }

        private static List<Judged> InOneOrder(IEnumerable<Judged> content) =>
            content.OrderBy(item => item.ToString(), StringComparer.Ordinal).ToList();

        private static (string Lanes, List<Judged> Content) Parse(string text)
        {
            Assert.That(text, Does.StartWith("openrt notes " + NotesIdentity.Version + "\n").And.EndsWith("\n"));
            int at = text.IndexOf('\n') + 1;
            string lanes = Until('\n');
            if (lanes != "keyboard")
            {
                Assert.That(lanes, Does.StartWith("lanes "));
                Number(lanes["lanes ".Length..]);
            }

            var content = new List<Judged>();
            while (at < text.Length)
            {
                long start = Number(Until(' '));
                if (text[at..].StartsWith("typing ", StringComparison.Ordinal))
                {
                    Skip("typing end=");
                    long end = Number(Until(' '));
                    Skip("text=");
                    int length = (int)Number(Until(':'));
                    content.Add(new Judged(start, end, -1, "typing", false, false, text.Substring(at, length)));
                    at += length;
                    Skip("\n");
                    continue;
                }

                string[] words = Until('\n').Split(' ');
                var values = words.Skip(2).Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
                Assert.That(values.Keys, Is.Ordered.Using((IComparer<string>)StringComparer.Ordinal), text);
                Assert.That(values.ContainsKey("end"), Is.EqualTo(words[1] is "hold" or "roll"), text);
                Assert.That(values, Has.Count.LessThanOrEqualTo(words[1] == "hold" ? 3 : 1), text);
                Assert.That(values.Where(value => value.Key != "end").Select(value => value.Value), Is.All.EqualTo("true"), text);
                content.Add(new Judged(start, values.TryGetValue("end", out string? tick) ? Number(tick) : start, (int)Number(words[0]), words[1],
                    values.Remove("catchStart"), values.Remove("catchEnd"), ""));
                Assert.That(values.Keys.Where(name => name != "end"), Is.Empty, text);
            }
            Assert.That(content, Is.EqualTo(content
                .OrderBy(item => item.Start)
                .ThenBy(item => item.Kind == "typing")
                .ThenBy(item => item.Lane)
                .ThenBy(item => item.Kind, StringComparer.Ordinal)
                .ThenBy(item => !item.CatchEnd)
                .ThenBy(item => !item.CatchStart)
                .ThenBy(item => item.End)), "the order of the lines\n" + text);
            return (lanes, InOneOrder(content));

            long Number(string digits)
            {
                Assert.That(digits, Does.Match(@"\A(0|[1-9][0-9]*)\z"), text);
                return long.Parse(digits);
            }

            string Until(char end)
            {
                int to = text.IndexOf(end, at);
                string word = text[at..to];
                at = to + 1;
                return word;
            }

            void Skip(string expected)
            {
                Assert.That(text.Substring(at, expected.Length), Is.EqualTo(expected), text);
                at += expected.Length;
            }
        }

        private static string TextOf(JudgedChart chart)
        {
            Assert.That(NotesIdentity.TryWriteText(chart, out string? text, out _, out string? fault), Is.True, fault);
            return text!;
        }

        private static string HashOf(JudgedChart chart)
        {
            Assert.That(NotesIdentity.TryCompute(chart, out NotesIdentity? identity, out string? fault), Is.True, fault);
            return identity!.Hash;
        }

        /// <summary>What was judged can be read back from the text, so two charts that are judged differently have two texts.</summary>
        [Test]
        public void TheTextHoldsEverythingThatIsJudged()
        {
            for (int i = 0; i < Charts; i++)
            {
                JudgedChart chart = RandomChart(Seeded(i, 1));
                string text = TextOf(chart);
                var expected = JudgedOf(chart);
                var read = Parse(text);

                Assert.That(read.Lanes, Is.EqualTo(expected.Lanes), $"chart {i}\n{text}");
                Assert.That(read.Content, Is.EqualTo(expected.Content), $"chart {i}\n{text}");
            }
        }

        [Test]
        public void NothingButWhatIsJudgedChangesTheIdentity()
        {
            for (int i = 0; i < Charts; i++)
            {
                Random random = Seeded(i, 2);
                JudgedChart chart = RandomChart(random);
                long shift = random.NextInt64(-1_000_000_000_000, 1_000_000_000_000);
                var play = new OrtmPlay
                {
                    Mode = chart.Mode,
                    KeyCount = chart.KeyCount,
                    ScratchMask = chart.Mode == GameMode.Vsrg ? (ulong)random.NextInt64(1L << chart.KeyCount) : 0,
                    OverallDifficulty = random.NextDouble() * 10,
                    TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = random.Next(), Bpm = random.Next(1, 400), MeterNumerator = random.Next(1, 9) } },
                    ScrollVelocities = { new OrtmScrollVelocity(random.Next(), random.NextDouble()) },
                    Notes = Shuffled(random, chart.Notes)
                        .Select(note => new OrtmNote(note.StartTicks + shift, (byte)note.Lane, note.Kind, note.EndTicks - note.StartTicks, note.HoldFlags, new NoteSound(random.Next(9), 1f)))
                        .ToList(),
                    // Of sections with one start the last is played, so those keep their order.
                    TypingSections = Shuffled(random, chart.TypingSections.GroupBy(section => section.StartTicks))
                        .SelectMany(section => section)
                        .Select(section => new OrtmTypingSection(section.StartTicks + shift, section.EndTicks - section.StartTicks, section.Text))
                        .ToList()
                };
                JudgedChart moved = JudgedChart.From(play);

                Assert.That(NotesIdentity.TryCompute(chart, out NotesIdentity? before, out string? fault), Is.True, fault);
                Assert.That(NotesIdentity.TryCompute(moved, out NotesIdentity? after, out fault), Is.True, fault);
                Assert.That(after!.Hash, Is.EqualTo(before!.Hash), $"chart {i}\n{TextOf(chart)}\n{TextOf(moved)}");
                bool isEmpty = JudgedOf(chart).Content.Count == 0;
                Assert.That(after.FirstTicks - before.FirstTicks, Is.EqualTo(isEmpty ? 0 : shift), $"chart {i}\n{TextOf(chart)}");
            }
        }

        [Test]
        public void AChangeOfWhatIsJudgedChangesTheIdentity()
        {
            var changed = new Dictionary<string, int>();
            for (int i = 0; i < Charts * 5; i++)
            {
                Random random = Seeded(i, 3);
                JudgedChart chart = RandomChart(random);
                (string change, JudgedChart other) = Changed(random, chart);

                var before = JudgedOf(chart);
                var after = JudgedOf(other);
                bool same = before.Lanes == after.Lanes && before.Content.SequenceEqual(after.Content);
                Assert.That(HashOf(other) == HashOf(chart), Is.EqualTo(same), $"chart {i}, {change}\n{TextOf(chart)}\n{TextOf(other)}");
                changed[change] = changed.GetValueOrDefault(change) + (same ? 0 : 1);
            }

            // Every kind of change has to have been judged differently in a good number of charts.
            Assert.That(changed.Keys, Is.EquivalentTo(new[] { "start", "end", "lane", "kind", "flags", "note gone", "note twice", "section", "lanes" }));
            Assert.That(changed.Values, Is.All.GreaterThan(50), string.Join(", ", changed));
        }

        [Test]
        public void BothModelsOfAChartHaveOneIdentity()
        {
            for (int i = 0; i < Charts; i++)
            {
                Random random = Seeded(i, 4);
                JudgedChart chart = RandomChart(random);
                var package = new OrtmChart
                {
                    Mode = chart.Mode,
                    KeyCount = chart.KeyCount,
                    ScratchMask = chart.Mode == GameMode.Vsrg ? (ulong)random.NextInt64(1L << chart.KeyCount) : 0,
                    Notes = chart.Notes.Select(note => new OrtmNote(note.StartTicks, (byte)note.Lane, note.Kind, note.EndTicks - note.StartTicks, note.HoldFlags)).ToList(),
                    TypingSections = chart.TypingSections.Select(section => new OrtmTypingSection(section.StartTicks, section.EndTicks - section.StartTicks, section.Text)).ToList()
                };
                BeatmapDifficulty played = OrtmPackage.BuildBeatmapDifficulty(package, 0, null, new List<TimingPoint>(), null, new HashSet<string>(), loadNotes: true);

                string text = TextOf(chart);
                Assert.That(TextOf(JudgedChart.From(package.Play)), Is.EqualTo(text), $"chart {i}");
                Assert.That(TextOf(JudgedChart.From(played)), Is.EqualTo(text), $"chart {i}");
            }
        }

        private static List<T> Shuffled<T>(Random random, IEnumerable<T> items)
        {
            T[] shuffled = items.ToArray();
            random.Shuffle(shuffled);
            return shuffled.ToList();
        }

        private static (string Change, JudgedChart Chart) Changed(Random random, JudgedChart chart)
        {
            int kind = random.Next(9);
            int kinds = chart.Mode == GameMode.Typing ? KeyboardKinds : LaneKinds;
            if (kind == 8 || (chart.Notes.Count == 0 && kind != 7))
            {
                bool keyboard = chart.Mode == GameMode.Typing;
                int keyCount = keyboard ? KeymodeKey.MaxVsrgKeyCount : chart.KeyCount % KeymodeKey.MaxVsrgKeyCount + 1;
                return ("lanes", chart with
                {
                    Mode = GameMode.Vsrg,
                    KeyCount = keyCount,
                    Notes = chart.Notes.Select(note => note with { Lane = Math.Min(note.Lane, keyCount - 1) }).ToArray()
                });
            }
            if (kind == 7)
            {
                var sections = chart.TypingSections.ToList();
                if (sections.Count == 0) sections.Add(new TickJudgeTypingSection(3, 9, "new"));
                else sections[^1] = random.Next(3) switch
                {
                    0 => sections[^1] with { Text = sections[^1].Text + "a" },
                    1 => sections[^1] with { EndTicks = sections[^1].EndTicks + 1 },
                    _ => sections[^1] with { StartTicks = sections[^1].StartTicks - 1 }
                };
                return ("section", chart with { TypingSections = sections });
            }

            var notes = chart.Notes.ToList();
            int at = random.Next(notes.Count);
            JudgedNote note = notes[at];
            switch (kind)
            {
                case 0:
                    notes[at] = note with { StartTicks = note.StartTicks - 1 };
                    return ("start", chart with { Notes = notes });
                case 1:
                    notes[at] = note with { EndTicks = note.EndTicks + 1 };
                    return ("end", chart with { Notes = notes });
                case 2:
                    notes[at] = note with { Lane = (note.Lane + 1) % chart.KeyCount };
                    return ("lane", chart with { Notes = notes });
                case 3:
                    notes[at] = note with { Kind = (OrtmNoteKind)(((int)note.Kind + 1 + random.Next(kinds - 1)) % kinds) };
                    return ("kind", chart with { Notes = notes });
                case 4:
                    notes[at] = note with { HoldFlags = note.HoldFlags ^ (random.Next(2) == 0 ? OrtmHoldFlags.CatchStart : OrtmHoldFlags.CatchEnd) };
                    return ("flags", chart with { Notes = notes });
                case 5:
                    notes.RemoveAt(at);
                    return ("note gone", chart with { Notes = notes });
                default:
                    notes.Insert(at, note);
                    return ("note twice", chart with { Notes = notes });
            }
        }
    }
}
