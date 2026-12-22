using System.Globalization;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.Tests.ColourPickerPropertyKit;
using static OpenRT.Tests.PickerSteps;

namespace OpenRT.Tests
{
    /// <summary>
    /// The colour picker's canonical colour as laws over seeded random sessions: every way to the gray axis keeps the hue, unchanged
    /// commits, mode switches and Tab never move the colour, and a field typed back as it shows changes nothing.
    /// </summary>
    [TestFixture]
    public class ColourPickerStatePropertyTests
    {
        // What a route to the gray axis must reach: saturation or value at exactly 0, or (for typed RGB and hex) a gray colour.
        private const string Axis = "axis";
        private const string Gray = "gray";

        private static readonly string[] RouteNames =
        {
            "DragToGray", "DragToBlack", "HomeToGray", "ShiftLeftToGray", "LeftToGray", "PageDownToBlack", "DownToBlack", "HsbSaturationTyped",
            "HsbBrightnessTyped", "HsbSaturationStepped", "HslSaturationTyped", "HslLightnessToBlack", "HslLightnessToWhite", "HexGray",
            "RgbFieldToGray"
        };

        private static readonly string[] ZeroTexts = { "0", "0%", "-5", "-0.4", "−12" };
        private static readonly string[] FullTexts = { "100", "100%", "150", "100.4" };

        private static readonly Spelling[] SameNumber =
        {
            Spelling.Bare, Spelling.LeadingZero, Spelling.TrailingPoint, Spelling.Comma, Spelling.Spaced, Spelling.WithPercent, Spelling.AfterBackspace
        };

        // ---------------------------------------------------------------- hue keeping

        [Test]
        [CancelAfter(TimeLimit)]
        public void EveryWayToTheGrayAxisKeepsTheHue()
        {
            var ran = new Dictionary<string, int>();

            ForAll("hue keeping", 2001, HueKeepingSession, session => HueKept(session, ran), SimplerSessions);

            string counts = string.Join(", ", ran.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}"));
            TestContext.Out.WriteLine($"routes that ran: {counts}");
            Assert.That(ran.Keys, Is.EquivalentTo(RouteNames), $"every route to the gray axis ran: {counts}");
            Assert.That(ran.Values.Min(), Is.GreaterThanOrEqualTo(20), $"each route ran at least 20 times: {counts}");
        }

        private static PickerSession HueKeepingSession(Random r)
        {
            var route = Route(r);
            var setup = new List<PickerStep>();
            switch (r.Next(5))
            {
                case 0:
                    setup.Add(PressHue(Hue(r)));
                    break;
                case 1:
                    setup.Add(DragHue(Hue(r), WideHue(r)));
                    break;
                case 2:
                    setup.Add(HueTyped((int)MathF.Round(Hue(r))));
                    break;
                case 3:
                    setup.Add(HueKeys(r.Next(2) == 0 ? Key.Right : Key.Left, 1 + r.Next(60), r.Next(2) == 0));
                    break;
            }
            if (route.Name.StartsWith("RgbFieldToGray", StringComparison.Ordinal) && r.Next(4) != 0)
            {
                // About one byte off the gray axis, whatever the hue: the middle channel rounds onto one of the other two, so one RGB
                // field edit makes the colour gray.
                float value = Between(r, 0.2f, 1f);
                setup.Add(PressSquare(Between(r, 0.6f, 1.4f) / (255f * value), value));
            }
            else
            {
                switch (r.Next(3))
                {
                    case 0:
                        setup.Add(PressSquare(Unit(r), Unit(r)));
                        break;
                    case 1:
                        setup.Add(DragSquare(Unit(r), Unit(r), Wide(r), Wide(r)));
                        break;
                }
                // Sometimes the colour is on the gray axis already, keeping its hue, and the route takes the other channel to 0.
                if (r.Next(4) == 0) setup.Add(r.Next(2) == 0 ? HomeOnSquare : PressSquare(Unit(r), 0f));
            }
            var opening = EightBit(r);
            var mode = Modes[r.Next(3)];
            return new PickerSession(opening, mode, false, setup, new[] { route });
        }

