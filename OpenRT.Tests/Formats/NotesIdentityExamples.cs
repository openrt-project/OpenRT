using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Gameplay.Scoring;
using OpenRT.Snapshots;

namespace OpenRT.Tests.Formats
{
    /// <summary>
    /// The examples of <see cref="NotesIdentity"/> that other programs check themselves against, and the JSON they are
    /// kept in: a chart in a simple form with the text, the identity and the first time it gives, or with the reason it
    /// gives none.
    /// </summary>
    internal static class NotesIdentityExamples
    {
        internal sealed record Example(string Name, string Shows, JudgedChart Chart);

        internal sealed record Outcome(string? Text, long First, string? Identity, string? Refused);

        private const long Second = TimeSpan.TicksPerSecond;
        private const long Latest = ChartTime.MaxMagnitudeTicks;

        private static readonly (OrtmNoteKind Kind, string Name)[] Kinds =
        {
            (OrtmNoteKind.Tap, "tap"),
            (OrtmNoteKind.Hold, "hold"),
            (OrtmNoteKind.Catch, "catch"),
            (OrtmNoteKind.Typing, "typed-tap"),
            (OrtmNoteKind.Mine, "mine"),
            (OrtmNoteKind.Roll, "roll")
        };

        public static readonly Example[] All =
        {
            new("chord", "Notes at one time go by lane, whatever their order in the file.", Lanes(4,
                Tap(Second, 2), Tap(Second, 0), Tap(2 * Second, 3), Tap(2 * Second, 1))),
            new("chord-later", "The notes of 'chord', half a second later and in another order: the same text.", Lanes(4,
                Tap(Second * 5 / 2, 1), Tap(Second * 3 / 2, 0), Tap(Second * 5 / 2, 3), Tap(Second * 3 / 2, 2))),
            new("equal-notes", "Two equal notes are two equal lines.", Lanes(4,
                Tap(0, 1), Tap(0, 1), Hold(Second, 2, 2 * Second), Hold(Second, 2, 2 * Second))),
            new("one-lane-at-one-time", "Notes of one lane at one time go by the name of their kind.", Lanes(1,
                Tap(0, 0), Note(OrtmNoteKind.Typing, 0, 0), Note(OrtmNoteKind.Mine, 0, 0), Hold(0, 0, Second), Note(OrtmNoteKind.Catch, 0, 0))),
            new("holds-at-one-time", "Then property by property as written, by name and then by value.", Lanes(1,
                Hold(0, 0, 10), Hold(0, 0, 9), Hold(0, 0, 9, OrtmHoldFlags.CatchStart), Hold(0, 0, 10, OrtmHoldFlags.CatchEnd),
                Hold(0, 0, 10, OrtmHoldFlags.CatchStart | OrtmHoldFlags.CatchEnd))),
            new("numbers-in-order", "Lanes and times are ordered as numbers, not as text.", Lanes(11,
                Tap(0, 10), Tap(0, 9), Tap(100, 0), Tap(20, 0), Tap(3, 0))),
            new("hold-of-no-length", "A hold may end where it starts.", Lanes(4,
                Hold(Second, 0, Second))),
            new("mine-first", "A mine is judged, so the times can count from one.", Lanes(4,
                Note(OrtmNoteKind.Mine, Second, 3), Tap(3 * Second, 0))),
            new("before-the-song", "Times before the song's start are negative; the text never holds one.", Lanes(4,
                Tap(-Second, 0), Hold(-Second / 2, 1, Second / 2))),
            new("earliest-to-latest", "The first and the last time a chart can have. The numbers need 64 bits.", Lanes(1,
                Hold(-Latest, 0, Latest))),
            new("empty-lanes", "A chart without notes.", Lanes(7)),
            new("empty-keyboard", "The same on the keyboard.", Keyboard()),
            new("keyboard-kinds", "Every kind the keyboard has.", Keyboard(
                Tap(0, 10), Hold(Second, 40, 2 * Second, OrtmHoldFlags.CatchEnd), Note(OrtmNoteKind.Catch, 2 * Second, 0),
                Note(OrtmNoteKind.Typing, 3 * Second, 39))),
            new("typing-section", "The section starts before the notes, so the times count from it. The text can look like a line.",
                Keyboard(new[] { Tap(5 * Second, 0) }, Section(Second, 4 * Second, "0 typing end=1 text=1:a \"b\" ~"))),
            new("typing-at-a-note", "At one time the notes come before the section.",
                Keyboard(new[] { Tap(Second, 3) }, Section(Second, 2 * Second, "go"))),
            new("typing-characters", "Only U+0020 to U+007E are typed. The text is what is left, with its length.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, Second, "caf\u00e9\t\u3042 au lait\u007f"))),
            new("typing-ends-early", "A section ends where the next one starts.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, 5 * Second, "one"), Section(2 * Second, 3 * Second, "two"))),
            new("typing-of-one-start", "Of sections with one start only the last of the list is played.",
                Keyboard(Array.Empty<JudgedNote>(), Section(4 * Second, 5 * Second, "first"), Section(4 * Second, 6 * Second, "last"))),
            new("typing-of-one-start-turned-round", "The same two in the other order: here the order of the list counts.",
                Keyboard(Array.Empty<JudgedNote>(), Section(4 * Second, 6 * Second, "last"), Section(4 * Second, 5 * Second, "first"))),
            new("typing-out-of-order", "The list does not have to go by start.",
                Keyboard(Array.Empty<JudgedNote>(), Section(2 * Second, 3 * Second, "two"), Section(0, 5 * Second, "one"))),
            new("typing-nothing-to-type-inside", "A section with nothing to type is gone before the ends are set, so it cuts none short.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, 5 * Second, "one"), Section(2 * Second, 3 * Second, "\u3042"))),
            new("typing-no-time-inside", "A section without time is not played, but the one before it still ends there.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, 5 * Second, "one"), Section(2 * Second, 2 * Second, "two"))),
            new("typing-ends-early-inside", "The same for a section that ends before it starts.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, 5 * Second, "one"), Section(3 * Second, Second, "two"))),
            new("typing-both-inside", "Both at once: the second one has nothing to type, the third has no time.",
                Keyboard(Array.Empty<JudgedNote>(),
                    Section(0, 5 * Second, "one"), Section(2 * Second, 3 * Second, "\u3042\u3044"), Section(Second * 7 / 2, Second * 7 / 2, "cut"))),
            new("typing-left-out", "What is left out does not start the count either.",
                Keyboard(new[] { Tap(9 * Second, 0) }, Section(0, Second, "\u3042"), Section(Second, Second, "no time"))),
            new("typing-in-lanes", "There is nothing to type in lanes, so a section there is left out.",
                new JudgedChart(GameMode.Vsrg, 4, new[] { Tap(Second, 0) }, new[] { Section(0, Second, "text") })),
            new("roll", "A roll has an end as a hold has, and a kind of its own.", Lanes(4,
                Tap(Second, 0), Roll(2 * Second, 1, 4 * Second))),
            new("roll-as-hold", "The chart of 'roll' with a hold in its place: another text, so another identity.", Lanes(4,
                Tap(Second, 0), Hold(2 * Second, 1, 4 * Second))),
            new("rolls-at-one-time", "Rolls of one lane at one time come after a mine and before a tap, and go by their ends as numbers.", Lanes(1,
                Tap(0, 0), Roll(0, 0, 10), Note(OrtmNoteKind.Mine, 0, 0), Roll(0, 0, 9), Hold(0, 0, 11))),
            new("roll-of-no-length", "A roll may end where it starts, as a hold may.", Lanes(4,
                Roll(Second, 0, Second))),

            new("no-such-lane", "Lane 4 of 4 lanes.", Lanes(4, Tap(0, 4))),
            new("no-such-key", "The keyboard has the keys 0 to 40.", Keyboard(Tap(0, 41))),
            new("hold-ends-early", "A hold that ends before it starts.", Lanes(4, Hold(Second, 0, Second - 1))),
            new("too-early", "One tick before the first time a chart can have.", Lanes(4, Tap(-Latest - 1, 0))),
            new("too-late", "A hold that ends one tick after the last time.", Lanes(4, Hold(0, 0, Latest + 1))),
            new("typing-too-late", "A section that ends one tick after the last time.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, Latest + 1, "text"))),
            new("typing-too-late-inside", "The same where the section is cut short long before.",
                Keyboard(Array.Empty<JudgedNote>(), Section(0, Latest + 1, "one"), Section(Second, 2 * Second, "two"))),
            new("typing-too-late-left-out", "The same in a section with nothing to type: the times are looked at first.",
                Keyboard(new[] { Tap(0, 0) }, Section(0, Latest + 1, "\u3042"))),
            new("keyboard-mine", "The keyboard has no mines.", Keyboard(Tap(0, 0), Note(OrtmNoteKind.Mine, Second, 5))),
            new("no-lanes", "A chart has at least one lane.", Lanes(0)),
            new("too-many-lanes", "A chart has at most 18 lanes.", Lanes(19)),
            new("keyboard-roll", "The keyboard has no rolls.", Keyboard(Tap(0, 0), Roll(Second, 5, 2 * Second))),
            new("roll-ends-early", "A roll that ends before it starts.", Lanes(4, Roll(Second, 0, Second - 1))),
            new("roll-too-late", "A roll that ends one tick after the last time.", Lanes(4, Roll(0, 0, Latest + 1)))
        };

        public static Outcome OutcomeOf(JudgedChart chart)
        {
            if (!NotesIdentity.TryCompute(chart, out NotesIdentity? identity, out string? fault))
                return new Outcome(null, 0, null, fault[..fault.IndexOf(':')]);
            NotesIdentity.TryWriteText(chart, out string? text, out _, out _);
            return new Outcome(text, identity.FirstTicks, identity.Hash, null);
        }

        /// <summary>The folder of the examples of <paramref name="version"/> in the source checkout.</summary>
        public static string FolderOf(string version) => Path.Combine(
            SourceCheckout.FindRoot(AppContext.BaseDirectory) ?? throw new DirectoryNotFoundException("no source checkout above the tests"),
            "OpenRT.Tests", "Fixtures", "NotesIdentity", version);

        public static string FileOf(string version) => Path.Combine(FolderOf(version), "examples.json");

        public static string ToJson(IEnumerable<Example> examples)
        {
            var layout = new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer, layout))
            {
                json.WriteStartObject();
                json.WriteString("version", NotesIdentity.Version);
                json.WriteStartArray("examples");
                foreach (Example example in examples)
                {
                    json.WriteStartObject();
                    json.WriteString("name", example.Name);
                    json.WriteString("shows", example.Shows);
                    WriteChart(json, example.Chart);
                    WriteOutcome(json, OutcomeOf(example.Chart));
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
        }

        public static IEnumerable<(string Name, JudgedChart Chart, Outcome Outcome)> FromJson(string text)
        {
            using JsonDocument json = JsonDocument.Parse(text);
            foreach (JsonElement example in json.RootElement.GetProperty("examples").EnumerateArray())
            {
                string? Text(string name) => example.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;
                yield return (
                    Text("name")!,
                    ReadChart(example.GetProperty("chart")),
                    new Outcome(Text("text"), example.TryGetProperty("first", out JsonElement first) ? first.GetInt64() : 0, Text("identity"), Text("refused")));
            }
        }

        private static void WriteOutcome(Utf8JsonWriter json, Outcome outcome)
        {
            if (outcome.Refused != null)
            {
                json.WriteString("refused", outcome.Refused);
                return;
            }
            json.WriteString("text", outcome.Text);
            json.WriteNumber("first", outcome.First);
            json.WriteString("identity", outcome.Identity);
        }

        private static void WriteChart(Utf8JsonWriter json, JudgedChart chart)
        {
            json.WriteStartObject("chart");
            if (chart.Mode == GameMode.Vsrg) json.WriteNumber("lanes", chart.KeyCount);
            WriteLines(json, "notes", chart.Notes, (line, note) =>
            {
                line.WriteNumber("start", note.StartTicks);
                line.WriteNumber("lane", note.Lane);
                line.WriteString("kind", Kinds.Single(kind => kind.Kind == note.Kind).Name);
                if (note.Kind.HasLength()) line.WriteNumber("end", note.EndTicks);
                if (note.HoldFlags.HasFlag(OrtmHoldFlags.CatchStart)) line.WriteBoolean("catchStart", true);
                if (note.HoldFlags.HasFlag(OrtmHoldFlags.CatchEnd)) line.WriteBoolean("catchEnd", true);
            });
            WriteLines(json, "typing", chart.TypingSections, (line, section) =>
            {
                line.WriteNumber("start", section.StartTicks);
                line.WriteNumber("end", section.EndTicks);
                line.WriteString("text", section.Text);
            });
            json.WriteEndObject();
        }

        // A list of objects with one line for each, which the writer itself only spreads out.
        private static void WriteLines<T>(Utf8JsonWriter json, string name, IReadOnlyList<T> items, Action<Utf8JsonWriter, T> write)
        {
            const string Indent = "\n        ";
            var lines = items.Select(item => Indent + "  " + OnOneLine(line =>
            {
                line.WriteStartObject();
                write(line, item);
                line.WriteEndObject();
            }));
            json.WritePropertyName(name);
            json.WriteRawValue(items.Count == 0 ? "[]" : "[" + string.Join(",", lines) + Indent + "]");
        }

        private static string OnOneLine(Action<Utf8JsonWriter> write)
        {
            using var buffer = new MemoryStream();
            using (var line = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                write(line);
            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        private static JudgedChart ReadChart(JsonElement chart)
        {
            bool isKeyboard = !chart.TryGetProperty("lanes", out JsonElement lanes);
            return new JudgedChart(
                isKeyboard ? GameMode.Typing : GameMode.Vsrg,
                isKeyboard ? FormatKeys.KeyCount : lanes.GetInt32(),
                chart.GetProperty("notes").EnumerateArray().Select(ReadNote).ToArray(),
                chart.GetProperty("typing").EnumerateArray()
                    .Select(section => Section(section.GetProperty("start").GetInt64(), section.GetProperty("end").GetInt64(), section.GetProperty("text").GetString()!))
                    .ToArray());
        }

        private static JudgedNote ReadNote(JsonElement note)
        {
            string name = note.GetProperty("kind").GetString()!;
            var flags = OrtmHoldFlags.None;
            if (note.TryGetProperty("catchStart", out JsonElement start) && start.GetBoolean()) flags |= OrtmHoldFlags.CatchStart;
            if (note.TryGetProperty("catchEnd", out JsonElement end) && end.GetBoolean()) flags |= OrtmHoldFlags.CatchEnd;
            return new JudgedNote(
                note.GetProperty("start").GetInt64(),
                note.GetProperty("lane").GetInt32(),
                Kinds.Single(kind => kind.Name == name).Kind,
                note.TryGetProperty("end", out JsonElement endTicks) ? endTicks.GetInt64() : 0,
                flags);
        }

        internal static JudgedNote Tap(long start, int lane) => new(start, lane);

        internal static JudgedNote Note(OrtmNoteKind kind, long start, int lane) => new(start, lane, kind);

        internal static JudgedNote Hold(long start, int lane, long end, OrtmHoldFlags flags = OrtmHoldFlags.None) =>
            new(start, lane, OrtmNoteKind.Hold, end, flags);

        internal static JudgedNote Roll(long start, int lane, long end) => new(start, lane, OrtmNoteKind.Roll, end);

        internal static TickJudgeTypingSection Section(long start, long end, string text) => new(start, end, text);

        internal static JudgedChart Lanes(int count, params JudgedNote[] notes) =>
            new(GameMode.Vsrg, count, notes, Array.Empty<TickJudgeTypingSection>());

        internal static JudgedChart Keyboard(params JudgedNote[] notes) => Keyboard(notes, Array.Empty<TickJudgeTypingSection>());

        internal static JudgedChart Keyboard(JudgedNote[] notes, params TickJudgeTypingSection[] sections) =>
            new(GameMode.Typing, FormatKeys.KeyCount, notes, sections);
    }
}
