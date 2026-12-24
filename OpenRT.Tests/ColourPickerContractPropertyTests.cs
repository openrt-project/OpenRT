using System.Globalization;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.Tests.ColourPickerPropertyKit;
using static OpenRT.Tests.ColourPickerTestKit;
using static OpenRT.Tests.PickerSteps;

namespace OpenRT.Tests
{
    /// <summary>
    /// What a colour picker promises its surface, as laws over seeded random input: a typed value past a field's range is limited
    /// with the limit note, keys keep the colour in range, and polling reports each colour change once and the close exactly once.
    /// </summary>
    [TestFixture]
    public class ColourPickerContractPropertyTests
    {
        private static readonly Key[] SteppingKeys = { Key.Left, Key.Right, Key.Up, Key.Down, Key.PageUp, Key.PageDown, Key.Home, Key.End };

        private static readonly ColourPickerPart[] KeyedParts =
        {
            ColourPickerPart.Square, ColourPickerPart.Hue, ColourPickerPart.Field1, ColourPickerPart.Field2, ColourPickerPart.Field3
        };

        private static readonly float[] WildCoordinates =
        {
            float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, -float.MaxValue, 1e30f, -1e30f
        };

        // ---------------------------------------------------------------- limits

        /// <summary>How an out-of-range number is typed: each spelling reads as the same number.</summary>
        private enum LimitSpelling
        {
            Plain,
            Comma,
            UnicodeMinus,
            Percent,
            Spaced
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void ATypedValuePastTheRangeIsLimitedWithTheLimitNote()
        {
            ForAll("typed limits", 5101, OutOfRange, LimitedWithItsNote, SimplerLimits);
        }

        private static LimitCase OutOfRange(Random r)
        {
            var mode = Modes[r.Next(3)];
            int field = r.Next(3);
            int max = LimitCase.MaxOf(mode, field);
            double magnitude = r.Next(4) switch
            {
                0 => 1 + r.Next(9),
                1 => r.Next(1, 1000),
                2 => Math.Round(0.001 + r.NextDouble() * 5, 3),
                _ => r.Next(1, 100000)
            };
            double raw = r.Next(2) == 0 ? max + magnitude : -magnitude;
            var spelling = (LimitSpelling)r.Next(5);
            var commit = r.Next(2) == 0 ? Commit.Tab : Commit.PressAway;
            return new LimitCase(EightBit(r), FineSetup(r), mode, field, raw, spelling, commit);
        }

        private static PropertyFailure? LimitedWithItsNote(LimitCase c)
        {
            if (!c.OutOfRange) return null;
            var picker = new ColourPicker(c.Opening, c.Mode, Control, Limits, "Test colour");
            foreach (var step in c.Setup) step.Apply(picker);
            var before = PickerState.Of(picker);
            int[] bytesBefore = BytesOf(picker.Colour);
            var hslBefore = UiColourMath.HsvToHsl(before.Hue, before.Saturation, before.Brightness);

            TypeInField(c.Field, c.Text, c.Commit).Apply(picker);

            int limit = c.Raw > c.Max ? c.Max : 0;
            string limitText = c.Mode == ColourPickerMode.Rgb ? $"{limit}" : c.Field == 0 ? $"{limit}°" : $"{limit}%";
            // The note NumberFieldEdit.LimitNote writes, as the existing field tests read it.
            string note = Texts.Common.NumberLimited(limitText);
            var snapshot = picker.Snapshot;
            if (snapshot.Note != note) return new PropertyFailure("limit note", $"\"{snapshot.Note}\" instead of \"{note}\"");
            if (snapshot.NoteField != c.Field) return new PropertyFailure("note under another field", $"field {snapshot.NoteField}");

            var after = PickerState.Of(picker);
            var hslAfter = UiColourMath.HsvToHsl(after.Hue, after.Saturation, after.Brightness);
            // Black and white have no HSL saturation, so that field shows 0 there whatever was typed.
            bool noSaturation = c.Mode == ColourPickerMode.Hsl && c.Field == 1 && (hslAfter.L <= 0f || hslAfter.L >= 1f);
            string shown = noSaturation ? "0%" : limitText;
            if (snapshot.Values[c.Field] != shown) return new PropertyFailure("field not at the limit", $"shows {snapshot.Values[c.Field]} instead of {shown}");

            string moved = $"{before} became {after}";
            switch (c.Mode)
            {
                case ColourPickerMode.Rgb:
                    int[] bytes = BytesOf(picker.Colour);
                    for (int i = 0; i < 3; i++)
                    {
                        if (i != c.Field && bytes[i] != bytesBefore[i]) return new PropertyFailure("another channel moved", $"channel {i}: {moved}");
                    }
                    break;
                case ColourPickerMode.Hsb:
                    if (c.Field != 0 && !after.Hue.Equals(before.Hue)
                        || c.Field != 1 && !after.Saturation.Equals(before.Saturation)
                        || c.Field != 2 && !after.Brightness.Equals(before.Brightness))
                        return new PropertyFailure("another channel moved", moved);
                    break;
                default:
                    if (c.Field != 0 && !after.Hue.Equals(before.Hue)) return new PropertyFailure("another channel moved", $"hue: {moved}");
                    if (c.Field == 0 && !(after.Saturation.Equals(before.Saturation) && after.Brightness.Equals(before.Brightness)))
                        return new PropertyFailure("another channel moved", $"saturation or value: {moved}");
                    if (c.Field == 1 && Math.Abs(hslAfter.L - hslBefore.L) > 1e-5f)
                        return new PropertyFailure("another channel moved", $"lightness {F(hslBefore.L)} became {F(hslAfter.L)}");
                    break;
            }
            return DisplayFailure(picker);
        }