        private static PickerStep Route(Random r)
        {
            var commit = r.Next(2) == 0 ? Commit.Tab : Commit.PressAway;
            switch (r.Next(15))
            {
                case 0:
                    return DragToGray(Unit(r), Unit(r), Unit(r), Wide(r));
                case 1:
                    return DragToBlack(Unit(r), Unit(r), Wide(r), Unit(r));
                case 2:
                    return SquareKeys("HomeToGray", Key.Home, 1, false);
                case 3:
                    return SquareKeys("ShiftLeftToGray", Key.Left, 11, true);
                case 4:
                    return SquareKeys("LeftToGray", Key.Left, 101, false);
                case 5:
                    return SquareKeys("PageDownToBlack", Key.PageDown, 11, false);
                case 6:
                    return SquareKeys("DownToBlack", Key.Down, 101, false);
                case 7:
                    return TypedToEnd("HsbSaturationTyped", ColourPickerMode.Hsb, 1, ZeroTexts[r.Next(ZeroTexts.Length)], commit, "0%");
                case 8:
                    return TypedToEnd("HsbBrightnessTyped", ColourPickerMode.Hsb, 2, ZeroTexts[r.Next(ZeroTexts.Length)], commit, "0%");
                case 9:
                    return SaturationStepped(r.Next(2) == 0);
                case 10:
                    return TypedToEnd("HslSaturationTyped", ColourPickerMode.Hsl, 1, ZeroTexts[r.Next(ZeroTexts.Length)], commit, "0%");
                case 11:
                    return TypedToEnd("HslLightnessToBlack", ColourPickerMode.Hsl, 2, ZeroTexts[r.Next(ZeroTexts.Length)], commit, "0%");
                case 12:
                    return TypedToEnd("HslLightnessToWhite", ColourPickerMode.Hsl, 2, FullTexts[r.Next(FullTexts.Length)], commit, "100%");
                case 13:
                    var spelling = (HexSpelling)(1 + r.Next(4));
                    // The shorthand reads as a colour only when committed, so it is never left open.
                    return HexGray(r.Next(256), spelling, spelling == HexSpelling.Short ? commit : (Commit)r.Next(3));
                default:
                    return RgbFieldToGray(commit);
            }
        }

        private static PropertyFailure? HueKept(PickerSession session, Dictionary<string, int> ran)
        {
            if (session.Steps.Count == 0) return null;
            var picker = session.Open();
            foreach (var step in session.Setup) step.Apply(picker);
            var route = session.Steps[^1];
            float hue = picker.Snapshot.Hue;
            if (route.Applies is { } applies && !applies(picker)) return null;

            route.Apply(picker);

            string name = route.Name.Split('(')[0];
            ran[name] = ran.GetValueOrDefault(name) + 1;
            var after = picker.Snapshot;
            string state = $"{picker.Hex}, s={F(after.Saturation)}, v={F(after.Brightness)}";
            if (!after.Hue.Equals(hue)) return new PropertyFailure("hue moved", $"{F(hue)} became {F(after.Hue)} at {state}");
            if (route.Label == Axis && after.Saturation != 0f && after.Brightness != 0f) return new PropertyFailure("gray axis not reached", state);
            var colour = picker.Colour;
            if (!(colour.R == colour.G && colour.G == colour.B)) return new PropertyFailure("colour not gray", state);
            if (after.Mode != ColourPickerMode.Rgb && after.Values[0] != $"{(int)Math.Round(hue)}°")
                return new PropertyFailure("hue field moved", $"shows {after.Values[0]} for hue {F(hue)}");
            return DisplayFailure(picker);
        }

        private static PickerStep HueTyped(int hue) =>
            new($"HueTyped({hue})", p =>
            {
                ModeByPointer(ColourPickerMode.Hsb).Apply(p);
                TypeInField(0, hue.ToString(CultureInfo.InvariantCulture), Commit.Tab).Apply(p);
            });

        private static PickerStep HueKeys(Key key, int times, bool shift) =>
            new($"HueKeys({(shift ? "Shift+" : "")}{key} x{times})", p =>
            {
                FocusOn(p, ColourPickerPart.Hue);
                for (int i = 0; i < times; i++) PressKey(p, key, shift);
            }, () => times > 1 ? new[] { HueKeys(key, times / 2, shift) } : Array.Empty<PickerStep>());

        private static PickerStep DragToGray(float s0, float v0, float past, float v1) =>
            new($"DragToGray({F(s0)}, {F(v0)}, {F(past)} past the left edge, {F(v1)})", DragSquare(s0, v0, -past, v1).Apply,
                Rounder(a => DragToGray(a[0], a[1], a[2], a[3]), s0, v0, past, v1)) { Label = Axis };

