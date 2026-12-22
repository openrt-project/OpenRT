using System.Globalization;
using System.Numerics;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.Tests.ColourPickerPropertyKit;
using static OpenRT.Tests.ColourPickerTestKit;

namespace OpenRT.Tests
{
    /// <summary>A broken property. <see cref="Kind"/> names the invariant, so shrinking keeps to the same failure.</summary>
    internal sealed record PropertyFailure(string Kind, string Detail)
    {
        public override string ToString() => $"{Kind}: {Detail}";
    }

    /// <summary>The canonical colour of a picker and the 8-bit colour it reports, compared exactly.</summary>
    internal readonly record struct PickerState(float Hue, float Saturation, float Brightness, Colour4 Colour, string Hex)
    {
        internal static PickerState Of(ColourPicker picker) =>
            new(picker.Snapshot.Hue, picker.Snapshot.Saturation, picker.Snapshot.Brightness, picker.Colour, picker.Hex);

        public override string ToString() => $"h={F(Hue)} s={F(Saturation)} v={F(Brightness)} {Hex}";
    }

    /// <summary>One replayable input to a colour picker, named as it reads in a counterexample.</summary>
    internal sealed class PickerStep
    {
        internal PickerStep(string name, Action<ColourPicker> apply, Func<IEnumerable<PickerStep>>? simpler = null)
        {
            Name = name;
            Apply = apply;
            Simpler = simpler;
        }

        internal string Name { get; }

        internal Action<ColourPicker> Apply { get; }

        /// <summary>The same input with rounder numbers or fewer repeats, for shrinking; null when there is none.</summary>
        internal Func<IEnumerable<PickerStep>>? Simpler { get; }

        /// <summary>A poll, which the property makes and judges itself.</summary>
        internal bool Polls { get; init; }

        /// <summary>The close this input asks for when it closes the picker; null for an input that must not close it.</summary>
        internal ColourPickerResult? Closes { get; init; }

        /// <summary>
        /// Whether the input can do what the property needs in the picker's present state, after any preparation that leaves the
        /// colour alone (a mode switch); null when it always can.
        /// </summary>
        internal Func<ColourPicker, bool>? Applies { get; init; }

        /// <summary>What the property expects of the input, in the property's own words.</summary>
        internal string Label { get; init; } = "";

        public override string ToString() => Name;
    }

    /// <summary>A colour picker session: the colour it opens on, the inputs that set it up, and the inputs under test.</summary>
    internal sealed record PickerSession(Colour4 Opening, ColourPickerMode Mode, bool EditHex, IReadOnlyList<PickerStep> Setup, IReadOnlyList<PickerStep> Steps)
    {
        internal ColourPicker Open() => new(Opening, Mode, Control, Limits, "Test colour", EditHex);

        public override string ToString() =>
            $"new ColourPicker({Describe(Opening)}, {Mode}{(EditHex ? ", editHex: true" : "")}); " +
            $"setup [{string.Join(", ", Setup)}]; steps [{string.Join(", ", Steps)}]";
    }

    /// <summary>
    /// The seeded generators, the replayable inputs' helpers and the shrinker of the colour picker property tests. The test project
    /// has no property-testing package, so each property draws its cases from a fixed seed; a failing case is replayed on ever
    /// simpler inputs until none of them fails the same way, and the assertion message carries that minimal counterexample.
    /// </summary>
    internal static class ColourPickerPropertyKit
    {
        /// <summary>Generated cases per property.</summary>
        internal const int Cases = 1000;

        /// <summary>The hang limit of one property test; the number of cases decides what is checked, never the clock.</summary>
        internal const int TimeLimit = HangGuard.LimitMs;

        // Replays one shrink may spend. A replay is a fresh picker and a few dozen inputs, far under a millisecond.
        private const int ShrinkBudget = 4000;

        internal static readonly ColourPickerMode[] Modes = { ColourPickerMode.Rgb, ColourPickerMode.Hsl, ColourPickerMode.Hsb };

        private static readonly int[] EdgeChannels = { 0, 1, 2, 126, 127, 128, 129, 253, 254, 255 };

        // ---------------------------------------------------------------- running and shrinking

        /// <summary>Checks <paramref name="cases"/> values drawn from <paramref name="seed"/>; fails with the minimal counterexample of the first that breaks the property.</summary>
        internal static void ForAll<T>(string property, int seed, Func<Random, T> generate, Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> simpler, int cases = Cases) where T : notnull
        {
            var random = new Random(seed);
            CheckAll(property, $"seed {seed}", Enumerable.Range(0, cases).Select(_ => generate(random)), check, simpler);
        }