        private static IEnumerable<LimitCase> SimplerLimits(LimitCase c)
        {
            var candidates = new List<LimitCase>();
            candidates.AddRange(SimplerLists(c.Setup).Select(setup => c with { Setup = setup }));
            candidates.AddRange(SimplerColours(c.Opening).Select(colour => c with { Opening = colour }));
            if (c.Mode != ColourPickerMode.Rgb) candidates.Add(c with { Mode = ColourPickerMode.Rgb });
            if (c.Field != 0) candidates.Add(c with { Field = 0 });
            double nearest = c.Raw > c.Max ? c.Max + 1 : -1;
            if (c.Raw != nearest) candidates.Add(c with { Raw = nearest });
            if (c.Raw != Math.Round(c.Raw)) candidates.Add(c with { Raw = c.Raw > 0 ? Math.Ceiling(c.Raw) : Math.Floor(c.Raw) });
            if (c.Spelling != LimitSpelling.Plain) candidates.Add(c with { Spelling = LimitSpelling.Plain });
            if (c.Commit != Commit.Tab) candidates.Add(c with { Commit = Commit.Tab });
            // A simpler case must still type a value past the range, or it tests nothing.
            return candidates.Where(candidate => candidate.OutOfRange);
        }

        private sealed record LimitCase(
            Colour4 Opening, IReadOnlyList<PickerStep> Setup, ColourPickerMode Mode, int Field, double Raw, LimitSpelling Spelling, Commit Commit)
        {
            internal static int MaxOf(ColourPickerMode mode, int field) => mode == ColourPickerMode.Rgb ? 255 : field == 0 ? 360 : 100;

            internal int Max => MaxOf(Mode, Field);

            internal bool OutOfRange => Raw > Max || Raw < 0;

            internal string Text
            {
                get
                {
                    string plain = Raw.ToString("0.###", CultureInfo.InvariantCulture);
                    return Spelling switch
                    {
                        LimitSpelling.Comma => plain.Replace('.', ','),
                        LimitSpelling.UnicodeMinus => plain.Replace('-', '−'),
                        LimitSpelling.Percent when Mode != ColourPickerMode.Rgb && Field != 0 => plain + "%",
                        LimitSpelling.Spaced => " " + plain + " ",
                        _ => plain
                    };
                }
            }

            public override string ToString() =>
                $"new ColourPicker({Describe(Opening)}, {Mode}); setup [{string.Join(", ", Setup)}]; type \"{Text}\" into field {Field}; commit by {Commit}";
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void KeysNeverPushTheColourOutOfRange()
        {
            ForAll("keys stay in range", 5201, random => new PickerSession(EightBit(random), Modes[random.Next(3)], false, FineSetup(random),
                Enumerable.Range(0, 1 + random.Next(30)).Select(_ => KeyInput(random)).ToList()), StaysInRange, SimplerSessions);
        }

        private static PickerStep KeyInput(Random r) => r.Next(6) switch
        {
            0 => Focus(KeyedParts[r.Next(KeyedParts.Length)]),
            1 => KeyPresses(SteppingKeys[r.Next(SteppingKeys.Length)], 1 + r.Next(40), r.Next(2) == 0),
            2 => Tabs(1 + r.Next(3), r.Next(3) == 0),
            _ => KeyPress(SteppingKeys[r.Next(SteppingKeys.Length)], r.Next(3) == 0)
        };

        // Every state after every step keeps the display invariants, a finite canonical colour in range among them.
        private static PropertyFailure? StaysInRange(PickerSession session)
        {
            var picker = session.Open();
            foreach (var step in session.Setup) step.Apply(picker);
            for (int i = 0; i < session.Steps.Count; i++)
            {
                session.Steps[i].Apply(picker);
                if (DisplayFailure(picker) is { } failure) return failure with { Detail = $"after step {i + 1} ({session.Steps[i]}): {failure.Detail}" };
            }
            return null;
        }

        // ---------------------------------------------------------------- polling

        [Test]
        [CancelAfter(TimeLimit)]
        public void PollReportsEachColourChangeOnceAndTheCloseExactlyOnce()
        {
            ForAll("poll contract", 6101, random => new PickerSession(AnyOpening(random), Modes[random.Next(3)], random.Next(4) == 0, Array.Empty<PickerStep>(),
                Enumerable.Range(0, 1 + random.Next(30)).Select(_ => AnyInput(random)).ToList()), KeepsThePollContract, SimplerSessions);
        }

        // An opening colour as a surface may hold it: 8-bit or finer, opaque or not.
        private static Colour4 AnyOpening(Random r)
        {
            switch (r.Next(3))
            {
                case 0:
                    return new Colour4((float)r.NextDouble(), (float)r.NextDouble(), (float)r.NextDouble(), (float)r.NextDouble());
                case 1:
                    var colour = EightBit(r);
                    return new Colour4(colour.R, colour.G, colour.B, (float)r.NextDouble());
                default:
                    return EightBit(r);
            }
        }

        private static PropertyFailure? KeepsThePollContract(PickerSession session)
        {
            var picker = session.Open();
            var opening = UiColourMath.ToEightBit(session.Opening);
            if (picker.Opening != opening || picker.Opening.A != 1f || HexColour.Format(picker.Opening) != HexColour.Format(session.Opening))
                return new PropertyFailure("opening is not the given colour", $"{Describe(picker.Opening)} for {Describe(session.Opening)}");
            if (picker.Colour != opening) return new PropertyFailure("opens on another colour", $"{picker.Hex} for {HexColour.Format(opening)}");

            var reported = picker.Colour;
            var polledMode = picker.Mode;
            bool switched = false, closeReported = false;
            ColourPickerResult? closedBy = null;
            // Three polls after the last input flush whatever is pending.
            var steps = session.Steps.Concat(Enumerable.Repeat(PickerSteps.Poll, 3)).ToList();
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                string at = $"step {i + 1} ({step})";
                if (!step.Polls)
                {
                    bool wasOpen = picker.IsOpen;
                    var mode = picker.Mode;
                    step.Apply(picker);
                    if (picker.Mode != mode) switched = true;
                    if (!wasOpen && picker.IsOpen) return new PropertyFailure("reopened", at);
                    if (wasOpen && !picker.IsOpen)
                    {
                        if (step.Closes is not { } closes) return new PropertyFailure("closed by an input that does not close", at);
                        closedBy = closes;
                    }
                    if (DisplayFailure(picker) is { } failure) return failure with { Detail = $"after {at}: {failure.Detail}" };
                    continue;
                }

                bool open = picker.IsOpen;
                var update = picker.Poll();
                switch (update.Result)
                {
                    case ColourPickerResult.Changed:
                        if (!open) return new PropertyFailure("change reported after the close", at);
                        if (picker.Colour == reported) return new PropertyFailure("change reported for the colour last reported", $"{at}: {HexColour.Format(reported)}");
                        reported = picker.Colour;
                        break;
                    case ColourPickerResult.None:
                        if (open && picker.Colour != reported) return new PropertyFailure("change not reported", $"{at}: {HexColour.Format(reported)} is now {picker.Hex}");
                        if (!open && !closeReported) return new PropertyFailure("close not reported", at);
                        break;
                    default:
                        if (open) return new PropertyFailure("close reported while open", at);
                        if (closeReported) return new PropertyFailure("close reported twice", at);
                        if (update.Result != closedBy) return new PropertyFailure("wrong close", $"{at}: {update.Result} after an input that asks for {closedBy}");
                        if (update.Result == ColourPickerResult.ClosedRevert && picker.Opening != opening)
                            return new PropertyFailure("revert gives another opening", $"{at}: {Describe(picker.Opening)}");
                        closeReported = true;
                        reported = picker.Colour;
                        break;
                }
                if (update.ModeChanged != switched)
                    return new PropertyFailure("mode change misreported", $"{at}: reported {update.ModeChanged} for {polledMode} then {picker.Mode}");
                switched = false;
                polledMode = picker.Mode;
            }
            return !picker.IsOpen && !closeReported ? new PropertyFailure("close not reported", "after the final polls") : null;
        }

        // ---------------------------------------------------------------- chaos

        [Test]
        [CancelAfter(TimeLimit)]
        public void APointerAtANonFinitePlaceKeepsTheColourFiniteAndInRange()
        {
            ForAll("finite colour under a wild pointer", 6301, random => new PickerSession(EightBit(random), Modes[random.Next(3)], false, Array.Empty<PickerStep>(),
                Enumerable.Range(0, 1 + random.Next(12)).Select(_ => WildPointer(random)).ToList()), StaysInRange, SimplerSessions);
        }

        // A drag begun on the square or the strip, then moves and releases at points a broken canvas transform could give.
        private static PickerStep WildPointer(Random r) => r.Next(6) switch
        {
            0 => DownOnSquare(Unit(r), Unit(r)),
            1 => DownOnHue(Hue(r)),
            2 or 3 => MoveTo(Coordinate(r), Coordinate(r)),
            4 => UpAt(Coordinate(r), Coordinate(r)),
            _ => KeyPress(SteppingKeys[r.Next(SteppingKeys.Length)], r.Next(3) == 0)
        };

        private static float Coordinate(Random r) => r.Next(3) == 0 ? Between(r, -50f, 400f) : WildCoordinates[r.Next(WildCoordinates.Length)];
    }
}