        private static PickerStep DragToBlack(float s0, float v0, float s1, float past) =>
            new($"DragToBlack({F(s0)}, {F(v0)}, {F(s1)}, {F(past)} past the bottom edge)", DragSquare(s0, v0, s1, -past).Apply,
                Rounder(a => DragToBlack(a[0], a[1], a[2], a[3]), s0, v0, s1, past)) { Label = Axis };

        private static PickerStep SquareKeys(string name, Key key, int times, bool shift) =>
            new($"{name}({(shift ? "Shift+" : "")}{key} x{times})", p =>
            {
                FocusOn(p, ColourPickerPart.Square);
                for (int i = 0; i < times; i++) PressKey(p, key, shift);
            }) { Label = Axis };

        // A field of the given mode typed to its end. A field that shows that end already is committed unchanged, which by design
        // moves nothing, so the route applies only when it does not.
        private static PickerStep TypedToEnd(string name, ColourPickerMode mode, int field, string text, Commit commit, string endShown) =>
            new($"{name}(\"{text}\", {commit})", TypeInField(field, text, commit).Apply)
            {
                Label = Axis,
                Applies = p =>
                {
                    ModeByPointer(mode).Apply(p);
                    return p.Snapshot.Values[field] != endShown;
                }
            };

        private static PickerStep SaturationStepped(bool big) =>
            new($"HsbSaturationStepped({(big ? "Shift+Down x11" : "Down x101")})", p =>
            {
                FocusOn(p, ColourPickerPart.Field2);
                for (int i = 0; i < (big ? 11 : 101); i++) PressKey(p, Key.Down, big);
            })
            {
                Label = Axis,
                Applies = p =>
                {
                    ModeByPointer(ColourPickerMode.Hsb).Apply(p);
                    return true;
                }
            };

        private static PickerStep HexGray(int level, HexSpelling spelling, Commit commit)
        {
            string text = SpellHex(HexOf(level, level, level), spelling);
            return new PickerStep($"HexGray(\"{text}\", {commit})", TypeHex(text, commit).Apply) { Label = Gray };
        }

        private static PickerStep RgbFieldToGray(Commit commit) =>
            new($"RgbFieldToGray({commit})", p =>
            {
                if (OddChannel(p) is not { } odd) return;
                TypeInField(odd.Field, odd.Value.ToString(CultureInfo.InvariantCulture), commit).Apply(p);
            })
            {
                Label = Gray,
                Applies = p =>
                {
                    ModeByPointer(ColourPickerMode.Rgb).Apply(p);
                    return OddChannel(p) != null;
                }
            };

        // The one channel that differs from the other two, which are equal, and their value: one RGB field edit makes it gray.
        private static (int Field, int Value)? OddChannel(ColourPicker picker)
        {
            int[] b = BytesOf(picker.Colour);
            if (b[0] == b[1] && b[2] != b[0]) return (2, b[0]);
            if (b[0] == b[2] && b[1] != b[0]) return (1, b[0]);
            if (b[1] == b[2] && b[0] != b[1]) return (0, b[1]);
            return null;
        }

        // ---------------------------------------------------------------- no drift

        [Test]
        [CancelAfter(TimeLimit)]
        public void UnchangedCommitsModeSwitchesAndTabNeverMoveTheColour()
        {
            ForAll("no drift", 2101, random => new PickerSession(EightBit(random), Modes[random.Next(3)], random.Next(4) == 0, FineSetup(random),
                Enumerable.Range(0, 1 + random.Next(30)).Select(_ => Unchanging(random)).ToList()), session => Unmoved(session, remarksAllowed: true), SimplerSessions);
        }

        // ---------------------------------------------------------------- field round trip

        [Test]
        [CancelAfter(TimeLimit)]
        public void EveryFieldTypedBackAsItShowsLeavesTheColourInEveryMode()
        {
            ForAll("field round trip", 2201, random => new PickerSession(EightBit(random), Modes[random.Next(3)], false, FineSetup(random), RetypeEveryField(random)),
                session => Unmoved(session, remarksAllowed: false), SimplerSessions);
        }