        /// <summary>Checks every value of <paramref name="values"/> in order; fails with the minimal counterexample of the first that breaks the property.</summary>
        internal static void CheckAll<T>(string property, string origin, IEnumerable<T> values, Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> simpler) where T : notnull
        {
            var token = TestContext.CurrentContext.CancellationToken;
            int index = 0;
            foreach (var value in values)
            {
                if (token.IsCancellationRequested) Assert.Fail(HangGuard.Message($"{property} to finish: {index} cases done ({origin})"));
                var failure = Check(check, value);
                if (failure != null)
                {
                    var (minimal, minimalFailure, replays) = Shrink(value, failure, check, simpler);
                    Assert.Fail($"{property} is broken ({origin}, case {index}, shrunk in {replays} replays).\n" +
                                $"Minimal counterexample: {minimal}\n    {minimalFailure}\n" +
                                $"Generated case: {value}\n    {failure}");
                }
                index++;
            }
            TestContext.Out.WriteLine($"{property}: {index} cases hold ({origin})");
        }

        /// <summary>The property's verdict on <paramref name="value"/>; an exception thrown by the code under test is a failure too.</summary>
        internal static PropertyFailure? Check<T>(Func<T, PropertyFailure?> check, T value)
        {
            try
            {
                return check(value);
            }
            catch (Exception e) when (e is not ResultStateException)
            {
                return new PropertyFailure("threw " + e.GetType().Name, e.Message);
            }
        }

        /// <summary>
        /// Replaces <paramref name="value"/> by the first simpler candidate that fails the same way, until none does or the replay
        /// budget is spent.
        /// </summary>
        internal static (T Value, PropertyFailure Failure, int Replays) Shrink<T>(T value, PropertyFailure failure, Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> simpler)
        {
            int replays = 0;
            bool improved = true;
            while (improved && replays < ShrinkBudget)
            {
                improved = false;
                foreach (var candidate in simpler(value))
                {
                    if (++replays > ShrinkBudget) break;
                    var candidateFailure = Check(check, candidate);
                    if (candidateFailure == null || candidateFailure.Kind != failure.Kind) continue;
                    value = candidate;
                    failure = candidateFailure;
                    improved = true;
                    break;
                }
            }
            return (value, failure, replays);
        }

        /// <summary>Sessions simpler than <paramref name="session"/>: fewer or rounder inputs, no hex edit at the start, RGB mode, a simpler colour.</summary>
        internal static IEnumerable<PickerSession> SimplerSessions(PickerSession session)
        {
            foreach (var steps in SimplerLists(session.Steps)) yield return session with { Steps = steps };
            foreach (var setup in SimplerLists(session.Setup)) yield return session with { Setup = setup };
            if (session.EditHex) yield return session with { EditHex = false };
            if (session.Mode != ColourPickerMode.Rgb) yield return session with { Mode = ColourPickerMode.Rgb };
            foreach (var colour in SimplerColours(session.Opening)) yield return session with { Opening = colour };
        }

