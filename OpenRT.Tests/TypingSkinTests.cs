using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Audio;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// The typing box's skin keys: which names the game has, how a skin file carries them, how the box falls back to the UI
    /// theme, the skin editor's Typing page, the game export's rule, and the Caps Lock indicator's setting and visibility.
    /// Invented skins in temporary folders only.
    /// </summary>
    [TestFixture]
    public class TypingSkinTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SkinEditorScreen editor = null!;
        private SettingsScreen settings = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-typing-skin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            settings = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
            editor = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => { });
        }

        [TearDown]
        public void TearDown()
        {
            editor.Dispose();
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static readonly UiColours Theme = new();

        private static void Near(Colour4 actual, Colour4 expected, float within = 0.003f)
        {
            Assert.That(actual.R, Is.EqualTo(expected.R).Within(within));
            Assert.That(actual.G, Is.EqualTo(expected.G).Within(within));
            Assert.That(actual.B, Is.EqualTo(expected.B).Within(within));
            Assert.That(actual.A, Is.EqualTo(expected.A).Within(within));
        }

        private SkinData LoadSkin(string json)
        {
            string folder = Path.Combine(skins.SkinsDirectory, "Invented typing skin");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), json);
            Assert.That(skins.LoadSkinFromDirectory(folder), Is.True);
            return skins.FolderSkins.Single().Skin;
        }

        // ---------------------------------------------------------------- the key lists

        [Test]
        public void TheGameKeysAreTheTenTheGamesSettingsExportHas()
        {
            Assert.That(TypingSkinKeys.GameKeys, Is.EqualTo(new[]
            {
                "typingTextSize", "typingBackgroundColor", "typingBorderColor", "typingPadding", "correctCharColor", "incorrectCharColor",
                "currentCharColor", "pendingCharColor", "progressBarColor", "progressBarBackgroundColor"
            }));
        }

        [Test]
        public void OpenRtsOwnKeyIsTheGlowAloneAndTheGameDoesNotHaveIt()
        {
            Assert.That(TypingSkinKeys.OpenRtKeys, Is.EqualTo(new[] { "typingGlowColor" }));
            Assert.That(TypingSkinKeys.OpenRtKeys.Intersect(TypingSkinKeys.GameKeys), Is.Empty);
        }

        [Test]
        public void EveryTypingKeyIsAFieldOfTheSkinColors()
        {
            var names = typeof(SkinColors).GetProperties()
                .Select(p => p.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName)
                .Where(n => n != null)
                .ToHashSet();

            foreach (string key in TypingSkinKeys.GameKeys.Concat(TypingSkinKeys.OpenRtKeys))
                Assert.That(names, Does.Contain(key), key);
        }

        // ---------------------------------------------------------------- a skin file

        [Test]
        public void ASkinFileCarriesEveryTypingKey()
        {
            var skin = LoadSkin("""
                {
                  "name": "Invented typing skin",
                  "colors": {
                    "typingTextSize": 64, "typingPadding": 30,
                    "typingBackgroundColor": { "r": 10, "g": 20, "b": 30, "a": 0.5 },
                    "typingBorderColor": "#112233",
                    "correctCharColor": "#00FF00", "incorrectCharColor": "#FF0000",
                    "currentCharColor": "#FFFFFF", "pendingCharColor": "#808080", "typingGlowColor": "#FFAA00",
                    "progressBarColor": "#00AAFF", "progressBarBackgroundColor": "#00AAFF40"
                  }
                }
                """);

            var c = skin.Colors;
            Assert.That(c.TypingTextSize, Is.EqualTo(64f));
            Assert.That(c.TypingPadding, Is.EqualTo(30f));
            Near(Colour4.FromObject(c.TypingBackgroundColor, Colour4.White), new Colour4(10 / 255f, 20 / 255f, 30 / 255f, 0.5f));
            Near(Colour4.FromObject(c.TypingBorderColor, Colour4.White), Colour4.FromHex("#112233"));
            Near(Colour4.FromObject(c.CorrectCharColor, Colour4.White), Colour4.FromHex("#00FF00"));
            Near(Colour4.FromObject(c.IncorrectCharColor, Colour4.White), Colour4.FromHex("#FF0000"));
            Near(Colour4.FromObject(c.TypingCurrentCharColor, Colour4.Black), Colour4.White);
            Near(Colour4.FromObject(c.TypingPendingCharColor, Colour4.White), Colour4.FromHex("#808080"));
            Near(Colour4.FromObject(c.TypingGlowColor, Colour4.White), Colour4.FromHex("#FFAA00"));
            Near(Colour4.FromObject(c.TypingTimeBarColor, Colour4.White), Colour4.FromHex("#00AAFF"));
            Near(Colour4.FromObject(c.TypingTimeBarTrackColor, Colour4.White), Colour4.FromHex("#00AAFF40"));
        }

        [TestCase("\"big\"")]
        [TestCase("[1, 2]")]
        [TestCase("{ \"px\": 3 }")]
        [TestCase("true")]
        public void ANonNumberSizeIsDroppedAndTheRestOfTheSkinStillLoads(string bad)
        {
            var skin = LoadSkin($$"""
                {
                  "name": "Invented typing skin",
                  "colors": { "typingTextSize": {{bad}}, "typingPadding": {{bad}}, "correctCharColor": "#00FF00", "keyColor": "#102030" }
                }
                """);

            Assert.That(skin.Colors.TypingTextSize, Is.Null);
            Assert.That(skin.Colors.TypingPadding, Is.Null);
            Near(Colour4.FromObject(skin.Colors.CorrectCharColor, Colour4.White), Colour4.FromHex("#00FF00"));
            Assert.That(skin.Colors.UsesCustomColours, Is.True);
            Assert.That(TypingStyle.Section(Theme, 9f, skin.Colors).TextSize, Is.EqualTo(TypingStyle.Section(Theme, 9f).TextSize));
        }

        [Test]
        public void ASkinFileWithoutTheKeysSetsNone()
        {
            var c = LoadSkin("""{ "name": "Invented typing skin", "colors": { "keyColor": "#102030" } }""").Colors;

            Assert.That(c.TypingTextSize, Is.Null);
            Assert.That(c.TypingPadding, Is.Null);
            Assert.That(new object?[]
            {
                c.TypingBackgroundColor, c.TypingBorderColor, c.CorrectCharColor, c.IncorrectCharColor, c.TypingCurrentCharColor,
                c.TypingPendingCharColor, c.TypingGlowColor, c.TypingTimeBarColor, c.TypingTimeBarTrackColor
            }, Is.All.Null);
        }

        [Test]
        public void ASkinThatSetsNothingIsWrittenWithoutTheKeys()
        {
            var document = new JObject { ["name"] = "Invented typing skin" };

            SkinFile.Patch(document, new SkinData { Name = "Invented typing skin" });

            var colors = (JObject)document["colors"]!;
            foreach (string key in TypingSkinKeys.GameKeys.Concat(TypingSkinKeys.OpenRtKeys))
                Assert.That(colors.ContainsKey(key), Is.False, key);
        }

        // ---------------------------------------------------------------- the box's style

        [Test]
        public void WithoutSkinKeysTheBoxFollowsTheThemeExactly()
        {
            Assert.That(TypingStyle.Section(Theme, 9f, new SkinColors()), Is.EqualTo(TypingStyle.Section(Theme, 9f)));
        }

        [Test]
        public void EveryKeyTheSkinSetsReplacesItsPartOfTheStyle()
        {
            var c = new SkinColors
            {
                TypingTextSize = 70f, TypingPadding = 12f,
                TypingBackgroundColor = "#010203", TypingBorderColor = "#040506", CorrectCharColor = "#070809", IncorrectCharColor = "#0A0B0C",
                TypingCurrentCharColor = "#0D0E0F", TypingPendingCharColor = "#101112", TypingGlowColor = "#131415",
                TypingTimeBarColor = "#161718", TypingTimeBarTrackColor = "#191A1B"
            };

            var style = TypingStyle.Section(Theme, 9f, c);

            Assert.That(style.TextSize, Is.EqualTo(70f));
            Assert.That(style.Padding, Is.EqualTo(12f));
            Assert.That(style.CornerRadius, Is.EqualTo(9f));
            Assert.That(style.Background, Is.EqualTo(Colour4.FromHex("#010203")));
            Assert.That(style.Border, Is.EqualTo(Colour4.FromHex("#040506")));
            Assert.That(style.Correct, Is.EqualTo(Colour4.FromHex("#070809")));
            Assert.That(style.Incorrect, Is.EqualTo(Colour4.FromHex("#0A0B0C")));
            Assert.That(style.Current, Is.EqualTo(Colour4.FromHex("#0D0E0F")));
            Assert.That(style.Pending, Is.EqualTo(Colour4.FromHex("#101112")));
            Assert.That(style.Glow, Is.EqualTo(Colour4.FromHex("#131415")));
            Assert.That(style.TimeFill, Is.EqualTo(Colour4.FromHex("#161718")));
            Assert.That(style.TimeTrack, Is.EqualTo(Colour4.FromHex("#191A1B")));
        }

        [Test]
        public void AKeyTheSkinLeavesOutKeepsTheThemesValueWhileOthersAreSet()
        {
            var themed = TypingStyle.Section(Theme, 9f);

            var style = TypingStyle.Section(Theme, 9f, new SkinColors { CorrectCharColor = "#070809" });

            Assert.That(style.Correct, Is.EqualTo(Colour4.FromHex("#070809")));
            Assert.That(style with { Correct = themed.Correct }, Is.EqualTo(themed));
        }

        [TestCase(5f, TypingSkinKeys.MinTextSize)]
        [TestCase(9000f, TypingSkinKeys.MaxTextSize)]
        public void ATextSizeOutsideTheRangeIsHeldToIt(float given, float used)
        {
            Assert.That(TypingStyle.Section(Theme, 9f, new SkinColors { TypingTextSize = given }).TextSize, Is.EqualTo(used));
        }

        [TestCase(-3f, TypingSkinKeys.MinPadding)]
        [TestCase(9000f, TypingSkinKeys.MaxPadding)]
        public void APaddingOutsideTheRangeIsHeldToIt(float given, float used)
        {
            Assert.That(TypingStyle.Section(Theme, 9f, new SkinColors { TypingPadding = given }).Padding, Is.EqualTo(used));
        }

        // ---------------------------------------------------------------- the editor's Typing page

        private SkinData OpenTypingPage()
        {
            Assert.That(editor.Open(), Is.True);
            editor.SelectPage(Texts.Skins.TypingPage());
            return skins.CurrentSkin.Value;
        }

        private void Press(Key key, int times = 1)
        {
            for (int i = 0; i < times; i++) editor.HandleKey(key, ModifierKeys.None);
        }

        private void Type(string text)
        {
            foreach (char character in text) editor.HandleText(character);
        }

        [Test]
        public void TheTypingPageListsTheElevenRowsInOrder()
        {
            OpenTypingPage();

            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage()).Select(s => s.Label).ToList(), Is.EqualTo(new[]
            {
                Texts.Skins.TypingTextSize(), Texts.Skins.TypingBoxColour(), Texts.Skins.TypingBorderColour(), Texts.Skins.TypingPadding(),
                Texts.Skins.TypedColour(), Texts.Skins.MistypedColour(), Texts.Skins.CurrentLetterColour(), Texts.Skins.PendingColour(),
                Texts.Skins.CurrentLetterLight(), Texts.Skins.TimebarColour(), Texts.Skins.TimebarTrackColour()
            }));
        }

        [Test]
        public void ARowForAnUnsetKeyShowsTheThemeAndSaysSo()
        {
            OpenTypingPage();

            foreach (var row in editor.SettingsOf(Texts.Skins.TypingPage()))
                Assert.That(row.Description, Is.EqualTo(Texts.Skins.ThemeFollowed()), row.Label);
            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage())[0].Number!.Min, Is.EqualTo(TypingSkinKeys.MinTextSize));
            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage())[0].Number!.Max, Is.EqualTo(TypingSkinKeys.MaxTextSize));
            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage())[3].Number!.Min, Is.EqualTo(TypingSkinKeys.MinPadding));
            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage())[3].Number!.Max, Is.EqualTo(TypingSkinKeys.MaxPadding));
        }

        [Test]
        public void ATypedNumberSetsTheSkinsKeyAndTheDescriptionLeavesTheThemeNote()
        {
            var skin = OpenTypingPage();

            Assert.That(editor.EditNumber(Texts.Skins.TypingTextSize()), Is.True);
            Type("72");
            Press(Key.Enter);

            Assert.That(skin.Colors.TypingTextSize, Is.EqualTo(72f));
            Assert.That(editor.SettingsOf(Texts.Skins.TypingPage())[0].Description, Is.Empty);
            Assert.That(skin.Colors.TypingPadding, Is.Null, "an edit changes only its own key");
        }

        [Test]
        public void ATypedHexSetsTheColorAndKeepsTheOpacityTheBoxHad()
        {
            var skin = OpenTypingPage();
            Press(Key.Down);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Skins.TypingBoxColour()));

            Press(Key.Enter);
            Type("#123456");

            var color = Colour4.FromObject(skin.Colors.TypingBackgroundColor, Colour4.White);
            Near(color, new Colour4(Colour4.FromHex("#123456").R, Colour4.FromHex("#123456").G, Colour4.FromHex("#123456").B, Theme.Raised.A * 0.94f), 0.004f);
            Assert.That(skin.Colors.TypingBorderColor, Is.Null);
        }

        [Test]
        public void EveryColorRowEditsItsOwnKey()
        {
            var skin = OpenTypingPage();
            string[] hexes = { "#010101", "#020202", "#030303", "#040404", "#050505", "#060606", "#070707", "#080808", "#090909" };
            string[] labels =
            {
                Texts.Skins.TypingBoxColour(), Texts.Skins.TypingBorderColour(), Texts.Skins.TypedColour(), Texts.Skins.MistypedColour(),
                Texts.Skins.CurrentLetterColour(), Texts.Skins.PendingColour(), Texts.Skins.CurrentLetterLight(), Texts.Skins.TimebarColour(),
                Texts.Skins.TimebarTrackColour()
            };

            for (int i = 0; i < labels.Length; i++)
            {
                // The padding number sits between the border color and the typed character color; arrowing through it edits nothing.
                for (int step = 0; step < 15 && editor.FocusedControl != labels[i]; step++) Press(Key.Down);
                Assert.That(editor.FocusedControl, Is.EqualTo(labels[i]));
                Press(Key.Enter);
                Type(hexes[i]);
                Press(Key.Enter);
            }

            var c = skin.Colors;
            object?[] stored =
            {
                c.TypingBackgroundColor, c.TypingBorderColor, c.CorrectCharColor, c.IncorrectCharColor, c.TypingCurrentCharColor,
                c.TypingPendingCharColor, c.TypingGlowColor, c.TypingTimeBarColor, c.TypingTimeBarTrackColor
            };
            for (int i = 0; i < stored.Length; i++)
                Assert.That(HexColour.Format(Colour4.FromObject(stored[i], Colour4.White)), Is.EqualTo(hexes[i]), labels[i]);
        }

        [Test]
        public void TheEditedKeysAreWrittenToTheSkinFileAndReadBack()
        {
            var skin = OpenTypingPage();
            editor.EditNumber(Texts.Skins.TypingPadding());
            Type("40");
            Press(Key.Enter);
            editor.Flush();

            string folder = Path.Combine(skins.SkinsDirectory, skin.Name);
            var written = JObject.Parse(File.ReadAllText(Path.Combine(folder, SkinFile.FileName)));
            Assert.That(written["colors"]![TypingSkinKeys.Padding]!.Value<int>(), Is.EqualTo(40));
            Assert.That(((JObject)written["colors"]!).ContainsKey(TypingSkinKeys.TextSize), Is.False, "a key the player never set is not written");

            var reloaded = new SkinManager(Path.Combine(dir, "Reloaded"));
            Assert.That(reloaded.LoadSkinFromDirectory(folder), Is.True);
            Assert.That(reloaded.FolderSkins.Single().Skin.Colors.TypingPadding, Is.EqualTo(40f));
        }

        [Test]
        public void ResettingTheSkinReturnsTheBoxToTheThemeAndIsOneUndoStep()
        {
            using var session = SkinEditSession.Open(skins)!;
            var colors = session.Skin.Colors;
            session.SetTypingTextSize(80f);
            session.SetTypingColour(TypingColourField.Glow, new Colour4(0.1f, 0.2f, 0.3f, 1f));
            Assert.That(colors.TypingTextSize, Is.EqualTo(80f));

            session.ResetToDefaults();

            Assert.That(colors.TypingTextSize, Is.Null);
            Assert.That(colors.TypingGlowColor, Is.Null);
            Assert.That(session.Undo(), Is.True);
            // An undo reads the skin back whole, so the colors are a new object.
            Assert.That(session.Skin.Colors.TypingTextSize, Is.EqualTo(80f));
            Assert.That(session.Skin.Colors.TypingGlowColor, Is.Not.Null);
        }

        [Test]
        public void TheSessionHoldsSizesToTheirRangeAndShowsNoColorForAnUnsetKey()
        {
            using var session = SkinEditSession.Open(skins)!;

            Assert.That(session.TypingColour(TypingColourField.Background), Is.Null);
            Assert.That(session.TypingTextSize, Is.Null);

            session.SetTypingTextSize(5000f);
            session.SetTypingPadding(-9f);
            session.SetTypingColour(TypingColourField.Pending, new Colour4(0.5f, 0.25f, 1f, 0.5f));

            Assert.That(session.TypingTextSize, Is.EqualTo(TypingSkinKeys.MaxTextSize));
            Assert.That(session.TypingPadding, Is.EqualTo(TypingSkinKeys.MinPadding));
            Near(session.TypingColour(TypingColourField.Pending)!.Value, new Colour4(0.5f, 0.25f, 1f, 0.5f));
        }

        // ---------------------------------------------------------------- the game export

        [Test]
        public void AnExportToTheGamesFormatWritesOnlyTheGameKeys()
        {
            var skin = OpenTypingPage();
            var c = skin.Colors;
            c.TypingTextSize = 66f;
            c.TypingPadding = 20f;
            c.TypingBackgroundColor = "#010203";
            c.TypingBorderColor = "#040506";
            c.CorrectCharColor = "#070809";
            c.IncorrectCharColor = "#0A0B0C";
            c.TypingCurrentCharColor = "#0D0E0F";
            c.TypingPendingCharColor = "#101112";
            c.TypingGlowColor = "#131415";
            c.TypingTimeBarColor = "#161718";
            c.TypingTimeBarTrackColor = "#191A1B";
            var document = new JObject { ["name"] = skin.Name };
            SkinFile.Patch(document, skin);

            var export = SkinFile.ExportDocument(document, skin, SkinEditSession.KeyRows.SelectMany(row => row.Select(ch => ch.ToString())));

            var colors = (JObject)export["colors"]!;
            foreach (string key in TypingSkinKeys.GameKeys) Assert.That(colors.ContainsKey(key), Is.True, key);
            foreach (string key in TypingSkinKeys.OpenRtKeys) Assert.That(colors.ContainsKey(key), Is.False, key);
            Assert.That(colors[TypingSkinKeys.TextSize]!.Value<int>(), Is.EqualTo(66));
            Assert.That(colors[TypingSkinKeys.Padding]!.Value<int>(), Is.EqualTo(20));
        }

        [Test]
        public void TheExportWritesTheGameColorsAsTheObjectTheGameStores()
        {
            var skin = OpenTypingPage();
            skin.Colors.TypingBackgroundColor = "#102030";
            skin.Colors.TypingTimeBarTrackColor = "#10203080";
            var document = new JObject { ["name"] = skin.Name };
            SkinFile.Patch(document, skin);

            var export = SkinFile.ExportDocument(document, skin, Array.Empty<string>());

            var background = (JObject)export["colors"]![TypingSkinKeys.BackgroundColor]!;
            Assert.That(background["r"]!.Value<int>(), Is.EqualTo(16));
            Assert.That(background["g"]!.Value<int>(), Is.EqualTo(32));
            Assert.That(background["b"]!.Value<int>(), Is.EqualTo(48));
            Assert.That(background["a"]!.Value<double>(), Is.EqualTo(1.0));
            var track = (JObject)export["colors"]![TypingSkinKeys.TimeBarTrackColor]!;
            Assert.That(track["b"]!.Value<int>(), Is.EqualTo(48));
            Assert.That(track["a"]!.Value<double>(), Is.EqualTo(0.502).Within(0.0005));
        }

        [Test]
        public void AValueThatIsNotAColorIsNotExportedAsWhite()
        {
            var skin = OpenTypingPage();
            skin.Colors.TypingBackgroundColor = 12;
            skin.Colors.TypingBorderColor = new[] { 1, 2 };
            var document = new JObject { ["name"] = skin.Name };
            SkinFile.Patch(document, skin);

            var export = SkinFile.ExportDocument(document, skin, Array.Empty<string>());

            var colors = (JObject)export["colors"]!;
            Assert.That(colors.ContainsKey(TypingSkinKeys.BackgroundColor), Is.False);
            Assert.That(colors.ContainsKey(TypingSkinKeys.BorderColor), Is.False);
        }

        [Test]
        public void ASkinThatSetsNoTypingKeyExportsNone()
        {
            var skin = OpenTypingPage();
            var document = new JObject { ["name"] = skin.Name };
            SkinFile.Patch(document, skin);

            var export = SkinFile.ExportDocument(document, skin, Array.Empty<string>());

            var colors = (JObject)export["colors"]!;
            foreach (string key in TypingSkinKeys.GameKeys.Concat(TypingSkinKeys.OpenRtKeys))
                Assert.That(colors.ContainsKey(key), Is.False, key);
        }

        // ---------------------------------------------------------------- the Caps Lock indicator

        private SettingInfo CapsRow() => settings.Settings.Single(s => s.Label == Texts.Settings.CapsLockWarning());

        [Test]
        public void TheSettingIsOffAndSitsUnderTheTypingHeadingAfterTheFade()
        {
            var gameplay = settings.Settings.Where(s => s.Section == Texts.Settings.SectionDuringPlay()).Select(s => s.Label).ToList();

            Assert.That(skins.ShowCapsLockIndicator.Value, Is.False);
            Assert.That(CapsRow().Section, Is.EqualTo(Texts.Settings.SectionDuringPlay()));
            Assert.That(CapsRow().Description, Is.EqualTo("Shows when Caps Lock is on during typing sections."));
            Assert.That(gameplay.IndexOf(Texts.Settings.CapsLockWarning()), Is.EqualTo(gameplay.IndexOf(Texts.Settings.TypingFadeTime()) + 1));
            Assert.That(CapsRow().Number, Is.Null);
        }

        [Test]
        public void TheSettingIsFoundByWordsPeopleSearchFor()
        {
            var row = CapsRow();

            Assert.That(row.Keywords, Is.SupersetOf(new[] { "caps", "capital", "uppercase", "typing" }));
            Assert.That(row.Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords));
            Assert.That(row.Keywords.All(k => k == k.ToLowerInvariant() && !k.Contains(' ')), Is.True);
        }

        [Test]
        public void EnterOnTheRowTurnsTheSettingOnAndOffAgain()
        {
            settings.SetQuery(Texts.Settings.CapsLockWarning());
            // The first Enter takes the search result to its own row; the next ones press the row.
            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.CapsLockWarning()));

            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(skins.ShowCapsLockIndicator.Value, Is.True);

            settings.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(skins.ShowCapsLockIndicator.Value, Is.False);
        }

        [TestCase(false, false, false, false)]
        [TestCase(false, true, true, false)]
        [TestCase(true, false, true, false)]
        [TestCase(true, true, false, false)]
        [TestCase(true, true, true, true)]
        public void ThePillShowsOnlyWithTheSettingOnCapsLockOnAndABoxOnScreen(bool settingOn, bool capsOn, bool sectionShown, bool expected)
        {
            Assert.That(CapsLockIndicator.IsShown(settingOn, capsOn, sectionShown), Is.EqualTo(expected));
        }

        [Test]
        public void ThePillIsRightAlignedToTheBoxAndFourteenPixelsAboveIt()
        {
            var box = new RectangleF(500f, 300f, 900f, 120f);

            var pill = CapsLockIndicator.PillFor(box, 130f);

            Assert.That(pill.Right, Is.EqualTo(box.Right));
            Assert.That(box.Y - pill.Bottom, Is.EqualTo(14f));
            Assert.That(CapsLockIndicator.GapToBox, Is.EqualTo(14f));
            Assert.That(pill.Width, Is.EqualTo(130f + 28f + 24f));
        }
    }
}