        [Test]
        [CancelAfter(TimeLimit)]
        public void EveryFieldTypedBackWithItsUnitLeavesTheColourWithoutARemark()
        {
            ForAll("field typed back with its unit", 2202, random => new PickerSession(EightBit(random), Modes[random.Next(3)], false, FineSetup(random),
                Modes.SelectMany(mode => new[]
                {
                    ModeByPointer(mode), RetypeField(0, Spelling.Verbatim, Commit.Tab), RetypeField(1, Spelling.Verbatim, Commit.Tab),
                    RetypeField(2, Spelling.Verbatim, Commit.Tab)
                }).ToList()), session => Unmoved(session, remarksAllowed: false), SimplerSessions);
        }

        private static List<PickerStep> RetypeEveryField(Random random)
        {
            var steps = new List<PickerStep>();
            foreach (var mode in Modes.OrderBy(_ => random.Next()))
            {
                steps.Add(ModeByPointer(mode));
                for (int field = 0; field < 3; field++)
                {
                    steps.Add(RetypeField(field, SameNumber[random.Next(SameNumber.Length)], random.Next(2) == 0 ? Commit.Tab : Commit.PressAway));
                }
            }
            return steps;
        }

        // After the setup, no step may move the canonical colour, close the picker, report a change, or break a display invariant;
        // without remarks allowed, no step may leave a remark either.
        private static PropertyFailure? Unmoved(PickerSession session, bool remarksAllowed)
        {
            var picker = session.Open();
            foreach (var step in session.Setup) step.Apply(picker);
            picker.Poll();
            var before = PickerState.Of(picker);
            if (DisplayFailure(picker) is { } setupFailure) return setupFailure with { Detail = $"after the setup: {setupFailure.Detail}" };

            for (int i = 0; i < session.Steps.Count; i++)
            {
                var step = session.Steps[i];
                step.Apply(picker);
                string at = $"after step {i + 1} ({step})";
                var now = PickerState.Of(picker);
                if (now != before) return new PropertyFailure("canonical colour moved", $"{at}: {before} became {now}");
                if (!picker.IsOpen) return new PropertyFailure("picker closed", at);
                var update = picker.Poll();
                if (update.Result != ColourPickerResult.None) return new PropertyFailure("poll reported a change", $"{at}: {update.Result}");
                if (!remarksAllowed && picker.Snapshot.Note is { } note)
                    return new PropertyFailure("remark on a value typed back", $"{at}: \"{note}\" under field {picker.Snapshot.NoteField} of {picker.Mode}");
                if (DisplayFailure(picker) is { } failure) return failure with { Detail = $"{at}: {failure.Detail}" };
            }
            return null;
        }

        // ---------------------------------------------------------------- a draft under a drag

        [Test]
        [CancelAfter(TimeLimit)]
        public void ADraftNobodyTypedInNeverMovesTheColourWhenItIsCommitted()
        {
            ForAll("untouched draft commit", 2301, random => new PickerSession(EightBit(random), Modes[random.Next(3)], false, Array.Empty<PickerStep>(),
                Enumerable.Range(0, 2 + random.Next(20)).Select(_ => DragOrTab(random)).ToList()), UntouchedCommitsHold, SimplerSessions);
        }

        // The pointer keeps a drag going while Tab moves the keyboard focus, as when Tab is pressed with the button held.
        private static PickerStep DragOrTab(Random r) => r.Next(8) switch
        {
            0 => DownOnSquare(Unit(r), Unit(r)),
            1 or 2 => MoveOverSquare(Wide(r), Wide(r)),
            3 => UpOverSquare(Wide(r), Wide(r)),
            4 => DownOnHue(Hue(r)),
            5 => MoveOverHue(WideHue(r)),
            _ => Tabs(1, r.Next(4) == 0)
        };

        private static PropertyFailure? UntouchedCommitsHold(PickerSession session)
        {
            var picker = session.Open();
            foreach (var step in session.Setup) step.Apply(picker);
            for (int i = 0; i < session.Steps.Count; i++)
            {
                var step = session.Steps[i];
                var snapshot = picker.Snapshot;
                bool untouched = snapshot.HexEditing && snapshot.HexSelected
                                 || Enumerable.Range(0, 3).Any(field => snapshot.DraftOf(field) != null && snapshot.DraftSelected(field));
                var before = PickerState.Of(picker);
                step.Apply(picker);
                var after = PickerState.Of(picker);
                if (untouched && step.Label == Commits && after != before)
                    return new PropertyFailure("untouched draft moved the colour", $"step {i + 1} ({step}) committed a draft nobody typed in: {before} became {after}");
            }
            return null;
        }
    }
}
