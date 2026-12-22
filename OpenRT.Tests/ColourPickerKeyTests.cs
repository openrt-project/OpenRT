using NUnit.Framework;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.Tests.ColourPickerTestKit;

namespace OpenRT.Tests
{
    /// <summary>The keyboard on a colour picker: the key map of the square and the hue strip, the Tab order, and the Esc and Enter ladders.</summary>
    [TestFixture]
    public class ColourPickerKeyTests
    {
        private const ModifierKeys None = ModifierKeys.None;
        private const ModifierKeys Shift = ModifierKeys.Shift;

        // ---------------------------------------------------------------- the square

        [TestCase(Key.Left, None, -0.01f, 0f)]
        [TestCase(Key.Right, None, 0.01f, 0f)]
        [TestCase(Key.Up, None, 0f, 0.01f)]
        [TestCase(Key.Down, None, 0f, -0.01f)]
        [TestCase(Key.Left, Shift, -0.10f, 0f)]
        [TestCase(Key.Right, Shift, 0.10f, 0f)]
        [TestCase(Key.Up, Shift, 0f, 0.10f)]
        [TestCase(Key.Down, Shift, 0f, -0.10f)]
        [TestCase(Key.PageUp, None, 0f, 0.10f)]
        [TestCase(Key.PageDown, None, 0f, -0.10f)]
        public void TheSquareMovesBySteps(Key key, ModifierKeys modifiers, float saturationBy, float brightnessBy)
        {
            var picker = Open("#8040C0");
            var before = picker.Snapshot;

            Press(picker, key, modifiers);

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation + saturationBy).Within(1e-3f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness + brightnessBy).Within(1e-3f));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue));
        }

        [Test]
        public void HomeAndEndSetTheSaturationToItsEnds()
        {
            var picker = Open("#8040C0");
            float brightness = picker.Snapshot.Brightness;

            Press(picker, Key.Home);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(brightness));

            Press(picker, Key.End);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(1f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(brightness));
        }

        [Test]
        public void TheSquareStopsAtItsEdges()
        {
            var picker = Open("#8040C0");
            Press(picker, Key.End);
            Press(picker, Key.Right);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(1f));

            Press(picker, Key.Home);
            Press(picker, Key.Left);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0f));

            Press(picker, Key.PageUp, None);
            Press(picker, Key.PageUp, None);
            Press(picker, Key.Up, Shift);
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(1f));

            for (int i = 0; i < 12; i++) Press(picker, Key.PageDown);
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0f));
        }

        [Test]
        public void ARunOfOnePercentStepsLeavesNoFloatNoise()
        {
            var picker = Open("#FF0000");
            Press(picker, Key.Home);
            for (int i = 0; i < 30; i++) Press(picker, Key.Right);

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.30f).Within(1e-4f));
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("255"));
        }

        // ---------------------------------------------------------------- the hue strip

        [TestCase(Key.Left, None, -1f)]
        [TestCase(Key.Down, None, -1f)]
        [TestCase(Key.Right, None, 1f)]
        [TestCase(Key.Up, None, 1f)]
        [TestCase(Key.Left, Shift, -10f)]
        [TestCase(Key.Down, Shift, -10f)]
        [TestCase(Key.Right, Shift, 10f)]
        [TestCase(Key.Up, Shift, 10f)]
        [TestCase(Key.PageUp, None, 10f)]
        [TestCase(Key.PageDown, None, -10f)]
        public void TheHueStripMovesByDegrees(Key key, ModifierKeys modifiers, float by)
        {
            var picker = Open("#00FF00");
            Tab(picker);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Hue));

            Press(picker, key, modifiers);

            Assert.That(picker.Snapshot.Hue, Is.EqualTo(120f + by).Within(1e-3f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(1f));
        }

        [Test]
        public void HomeAndEndSetTheHueToItsEnds()
        {
            var picker = Open("#00FF00");
            Tab(picker);

            Press(picker, Key.Home);
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(0f));

            Press(picker, Key.End);
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(360f));
            Press(picker, Key.Right);
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(360f), "the strip does not wrap");
        }

        [Test]
        public void TheHueStripKeysKeepTheHueOfAGray()
        {
            var picker = Open("#808080");
            Tab(picker);

            Press(picker, Key.Right, Shift);

            Assert.That(picker.Snapshot.Hue, Is.EqualTo(10f));
            Assert.That(picker.Hex, Is.EqualTo("#808080"));
        }

        // ---------------------------------------------------------------- focus

        [Test]
        public void TabVisitsTheSquareTheStripTheHexFieldTheModeAndTheThreeFieldsThenWraps()
        {
            var picker = Open();
            var order = new[]
            {
                ColourPickerPart.Square, ColourPickerPart.Hue, ColourPickerPart.Hex, ColourPickerPart.Mode,
                ColourPickerPart.Field1, ColourPickerPart.Field2, ColourPickerPart.Field3, ColourPickerPart.Square
            };

            Assert.That(picker.Snapshot.Focus, Is.EqualTo(order[0]));
            for (int i = 1; i < order.Length; i++)
            {
                Tab(picker);
                Assert.That(picker.Snapshot.Focus, Is.EqualTo(order[i]), $"after {i} tabs");
            }
        }

        [Test]
        public void ShiftTabGoesBackwardsAndWraps()
        {
            var picker = Open();

            Tab(picker, backwards: true);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field3));
            Tab(picker, backwards: true);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field2));

            Tab(picker, 6);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field1));
        }

        [Test]
        public void TabbingToAFieldTypesInItWithItsTextSelected()
        {
            var picker = Open("#FF6A3D");

            FocusPart(picker, ColourPickerPart.Hex);
            Assert.That(picker.Snapshot.HexEditing, Is.True);
            Assert.That(picker.Snapshot.HexSelected, Is.True);

            FocusPart(picker, ColourPickerPart.Field1);
            Assert.That(picker.Snapshot.HexEditing, Is.False, "leaving the hex field ends its edit");
            Assert.That(picker.Snapshot.DraftOf(0), Is.EqualTo("255"));
            Assert.That(picker.Snapshot.DraftSelected(0), Is.True);

            Tab(picker);
            Assert.That(picker.Snapshot.DraftOf(0), Is.Null);
            Assert.That(picker.Snapshot.DraftOf(1), Is.EqualTo("106"));
        }

        [Test]
        public void TabbingOnToTheModeDropdownDoesNotOpenItsList()
        {
            var picker = Open();

            FocusPart(picker, ColourPickerPart.Mode);

            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
        }

        [Test]
        public void TabbingOffAnOpenListClosesItWithoutPicking()
        {
            var picker = Open();
            FocusPart(picker, ColourPickerPart.Mode);
            Press(picker, Key.Space);
            Press(picker, Key.Down);

            Tab(picker);

            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
            Assert.That(picker.Mode, Is.EqualTo(ColourPickerMode.Rgb));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field1));
        }

        [Test]
        public void AControlOrAltChordBelongsToTheSurface()
        {
            var picker = Open();

            Assert.That(picker.HandleKey(Key.Z, ModifierKeys.Control), Is.False);
            Assert.That(picker.HandleKey(Key.Enter, ModifierKeys.Alt), Is.False);
            Assert.That(picker.HandleKey(Key.Tab, ModifierKeys.Control), Is.False);
            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Square));
        }

        [Test]
        public void AModifierKeyOnItsOwnChangesNothing()
        {
            var picker = Open();
            var snapshot = picker.Snapshot;

            Assert.That(picker.HandleKey(Key.ShiftLeft, ModifierKeys.Shift), Is.True);
            Assert.That(picker.HandleKey(Key.ControlLeft, ModifierKeys.Control), Is.True);

            Assert.That(picker.Snapshot, Is.SameAs(snapshot));
        }

        // ---------------------------------------------------------------- the Esc ladder

        [Test]
        public void EscClosesTheModeListFirst()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Mode);
            Press(picker, Key.Space);
            Assert.That(picker.Snapshot.ModeListOpen, Is.True);

            Press(picker, Key.Escape);

            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.None));
        }

        [Test]
        public void EscRevertsAFieldDraftBeforeItClosesThePicker()
        {
            var picker = Open("#FF6A3D", editHex: true);
            Type(picker, "00FF00");
            Assert.That(picker.Hex, Is.EqualTo("#00FF00"));

            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.Changed));

            Press(picker, Key.Escape);

            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot.HexEditing, Is.False);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.Changed), "the preview goes back to the opening colour");
        }

        [Test]
        public void EscDropsATypedNumberDraftWithoutChangingTheColour()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "7");

            Press(picker, Key.Escape);

            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot.DraftOf(1), Is.Null);
        }

        [Test]
        public void EscWithNothingOpenRevertsToTheOpeningColourAndCloses()
        {
            var picker = Open("#FF6A3D");
            Press(picker, Key.End);
            Press(picker, Key.Down);
            picker.Poll();

            Press(picker, Key.Escape);

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedRevert));
            Assert.That(picker.Opening, Is.EqualTo(OpenRT.Framework.Graphics.Colour4.FromHex("#FF6A3D")));
        }

        [Test]
        public void EscUnwindsAFieldDraftAndThenThePicker()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Field2);
            Type(picker, "9");
            Assert.That(picker.Snapshot.DraftOf(1), Is.EqualTo("9"));

            Press(picker, Key.Escape);
            Assert.That(picker.Snapshot.DraftOf(1), Is.Null);
            Assert.That(picker.IsOpen, Is.True);

            Press(picker, Key.Escape);
            Assert.That(picker.IsOpen, Is.False);
        }

        // ---------------------------------------------------------------- the Enter ladder

        [Test]
        public void EnterKeepsTheColourAndCloses()
        {
            var picker = Open("#FF6A3D");
            Press(picker, Key.Home);

            Press(picker, Key.Enter);

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
            Assert.That(picker.DiffersFromOpening, Is.True);
        }

        [Test]
        public void KeypadEnterDoesTheSame()
        {
            var picker = Open("#FF6A3D");

            Press(picker, Key.KeypadEnter);

            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
        }

        [Test]
        public void EnterOnTheClosedModeDropdownOpensItsList()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsl);
            FocusPart(picker, ColourPickerPart.Mode);

            Press(picker, Key.Enter);

            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
            Assert.That(picker.Snapshot.ModeHighlight, Is.EqualTo((int)ColourPickerMode.Hsl));
        }

        [Test]
        public void SpaceOnTheClosedModeDropdownOpensItsListToo()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Mode);

            Press(picker, Key.Space);

            Assert.That(picker.Snapshot.ModeListOpen, Is.True);
        }

        [Test]
        public void EnterInAnOpenListPicksTheHighlightedMode()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Mode);
            Press(picker, Key.Enter);
            Press(picker, Key.Down);
            Press(picker, Key.Down);
            Press(picker, Key.Down);
            Assert.That(picker.Snapshot.ModeHighlight, Is.EqualTo(2), "the highlight stops at the last row");
            Press(picker, Key.Up);

            Press(picker, Key.Enter);

            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
            Assert.That(picker.Mode, Is.EqualTo(ColourPickerMode.Hsl));
            Assert.That(picker.Poll().ModeChanged, Is.True);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void SpaceInAnOpenListPicksTheHighlightedModeToo()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Mode);
            Press(picker, Key.Enter);
            Press(picker, Key.Down);

            Press(picker, Key.Space);

            Assert.That(picker.Mode, Is.EqualTo(ColourPickerMode.Hsl));
            Assert.That(picker.Snapshot.ModeListOpen, Is.False);
        }

        [Test]
        public void EnterCommitsAFieldDraftThenKeepsAndCloses()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Field2);
            Type(picker, "200");

            Press(picker, Key.Enter);

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Hex, Is.EqualTo("#FFC83D"));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
        }

        [Test]
        public void OpeningFromTheKeyboardTypesInTheHexFieldSoEnterTypeEnterWorks()
        {
            var picker = Open("#FF6A3D", editHex: true);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Hex));
            Assert.That(picker.Snapshot.HexEditing, Is.True);
            Assert.That(picker.Snapshot.HexSelected, Is.True);
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#FF6A3D"));

            Type(picker, "1f9e8e");
            Press(picker, Key.Enter);

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Hex, Is.EqualTo("#1F9E8E"));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
        }

        [Test]
        public void EscOnAnUntouchedHexFieldOfAKeyboardOpenedPickerRevertsAndClosesInOnePress()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Press(picker, Key.Escape);

            Assert.That(picker.IsOpen, Is.False);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedRevert));
        }

        [Test]
        public void EscOnATouchedHexFieldRevertsTheTypingFirstAndThePickerNext()
        {
            var picker = Open("#FF6A3D", editHex: true);
            Type(picker, "00FF00");

            Press(picker, Key.Escape);
            Assert.That(picker.IsOpen, Is.True);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));

            Press(picker, Key.Escape);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedRevert));
        }

        [Test]
        public void EscOnAFieldActivatedByTabOrByClickIsOnePressWhileNothingIsTyped()
        {
            var byTab = Open("#FF6A3D");
            FocusPart(byTab, ColourPickerPart.Hex);
            Press(byTab, Key.Escape);
            Assert.That(byTab.IsOpen, Is.False, "an untouched hex field reached by Tab");

            var numberByTab = Open("#FF6A3D");
            FocusPart(numberByTab, ColourPickerPart.Field2);
            Press(numberByTab, Key.Escape);
            Assert.That(numberByTab.IsOpen, Is.False, "an untouched number field reached by Tab");

            var byClick = Open("#FF6A3D");
            Click(byClick, ChannelCentre(byClick, 0));
            Press(byClick, Key.Escape);
            Assert.That(byClick.IsOpen, Is.False, "an untouched number field reached by a click");

            var hexByClick = Open("#FF6A3D");
            Click(hexByClick, Centre(ColourPickerLayout.Hex(hexByClick.Origin)));
            Press(hexByClick, Key.Escape);
            Assert.That(hexByClick.IsOpen, Is.False, "an untouched hex field reached by a click");
        }

        [Test]
        public void DeletingACharacterTouchesAFieldAndATypingKeyTheFieldRefusesDoesNot()
        {
            var deleted = Open("#FF6A3D");
            FocusPart(deleted, ColourPickerPart.Field1);
            Press(deleted, Key.BackSpace);
            Press(deleted, Key.Escape);
            Assert.That(deleted.IsOpen, Is.True, "a deleted draft is reverted first");

            var refused = Open("#FF6A3D", editHex: true);
            Type(refused, "zq");
            Press(refused, Key.Escape);
            Assert.That(refused.IsOpen, Is.False, "characters the hex field does not take change nothing");
        }

        [Test]
        public void AFieldIsUntouchedAgainAfterItsCommit()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Field1);
            Type(picker, "20");
            Tab(picker, 7);
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Field1));
            Assert.That(picker.Hex, Is.EqualTo("#146A3D"));

            Press(picker, Key.Escape);

            Assert.That(picker.IsOpen, Is.False, "the second visit starts with nothing typed");
        }

        [Test]
        public void AnUntouchedFieldFollowsTheColourAndCommitsNothing()
        {
            var picker = Open("#000000");
            picker.PointerDown(SquarePoint(picker, 0f, 0f));
            FocusPart(picker, ColourPickerPart.Hex);
            picker.PointerUp(SquarePoint(picker, 0f, 1f));
            Assert.That(picker.Hex, Is.EqualTo("#FFFFFF"));
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#FFFFFF"), "the field shows the colour as it is now");

            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FFFFFF"));
        }

        [Test]
        public void AClosedRevertGivesTheOpeningColourBack()
        {
            var picker = Open("#FF6A3D");
            Press(picker, Key.End);
            Press(picker, Key.Down, ModifierKeys.Shift);
            Assert.That(picker.DiffersFromOpening, Is.True);

            Press(picker, Key.Escape);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.DiffersFromOpening, Is.False);
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedRevert));
        }

        [Test]
        public void ANudgeOnOneAxisLeavesTheOtherExactlyAsItWas()
        {
            var picker = Open("#FF6A3D");
            picker.PointerDown(SquarePoint(picker, 0.123456f, 0.654321f));
            picker.PointerUp(SquarePoint(picker, 0.123456f, 0.654321f));
            var before = picker.Snapshot;

            Press(picker, Key.Right);
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness));

            float saturation = picker.Snapshot.Saturation;
            Press(picker, Key.Up);
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(saturation));
        }

        [Test]
        public void ANonFinitePointerIsIgnoredEverywhere()
        {
            var picker = Open("#FF6A3D");
            var nan = new System.Numerics.Vector2(float.NaN, 5f);
            var infinite = new System.Numerics.Vector2(10f, float.PositiveInfinity);

            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));
            picker.PointerMoved(nan);
            picker.PointerMoved(infinite);
            picker.PointerUp(nan);
            Assert.That(picker.Contains(nan), Is.False);
            Assert.That(picker.PointerDown(nan), Is.True, "used and ignored, not a dismissal");

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(picker.IsOpen, Is.True);
        }
    }
}