        /// <summary>The list without a run of inputs (halves first, then single ones), then with one input made simpler.</summary>
        internal static IEnumerable<IReadOnlyList<PickerStep>> SimplerLists(IReadOnlyList<PickerStep> steps)
        {
            for (int size = steps.Count; size >= 1; size /= 2)
            {
                for (int start = 0; start + size <= steps.Count; start += size)
                {
                    yield return steps.Take(start).Concat(steps.Skip(start + size)).ToList();
                }
            }
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Simpler is not { } simpler) continue;
                foreach (var step in simpler())
                {
                    yield return steps.Take(i).Append(step).Concat(steps.Skip(i + 1)).ToList();
                }
            }
        }

        /// <summary>
        /// Colours simpler than <paramref name="colour"/>: opaque, in whole 8-bit channels, then with a channel moved toward 0, 128 or
        /// 255 or onto another channel's value. Every candidate costs strictly less, so shrinking cannot cycle.
        /// </summary>
        internal static IEnumerable<Colour4> SimplerColours(Colour4 colour)
        {
            var opaque = new Colour4(colour.R, colour.G, colour.B);
            if (colour.A != 1f) yield return opaque;
            var eightBit = UiColourMath.ToEightBit(colour);
            if (eightBit != opaque)
            {
                yield return eightBit;
                yield break;
            }

            int[] channels = BytesOf(colour);
            int cost = Cost(channels);
            for (int i = 0; i < 3; i++)
            {
                foreach (int value in ChannelCandidates(channels, i))
                {
                    int[] next = (int[])channels.Clone();
                    next[i] = value;
                    if (Cost(next) < cost) yield return Bytes(next[0], next[1], next[2]);
                }
            }
        }

        /// <summary>As <see cref="SimplerColours"/>, for colours written as "#RRGGBB".</summary>
        internal static IEnumerable<string> SimplerHexes(string hex) => SimplerColours(Colour4.FromHex(hex)).Select(HexColour.Format);

        private static IEnumerable<int> ChannelCandidates(int[] channels, int index)
        {
            int value = channels[index];
            int anchor = value < 64 ? 0 : value < 192 ? 128 : 255;
            yield return 0;
            yield return 255;
            yield return 128;
            yield return (value + anchor) / 2;
            yield return value + Math.Sign(anchor - value);
            for (int other = 0; other < 3; other++)
            {
                if (other != index) yield return channels[other];
            }
        }

        private static int Cost(int[] channels) => ChannelCost(channels[0]) + ChannelCost(channels[1]) + ChannelCost(channels[2]);

        private static int ChannelCost(int value) => value switch
        {
            0 => 0,
            255 => 1,
            128 => 2,
            _ => 3 + Math.Min(value, Math.Min(Math.Abs(value - 128), 255 - value))
        };

        /// <summary>Numbers simpler than <paramref name="value"/>: 0, 1, a half, or the value with fewer decimals. A non-finite value has none.</summary>
        internal static IEnumerable<float> SimplerFloats(float value)
        {
            int decimals = Decimals(value);
            var seen = new HashSet<float>();
            foreach (float candidate in new[] { 0f, 1f, 0.5f, MathF.Round(value), MathF.Round(value, 1), MathF.Round(value, 2), MathF.Round(value, 3) })
            {
                if (Decimals(candidate) < decimals && seen.Add(candidate)) yield return candidate;
            }
        }

        private static int Decimals(float value)
        {
            if (!float.IsFinite(value)) return 0;
            for (int digits = 0; digits <= 6; digits++)
            {
                if (MathF.Round(value, digits) == value) return digits;
            }
            return 7;
        }

        // ---------------------------------------------------------------- generators

        /// <summary>
        /// An opaque 8-bit colour: uniform half of the time, otherwise built from channel values at the ends and the middle, or near a
        /// gray, since grays and tied channels are where a hue can go missing.
        /// </summary>
        internal static Colour4 EightBit(Random random)
        {
            switch (random.Next(4))
            {
                case 0:
                    return Bytes(Edge(random), Edge(random), Edge(random));
                case 1:
                    int gray = random.Next(256);
                    return Bytes(Near(random, gray), Near(random, gray), Near(random, gray));
                default:
                    return Bytes(random.Next(256), random.Next(256), random.Next(256));
            }
        }

        /// <summary>A number in [0, 1]: mostly uniform, otherwise an end, a hair inside an end, or a half.</summary>
        internal static float Unit(Random random) => random.Next(10) switch
        {
            0 => 0f,
            1 => 1f,
            2 => 1e-6f,
            3 => 1f - 1e-6f,
            4 => 0.5f,
            _ => (float)random.NextDouble()
        };

        /// <summary>A hue in [0, 360]: mostly uniform, otherwise an end or a multiple of 60 degrees.</summary>
        internal static float Hue(Random random) => random.Next(8) switch
        {
            0 => 0f,
            1 => 360f,
            2 => 60f * random.Next(7),
            _ => (float)(random.NextDouble() * 360.0)
        };

        /// <summary>A square coordinate that may lie past an edge, for drags that leave the square.</summary>
        internal static float Wide(Random random) => (float)(random.NextDouble() * 1.6 - 0.3);

        /// <summary>A hue that may lie past an end of the strip, for drags that leave it.</summary>
        internal static float WideHue(Random random) => (float)(random.NextDouble() * 480.0 - 60.0);

        internal static float Between(Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);

        /// <summary>Text for a number field: in range, out of range, a decimal, a unit, empty or no number.</summary>
        internal static string NumberText(Random random) => random.Next(8) switch
        {
            0 => random.Next(-50, 0).ToString(CultureInfo.InvariantCulture),
            1 => random.Next(256, 1000).ToString(CultureInfo.InvariantCulture),
            2 => (random.NextDouble() * 300).ToString("0.##", CultureInfo.InvariantCulture),
            3 => "abc",
            4 => "",
            5 => random.Next(0, 101).ToString(CultureInfo.InvariantCulture) + "%",
            _ => random.Next(0, 361).ToString(CultureInfo.InvariantCulture)
        };

        /// <summary>Text for the hex field: six digits mostly, sometimes the three-digit shorthand or an incomplete draft, with or without '#'.</summary>
        internal static string HexText(Random random)
        {
            const string digits = "0123456789ABCDEFabcdef";
            int length = random.Next(8) switch
            {
                0 => 3,
                1 => random.Next(1, 6),
                _ => 6
            };
            var text = new char[length];
            for (int i = 0; i < length; i++) text[i] = digits[random.Next(digits.Length)];
            return (random.Next(4) == 0 ? "#" : "") + new string(text);
        }

        /// <summary>
        /// Inputs that leave the picker on a canonical colour finer than 8 bits: a pressed hue and square point, sometimes then a
        /// gray or a black that keeps the hue. Rebuilding such a colour from its 8-bit colour would move it.
        /// </summary>
        internal static List<PickerStep> FineSetup(Random random)
        {
            var steps = new List<PickerStep>();
            if (random.Next(4) != 0) steps.Add(PickerSteps.PressHue(Hue(random)));
            if (random.Next(4) != 0) steps.Add(PickerSteps.PressSquare(Unit(random), Unit(random)));
            switch (random.Next(6))
            {
                case 0:
                    steps.Add(PickerSteps.HomeOnSquare);
                    break;
                case 1:
                    steps.Add(PickerSteps.PressSquare(Unit(random), 0f));
                    break;
            }
            return steps;
        }

        private static int Edge(Random random) => EdgeChannels[random.Next(EdgeChannels.Length)];

        private static int Near(Random random, int value) => Math.Clamp(value + random.Next(-2, 3), 0, 255);

        // ---------------------------------------------------------------- colours and text

        internal static Colour4 Bytes(int red, int green, int blue) => new((byte)red, (byte)green, (byte)blue);

        internal static int[] BytesOf(Colour4 colour) =>
            new[] { UiColourMath.ToByte(colour.R), UiColourMath.ToByte(colour.G), UiColourMath.ToByte(colour.B) };

        internal static string HexOf(int red, int green, int blue) => $"#{red:X2}{green:X2}{blue:X2}";

        /// <summary>A float as C# source, so a counterexample can be pasted into a test.</summary>
        internal static string F(float value) =>
            float.IsNaN(value) ? "float.NaN"
            : float.IsPositiveInfinity(value) ? "float.PositiveInfinity"
            : float.IsNegativeInfinity(value) ? "float.NegativeInfinity"
            : value.ToString("R", CultureInfo.InvariantCulture) + "f";

        /// <summary>A colour as C# source: its hex text when it is opaque and in whole 8-bit channels.</summary>
        internal static string Describe(Colour4 colour) =>
            colour.A == 1f && UiColourMath.ToEightBit(colour) == colour
                ? $"Colour4.FromHex(\"{HexColour.Format(colour)}\")"
                : $"new Colour4({F(colour.R)}, {F(colour.G)}, {F(colour.B)}, {F(colour.A)})";

        // ---------------------------------------------------------------- input without assertions

        // A replayed input must not assert: NUnit records a failed assertion even when it is caught, so a shrink could not try it.

        internal static void PressKey(ColourPicker picker, Key key, bool shift = false, bool control = false)
        {
            var modifiers = (shift ? ModifierKeys.Shift : ModifierKeys.None) | (control ? ModifierKeys.Control : ModifierKeys.None);
            picker.HandleKey(key, modifiers);
        }

        /// <summary>Tabs forward until <paramref name="part"/> has the focus; one lap at most.</summary>
        internal static void FocusOn(ColourPicker picker, ColourPickerPart part)
        {
            for (int i = 0; i < 7 && picker.IsOpen && picker.Snapshot.Focus != part; i++) PressKey(picker, Key.Tab);
        }

        internal static Vector2 HuePoint(ColourPicker picker, float hue) => ColourPickerLayout.HueHandle(picker.Origin, hue);

        /// <summary>A point on the panel that is no part (the swatch pair): a press there ends a field being typed in, committing it.</summary>
        internal static Vector2 AwayPoint(ColourPicker picker) => Centre(ColourPickerLayout.Pair(picker.Origin));

        // ---------------------------------------------------------------- the invariants of every state

        /// <summary>
        /// The invariants every picker state keeps: the canonical colour is finite and in range, the reported colour is its 8-bit
        /// colour, the snapshot agrees, the red, green and blue fields are the hex text's channels, hue shows 0 to 360 degrees and
        /// the other HSL and HSB channels 0 to 100 percent, each the canonical value rounded.
        /// </summary>
        internal static PropertyFailure? DisplayFailure(ColourPicker picker)
        {
            var snapshot = picker.Snapshot;
            float h = snapshot.Hue, s = snapshot.Saturation, v = snapshot.Brightness;
            if (!(h >= 0f && h <= 360f && s >= 0f && s <= 1f && v >= 0f && v <= 1f))
                return new PropertyFailure("canonical colour out of range", $"h={F(h)} s={F(s)} v={F(v)}");

            var colour = picker.Colour;
            if (colour != UiColourMath.ToEightBit(colour)) return new PropertyFailure("colour not in whole 8-bit channels", Describe(colour));
            string canonical = HexColour.Format(UiColourMath.FromHsv(h, s, v));
            if (picker.Hex != canonical)
                return new PropertyFailure("colour is not the canonical colour", $"{picker.Hex} for h={F(h)} s={F(s)} v={F(v)}, which is {canonical}");
            if (snapshot.Colour != colour) return new PropertyFailure("snapshot colour stale", $"{HexColour.Format(snapshot.Colour)} for {picker.Hex}");
            if (!snapshot.HexEditing && snapshot.Hex != picker.Hex)
                return new PropertyFailure("hex text disagrees with the colour", $"{snapshot.Hex} for {picker.Hex}");

            string[] labels = snapshot.Mode switch
            {
                ColourPickerMode.Rgb => new[] { "R", "G", "B" },
                ColourPickerMode.Hsl => new[] { "H", "S", "L" },
                _ => new[] { "H", "S", "B" }
            };
            if (!snapshot.Labels.SequenceEqual(labels)) return new PropertyFailure("labels disagree with the mode", $"{string.Join("", snapshot.Labels)} in {snapshot.Mode}");

            int[] bytes = BytesOf(colour);
            var hsl = UiColourMath.HsvToHsl(h, s, v);
            for (int i = 0; i < 3; i++)
            {
                string shown = snapshot.Values[i];
                if (snapshot.Mode == ColourPickerMode.Rgb)
                {
                    if (shown != bytes[i].ToString(CultureInfo.InvariantCulture))
                        return new PropertyFailure("RGB field disagrees with the hex text", $"field {i} shows {shown} for {picker.Hex}");
                    continue;
                }

                string unit = i == 0 ? "°" : "%";
                int max = i == 0 ? 360 : 100;
                if (!shown.EndsWith(unit, StringComparison.Ordinal)
                    || !int.TryParse(shown[..^unit.Length], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value > max)
                    return new PropertyFailure("field out of range", $"field {i} shows {shown} in {snapshot.Mode}");
                float exact = i == 0 ? h
                    : snapshot.Mode == ColourPickerMode.Hsb ? (i == 1 ? s : v) * 100f
                    : (i == 1 ? hsl.S : hsl.L) * 100f;
                if (Math.Abs(value - exact) > 0.5f + 1e-3f)
                    return new PropertyFailure("field disagrees with the canonical colour", $"field {i} shows {shown} for {exact} in {snapshot.Mode}");
            }
            return null;
        }
    }

    /// <summary>The inputs the colour picker property tests replay, each named as it reads in a counterexample.</summary>
    internal static class PickerSteps
    {
        /// <summary>How a typed field is left: Tab commits, a press on no part commits, or the draft stays open.</summary>
        internal enum Commit
        {
            Tab,
            PressAway,
            Leave
        }

        /// <summary>How the value a number field shows is typed back: each spelling reads as the same number.</summary>
        internal enum Spelling
        {
            Untyped,
            Bare,
            LeadingZero,
            TrailingPoint,
            Comma,
            Spaced,
            WithPercent,
            AfterBackspace,
            Verbatim
        }

        /// <summary>How the hex text is typed back.</summary>
        internal enum HexSpelling
        {
            Untyped,
            Upper,
            Lower,
            WithHash,
            Short
        }

        /// <summary>The label of an input that commits the field being typed in.</summary>
        internal const string Commits = "commits";

        internal static readonly PickerStep Poll = new("Poll", _ => { }) { Polls = true };

        internal static readonly PickerStep PressAway = new("PressAway", p => Click(p, AwayPoint(p)));

        internal static readonly PickerStep CancelPointer = new("CancelPointer", p => p.CancelPointer());

        internal static readonly PickerStep LightDismiss = new("LightDismiss", p => p.LightDismiss()) { Closes = ColourPickerResult.ClosedKeep };

        internal static readonly PickerStep HomeOnSquare = new("HomeOnSquare", p =>
        {
            FocusOn(p, ColourPickerPart.Square);
            PressKey(p, Key.Home);
        });

        /// <summary>
        /// Esc while the list is open or a field holds a draft, which closes or reverts that; never the Esc that closes the picker.
        /// A field holds a draft once something was typed or deleted in it, which is when its text is no longer selected.
        /// </summary>
        internal static readonly PickerStep EscapeIfBusy = new("EscIfBusy", p =>
        {
            var s = p.Snapshot;
            bool typedHex = s.HexEditing && !s.HexSelected;
            bool typedField = Enumerable.Range(0, 3).Any(field => s.DraftOf(field) != null && !s.DraftSelected(field));
            if (s.ModeListOpen || typedHex || typedField) PressKey(p, Key.Escape);
        });

        /// <summary>Opens the mode list from the keyboard, moves the highlight, and closes it with Esc without picking.</summary>
        internal static readonly PickerStep ModeListThenEscape = new("ModeListThenEsc", p =>
        {
            FocusOn(p, ColourPickerPart.Mode);
            if (p.Snapshot.Focus != ColourPickerPart.Mode) return;
            if (!p.Snapshot.ModeListOpen) PressKey(p, Key.Enter);
            PressKey(p, Key.Down);
            PressKey(p, Key.Escape);
        });

        private static readonly Key[] NavigationKeys =
        {
            Key.Left, Key.Right, Key.Up, Key.Down, Key.PageUp, Key.PageDown, Key.Home, Key.End, Key.Space, Key.BackSpace, Key.F5
        };

        private static readonly string[] Garbage = { "abc", "", "-", ".", "1e3", "x7" };

        private static readonly string[] IncompleteHex = { "1", "12", "1234", "12345", "#", "zz" };

        // ---------------------------------------------------------------- pointer

        internal static PickerStep PressSquare(float s, float v) =>
            new($"PressSquare({F(s)}, {F(v)})", p => Click(p, SquarePoint(p, s, v)), Rounder(a => PressSquare(a[0], a[1]), s, v));

        internal static PickerStep DragSquare(float s0, float v0, float s1, float v1) =>
            new($"DragSquare({F(s0)}, {F(v0)} to {F(s1)}, {F(v1)})", p =>
            {
                p.PointerDown(SquarePoint(p, s0, v0));
                var end = SquarePoint(p, s1, v1);
                p.PointerMoved(end);
                p.PointerUp(end);
            }, Rounder(a => DragSquare(a[0], a[1], a[2], a[3]), s0, v0, s1, v1));

        internal static PickerStep PressHue(float hue) =>
            new($"PressHue({F(hue)})", p => Click(p, HuePoint(p, hue)), Rounder(a => PressHue(a[0]), hue));

        internal static PickerStep DragHue(float from, float to) =>
            new($"DragHue({F(from)} to {F(to)})", p =>
            {
                p.PointerDown(HuePoint(p, from));
                var end = HuePoint(p, to);
                p.PointerMoved(end);
                p.PointerUp(end);
            }, Rounder(a => DragHue(a[0], a[1]), from, to));

        internal static PickerStep DownOnSquare(float s, float v) =>
            new($"PointerDown(square {F(s)}, {F(v)})", p => p.PointerDown(SquarePoint(p, s, v)), Rounder(a => DownOnSquare(a[0], a[1]), s, v));

        internal static PickerStep MoveOverSquare(float s, float v) =>
            new($"PointerMoved(square {F(s)}, {F(v)})", p => p.PointerMoved(SquarePoint(p, s, v)), Rounder(a => MoveOverSquare(a[0], a[1]), s, v));

        internal static PickerStep UpOverSquare(float s, float v) =>
            new($"PointerUp(square {F(s)}, {F(v)})", p => p.PointerUp(SquarePoint(p, s, v)), Rounder(a => UpOverSquare(a[0], a[1]), s, v));

        internal static PickerStep DownOnHue(float hue) =>
            new($"PointerDown(hue {F(hue)})", p => p.PointerDown(HuePoint(p, hue)), Rounder(a => DownOnHue(a[0]), hue));

        internal static PickerStep MoveOverHue(float hue) =>
            new($"PointerMoved(hue {F(hue)})", p => p.PointerMoved(HuePoint(p, hue)), Rounder(a => MoveOverHue(a[0]), hue));

        /// <summary>A pointer move to a point given from the panel's top-left corner, finite or not.</summary>
        internal static PickerStep MoveTo(float x, float y) =>
            new($"PointerMoved(panel {F(x)}, {F(y)})", p => p.PointerMoved(p.Origin + new Vector2(x, y)), Rounder(a => MoveTo(a[0], a[1]), x, y));

        /// <summary>A button release at a point given from the panel's top-left corner, finite or not.</summary>
        internal static PickerStep UpAt(float x, float y) =>
            new($"PointerUp(panel {F(x)}, {F(y)})", p => p.PointerUp(p.Origin + new Vector2(x, y)), Rounder(a => UpAt(a[0], a[1]), x, y));

        // ---------------------------------------------------------------- keys

        internal static PickerStep KeyPress(Key key, bool shift = false, bool control = false) =>
            new(KeyName(key, shift, control), p => PressKey(p, key, shift, control))
            {
                Closes = key == Key.Escape ? ColourPickerResult.ClosedRevert
                    : key is Key.Enter or Key.KeypadEnter ? ColourPickerResult.ClosedKeep
                    : (ColourPickerResult?)null
            };

        internal static PickerStep KeyPresses(Key key, int times, bool shift = false) =>
            new($"{KeyName(key, shift, false)} x{times}", p =>
            {
                for (int i = 0; i < times; i++) PressKey(p, key, shift);
            }, () => times > 1 ? new[] { KeyPresses(key, times / 2, shift), KeyPresses(key, times - 1, shift) } : Array.Empty<PickerStep>());

        internal static PickerStep Tabs(int times, bool backwards = false) =>
            new($"{(backwards ? "Shift+Tab" : "Tab")} x{times}", p =>
            {
                for (int i = 0; i < times; i++) PressKey(p, Key.Tab, backwards);
            }, () => times > 1 ? new[] { Tabs(times / 2, backwards), Tabs(times - 1, backwards) } : Array.Empty<PickerStep>())
            {
                Label = Commits
            };

        internal static PickerStep Focus(ColourPickerPart part) => new($"FocusOn({part})", p => FocusOn(p, part));

        private static string KeyName(Key key, bool shift, bool control) => (control ? "Ctrl+" : "") + (shift ? "Shift+" : "") + key;

        // ---------------------------------------------------------------- typed fields

        internal static PickerStep TypeInField(int field, string text, Commit commit) =>
            new($"TypeInField({field}, \"{text}\", {commit})", p =>
            {
                StartField(p, field);
                Type(p, text);
                Finish(p, commit);
            });

        /// <summary>Types the value number field <paramref name="field"/> shows back into it, spelled as <paramref name="spelling"/>.</summary>
        internal static PickerStep RetypeField(int field, Spelling spelling, Commit commit) =>
            new($"RetypeField({field}, {spelling}, {commit})", p =>
            {
                StartField(p, field);
                string shown = p.Snapshot.Values[field];
                if (spelling == Spelling.AfterBackspace) PressKey(p, Key.BackSpace);
                if (spelling != Spelling.Untyped) Type(p, Spell(shown, spelling));
                Finish(p, commit);
            });

        internal static PickerStep TypeHex(string text, Commit commit) =>
            new($"TypeHex(\"{text}\", {commit})", p =>
            {
                StartHex(p);
                Type(p, text);
                Finish(p, commit);
            });

        /// <summary>Types the colour's own hex text back into the hex field, spelled as <paramref name="spelling"/>.</summary>
        internal static PickerStep RetypeHex(HexSpelling spelling, Commit commit) =>
            new($"RetypeHex({spelling}, {commit})", p =>
            {
                StartHex(p);
                if (spelling != HexSpelling.Untyped) Type(p, SpellHex(p.Hex, spelling));
                Finish(p, commit);
            });

        /// <summary>
        /// Types <paramref name="other"/> into the hex field, which shows as it completes, then the colour's own hex text again, and
        /// ends the edit with a commit or Esc: as a whole the edit changes nothing.
        /// </summary>
        internal static PickerStep HexDetour(string other, Commit commit, bool escape) =>
            new($"HexDetour(\"{other}\", {(escape ? "Esc" : commit.ToString())})", p =>
            {
                StartHex(p);
                string own = p.Hex;
                Type(p, other);
                PressKey(p, Key.BackSpace, control: true);
                Type(p, own[1..]);
                if (escape) PressKey(p, Key.Escape);
                else Finish(p, commit);
            });

        /// <summary>Types <paramref name="other"/> into a number field, then either Esc or the value it shows again and a commit: as a whole the edit changes nothing.</summary>
        internal static PickerStep FieldDetour(int field, string other, Commit commit, bool escape) =>
            new($"FieldDetour({field}, \"{other}\", {(escape ? "Esc" : commit.ToString())})", p =>
            {
                StartField(p, field);
                string shown = p.Snapshot.Values[field];
                Type(p, other);
                if (escape)
                {
                    // Text the field refuses leaves it untouched, and Esc on an untouched field closes the picker instead.
                    if (!p.Snapshot.DraftSelected(field)) PressKey(p, Key.Escape);
                    return;
                }
                PressKey(p, Key.BackSpace, control: true);
                Type(p, Spell(shown, Spelling.Bare));
                Finish(p, commit);
            });

        internal static string Spell(string shown, Spelling spelling)
        {
            string number = NumberEntry.Split(shown).Number;
            return spelling switch
            {
                Spelling.LeadingZero => "0" + number,
                Spelling.TrailingPoint => number + ".0",
                Spelling.Comma => number + ",0",
                Spelling.Spaced => " " + number + " ",
                Spelling.WithPercent => shown.EndsWith('%') ? number + "%" : number,
                Spelling.Verbatim => shown,
                _ => number
            };
        }

        internal static string SpellHex(string hex, HexSpelling spelling)
        {
            string digits = hex[1..];
            bool shorthand = digits[0] == digits[1] && digits[2] == digits[3] && digits[4] == digits[5];
            return spelling switch
            {
                HexSpelling.Lower => digits.ToLowerInvariant(),
                HexSpelling.WithHash => hex,
                HexSpelling.Short when shorthand => $"{digits[0]}{digits[2]}{digits[4]}",
                _ => digits
            };
        }

        // Presses the number field, so it is typed in with its value selected; a draft typed into it before is cleared first.
        private static void StartField(ColourPicker p, int field)
        {
            CloseList(p);
            Click(p, ChannelCentre(p, field));
            if (p.Snapshot.DraftOf(field) != null && !p.Snapshot.DraftSelected(field)) PressKey(p, Key.BackSpace, control: true);
        }

        private static void StartHex(ColourPicker p)
        {
            CloseList(p);
            Click(p, Centre(ColourPickerLayout.Hex(p.Origin)));
            if (p.Snapshot.HexEditing && !p.Snapshot.HexSelected) PressKey(p, Key.BackSpace, control: true);
        }

        private static void Finish(ColourPicker p, Commit commit)
        {
            if (commit == Commit.Tab) PressKey(p, Key.Tab);
            else if (commit == Commit.PressAway) Click(p, AwayPoint(p));
        }

        // A press on a part while the mode list is open would only close the list (or pick a mode under it), so it is closed first.
        private static void CloseList(ColourPicker p)
        {
            if (p.Snapshot.ModeListOpen) PressKey(p, Key.Escape);
        }

        // ---------------------------------------------------------------- mode

        internal static PickerStep ModeByPointer(ColourPickerMode mode) =>
            new($"ModeByPointer({mode})", p =>
            {
                CloseList(p);
                Click(p, Centre(ColourPickerLayout.Mode(p.Origin)));
                Click(p, Centre(ColourPickerLayout.ModeOption(p.Snapshot.ModeListRect, (int)mode)));
            });

        internal static PickerStep ModeByKeys(ColourPickerMode mode, bool space) =>
            new($"ModeByKeys({mode}, {(space ? "Space" : "Enter")})", p =>
            {
                FocusOn(p, ColourPickerPart.Mode);
                if (p.Snapshot.Focus != ColourPickerPart.Mode) return;
                var pick = space ? Key.Space : Key.Enter;
                if (!p.Snapshot.ModeListOpen) PressKey(p, pick);
                PressKey(p, Key.Up);
                PressKey(p, Key.Up);
                for (int i = 0; i < (int)mode; i++) PressKey(p, Key.Down);
                PressKey(p, pick);
            });

        // ---------------------------------------------------------------- generators

        /// <summary>
        /// An input that must leave the colour as it is: a mode switch, a field or the hex text committed as shown (or typed back,
        /// or no number, or incomplete, or typed back after a detour through another value), Tab, Esc on a draft or the list, a hover.
        /// </summary>
        internal static PickerStep Unchanging(Random r) => r.Next(15) switch
        {
            13 => HexDetour(HexText(r), r.Next(2) == 0 ? Commit.Tab : Commit.PressAway, r.Next(3) == 0),
            14 => FieldDetour(r.Next(3), NumberText(r), r.Next(2) == 0 ? Commit.Tab : Commit.PressAway, r.Next(3) == 0),
            0 => ModeByPointer(Modes[r.Next(3)]),
            1 => ModeByKeys(Modes[r.Next(3)], r.Next(2) == 0),
            2 => ModeListThenEscape,
            3 or 4 => RetypeField(r.Next(3), (Spelling)r.Next(9), (Commit)r.Next(3)),
            5 or 6 => RetypeHex((HexSpelling)r.Next(5), (Commit)r.Next(3)),
            7 => Tabs(1 + r.Next(7), r.Next(3) == 0),
            8 => EscapeIfBusy,
            9 => TypeInField(r.Next(3), Garbage[r.Next(Garbage.Length)], (Commit)r.Next(3)),
            10 => TypeHex(IncompleteHex[r.Next(IncompleteHex.Length)], (Commit)r.Next(3)),
            11 => PressAway,
            _ => MoveTo(Between(r, -20f, ColourPickerLayout.Width + 20f), Between(r, -20f, ColourPickerLayout.BaseHeight + 20f))
        };

        /// <summary>Any input a surface may give, a poll among them; the inputs that close the picker are rare, so most sessions run on.</summary>
        internal static PickerStep AnyInput(Random r) => r.Next(40) switch
        {
            < 6 => Poll,
            < 8 => PressSquare(Unit(r), Unit(r)),
            < 10 => DragSquare(Unit(r), Unit(r), Wide(r), Wide(r)),
            < 11 => PressHue(Hue(r)),
            < 12 => DragHue(Hue(r), WideHue(r)),
            < 13 => DownOnSquare(Unit(r), Unit(r)),
            < 14 => MoveOverSquare(Wide(r), Wide(r)),
            < 15 => UpOverSquare(Wide(r), Wide(r)),
            < 19 => KeyPress(NavigationKeys[r.Next(NavigationKeys.Length)], r.Next(3) == 0),
            < 21 => Tabs(1 + r.Next(3), r.Next(3) == 0),
            < 24 => TypeInField(r.Next(3), NumberText(r), (Commit)r.Next(3)),
            < 26 => TypeHex(HexText(r), (Commit)r.Next(3)),
            < 28 => ModeByPointer(Modes[r.Next(3)]),
            < 29 => ModeByKeys(Modes[r.Next(3)], r.Next(2) == 0),
            < 30 => MoveTo(Between(r, -20f, ColourPickerLayout.Width + 20f), Between(r, -20f, ColourPickerLayout.BaseHeight + 20f)),
            < 31 => PressAway,
            < 32 => CancelPointer,
            < 34 => RetypeField(r.Next(3), (Spelling)r.Next(9), (Commit)r.Next(3)),
            < 35 => KeyPress(Key.BackSpace, control: true),
            < 36 => EscapeIfBusy,
            < 37 => KeyPresses(NavigationKeys[r.Next(8)], 2 + r.Next(20), r.Next(2) == 0),
            < 38 => r.Next(3) switch
            {
                0 => KeyPress(Key.Escape),
                1 => KeyPress(r.Next(2) == 0 ? Key.Enter : Key.KeypadEnter),
                _ => LightDismiss
            },
            _ => ModeListThenEscape
        };

        /// <summary>Shrinking candidates for a step with number parameters: the same step with one of them made simpler.</summary>
        internal static Func<IEnumerable<PickerStep>> Rounder(Func<float[], PickerStep> make, params float[] values) => () => RounderSteps(make, values);

        private static IEnumerable<PickerStep> RounderSteps(Func<float[], PickerStep> make, float[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                foreach (float simpler in SimplerFloats(values[i]))
                {
                    float[] next = (float[])values.Clone();
                    next[i] = simpler;
                    yield return make(next);
                }
            }
        }
    }
}
