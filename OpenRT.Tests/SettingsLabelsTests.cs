using System;
using System.Collections.Generic;
using System.Linq;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SettingsLabelsTests
    {
        [Test]
        public void TimingsAreWholeMillisecondsAndDelaysReadInSeconds()
        {
            Assert.That(SettingsLabels.Milliseconds(1300), Is.EqualTo("1300 ms"));
            Assert.That(SettingsLabels.Milliseconds(-24), Is.EqualTo("-24 ms"));
            Assert.That(SettingsLabels.Seconds(1500), Is.EqualTo("1.5 s"));
            Assert.That(SettingsLabels.Seconds(0), Is.EqualTo("0.0 s"));
            Assert.That(SettingsLabels.Seconds(3000), Is.EqualTo("3.0 s"));
        }

        [Test]
        public void ValuesCarryTheirUnitAsTheMockShowsThem()
        {
            Assert.That(SettingsLabels.Percent(50), Is.EqualTo("50%"));
            Assert.That(SettingsLabels.Percent(0.7f * 100.0), Is.EqualTo("70%"));
            Assert.That(SettingsLabels.Multiplier(1.0, 2), Is.EqualTo("1.00×"));
            Assert.That(SettingsLabels.Multiplier(3.0, 1), Is.EqualTo("3.0×"));
            Assert.That(SettingsLabels.Pixels(32), Is.EqualTo("32 px"));
            Assert.That(SettingsLabels.Whole(30), Is.EqualTo("30"));
        }

        [Test]
        public void VolumesShowTheirSliderPositionAsAPercentage()
        {
            Assert.That(SettingsLabels.Volume(100), Is.EqualTo("100%"));
            Assert.That(SettingsLabels.Volume(50), Is.EqualTo("50%"));
            Assert.That(SettingsLabels.Volume(95.103), Is.EqualTo("95%"));
            Assert.That(SettingsLabels.Volume(0.4), Is.EqualTo("1%"), "an audible level is not written as silent");
            Assert.That(SettingsLabels.Volume(0), Is.EqualTo("0%"));
        }

        [Test]
        public void ValuesAreFormattedWithTheInvariantCulture()
        {
            var previous = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.That(SettingsLabels.Seconds(1500), Is.EqualTo("1.5 s"));
                Assert.That(SettingsLabels.Multiplier(1.25, 2), Is.EqualTo("1.25×"));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }

        [Test]
        public void EveryEnumValueHasADistinctLabelInDeclarationOrder()
        {
            var easings = SettingsLabels.EnumOptions<ApproachEasing>(SettingsLabels.Easing);
            Assert.That(easings, Has.Count.EqualTo(Enum.GetValues<ApproachEasing>().Length));
            Assert.That(easings.Distinct().Count(), Is.EqualTo(easings.Count));
            Assert.That(easings[0], Is.EqualTo("Linear"));
            Assert.That(SettingsLabels.Easing(ApproachEasing.CubicInOut), Is.EqualTo("Cubic in-out"));
            Assert.That(SettingsLabels.Easing(ApproachEasing.Stepped), Is.EqualTo("Metronome"));

            foreach (var labels in new[]
            {
                SettingsLabels.EnumOptions<RelativeSnapMode>(SettingsLabels.SnapMode),
                SettingsLabels.EnumOptions<JudgmentPosition>(SettingsLabels.JudgmentPosition),
                SettingsLabels.EnumOptions<WindowMode>(SettingsLabels.Window),
                SettingsLabels.EnumOptions<ExecutionMode>(SettingsLabels.Threading),
                SettingsLabels.EnumOptions<ThemeMode>(SettingsLabels.Theme)
            })
            {
                Assert.That(labels.Distinct().Count(), Is.EqualTo(labels.Count));
            }

            Assert.That(SettingsLabels.EnumOptions<ExecutionMode>(SettingsLabels.Threading), Is.EqualTo(new[] { "Single threaded", "Multi threaded" }));
            Assert.That(SettingsLabels.EnumOptions<ThemeMode>(SettingsLabels.Theme), Is.EqualTo(new[] { "Light", "Dark" }));
        }

        [Test]
        public void ShapeOptionsAreTheShapesTheGameKnows()
        {
            Assert.That(SettingsLabels.ShapeIds, Is.EquivalentTo(new[] { "circle", "square", "rounded_square", "heart", "star", "hexagon", "diamond", "triangle", "triangle_flipped" }));
            Assert.That(SettingsLabels.Shape("rounded_square"), Is.EqualTo("Rounded square"));
            Assert.That(SettingsLabels.Shape("circle"), Is.EqualTo("Circle"));
            Assert.That(SettingsLabels.Shape("triangle_flipped"), Is.EqualTo("Upside-down triangle"));
            Assert.That(SettingsLabels.ShapeIds.ToList().IndexOf("triangle_flipped"), Is.EqualTo(SettingsLabels.ShapeIds.ToList().IndexOf("triangle") + 1), "listed right after the triangle");
            Assert.That(SettingsLabels.Shape(""), Is.EqualTo(""));
        }

        private static CustomKeyboardLayout Layout(string name, double created, char first = 'a')
        {
            string[] Row(char start) => Enumerable.Range(0, KeyboardLayout.ColumnCount).Select(i => ((char)(start + i)).ToString()).ToArray();
            string[][] rows = { Row(first), Row((char)(first + 10)), Row((char)(first + 20)) };
            return new CustomKeyboardLayout { Name = name, Rows = rows, DisplayRows = rows, Created = created };
        }

        [Test]
        public void LayoutChoicesListQwertyThenThePlayersValidLayouts()
        {
            var custom = new Dictionary<string, CustomKeyboardLayout>
            {
                ["custom_b"] = Layout("Second", 2000),
                ["custom_a"] = Layout("First", 1000),
                ["custom_bad"] = new CustomKeyboardLayout { Name = "Broken" },
                ["not_custom"] = Layout("Wrong id", 1)
            };

            var choices = SettingsLabels.LayoutChoices(custom);

            Assert.That(choices.Select(c => c.Id), Is.EqualTo(new[] { KeyboardLayouts.QwertyId, "custom_a", "custom_b" }));
            Assert.That(choices[0].Name, Is.EqualTo(KeyboardLayout.Qwerty.Name));
            Assert.That(choices.Select(c => c.Name), Is.EqualTo(new[] { KeyboardLayout.Qwerty.Name, "First", "Second" }));
        }

        [Test]
        public void LayoutChoicesWithoutCustomLayoutsAreJustQwerty()
        {
            Assert.That(SettingsLabels.LayoutChoices(new Dictionary<string, CustomKeyboardLayout>()), Has.Count.EqualTo(1));
        }

        [Test]
        public void SnapSwatchesFollowTheBeatDivisionsInNumericOrder()
        {
            var swatches = SettingsLabels.SnapSwatches(new Dictionary<string, string> { ["16"] = "#44ff44", ["2"] = "#6666ff", ["1"] = "#ff4444", ["x"] = "#000000" });

            Assert.That(swatches, Is.EqualTo(new[] { ("1/1", "#ff4444"), ("1/2", "#6666ff"), ("1/16", "#44ff44") }));
        }
    }

    [TestFixture]
    public class SettingsSearchTests
    {
        [Test]
        public void ALabelOrDescriptionMatchIgnoresCase()
        {
            Assert.That(SettingsSearch.Matches("Note fade in", "Time a note takes to appear.", "FADE"), Is.True);
            Assert.That(SettingsSearch.Matches("Background dim", "Darkens the map background; higher values fade it out.", "Fade"), Is.True);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "fade"), Is.False);
        }

        [Test]
        public void ABlankQueryMatchesNothingAndDoesNotNarrowTheList()
        {
            Assert.That(SettingsSearch.IsActive(""), Is.False);
            Assert.That(SettingsSearch.IsActive("   "), Is.False);
            Assert.That(SettingsSearch.IsActive(null), Is.False);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "  "), Is.False);
        }

        [Test]
        public void SpacesAroundTheQueryAreIgnored()
        {
            Assert.That(SettingsSearch.Normalize("  fade "), Is.EqualTo("fade"));
            Assert.That(SettingsSearch.Matches("Note fade in", "", " fade "), Is.True);
        }

        [Test]
        public void AKeywordFindsTheSettingIgnoringCase()
        {
            var keywords = new[] { "scale", "bigger", "zoom" };

            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "ZOOM"), Is.True);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "big"), Is.True, "part of a keyword is enough");
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "tiny"), Is.False);
        }

        [Test]
        public void ASectionNameFindsEverySettingInIt()
        {
            Assert.That(SettingsSearch.Matches("Layout", "Which character each key position needs and shows.", "Keyboard", Array.Empty<string>(), "keyboard"), Is.True);
            Assert.That(SettingsSearch.Matches("Layout", "Which character each key position needs and shows.", "Keyboard", Array.Empty<string>(), "Audio"), Is.False);
        }

        [Test]
        public void EveryWordOfTheQueryMustBeFoundSomewhereInTheRow()
        {
            var keywords = new[] { "scale", "bigger", "zoom" };

            Assert.That(SettingsSearch.Matches("Hidden fade point", "", "Gameplay", Array.Empty<string>(), "hidden fade"), Is.True);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "bigger zoom"), Is.True, "two keywords");
            Assert.That(SettingsSearch.Matches("Judge", "How strict hit timing is.", "Timing", new[] { "windows" }, "hit windows"), Is.True,
                "one word in the description, one in the keywords");
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "bigger tiny"), Is.False, "one word is nowhere");
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", keywords, "  key   zoom "), Is.True, "extra spaces");
        }

        [Test]
        public void ABlankQueryMatchesNoKeywordEither()
        {
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", new[] { "scale" }, ""), Is.False);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", new[] { "scale" }, "   "), Is.False);
            Assert.That(SettingsSearch.Matches("Key size", "Size of each key.", "Keyboard", new[] { "scale" }, null), Is.False);
        }

        [TestCase(10, 5, -1, 0, 0)]
        [TestCase(10, 5, -1, 9, 5)]
        [TestCase(10, 5, 7, 0, 3)]
        [TestCase(10, 5, 1, 4, 1)]
        [TestCase(10, 5, 2, 0, 0)]
        [TestCase(10, 5, 2, 4, 2)]
        [TestCase(3, 5, 2, 0, 0)]
        public void TheDropdownWindowKeepsTheHighlightInView(int count, int visible, int highlight, int first, int expected)
        {
            Assert.That(DropdownWindow.Start(count, visible, highlight, first), Is.EqualTo(expected));
        }
    }
}
