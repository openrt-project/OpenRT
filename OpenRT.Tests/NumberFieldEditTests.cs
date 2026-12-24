using System;
using NUnit.Framework;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// The text of a number field while it is typed in: the draft, select-all, commit, the units it reads, the limits it
    /// reports and the steps. These run on the model alone, with a plain number standing for the setting.
    /// </summary>
    [TestFixture]
    public class NumberFieldEditTests
    {
        private sealed class Cell
        {
            public double Value;
            public int Writes;
        }

        /// <summary>A number setting kept in a <see cref="Cell"/>, with the range rule the settings use.</summary>
        private sealed class FakeNumber : INumberSource
        {
            private readonly Cell cell;
            private readonly NumberRange range;
            private readonly Func<double, string> format;

            public FakeNumber(Cell cell, NumberRange range, NumberEntry entry, Func<double, string> format)
            {
                this.cell = cell;
                this.range = range;
                Entry = entry;
                this.format = format;
            }

            public NumberEntry Entry { get; }

            public double Min => range.Min;

            public double Max => range.Max;

            public double Value => cell.Value;

            public string Format(double value) => format(value);

            public double Normalize(double raw) => range.Normalize(raw);

            public void Set(double value)
            {
                cell.Value = value;
                cell.Writes++;
            }

            public void StepBy(int steps) => Set(Math.Round(Math.Clamp(cell.Value + steps * range.Step, range.Min, range.Max), 4));
        }

        private static FakeNumber Part(Cell cell, double min, double max, double step, NumberEntry entry, Func<double, string> format) =>
            new(cell, new NumberRange(min, max, step), entry, format);

        // The approach time: 200 to 10000 ms in steps of 10.
        private static FakeNumber Approach(Cell cell) => Part(cell, 200, 10000, 10, NumberEntry.Milliseconds, SettingsLabels.Milliseconds);

        // The initial delay: 0 to 3 s in steps of 0.1 s, kept in milliseconds.
        private static FakeNumber Delay(Cell cell) => Part(cell, 0, 3000, 100, NumberEntry.Seconds, SettingsLabels.Seconds);

        private static NumberFieldEdit Edit(INumberSource part) => new(part);

        private static NumberCommit Type(NumberFieldEdit edit, string text)
        {
            foreach (char character in text) edit.Type(character);
            return edit.Commit();
        }

        // ---------------------------------------------------------------- draft

        [Test]
        public void TheFieldStartsWithTheValueSelected()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));

            Assert.That(edit.Draft, Is.EqualTo("1300"));
            Assert.That(edit.Selected, Is.True);
        }

        [Test]
        public void ASecondsFieldStartsWithTheSecondsAsShown()
        {
            var edit = Edit(Delay(new Cell { Value = 1500 }));

            Assert.That(edit.Draft, Is.EqualTo("1.5"));
        }

        [Test]
        public void TypingReplacesTheSelectedValueThenAppends()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));

            edit.Type('2');
            Assert.That(edit.Draft, Is.EqualTo("2"));
            Assert.That(edit.Selected, Is.False);

            edit.Type('5');
            Assert.That(edit.Draft, Is.EqualTo("25"));
        }

        [Test]
        public void ADraftIsNotAppliedUntilItIsCommitted()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));

            edit.Type('9');
            edit.Type('9');

            Assert.That(cell.Value, Is.EqualTo(1300));
            Assert.That(cell.Writes, Is.Zero);
        }

        [Test]
        public void BackspaceDeletesTheLastCharacterDownToAnEmptyDraft()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));
            edit.Type('2');
            edit.Type('5');

            edit.Backspace(false);
            Assert.That(edit.Draft, Is.EqualTo("2"));

            edit.Backspace(false);
            Assert.That(edit.Draft, Is.Empty);

            edit.Backspace(false);
            Assert.That(edit.Draft, Is.Empty);
        }

        [Test]
        public void BackspaceOnASelectedValueClearsAllOfIt()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));

            edit.Backspace(false);

            Assert.That(edit.Draft, Is.Empty);
            Assert.That(edit.Selected, Is.False);
        }

        [Test]
        public void BackspaceWithTheWholeFlagClearsTheDraft()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));
            edit.Type('2');
            edit.Type('5');

            edit.Backspace(true);

            Assert.That(edit.Draft, Is.Empty);
        }

        [Test]
        public void ControlCharactersAndAStartingSpaceAreNotTyped()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));

            edit.Type('\t');
            edit.Type(' ');

            Assert.That(edit.Draft, Is.EqualTo("1300"));
            Assert.That(edit.Selected, Is.True);

            edit.Type('1');
            edit.Type(' ');
            Assert.That(edit.Draft, Is.EqualTo("1 "));
        }

        [Test]
        public void TheDraftHasALength()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));

            for (int i = 0; i < 100; i++) edit.Type('1');

            // Twelve characters hold the longest number a setting takes with its unit typed out, such as "-10000.5 ms".
            Assert.That(edit.Draft.Length, Is.EqualTo(12));
        }

        [TestCase("1300", false)]
        [TestCase("-12.5", false)]
        [TestCase("1,5", false)]
        [TestCase("−12", false)]
        [TestCase("−12.5", false)]
        [TestCase("1500ms", true)]
        [TestCase("abc", true)]
        public void OnlyADraftWithLettersOrSignsOfItsOwnHidesTheFixedUnit(string draft, bool carriesUnit)
        {
            Assert.That(NumberEntry.CarriesUnit(draft), Is.EqualTo(carriesUnit));
        }

        // ---------------------------------------------------------------- commit

        [Test]
        public void CommittingANumberSetsTheSetting()
        {
            var cell = new Cell { Value = 1300 };

            var commit = Type(Edit(Approach(cell)), "1500");

            Assert.That(cell.Value, Is.EqualTo(1500));
            Assert.That(commit, Is.EqualTo(new NumberCommit(NumberOutcome.Applied, null)));
        }

        [Test]
        public void CommittingEmptyTextKeepsTheValueWithoutARemark()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));
            edit.Backspace(false);

            var commit = edit.Commit();

            Assert.That(cell.Value, Is.EqualTo(1300));
            Assert.That(cell.Writes, Is.Zero);
            Assert.That(commit, Is.EqualTo(new NumberCommit(NumberOutcome.Reverted, null)));
        }

        [Test]
        public void CommittingTheValueAsItWasWritesNothing()
        {
            var cell = new Cell { Value = 1300 };

            Edit(Approach(cell)).Commit();

            Assert.That(cell.Writes, Is.Zero);
        }

        [TestCase("abc")]
        [TestCase("-")]
        [TestCase(".")]
        [TestCase("1e3")]
        [TestCase("--5")]
        [TestCase("1.2.3")]
        [TestCase("5-")]
        [TestCase("∞")]
        [TestCase("Infinity")]
        [TestCase("NaN")]
        [TestCase("12 34")]
        [TestCase("ms")]
        [TestCase("15px")]
        public void TextThatIsNotANumberKeepsTheValueAndSaysSo(string text)
        {
            var cell = new Cell { Value = 1300 };

            var commit = Type(Edit(Approach(cell)), text);

            Assert.That(cell.Value, Is.EqualTo(1300));
            Assert.That(cell.Writes, Is.Zero);
            Assert.That((commit.Outcome, commit.Note), Is.EqualTo((NumberOutcome.Rejected, Texts.Common.NumberUnreadable())));
        }

        [Test]
        public void TheRemarkOfALimitedValueIsMadeOnceHoweverOftenItIsRead()
        {
            double value = 0;
            int formatted = 0;
            var part = new SliderPart(0, 10, 1, () => value, v => value = v, v =>
            {
                formatted++;
                return SettingsLabels.Milliseconds(v);
            }, NumberEntry.Milliseconds);
            var editing = new NumberEditing();
            Assert.That(editing.Begin(new SliderRow("Delay", "", part), 0), Is.True);
            foreach (char character in "99") editing.Type(character);
            editing.Commit();
            var remark = editing.View.Notes["Delay"];
            Assert.That(remark.Text, Is.EqualTo(Texts.Common.NumberLimited("10 ms")));
            int before = formatted;

            // Drawing reads the remark in every frame it shows.
            Assert.That((remark.Text, remark.Text), Is.EqualTo((Texts.Common.NumberLimited("10 ms"), Texts.Common.NumberLimited("10 ms"))));
            Assert.That(formatted, Is.EqualTo(before), "reading it again formats the limit no more");
        }

        [Test]
        public void ASpaceAroundTheNumberIsAccepted()
        {
            var cell = new Cell { Value = 1300 };

            Type(Edit(Approach(cell)), "1400 ");
            Assert.That(cell.Value, Is.EqualTo(1400));

            Type(Edit(Approach(cell)), "1500 ms");
            Assert.That(cell.Value, Is.EqualTo(1500));
        }

        // ---------------------------------------------------------------- units

        [Test]
        public void AMillisecondsFieldReadsMsAndSecondsSuffixes()
        {
            var cell = new Cell { Value = 1300 };

            Type(Edit(Approach(cell)), "1500ms");
            Assert.That(cell.Value, Is.EqualTo(1500));

            Type(Edit(Approach(cell)), "2s");
            Assert.That(cell.Value, Is.EqualTo(2000));

            Type(Edit(Approach(cell)), "2.5 S");
            Assert.That(cell.Value, Is.EqualTo(2500));
        }

        [Test]
        public void ASecondsFieldReadsAPlainNumberAsSecondsAndMsAsMilliseconds()
        {
            var cell = new Cell { Value = 1500 };

            Type(Edit(Delay(cell)), "2");
            Assert.That(cell.Value, Is.EqualTo(2000));

            Type(Edit(Delay(cell)), "1500ms");
            Assert.That(cell.Value, Is.EqualTo(1500));

            Type(Edit(Delay(cell)), "0.5s");
            Assert.That(cell.Value, Is.EqualTo(500));
        }

        [Test]
        public void ADecimalCommaIsAcceptedAsAPoint()
        {
            var cell = new Cell { Value = 1000 };

            Type(Edit(Delay(cell)), "1,5");

            Assert.That(cell.Value, Is.EqualTo(1500));
        }

        [Test]
        public void ALeadingMinusIsAcceptedIncludingTheUnicodeMinusSign()
        {
            var cell = new Cell { Value = 0 };
            FakeNumber Offset() => Part(cell, -1000, 1000, 1, NumberEntry.Milliseconds, SettingsLabels.Milliseconds);

            Type(Edit(Offset()), "-25");
            Assert.That(cell.Value, Is.EqualTo(-25));

            Type(Edit(Offset()), "−40");
            Assert.That(cell.Value, Is.EqualTo(-40));

            Type(Edit(Offset()), "−12 ms");
            Assert.That(cell.Value, Is.EqualTo(-12));
        }

        [Test]
        public void APercentFieldReadsAPercentSign()
        {
            var cell = new Cell { Value = 50 };
            FakeNumber Dim() => Part(cell, 0, 100, 1, NumberEntry.Percent, SettingsLabels.Percent);

            Type(Edit(Dim()), "30%");
            Assert.That(cell.Value, Is.EqualTo(30));

            Type(Edit(Dim()), "45 %");
            Assert.That(cell.Value, Is.EqualTo(45));
        }

        [Test]
        public void APercentageOfAFractionIsStoredAsTheFraction()
        {
            var cell = new Cell { Value = 0.7 };
            FakeNumber FadePoint() => Part(cell, 0.1, 1.0, 0.05, NumberEntry.FractionPercent, v => SettingsLabels.Percent(v * 100.0));

            Assert.That(Edit(FadePoint()).Draft, Is.EqualTo("70"));

            Type(Edit(FadePoint()), "35%");

            Assert.That(cell.Value, Is.EqualTo(0.35).Within(1e-9));
        }

        [Test]
        public void APixelFieldReadsPx()
        {
            var cell = new Cell { Value = 32 };

            Type(Edit(Part(cell, 10, 64, 1, NumberEntry.Pixels, SettingsLabels.Pixels)), "40 px");

            Assert.That(cell.Value, Is.EqualTo(40));
        }

        [TestCase("1.5x")]
        [TestCase("1.5 ×")]
        [TestCase("1.5X")]
        [TestCase("1.5")]
        public void AMultiplierFieldReadsTheTimesSign(string text)
        {
            var cell = new Cell { Value = 1.0 };

            Type(Edit(Part(cell, 0.2, 3.0, 0.05, NumberEntry.Multiplier, v => SettingsLabels.Multiplier(v, 2))), text);

            Assert.That(cell.Value, Is.EqualTo(1.5).Within(1e-9));
        }

        [Test]
        public void APlainNumberFieldTakesNoSuffix()
        {
            var cell = new Cell { Value = 30 };
            FakeNumber Glow() => Part(cell, 0, 100, 1, NumberEntry.Plain, SettingsLabels.Whole);

            Type(Edit(Glow()), "55");
            Assert.That(cell.Value, Is.EqualTo(55));

            Assert.That(Type(Edit(Glow()), "55px").Outcome, Is.EqualTo(NumberOutcome.Rejected));
        }

        // ---------------------------------------------------------------- range and step

        [Test]
        public void AValueAboveTheRangeIsLimitedAndNamesTheLimit()
        {
            var cell = new Cell { Value = 1300 };

            var commit = Type(Edit(Approach(cell)), "99999");

            Assert.That(cell.Value, Is.EqualTo(10000));
            Assert.That((commit.Outcome, commit.Note), Is.EqualTo((NumberOutcome.Limited, Texts.Common.NumberLimited("10000 ms"))));
        }

        [Test]
        public void AValueBelowTheRangeIsLimitedAndNamesTheLimit()
        {
            var cell = new Cell { Value = 1300 };

            var commit = Type(Edit(Approach(cell)), "5");

            Assert.That(cell.Value, Is.EqualTo(200));
            Assert.That((commit.Outcome, commit.Note), Is.EqualTo((NumberOutcome.Limited, Texts.Common.NumberLimited("200 ms"))));
        }

        [Test]
        public void ALimitIsNamedInTheFieldsOwnUnit()
        {
            var cell = new Cell { Value = 1500 };

            var commit = Type(Edit(Delay(cell)), "10s");

            Assert.That(cell.Value, Is.EqualTo(3000));
            Assert.That(commit.Note, Is.EqualTo(Texts.Common.NumberLimited("3.0 s")));
        }

        [Test]
        public void ThePercentLimitsReadAsPercentages()
        {
            var cell = new Cell { Value = 50 };
            FakeNumber Volume() => Part(cell, 0, 100, 1, NumberEntry.Percent, SettingsLabels.Volume);

            Assert.That(Type(Edit(Volume()), "150").Note, Is.EqualTo(Texts.Common.NumberLimited("100%")));
            Assert.That(cell.Value, Is.EqualTo(100));

            Assert.That(Type(Edit(Volume()), "-5").Note, Is.EqualTo(Texts.Common.NumberLimited("0%")));
            Assert.That(cell.Value, Is.EqualTo(0));
        }

        [Test]
        public void AValueWithinTheRangeNeedsNoRemark()
        {
            var cell = new Cell { Value = 1300 };

            Assert.That(Type(Edit(Approach(cell)), "10000").Note, Is.Null);
            Assert.That(Type(Edit(Approach(cell)), "200").Note, Is.Null);
        }

        [Test]
        public void AValueIsRoundedToTheStepCountedFromTheMinimum()
        {
            var cell = new Cell { Value = 1300 };

            Type(Edit(Approach(cell)), "1234");
            Assert.That(cell.Value, Is.EqualTo(1230));

            Type(Edit(Approach(cell)), "1236");
            Assert.That(cell.Value, Is.EqualTo(1240));
        }

        [Test]
        public void AValueHalfWayBetweenStepsRoundsAwayFromZero()
        {
            var cell = new Cell { Value = 1300 };

            Type(Edit(Approach(cell)), "1235");
            Assert.That(cell.Value, Is.EqualTo(1240));

            Type(Edit(Approach(cell)), "1225");
            Assert.That(cell.Value, Is.EqualTo(1230));
        }

        [Test]
        public void ASecondsFieldRoundsToTheTenthOfASecond()
        {
            var cell = new Cell { Value = 1500 };

            Type(Edit(Delay(cell)), "1.26");

            Assert.That(cell.Value, Is.EqualTo(1300));
        }

        [Test]
        public void ARangeWithNoStepOnlyClamps()
        {
            var range = new NumberRange(0, 1, 0);

            Assert.That(range.Normalize(0.123456), Is.EqualTo(0.1235));
            Assert.That(range.Normalize(7), Is.EqualTo(1));
            Assert.That(range.Normalize(-7), Is.EqualTo(0));
        }

        [TestCase(0.15, 0.2)]
        [TestCase(0.25, 0.3)]
        [TestCase(0.35, 0.4)]
        [TestCase(0.45, 0.5)]
        public void AHalfWayValueOnADecimalStepRoundsAwayFromZero(double raw, double expected)
        {
            Assert.That(new NumberRange(0, 1, 0.1).Normalize(raw), Is.EqualTo(expected));
        }

        [Test]
        public void ANegativeHalfWayValueRoundsAwayFromZero()
        {
            var range = new NumberRange(-1000, 1000, 1);

            Assert.That(range.Normalize(-12.5), Is.EqualTo(-13));
            Assert.That(range.Normalize(12.5), Is.EqualTo(13));
        }

        // ---------------------------------------------------------------- steps

        [Test]
        public void UpAndDownStepBySettingStepAndApplyAtOnce()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));

            edit.Step(1, big: false);
            Assert.That(cell.Value, Is.EqualTo(1310));
            Assert.That(edit.Draft, Is.EqualTo("1310"));
            Assert.That(edit.Selected, Is.True);

            edit.Step(-1, big: false);
            edit.Step(-1, big: false);
            Assert.That(cell.Value, Is.EqualTo(1290));
        }

        [Test]
        public void ShiftStepsByTenSteps()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));

            edit.Step(1, big: true);
            Assert.That(cell.Value, Is.EqualTo(1400));

            edit.Step(-1, big: true);
            edit.Step(-1, big: true);
            Assert.That(cell.Value, Is.EqualTo(1200));
        }

        [Test]
        public void SteppingStaysInsideTheRange()
        {
            var cell = new Cell { Value = 10000 };
            var edit = Edit(Approach(cell));

            edit.Step(1, big: true);
            Assert.That(cell.Value, Is.EqualTo(10000));

            cell.Value = 220;
            edit = Edit(Approach(cell));
            edit.Step(-1, big: true);
            Assert.That(cell.Value, Is.EqualTo(200));
        }

        [Test]
        public void ASecondsFieldStepsByItsOwnStep()
        {
            var cell = new Cell { Value = 1500 };
            var edit = Edit(Delay(cell));

            edit.Step(1, big: false);

            Assert.That(cell.Value, Is.EqualTo(1600));
            Assert.That(edit.Draft, Is.EqualTo("1.6"));
        }

        [Test]
        public void SteppingStartsFromTheTypedNumber()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));
            foreach (char character in "2000") edit.Type(character);

            edit.Step(1, big: false);

            Assert.That(cell.Value, Is.EqualTo(2010));
            Assert.That(edit.Draft, Is.EqualTo("2010"));
        }

        [Test]
        public void SteppingFromAnEmptyOrBrokenDraftStartsFromTheSettingsValue()
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));
            edit.Backspace(false);

            edit.Step(1, big: false);
            Assert.That(cell.Value, Is.EqualTo(1310));

            foreach (char character in "x") edit.Type(character);
            edit.Step(-1, big: false);
            Assert.That(cell.Value, Is.EqualTo(1300));
        }

        // ---------------------------------------------------------------- out of range

        [TestCase("20000", true)]
        [TestCase("20000ms", true)]
        [TestCase("5", true)]
        [TestCase("199", true)]
        [TestCase("200", false)]
        [TestCase("1300", false)]
        [TestCase("10000", false)]
        [TestCase("10001", true)]
        [TestCase("abc", false)]
        [TestCase("-", false)]
        [TestCase("", false)]
        public void ADraftOutsideTheRangeIsFlaggedBeforeItIsCommitted(string text, bool expected)
        {
            var cell = new Cell { Value = 1300 };
            var edit = Edit(Approach(cell));
            foreach (char character in text) edit.Type(character);
            if (text.Length == 0) edit.Backspace(false);

            Assert.That(edit.OutOfRange, Is.EqualTo(expected));
            Assert.That(cell.Value, Is.EqualTo(1300));
        }

        [Test]
        public void ASelectedValueIsNeverOutOfRangeAndEditingAClearsTheFlag()
        {
            var edit = Edit(Approach(new Cell { Value = 1300 }));
            Assert.That(edit.OutOfRange, Is.False);

            foreach (char character in "20000") edit.Type(character);
            Assert.That(edit.OutOfRange, Is.True);

            edit.Backspace(false);
            Assert.That(edit.OutOfRange, Is.False);
        }

        [Test]
        public void ASecondsDraftIsJudgedInSeconds()
        {
            var edit = Edit(Delay(new Cell { Value = 1500 }));
            foreach (char character in "4") edit.Type(character);

            Assert.That(edit.OutOfRange, Is.True);

            edit.Backspace(false);
            foreach (char character in "2.5") edit.Type(character);
            Assert.That(edit.OutOfRange, Is.False);
        }

        // ---------------------------------------------------------------- text helpers

        [Test]
        public void SplittingTheSameTextAgainGivesTheSameStringsWithoutNewOnes()
        {
            string text = new string("1300 ms".ToCharArray());
            var first = NumberEntry.Split(text);
            var second = NumberEntry.Split(new string(text.ToCharArray()));

            Assert.That(second.Number, Is.SameAs(first.Number));
            Assert.That(second.Unit, Is.SameAs(first.Unit));
        }

        [TestCase("1300 ms", "1300", "ms")]
        [TestCase("1.5 s", "1.5", "s")]
        [TestCase("50%", "50", "%")]
        [TestCase("1.00×", "1.00", "×")]
        [TestCase("-12 px", "-12", "px")]
        [TestCase("30", "30", "")]
        [TestCase("Disabled", "", "Disabled")]
        public void AFormattedValueSplitsIntoNumberAndUnit(string text, string number, string unit)
        {
            Assert.That(NumberEntry.Split(text), Is.EqualTo((number, unit)));
        }
    }
}
