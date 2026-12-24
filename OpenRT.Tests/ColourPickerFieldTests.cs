using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using Veldrid;
using static OpenRT.Tests.ColourPickerTestKit;

namespace OpenRT.Tests
{
    /// <summary>The hex field and the three number fields of a colour picker: typing, committing, limits and steps.</summary>
    [TestFixture]
    public class ColourPickerFieldTests
    {
        private const ModifierKeys Shift = ModifierKeys.Shift;

        // ---------------------------------------------------------------- the hex field

        [Test]
        public void TheHexColourShowsOnceAllSixDigitsAreTyped()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "1F9E8");
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"), "five digits are no colour yet");
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#1F9E8"));

            Type(picker, "E");
            Assert.That(picker.Hex, Is.EqualTo("#1F9E8E"));
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#1F9E8E"));
        }

        [Test]
        public void ATypedDraftShowsInCapitalsAndTheFirstCharacterReplacesTheSelectedText()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "ab");

            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#AB"));
            Assert.That(picker.Snapshot.HexSelected, Is.False);
        }

        [Test]
        public void ThreeDigitShorthandIsAppliedOnCommit()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "#F80");
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"), "the shorthand is not applied while it is typed");
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF8800"));
        }

        [Test]
        public void AnIncompleteHexDraftRevertsOnCommit()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "12");
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void ACompleteDraftThatLostADigitRevertsToTheColourTheFieldBeganWith()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "00FF00");
            Assert.That(picker.Hex, Is.EqualTo("#00FF00"));
            Press(picker, Key.BackSpace);
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
        }

        [Test]
        public void BackspaceDeletesTheLastCharacterAndControlBackspaceTheWholeDraft()
        {
            var picker = Open("#FF6A3D", editHex: true);
            Type(picker, "1234");

            Press(picker, Key.BackSpace);
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#123"));

            Press(picker, Key.BackSpace, ModifierKeys.Control);
            Assert.That(picker.Snapshot.HexDraftEmpty, Is.True);
            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#FF6A3D"), "an empty draft shows the colour faintly");
        }

        [Test]
        public void CharactersThatAreNotHexDigitsAreIgnored()
        {
            var picker = Open("#FF6A3D", editHex: true);

            Type(picker, "zz!#1g2");

            Assert.That(picker.Snapshot.Hex, Is.EqualTo("#12"));
        }

        [Test]
        public void CommittingTheSameColourLeavesTheCanonicalColourUntouched()
        {
            var picker = Open("#FF6A3D", editHex: true);
            var before = picker.Snapshot;

            Type(picker, "FF6A3D");
            Tab(picker);

            Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness));
            Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.None));
        }

        [Test]
        public void TypingAColourAndThenTheOriginalBackRestoresTheCanonicalColour()
        {
            var picker = Open("#FF6A3D");
            var before = picker.Snapshot;
            FocusPart(picker, ColourPickerPart.Hex);

            Type(picker, "00FF00");
            Press(picker, Key.BackSpace, ModifierKeys.Control);
            Type(picker, "FF6A3D");
            Tab(picker);

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue));
        }

        // ---------------------------------------------------------------- the number fields

        [Test]
        public void TypingReplacesTheSelectedValueAndACommitAppliesIt()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));

            Type(picker, "200");
            Assert.That(picker.Snapshot.DraftOf(1), Is.EqualTo("200"));
            Assert.That(picker.Snapshot.DraftSelected(1), Is.False);
            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"), "the colour changes at the commit");

            Tab(picker);
            Assert.That(picker.Hex, Is.EqualTo("#FFC83D"));
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("200"));
        }

        [Test]
        public void ClickingElsewhereCommitsTheDraft()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 2));
            Type(picker, "0");

            Click(picker, Centre(ColourPickerLayout.Pair(picker.Origin)));

            Assert.That(picker.Hex, Is.EqualTo("#FF6A00"));
            Assert.That(picker.Snapshot.DraftOf(2), Is.Null);
        }

        [Test]
        public void BackspaceDeletesFromTheDraft()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "123");

            Press(picker, Key.BackSpace);
            Assert.That(picker.Snapshot.DraftOf(0), Is.EqualTo("12"));

            Press(picker, Key.BackSpace, ModifierKeys.Control);
            Assert.That(picker.Snapshot.DraftOf(0), Is.EqualTo(""));
        }

        [Test]
        public void EscRevertsTheDraftAndTheValueStays()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "5");

            Press(picker, Key.Escape);

            Assert.That(picker.Snapshot.DraftOf(1), Is.Null);
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("106"));
        }

        [Test]
        public void AnEmptyDraftLeavesTheValueAlone()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Press(picker, Key.BackSpace);

            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot.Note, Is.Null);
        }

        [Test]
        public void ATextThatIsNoNumberIsRejectedWithARemark()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "abc");

            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A3D"));
            Assert.That(picker.Snapshot.Note, Is.EqualTo(Texts.Common.NumberUnreadable()));
            Assert.That(picker.Snapshot.NoteField, Is.EqualTo(1));
        }

        [Test]
        public void AValueAboveTheRangeIsClampedWithTheLimitNote()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "300");

            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FFFF3D"));
            Assert.That(picker.Snapshot.Note, Is.EqualTo(Texts.Common.NumberLimited("255")));
            Assert.That(picker.Snapshot.NoteField, Is.EqualTo(1));
        }

        [Test]
        public void AValueBelowTheRangeIsClampedWithTheLimitNote()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "-5");

            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#006A3D"));
            Assert.That(picker.Snapshot.Note, Is.EqualTo(Texts.Common.NumberLimited("0")));
        }

        [Test]
        public void TheHueFieldLimitNoteCarriesTheDegreeSign()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsb);
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "400");

            Tab(picker);

            Assert.That(picker.Snapshot.Note, Is.EqualTo(Texts.Common.NumberLimited("360°")));
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("360°"));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(360f));
        }

        [TestCase(ColourPickerMode.Hsb)]
        [TestCase(ColourPickerMode.Hsl)]
        public void ThePercentFieldsLimitAtOneHundred(ColourPickerMode mode)
        {
            var picker = Open("#FF6A3D", mode);
            Click(picker, ChannelCentre(picker, 2));
            Type(picker, "150%");

            Tab(picker);

            Assert.That(picker.Snapshot.Note, Is.EqualTo(Texts.Common.NumberLimited("100%")));
            Assert.That(picker.Snapshot.NoteField, Is.EqualTo(2));
        }

        [Test]
        public void ThePercentSignIsAcceptedOnTheFieldsThatShowOne()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsb);
            Click(picker, ChannelCentre(picker, 2));
            Type(picker, "50%");

            Tab(picker);

            Assert.That(picker.Snapshot.Values[2], Is.EqualTo("50%"));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(0.5f));
            Assert.That(picker.Snapshot.Note, Is.Null);
        }

        [Test]
        public void ARemarkGoesWhenTheColourIsChangedByThePointer()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "300");
            Tab(picker);
            Assert.That(picker.Snapshot.Note, Is.Not.Null);

            picker.PointerDown(SquarePoint(picker, 0.5f, 0.5f));

            Assert.That(picker.Snapshot.Note, Is.Null);
            Assert.That(picker.Snapshot.Height, Is.EqualTo(ColourPickerLayout.BaseHeight));
        }

        [Test]
        public void ARemarkGoesWhenItsFieldIsTypedInAgain()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "300");
            Click(picker, ChannelCentre(picker, 2));
            Assert.That(picker.Snapshot.Note, Is.Not.Null, "the remark stays while another field is typed in");

            Click(picker, ChannelCentre(picker, 1));

            Assert.That(picker.Snapshot.Note, Is.Null);
        }

        [Test]
        public void ARemarkMovesToTheFieldOfTheLatestCommit()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "999");
            Tab(picker);
            Assert.That(picker.Snapshot.NoteField, Is.EqualTo(0));

            Type(picker, "999");
            Tab(picker);

            Assert.That(picker.Snapshot.NoteField, Is.EqualTo(1));
        }

        [Test]
        public void AnAcceptedCommitClearsTheEarlierRemark()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "999");
            Tab(picker);
            Assert.That(picker.Snapshot.Note, Is.Not.Null);

            Type(picker, "20");
            Tab(picker);

            Assert.That(picker.Snapshot.Note, Is.Null);
        }

        [Test]
        public void ChangingTheModeClearsTheRemark()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "999");
            Tab(picker);

            Click(picker, Centre(ColourPickerLayout.Mode(picker.Origin)));
            Click(picker, Centre(ColourPickerLayout.ModeOption(picker.Snapshot.ModeListRect, 2)));

            Assert.That(picker.Snapshot.Note, Is.Null);
        }

        // ---------------------------------------------------------------- steps

        [Test]
        public void UpAndDownStepTheFieldByOneAndShiftByTen()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));

            Press(picker, Key.Down);
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("105"));
            Press(picker, Key.Up);
            Press(picker, Key.Up);
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("107"));
            Press(picker, Key.Up, Shift);
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("117"));
            Press(picker, Key.Down, Shift);
            Press(picker, Key.Down, Shift);
            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("97"));
            Assert.That(picker.Hex, Is.EqualTo("#FF613D"));
        }

        [Test]
        public void AStepShowsTheNewValueSelected()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));

            Press(picker, Key.Up);

            Assert.That(picker.Snapshot.DraftOf(1), Is.EqualTo("107"));
            Assert.That(picker.Snapshot.DraftSelected(1), Is.True);
        }

        [Test]
        public void StepsStopAtTheEndsOfTheRange()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));

            Press(picker, Key.Up);
            Press(picker, Key.Up, Shift);
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("255"));

            Press(picker, Key.Down, Shift);
            for (int i = 0; i < 30; i++) Press(picker, Key.Down, Shift);
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("0"));
        }

        [Test]
        public void TheStepStartsFromTheValueNotFromAnUnreadableDraft()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "xyz");

            Press(picker, Key.Up);

            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("107"));
        }

        [Test]
        public void ASteppedFieldKeepsTheValueWhenTheKeyboardMovesOn()
        {
            var picker = Open("#FF6A3D");
            FocusPart(picker, ColourPickerPart.Field3);

            Press(picker, Key.Down, Shift);
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#FF6A33"));
            Assert.That(picker.Snapshot.Focus, Is.EqualTo(ColourPickerPart.Square));
        }

        // ---------------------------------------------------------------- the model of each field

        [Test]
        public void CommittingAFieldUnchangedMovesNothing()
        {
            foreach (var mode in new[] { ColourPickerMode.Rgb, ColourPickerMode.Hsl, ColourPickerMode.Hsb })
            {
                var picker = Open("#FF6A3D", mode);
                var before = picker.Snapshot;

                FocusPart(picker, ColourPickerPart.Field1);
                Tab(picker, 3);
                Click(picker, ChannelCentre(picker, 1));
                Click(picker, ChannelCentre(picker, 2));
                Press(picker, Key.Enter);

                Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue), $"{mode} hue");
                Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation), $"{mode} saturation");
                Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness), $"{mode} brightness");
                Assert.That(picker.Poll().Result, Is.EqualTo(ColourPickerResult.ClosedKeep));
                Assert.That(picker.DiffersFromOpening, Is.False);
            }
        }

        [Test]
        public void TypingTheDisplayedValueAgainMovesNothing()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsb);
            var before = picker.Snapshot;

            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "76");
            Tab(picker);

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation), "76 % is what 0.7608 shows, so the field changes nothing");
        }

        [Test]
        public void AHueSaturationBrightnessFieldSetsThatChannelAlone()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsb);
            var before = picker.Snapshot;

            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "50");
            Tab(picker);

            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(0.5f));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(before.Hue));
            Assert.That(picker.Snapshot.Brightness, Is.EqualTo(before.Brightness));
            Assert.That(picker.Hex, Is.EqualTo(HexColour.Format(UiColourMath.FromHsv(before.Hue, 0.5f, before.Brightness))));
        }

        [Test]
        public void TheHueFieldSetsTheHueAndTheColourFollows()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsb);
            var before = picker.Snapshot;

            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "120");
            Tab(picker);

            Assert.That(picker.Snapshot.Hue, Is.EqualTo(120f));
            Assert.That(picker.Snapshot.Saturation, Is.EqualTo(before.Saturation));
            Assert.That(picker.Hex, Is.EqualTo(HexColour.Format(UiColourMath.FromHsv(120f, before.Saturation, before.Brightness))));
        }

        [Test]
        public void TheChannelValuesFollowTheWordsWithoutAnyInput()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsl);
            Assert.That(picker.Snapshot.Values, Is.EqualTo(new[] { "14°", "100%", "62%" }));
            using var folder = new OpenRT.Tests.Localization.TextFolder();
            folder.Write("en", "common", "common-angle-degrees = { $value } deg\ncommon-percent-value = { $value } pct\n");

            using var words = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            Assert.That(picker.Snapshot.Values, Is.EqualTo(new[] { "14 deg", "100 pct", "62 pct" }));
        }

        [Test]
        public void ALightnessFieldChangesTheLightnessAndKeepsTheHslHueAndSaturation()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsl);

            Click(picker, ChannelCentre(picker, 2));
            Type(picker, "50");
            Tab(picker);

            Assert.That(picker.Snapshot.Values, Is.EqualTo(new[] { "14°", "100%", "50%" }));
        }

        [Test]
        public void AHslSaturationFieldOfZeroKeepsTheHue()
        {
            var picker = Open("#FF6A3D", ColourPickerMode.Hsl);
            float hue = picker.Snapshot.Hue;

            Click(picker, ChannelCentre(picker, 1));
            Type(picker, "0");
            Tab(picker);

            Assert.That(picker.Snapshot.Values[1], Is.EqualTo("0%"));
            Assert.That(picker.Snapshot.Hue, Is.EqualTo(hue));
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("14°"));
        }

        [Test]
        public void ARedGreenBlueFieldSetsThatChannelAlone()
        {
            var picker = Open("#FF6A3D");

            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "16");
            Tab(picker);

            Assert.That(picker.Hex, Is.EqualTo("#106A3D"));
            Assert.That(picker.Snapshot.Values, Is.EqualTo(new[] { "16", "106", "61" }));
        }

        [Test]
        public void TheFieldsFollowTheColourWhileThePointerDragsIt()
        {
            var picker = Open("#FF0000");

            picker.PointerDown(SquarePoint(picker, 1f, 0.5f));

            Assert.That(picker.Snapshot.Values, Is.EqualTo(new[] { "128", "0", "0" }));
        }

        [Test]
        public void ATypedFieldDoesNotFollowTheColourUnderItsDraft()
        {
            var picker = Open("#FF6A3D");
            Click(picker, ChannelCentre(picker, 0));
            Type(picker, "9");

            Assert.That(picker.Snapshot.DraftOf(0), Is.EqualTo("9"));
            Assert.That(picker.Snapshot.Values[0], Is.EqualTo("255"));
        }
    }
}
