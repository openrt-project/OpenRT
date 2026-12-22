using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeyboardLayoutTests
    {
        private const string QwertyInput = "qwertyuiopasdfghjkl;zxcvbnm,./";
        private static readonly string Blank = new(' ', 30);

        // Rows "abcdefghij", "klmnopqrst", "uvwxyz,.;/": every key differs from QWERTY except "/", which stays last.
        private const string ShiftedInput = "abcdefghijklmnopqrstuvwxyz,.;/";
        private const string ShiftedLabels = "ABCDEFGHIJKLMNOPQRSTUVWXYZ,.;/";

        // Splits a string into rows of 10 single-character strings; the last row is short when the string is.
        private static string[][] Rows(string keys) =>
            Enumerable.Range(0, (keys.Length + 9) / 10)
                .Select(r => keys.Skip(r * 10).Take(10).Select(c => c.ToString()).ToArray())
                .ToArray();

        private static CustomKeyboardLayout Custom(string input, string display, string name = "Test layout") =>
            new() { Name = name, Description = "Custom layout: " + name, Rows = Rows(input), DisplayRows = Rows(display), Created = 1_760_000_000_000, IsCustom = true };

        private static Dictionary<string, CustomKeyboardLayout> Layouts(string id, CustomKeyboardLayout layout) => new() { [id] = layout };

        private static VirtualKeyboardDrawable Keyboard(SkinManager skins, params string[] chartKeys)
        {
            skins.KeySize.Value = 1f;
            skins.KeySpacing.Value = 1f;
            skins.RowSpacing.Value = 1f;
            skins.OffsetX.Value = 0f;
            skins.OffsetY.Value = 0f;
            skins.Split.Value = 0f;
            var keyboard = new VirtualKeyboardDrawable(skins);
            keyboard.ConfigureKeysForBeatmap(chartKeys.Select(k => new HitNote { Key = k, StartTime = ChartTime.FromMilliseconds(1000), TypeString = "tap" }).ToList());
            keyboard.UpdateLayout(new Vector2(1920f, 1080f), Vector2.Zero);
            return keyboard;
        }

        [Test]
        public void QwertyHasTheUsRowsAndUppercaseLabels()
        {
            var layout = KeyboardLayouts.Resolve("qwerty", null);

            Assert.That(layout, Is.SameAs(KeyboardLayout.Qwerty));
            Assert.That(layout.Id, Is.EqualTo("qwerty"));
            string typed = string.Concat(Enumerable.Range(0, 30).Select(i => layout.InputKeyAt(i / 10, i % 10)));
            Assert.That(typed, Is.EqualTo(QwertyInput));
            Assert.That(layout.LabelAt(0, 0), Is.EqualTo("Q"));
            Assert.That(layout.LabelAt(1, 9), Is.EqualTo(";"));
            Assert.That(layout.LabelAt(2, 9), Is.EqualTo("/"));
        }

        [Test]
        public void ACustomLayoutWithBlankLabelsParses()
        {
            var layouts = Layouts("custom_blank", Custom(QwertyInput, Blank, "Blank"));

            var layout = KeyboardLayouts.Resolve("custom_blank", layouts);

            Assert.That(layout, Is.Not.SameAs(KeyboardLayout.Qwerty));
            Assert.That(layout.Id, Is.EqualTo("custom_blank"));
            Assert.That(layout.Name, Is.EqualTo("Blank"));
            Assert.That(layout.InputKeyAt(1, 9), Is.EqualTo(";"));
            for (int i = 0; i < 30; i++) Assert.That(layout.LabelAt(i / 10, i % 10), Is.EqualTo(" "), $"key {i}");
        }

        [TestCase(QwertyInput + "x", 30, TestName = "31 input characters")]
        [TestCase("qwertyuiopasdfghjkl;zxcvbnm,.", 30, TestName = "29 input characters")]
        [TestCase("qwertyuiopasdfghjkl;zxcvbnm,.q", 30, TestName = "a repeated input character")]
        [TestCase("qwertyuiopasdfghjkl;zxcvbnm,.Q", 30, TestName = "an input character repeated in another case")]
        [TestCase(QwertyInput, 29, TestName = "29 display characters")]
        [TestCase(QwertyInput, 31, TestName = "31 display characters")]
        public void AnInvalidCustomLayoutFallsBackToQwerty(string input, int displayLength)
        {
            var layouts = Layouts("custom_bad", Custom(input, new string(' ', displayLength)));

            Assert.That(KeyboardLayouts.Resolve("custom_bad", layouts), Is.SameAs(KeyboardLayout.Qwerty));
        }

        [Test]
        public void ARecordThatIsNotTheRightShapeFallsBackToQwerty()
        {
            var twoCharacterEntry = Custom(QwertyInput, Blank);
            twoCharacterEntry.Rows[0][0] = "qq";
            var noRows = new CustomKeyboardLayout { Name = "Empty" };
            var nullEntry = Custom(QwertyInput, Blank);
            nullEntry.DisplayRows[2][9] = null!;

            var layouts = new Dictionary<string, CustomKeyboardLayout>
            {
                ["custom_two"] = twoCharacterEntry,
                ["custom_none"] = noRows,
                ["custom_null"] = nullEntry,
                ["custom_missing"] = null!,
            };

            foreach (var id in layouts.Keys)
                Assert.That(KeyboardLayouts.Resolve(id, layouts), Is.SameAs(KeyboardLayout.Qwerty), id);
        }

        [Test]
        public void AnUnknownLayoutIdFallsBackToQwerty()
        {
            var layouts = Layouts("custom_mine", Custom(ShiftedInput, ShiftedLabels));

            Assert.That(KeyboardLayouts.Resolve("custom_other", layouts), Is.SameAs(KeyboardLayout.Qwerty));
            Assert.That(KeyboardLayouts.Resolve("dvorak", layouts), Is.SameAs(KeyboardLayout.Qwerty));
            Assert.That(KeyboardLayouts.Resolve("", layouts), Is.SameAs(KeyboardLayout.Qwerty));
            Assert.That(KeyboardLayouts.Resolve(null, layouts), Is.SameAs(KeyboardLayout.Qwerty));
            Assert.That(KeyboardLayouts.Resolve("custom_mine", null), Is.SameAs(KeyboardLayout.Qwerty));
        }

        [Test]
        public void ACustomLayoutNeedsTheCustomIdPrefix()
        {
            var layouts = Layouts("mine", Custom(ShiftedInput, ShiftedLabels));

            Assert.That(KeyboardLayouts.Resolve("mine", layouts), Is.SameAs(KeyboardLayout.Qwerty));
        }

        [Test]
        public void ATypedCharacterStandsForTheQwertyKeyAtItsPosition()
        {
            var layout = KeyboardLayouts.Resolve("custom_shifted", Layouts("custom_shifted", Custom(ShiftedInput, ShiftedLabels)));

            // "a" is the layout's first key, which is the chart's "q" position; "k" starts row 1 (chart "a").
            Assert.That(layout.ToChartKey("a"), Is.EqualTo("q"));
            Assert.That(layout.ToChartKey("K"), Is.EqualTo("a"));
            // ";" is the layout's 29th key (row 2, column 8), the chart's "." position.
            Assert.That(layout.ToChartKey(";"), Is.EqualTo("."));
            Assert.That(layout.ToChartKey("/"), Is.EqualTo("/"));
            // The inverse: the chart's "q" is typed as "a" and "." as ";".
            Assert.That(layout.ToInputKey("q"), Is.EqualTo("a"));
            Assert.That(layout.ToInputKey("."), Is.EqualTo(";"));
            // Keys outside the 30 letter-row keys are not remapped.
            Assert.That(layout.ToChartKey("1"), Is.EqualTo("1"));
            Assert.That(layout.ToInputKey("SPACE"), Is.EqualTo("SPACE"));
            Assert.That(layout.TryGetInputPosition("k", out int row, out int column), Is.True);
            Assert.That((row, column), Is.EqualTo((1, 0)));
            Assert.That(layout.TryGetInputPosition("1", out _, out _), Is.False);
        }

        [Test]
        public void ARowOffsetListMissingEntriesTakesTheGameDefaults()
        {
            Assert.That(KeyboardRows.LetterRowOffset(null, 0), Is.EqualTo(1.75f));
            Assert.That(KeyboardRows.LetterRowOffset(new[] { 1f }, 0), Is.EqualTo(1f));
            Assert.That(KeyboardRows.LetterRowOffset(new[] { 1f }, 1), Is.EqualTo(2f));
            Assert.That(KeyboardRows.LetterRowOffset(new[] { 1f, 2f, float.NaN }, 2), Is.EqualTo(2.5f));
            Assert.That(new SkinKeyboard().RowOffsets, Is.EqualTo(new[] { 1.75f, 2f, 2.5f }));
        }

        [Test]
        public void KeysAreSpacedByTheSkinsRowOffsets()
        {
            var skins = new SkinManager("TestSkins");
            skins.CurrentSkin.Value.Keyboard.RowOffsets = new[] { 1.75f, 2f, 2.5f };
            var keys = Keyboard(skins).Keys;

            // A key pitch is 145 px on the 1920x1080 canvas at spacing 1.
            Assert.That(keys["A"].Position.X - keys["Q"].Position.X, Is.EqualTo(0.25f * 145f).Within(1e-3));
            Assert.That(keys["Z"].Position.X - keys["A"].Position.X, Is.EqualTo(0.5f * 145f).Within(1e-3));
            Assert.That(keys["S"].Position.X - keys["A"].Position.X, Is.EqualTo(145f).Within(1e-3));

            skins.CurrentSkin.Value.Keyboard.RowOffsets = new[] { 1f, 2f, 4f };
            var moved = Keyboard(skins).Keys;
            Assert.That(moved["A"].Position.X - moved["Q"].Position.X, Is.EqualTo(145f).Within(1e-3));
            Assert.That(moved["Z"].Position.X - moved["A"].Position.X, Is.EqualTo(2f * 145f).Within(1e-3));
        }

        [Test]
        public void TheNumberRowAndTheSpaceBarUseTheFixedOffsets()
        {
            var skins = new SkinManager("TestSkins");
            skins.CurrentSkin.Value.Keyboard.RowOffsets = new[] { 1.75f, 2f, 2.5f };
            var keys = Keyboard(skins, "1", " ").Keys;

            // The number row starts 1.25 pitches in, half a pitch left of the top letter row.
            Assert.That(keys["Q"].Position.X - keys["1"].Position.X, Is.EqualTo(0.5f * 145f).Within(1e-3));
            // The space bar's left edge is 3 pitches right of the home row's fixed start of 2, and it spans 3 pitches plus a key.
            Assert.That(keys["SPACE"].Position.X - keys["A"].Position.X, Is.EqualTo(3f * 145f).Within(1e-3));
            Assert.That(keys["SPACE"].Size.X, Is.EqualTo(3f * 145f + 130f).Within(1e-3));
            Assert.That(keys["SPACE"].Label, Is.EqualTo("[ SPACE ]"));
            Assert.That(keys["1"].Label, Is.EqualTo("1"));
        }

        [Test]
        public void ALayoutLabelsTheKeysWithoutMovingThem()
        {
            var skins = new SkinManager("TestSkins");
            var qwertyKeys = Keyboard(skins).Keys.ToDictionary(k => k.Key, k => k.Value.Position);

            skins.CustomLayouts.Value = Layouts("custom_shifted", Custom(ShiftedInput, ShiftedLabels));
            skins.Layout.Value = "custom_shifted";
            var keyboard = Keyboard(skins);

            // The chart's "q" is still drawn at the first key of the top row; that key now shows the layout's label.
            foreach (var (name, position) in qwertyKeys)
                Assert.That(keyboard.Keys[name].Position, Is.EqualTo(position), name);
            Assert.That(keyboard.Keys["Q"].Label, Is.EqualTo("A"));
            Assert.That(keyboard.Keys[";"].Label, Is.EqualTo("T"));
            // Typing the layout's "a" presses the chart's "q" key, so the note and the key it lights are the same one.
            Assert.That(keyboard.GetKeyCenter(keyboard.Layout.ToChartKey("a")), Is.EqualTo(keyboard.GetKeyCenter("q")));
        }

        [Test]
        public void ABlankLabelledLayoutDrawsEveryKeyBlank()
        {
            var skins = new SkinManager("TestSkins");
            skins.CustomLayouts.Value = Layouts("custom_blank", Custom(QwertyInput, Blank));
            skins.Layout.Value = "custom_blank";

            var keyboard = Keyboard(skins);

            Assert.That(keyboard.Keys.Values.Select(k => k.Label), Is.All.EqualTo(" "));
        }

        [Test]
        public void AnInvalidSelectedLayoutDrawsQwerty()
        {
            var skins = new SkinManager("TestSkins");
            skins.CustomLayouts.Value = Layouts("custom_bad", Custom(QwertyInput.Substring(1), Blank));
            skins.Layout.Value = "custom_bad";

            Assert.That(Keyboard(skins).Keys["Q"].Label, Is.EqualTo("Q"));
        }

        [Test]
        public void TheLayoutFollowsASettingChangeOnTheNextLayoutPass()
        {
            var skins = new SkinManager("TestSkins");
            var keyboard = Keyboard(skins);
            Assert.That(keyboard.Keys["Q"].Label, Is.EqualTo("Q"));

            skins.CustomLayouts.Value = Layouts("custom_shifted", Custom(ShiftedInput, ShiftedLabels));
            skins.Layout.Value = "custom_shifted";
            keyboard.UpdateLayout(new Vector2(1920f, 1080f), Vector2.Zero);
            Assert.That(keyboard.Keys["Q"].Label, Is.EqualTo("A"));

            skins.Layout.Value = "qwerty";
            keyboard.UpdateLayout(new Vector2(1920f, 1080f), Vector2.Zero);
            Assert.That(keyboard.Keys["Q"].Label, Is.EqualTo("Q"));
        }

        [Test]
        public void ALayoutInTheGamesExportShapeLoadsFromTheSettingsFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "openrt-layouts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string rowOf(string keys) => "[" + string.Join(",", keys.Select(c => $"\"{c}\"")) + "]";
                string rows(string keys) => "[" + rowOf(keys.Substring(0, 10)) + "," + rowOf(keys.Substring(10, 10)) + "," + rowOf(keys.Substring(20, 10)) + "]";
                File.WriteAllText(Path.Combine(dir, SettingsStore.FileName),
                    "{\"layouts.custom\":{\"custom_1700000000000\":{\"name\":\"Mine\",\"description\":\"Custom layout: Mine\"," +
                    $"\"rows\":{rows(QwertyInput)},\"displayRows\":{rows(Blank)},\"created\":1700000000000,\"isCustom\":true}}}}}}");

                var reports = new List<string>();
                using var store = new SettingsStore(dir, reports.Add);
                var bound = new Bindable<Dictionary<string, CustomKeyboardLayout>>(new Dictionary<string, CustomKeyboardLayout>());
                store.Bind("layouts.custom", bound);

                Assert.That(reports, Is.Empty);
                Assert.That(bound.Value.Keys, Is.EqualTo(new[] { "custom_1700000000000" }));
                var layout = KeyboardLayouts.Resolve("custom_1700000000000", bound.Value);
                Assert.That(layout.Name, Is.EqualTo("Mine"));
                Assert.That(layout.InputKeyAt(2, 9), Is.EqualTo("/"));
                Assert.That(layout.LabelAt(0, 0), Is.EqualTo(" "));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [TestCase(0f, 0f, 0f)]
        [TestCase(0.5f, 170f, 8f)]
        [TestCase(1f, 340f, 16f)]
        [TestCase(2f, 680f, 32f)]
        [TestCase(5f, 680f, 32f, TestName = "a scale above 2 is held at 2")]
        [TestCase(-1f, 0f, 0f, TestName = "a negative scale hides the bar")]
        public void TheUrBarScalesWithTheSkin(float scale, float width, float height)
        {
            var skins = new SkinManager("TestSkins");
            skins.CurrentSkin.Value.Keyboard.UrBarScale = scale;
            var bar = new URBarDrawable(new ScoreProcessor(), skins);

            bar.UpdateLayout(new Vector2(1920f, 1080f), Vector2.Zero);

            Assert.That(bar.DrawSize.X, Is.EqualTo(width).Within(1e-3));
            Assert.That(bar.DrawSize.Y, Is.EqualTo(height).Within(1e-3));
        }

        [Test]
        public void ANonNumberUrBarScaleIsTreatedAsOne()
        {
            Assert.That(URBarDrawable.EffectiveScale(float.NaN), Is.EqualTo(1f));
        }
    }
}
