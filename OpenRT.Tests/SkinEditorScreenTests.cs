using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The skin editor screen's keyboard handling against a real skin in a temporary folder; nothing is drawn.</summary>
    [TestFixture]
    public class SkinEditorScreenTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private SkinEditorScreen screen = null!;
        private int closed;
        private readonly List<(FilePickRequest Request, Action<string> Chosen)> picks = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skin-editor-screen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            closed = 0;
            picks.Clear();
            screen = NewScreen(canPick: true);
            Assert.That(screen.Open(), Is.True);
            FocusKeyColour();
        }

        // Key shape, Key size and Key spacing come first; the tests start on the first row of the skin's own colors.
        private void FocusKeyColour()
        {
            Press(Key.Down, 3);
            Assert.That(screen.FocusedControl, Is.EqualTo(Texts.Skins.KeyColour()));
        }

        [TearDown]
        public void TearDown()
        {
            screen.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SkinEditorScreen NewScreen(bool canPick) =>
            new(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => canPick, (request, chosen) => picks.Add((request, chosen))), () => closed++);

        private SkinData Skin => skins.CurrentSkin.Value;

        private void Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => screen.HandleKey(key, modifiers);

        private void Press(Key key, int times)
        {
            for (int i = 0; i < times; i++) Press(key);
        }

        private void Type(string text)
        {
            foreach (char character in text) screen.HandleText(character);
        }

        private static string Hex(object? colour) => HexColour.Format(Colour4.FromObject(colour, Colour4.Black));

        [Test]
        public void TheRailHasTheMocksPagesInOrder()
        {
            Assert.That(screen.PageNames, Is.EqualTo(new[]
            {
                Texts.Skins.KeysPage(), Texts.Skins.LabelsPage(), Texts.Skins.NotesEffectsPage(), Texts.Skins.NoteColouringPage(),
                Texts.Skins.TypingPage(), Texts.Skins.KeyColoursPage(), Texts.Common.JudgmentsHeading(), Texts.Skins.SoundsPage(),
                Texts.Skins.HitsoundsPage()
            }));
        }

        [Test]
        public void OpeningWithABuiltInSkinSelectedEditsTheCustomSkin()
        {
            Assert.That(Skin.Name, Is.EqualTo("Custom skin"));
            Assert.That(Skin.IsBuiltIn, Is.False);
            Assert.That(File.Exists(Path.Combine(skins.SkinsDirectory, "Custom skin", "skin.json")), Is.True);
        }

        [Test]
        public void TheSettingsScreenOffersEditSkinBetweenKeyShapeAndImportSkin()
        {
            using var audio = new OpenRT.Audio.AudioManager();
            int edits = 0;
            var settings = new SettingsScreen(new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { }, () => edits++), () => { });
            settings.SelectSection(Texts.Settings.SectionSkin());

            // Active skin, Key shape, then Edit skin.
            settings.HandleKey(Key.Down, ModifierKeys.None);
            settings.HandleKey(Key.Down, ModifierKeys.None);
            settings.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(edits, Is.EqualTo(1));
        }

        [Test]
        public void EnterOpensThePickerAndTheTypedHexAppliesAtOnce()
        {
            Press(Key.Enter);
            Assert.That(screen.HasColourPicker, Is.True);
            Type("#FF0000");

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#FF0000"));

            Press(Key.Enter);
            Assert.That(screen.HasColourPicker, Is.False);
            Assert.That(closed, Is.EqualTo(0));
            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#FF0000"));
        }

        [Test]
        public void TypingAHexDigitOnAColourRowStartsEditingWithoutEnter()
        {
            Type("00ff00");

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#00FF00"));
        }

        [Test]
        public void ThreeHexDigitsAreReadAsShorthand()
        {
            Type("#f0a");

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#FF00AA"));
        }

        [Test]
        public void TypedTextKeepsTheColoursOpacity()
        {
            Press(Key.Down);
            Press(Key.Left, 3);
            Press(Key.Up);

            Type("123456");

            var colour = Colour4.FromObject(Skin.Colors.KeyColor, Colour4.Black);
            Assert.That(HexColour.Format(colour), Is.EqualTo("#123456"));
            Assert.That(colour.A, Is.EqualTo(0.7f).Within(0.001f));
        }

        [Test]
        public void EscapeWhileTypingPutsTheOldColourBackAndDoesNotLeave()
        {
            Type("#00FF00");
            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#00FF00"));

            Press(Key.Escape);

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#1F1F33"));
            Assert.That(closed, Is.EqualTo(0));
            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void AnIncompleteHexKeepsTheOldColourWhenTheTypingEnds()
        {
            Type("#12");
            Press(Key.Enter);

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#1F1F33"));
        }

        [Test]
        public void BackspaceDeletesTheLastTypedCharacter()
        {
            Type("#ABCDEF");
            Press(Key.BackSpace);
            Type("0");

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#ABCDE0"));
        }

        [Test]
        public void OnlyHexCharactersAreTypedAndTheTextStopsAtSevenCharacters()
        {
            Type("#ABxyz12345678");

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#AB1234"));
        }

        [Test]
        public void ArrowsMoveTheFocusAndLeftAndRightAdjustTheFocusedSlider()
        {
            Press(Key.Down, 3);
            Press(Key.Right);

            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));

            Press(Key.Left, 2);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(1f));
        }

        [Test]
        public void ControlTabMovesToTheNextPageAndControlShiftTabWrapsToTheLast()
        {
            Press(Key.Tab, ModifierKeys.Control);
            // Label settings: the first row is the Show labels toggle.
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyLabelEnabled, Is.False);

            // Back to Key settings, then round to Hitsounds, whose first cell opens a list of file choices.
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Press(Key.Tab, ModifierKeys.Control | ModifierKeys.Shift);
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(picks, Has.Count.EqualTo(1));
            Assert.That(picks[0].Request.FilterName, Is.EqualTo(Texts.Import.SoundTypeFilter()));
        }

        [Test]
        public void ADisabledRowIgnoresTyping()
        {
            Press(Key.Tab, ModifierKeys.Control);
            Press(Key.Enter);
            Press(Key.Down);
            Assert.That(Skin.Colors.KeyLabelEnabled, Is.False);

            Type("ff0000");

            Assert.That(Hex(Skin.Colors.KeyLabelColor), Is.EqualTo("#E2E8F0"));
        }

        /// <summary>Replaces the editor with one on an invented skin that colors keys one by one.</summary>
        private void OpenPerKeySkin()
        {
            screen.Dispose();
            string folder = Path.Combine(skins.SkinsDirectory, "Invented per-key skin");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"),
                """{ "name": "Invented per-key skin", "colors": { "label": "#EEEEEE", "labelSize": 22, "border": "#556677" } }""");
            Assert.That(skins.LoadSkinFromDirectory(folder), Is.True);
            skins.SelectSkin("Invented per-key skin");
            screen = NewScreen(canPick: true);
            Assert.That(screen.Open(), Is.True);
            FocusKeyColour();
        }

        [Test]
        public void ThePerKeyPageMovesAKeyWithTheArrowsAndEditsOnlyThatKey()
        {
            OpenPerKeySkin();
            screen.SelectPage(Texts.Skins.KeyColoursPage());

            // The scope chips first, then the diagram: q, right to w, down to s, down to x; one more Down leaves the diagram for the Key row.
            Press(Key.Down);
            Press(Key.Right);
            Press(Key.Down, 2);
            Press(Key.Down);
            Press(Key.Enter);
            Type("#123456");
            Press(Key.Enter);

            Assert.That(Skin.Colors.KeyColors.Keys, Is.EquivalentTo(new[] { "x" }));
            Assert.That(Skin.Colors.KeyColors["x"], Is.EqualTo("#123456"));
        }

        [Test]
        public void ThePerKeyScopeChipsChooseTheRowOrEveryKey()
        {
            OpenPerKeySkin();
            screen.SelectPage(Texts.Skins.KeyColoursPage());

            // Row scope, then down through the diagram to its last row and on to the Key row.
            Press(Key.Right);
            Press(Key.Down, 4);
            Press(Key.Enter);
            Type("#ABCDEF");
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyColors.Keys, Is.EquivalentTo("zxcvbnm,./".Select(ch => ch.ToString())));

            // Back up to the chips, All scope, and down to the Border row.
            Press(Key.Up);
            Press(Key.Up, 3);
            Press(Key.Right);
            Press(Key.Down, 6);
            Press(Key.Enter);
            Type("#010203");
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyBorderColors, Has.Count.EqualTo(30));
        }

        [Test]
        public void TheSnapColoursRowMovesAMarkAlongTheSwatchesAndTypesHexForTheMarkedOne()
        {
            screen.SelectPage(Texts.Skins.NoteColouringPage());

            // The fifth row is Enable snap coloring; Snap mode and then Snap colors follow it.
            Press(Key.Down, 4);
            Press(Key.Enter);
            Press(Key.Down, 2);
            Press(Key.Right, 2);
            Press(Key.Enter);
            Type("#0A0B0C");
            Press(Key.Enter);

            Assert.That(Skin.SnapColoringEnabled, Is.True);
            Assert.That(Skin.SnapColors!["3"], Is.EqualTo("#0a0b0c"));
            Assert.That(Skin.SnapColors["1"], Is.EqualTo("#ff4444"));
        }

        [Test]
        public void TheSnapModeListChoosesAMode()
        {
            screen.SelectPage(Texts.Skins.NoteColouringPage());

            Press(Key.Down, 4);
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(Skin.SnapColors!["relativeSnapMode"], Is.EqualTo("forward"));
        }

        [Test]
        public void ResetAllToDefaultsIsReachedWithTheKeyboardAndAsksFirst()
        {
            Press(Key.Down, 3);
            Press(Key.Right, 4);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(6f));

            // Pressed key color, Pressed key opacity, Unpressed key opacity and the Key look row come first, then the Reset button.
            Press(Key.Down, 5);
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(6f));

            // The dialog opens on Cancel; Right moves to Reset.
            Press(Key.Right);
            Press(Key.Enter);

            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(2f));
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(6f));
        }

        [Test]
        public void CancellingTheResetDialogLeavesTheSkinAndEscapeOnlyClosesTheDialog()
        {
            Press(Key.Down, 3);
            Press(Key.Right, 4);
            Press(Key.Down, 4);

            Press(Key.Enter);
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(6f));

            Press(Key.Enter);
            Press(Key.Escape);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(6f));
            Assert.That(closed, Is.EqualTo(0));
        }

        [Test]
        public void ControlZUndoesAndControlYAndControlShiftZRedoTheLastChange()
        {
            Press(Key.Down, 3);
            Press(Key.Right);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));

            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(2f));

            Press(Key.Y, ModifierKeys.Control);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));

            Press(Key.Z, ModifierKeys.Control);
            Press(Key.Z, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));
        }

        [Test]
        public void UndoWorksOnAnotherPageThanTheChangeWasMadeOn()
        {
            Press(Key.Down, 3);
            Press(Key.Right);
            Press(Key.Tab, ModifierKeys.Control);
            Press(Key.Tab, ModifierKeys.Control);

            Press(Key.Z, ModifierKeys.Control);

            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(2f));
        }

        [Test]
        public void ATypedColorAndItsCancellationLeaveNoUndoStepBehind()
        {
            Press(Key.Enter);
            Type("#00FF00");
            Press(Key.Escape);

            Press(Key.Z, ModifierKeys.Control);

            Assert.That(Hex(Skin.Colors.KeyColor), Is.EqualTo("#1F1F33"));
        }

        [Test]
        public void ARowOffForAPerKeySkinIgnoresTypingAndTheSwitchRowAsksBeforeChangingTheLook()
        {
            OpenPerKeySkin();

            // The Key color row is off for a skin that colors keys one by one.
            Press(Key.Enter);
            Type("ff0000");
            Assert.That(Skin.Colors.KeyColor, Is.Null);

            // Key color, Key opacity, Border color, Border thickness, Pressed key color, Pressed key opacity, Unpressed key opacity, then Key look.
            Press(Key.Down, 7);
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyColor, Is.Null);
            Press(Key.Escape);
            Assert.That(Skin.Colors.KeyColor, Is.Null);
            Assert.That(closed, Is.EqualTo(0));

            Press(Key.Enter);
            Press(Key.Right);
            Press(Key.Enter);

            Assert.That(Skin.Colors.UsesCustomColours, Is.True);
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.Colors.UsesCustomColours, Is.False);
        }

        [Test]
        public void TheRestoreButtonListsBackupsAndRestoresOneAfterAskingAndUndoes()
        {
            Press(Key.Down, 3);
            Press(Key.Right);
            screen.Flush();
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));

            // Key look is the eleventh row; Reset and then Restore follow it.
            Press(Key.Down, 6);
            Press(Key.Enter);
            Press(Key.Enter);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f), "choosing a backup only asks for the confirmation");
            Press(Key.Right);
            Press(Key.Enter);

            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(2f));
            Press(Key.Z, ModifierKeys.Control);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));
        }

        [Test]
        public void TheRestoreListSaysSoWhenThereAreNoBackups()
        {
            Press(Key.Down, 9);
            Press(Key.Enter);

            // The list has only a Close button, which Enter and Escape both press; neither leaves the editor.
            Press(Key.Enter);
            Assert.That(closed, Is.EqualTo(0));
            Press(Key.Enter);
            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(0));
            Press(Key.Escape);
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void ExportWritesAnRtsToTheExportsFolder()
        {
            Press(Key.Down, 11);
            Press(Key.Enter);

            string archive = Path.Combine(dir, "Exports", "Custom skin.rts");
            Assert.That(File.Exists(archive), Is.True);
            using var zip = ZipFile.OpenRead(archive);
            Assert.That(zip.GetEntry("skin.json"), Is.Not.Null);
        }

        [Test]
        public void LeavingWritesTheEditAtOnceWithoutWaitingForTheDelay()
        {
            Press(Key.Down, 3);
            Press(Key.Right, 5);

            Press(Key.Escape);

            var document = JObject.Parse(File.ReadAllText(Path.Combine(skins.SkinsDirectory, "Custom skin", "skin.json")));
            Assert.That(document["colors"]!["keyBorderThickness"]!.Value<int>(), Is.EqualTo(7));
            Assert.That(closed, Is.EqualTo(1));
        }

        [Test]
        public void ImportAsksForASkinFileAndEditsTheSkinItHolds()
        {
            Press(Key.Down, 10);
            Press(Key.Enter);

            Assert.That(picks, Has.Count.EqualTo(1));
            Assert.That(picks[0].Request.Title, Is.EqualTo(Texts.Import.SkinWindowTitle()));
            Assert.That(picks[0].Request.Patterns, Is.EquivalentTo(new[] { "*.rts", "*.orts", "*.zip" }));
            string archive = Path.Combine(dir, "Neon Test.rts");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("skin.json");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("""{ "name": "Neon Test", "colors": { "keyColor": "#102030" } }""");
            }

            picks[0].Chosen(archive);

            Assert.That(Skin.Name, Is.EqualTo("Neon Test"));
            // The imported skin starts the page over on Key shape; Border thickness is the seventh row.
            Press(Key.Down, 6);
            Press(Key.Right);
            Press(Key.Escape);
            Assert.That(File.ReadAllText(Path.Combine(skins.SkinsDirectory, "Neon Test", "skin.json")), Does.Contain("\"keyBorderThickness\": 3"));
        }

        // Lifts a block the moment the game reports the failed save, so the block is gone when the import unpacks.
        private sealed class UnblockOnFailedSave : StringWriter
        {
            private readonly string blocker;

            public UnblockOnFailedSave(string blocker) => this.blocker = blocker;

            public bool Failed { get; private set; }

            public override void WriteLine(string? value)
            {
                if (value?.Contains("ERR_SKIN_SAVE_FAILED") != true || !Directory.Exists(blocker)) return;
                Failed = true;
                Directory.Delete(blocker);
            }
        }

        private string WriteSkinArchive(string name)
        {
            string archive = Path.Combine(dir, name + ".rts");
            using var zip = ZipFile.Open(archive, ZipArchiveMode.Create);
            using var writer = new StreamWriter(zip.CreateEntry("skin.json").Open());
            writer.Write($$"""{ "name": "{{name}}", "colors": { "keyColor": "#102030" } }""");
            return archive;
        }

        [TestCase("Custom skin", "#102030", TestName = "{m}(the import replaces the skin)")]
        [TestCase("Neon Test", null, TestName = "{m}(the import is another skin)")]
        public void AnEditThatCouldNotBeSavedNeverLandsOnAnImportedSkin(string imported, string? keyColour)
        {
            string edited = Path.Combine(skins.SkinsDirectory, "Custom skin");
            string archive = WriteSkinArchive(imported);
            // Before the first edit, so that its delay running out early cannot save it.
            string blocker = Path.Combine(edited, "skin.json.tmp");
            Directory.CreateDirectory(blocker);
            Press(Key.Down, 3);
            Press(Key.Right);
            Press(Key.Down, 7);
            Press(Key.Enter);
            var console = Console.Out;
            var unblock = new UnblockOnFailedSave(blocker);
            Console.SetOut(unblock);
            try
            {
                picks[0].Chosen(archive);
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.That(unblock.Failed, Is.True, "the save before the import was blocked");
            var colours = JObject.Parse(File.ReadAllText(Path.Combine(edited, "skin.json")))["colors"]!;
            Assert.That(colours["keyBorderThickness"]?.Value<int>(), keyColour == null ? Is.EqualTo(3) : Is.Null);
            if (keyColour != null) Assert.That(colours["keyColor"]!.Value<string>(), Is.EqualTo(keyColour));
        }

        [TestCase("Custom skin", "#102030", TestName = "{m}(the import replaces the skin)")]
        [TestCase("Neon Test", null, TestName = "{m}(the import is another skin)")]
        [TestCase(null, null, TestName = "{m}(the import fails)")]
        public void AnEditStillWaitingAfterTheEditorClosedNeverLandsOnAnImportedSkin(string? imported, string? keyColour)
        {
            string edited = Path.Combine(skins.SkinsDirectory, "Custom skin");
            string blocker = Path.Combine(edited, "skin.json.tmp");
            Directory.CreateDirectory(blocker);
            Press(Key.Down, 3);
            Press(Key.Right);
            Press(Key.Escape);
            screen.Flush();
            Assert.That(closed, Is.EqualTo(1));
            Directory.Delete(blocker);

            // As the game imports a dropped skin or a settings file, with the editor closed.
            if (imported == null)
                Assert.Throws<IOException>(() => screen.ImportAround(() => throw new IOException("no such file")));
            else
                screen.ImportAround(() => skins.TryImportSkin(WriteSkinArchive(imported), replace: true, out string? folder) ? folder : null);
            // Opening the editor again ends the session that held the edit.
            Assert.That(screen.Open(), Is.True);

            var colours = JObject.Parse(File.ReadAllText(Path.Combine(edited, "skin.json")))["colors"]!;
            Assert.That(colours["keyBorderThickness"]?.Value<int>(), keyColour == null ? Is.EqualTo(3) : Is.Null);
            if (keyColour != null) Assert.That(colours["keyColor"]!.Value<string>(), Is.EqualTo(keyColour));
        }

        [Test]
        public void ImportingAFileThatIsNotASkinKeepsTheSkinBeingEdited()
        {
            Press(Key.Down, 10);
            Press(Key.Enter);
            string junk = Path.Combine(dir, "junk.rts");
            File.WriteAllText(junk, "not a zip file");

            picks[0].Chosen(junk);

            Assert.That(Skin.Name, Is.EqualTo("Custom skin"));
            // The editor starts the page over on Key shape; Border thickness is the seventh row.
            Press(Key.Down, 6);
            Press(Key.Right);
            Assert.That(Skin.Colors.KeyBorderThickness, Is.EqualTo(3f));
        }

        [Test]
        public void ChooseFileAsksForASoundAndCopiesThePickedFileIntoTheSkin()
        {
            screen.SelectPage(Texts.Skins.SoundsPage());
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(picks, Has.Count.EqualTo(1));
            Assert.That(picks[0].Request.Patterns, Is.EquivalentTo(new[] { "*.wav", "*.ogg", "*.mp3", "*.m4a" }));
            string source = Path.Combine(dir, "tick.wav");
            File.WriteAllBytes(source, new byte[] { 1, 2, 3 });

            picks[0].Chosen(source);

            Assert.That(Skin.Sounds["hitsound"], Is.EqualTo("tick.wav"));
            Assert.That(File.ReadAllBytes(Path.Combine(skins.SkinsDirectory, "Custom skin", "tick.wav")), Is.EqualTo(new byte[] { 1, 2, 3 }));
        }

        [Test]
        public void ChooseFileOnAJudgementAsksForAnImage()
        {
            screen.SelectPage(Texts.Common.JudgmentsHeading());
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);

            Assert.That(picks[0].Request.FilterName, Is.EqualTo(Texts.Import.PictureTypeFilter()));
            Assert.That(picks[0].Request.Patterns, Does.Contain("*.png"));
        }

        [Test]
        public void ChoosingDefaultRemovesTheEntryAndLeftAndRightChangeAJudgementScale()
        {
            screen.SelectPage(Texts.Common.JudgmentsHeading());
            string image = Path.Combine(dir, "great.png");
            File.WriteAllBytes(image, new byte[] { 7 });
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);
            picks[0].Chosen(image);
            Assert.That(Skin.Judgments["perfect"], Is.EqualTo("great.png"));

            Press(Key.Right, 2);
            Assert.That(((JObject)Skin.Judgments["perfect"]).Value<double>("scale"), Is.EqualTo(1.2).Within(0.001));

            Press(Key.Enter);
            Press(Key.Enter);
            Assert.That(Skin.Judgments.ContainsKey("perfect"), Is.False);
        }

        // Chooses an image for the first judgement row and returns the row's label.
        private string ChooseJudgementImage()
        {
            screen.SelectPage(Texts.Common.JudgmentsHeading());
            string row = screen.FocusedControl!;
            string image = Path.Combine(dir, "great.png");
            File.WriteAllBytes(image, new byte[] { 7 });
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);
            picks[0].Chosen(image);
            return row;
        }

        private double JudgementScale(string row) => ((JObject)Skin.Judgments[row]).Value<double>("scale");

        [Test]
        public void AJudgementWithNoImageHasNoScaleField()
        {
            screen.SelectPage(Texts.Common.JudgmentsHeading());

            Assert.That(screen.EditNumber(screen.FocusedControl!), Is.False);
        }

        [Test]
        public void AJudgementScaleIsTypedIntoTheSameNumberFieldAsASlider()
        {
            string row = ChooseJudgementImage();

            Assert.That(screen.EditNumber(row), Is.True);
            Assert.That(screen.NumberDraft, Is.EqualTo("1.0"));
            Type("2,5x");
            Press(Key.Enter);

            Assert.That(JudgementScale(row), Is.EqualTo(2.5).Within(0.001));
            Assert.That(screen.IsEditingNumber, Is.False);
        }

        [Test]
        public void AJudgementScaleIsLimitedToTheEditorsRangeAndRoundedToItsStep()
        {
            string row = ChooseJudgementImage();

            screen.EditNumber(row);
            Type("9");
            Press(Key.Enter);
            Assert.That(JudgementScale(row), Is.EqualTo(3.0).Within(0.001));
            Assert.That(screen.NumberNote(row), Is.EqualTo("Limited to 3.0×"));

            screen.EditNumber(row);
            Type("0.04");
            Press(Key.Enter);
            Assert.That(JudgementScale(row), Is.EqualTo(0.1).Within(0.001));
            Assert.That(screen.NumberNote(row), Is.EqualTo("Limited to 0.1×"));

            screen.EditNumber(row);
            Type("1.26");
            Press(Key.Enter);
            Assert.That(JudgementScale(row), Is.EqualTo(1.3).Within(0.001));
            Assert.That(screen.NumberNote(row), Is.Null);
        }

        [Test]
        public void UpAndDownStepAJudgementScaleFieldByATenth()
        {
            string row = ChooseJudgementImage();
            screen.EditNumber(row);

            Press(Key.Up);
            Press(Key.Up, ModifierKeys.Shift);

            Assert.That(JudgementScale(row), Is.EqualTo(2.1).Within(0.001));
            Assert.That(screen.NumberDraft, Is.EqualTo("2.1"));
        }

        [Test]
        public void TabGoesFromAFileRowsListToItsScaleFieldAndShiftTabBack()
        {
            string row = ChooseJudgementImage();
            Assert.That(screen.FocusedControl, Is.EqualTo(row));
            Assert.That(screen.FocusOnScaleField, Is.False);

            Press(Key.Tab);
            Assert.That(screen.FocusedControl, Is.EqualTo(row));
            Assert.That(screen.FocusOnScaleField, Is.True);

            Press(Key.Tab, ModifierKeys.Shift);
            Assert.That(screen.FocusOnScaleField, Is.False);
            Assert.That(screen.FocusedControl, Is.EqualTo(row));
        }

        [Test]
        public void TabOffTheScaleFieldMovesOnToTheNextControl()
        {
            ChooseJudgementImage();

            Press(Key.Tab, 2);

            Assert.That(screen.FocusOnScaleField, Is.False);
            Assert.That(screen.FocusedControl, Is.EqualTo("@reset"));
        }

        [Test]
        public void ARowWithNoImageHasNoScaleFieldToTabTo()
        {
            screen.SelectPage(Texts.Common.JudgmentsHeading());

            Press(Key.Tab);

            Assert.That(screen.FocusedControl, Is.EqualTo("@reset"));
        }

        [Test]
        public void EnterOnTheScaleFieldOpensItAndEnterOnTheListStillOpensTheList()
        {
            string row = ChooseJudgementImage();

            Press(Key.Enter);
            Assert.That(screen.HasOpenDropdown, Is.True);
            Press(Key.Escape);

            Press(Key.Tab);
            Press(Key.Enter);
            Assert.That(screen.HasOpenDropdown, Is.False);
            Assert.That(screen.IsEditingNumber, Is.True);
            Assert.That(screen.NumberDraft, Is.EqualTo("1.0"));
            Type("2");
            Press(Key.Enter);
            Assert.That(JudgementScale(row), Is.EqualTo(2.0).Within(0.001));
        }

        [Test]
        public void ComingBackToAPageStartsOnTheFileListNotTheScaleField()
        {
            ChooseJudgementImage();
            Press(Key.Tab);
            Assert.That(screen.FocusOnScaleField, Is.True);

            screen.SelectPage(Texts.Skins.SoundsPage());
            screen.SelectPage(Texts.Common.JudgmentsHeading());

            Assert.That(screen.FocusOnScaleField, Is.False);
            Press(Key.Enter);
            Assert.That(screen.HasOpenDropdown, Is.True);
        }

        [Test]
        public void MovingToAnotherRowLeavesTheScaleField()
        {
            ChooseJudgementImage();
            Press(Key.Tab);
            Assert.That(screen.FocusOnScaleField, Is.True);

            Press(Key.Down);
            Press(Key.Up);

            Assert.That(screen.FocusOnScaleField, Is.False);
        }

        [Test]
        public void AJudgementScaleKeepsItsKeyboardSteps()
        {
            string row = ChooseJudgementImage();

            Press(Key.Right, 2);

            Assert.That(JudgementScale(row), Is.EqualTo(1.2).Within(0.001));
        }

        [Test]
        public void TheHitsoundTableMovesAlongAndDownItsCells()
        {
            screen.SelectPage(Texts.Skins.HitsoundsPage());
            string sound = Path.Combine(dir, "clap.ogg");
            File.WriteAllBytes(sound, new byte[] { 5 });

            // From normal-hitnormal: right to soft, down to hitclap.
            Press(Key.Right);
            Press(Key.Down);
            Press(Key.Enter);
            Press(Key.Down);
            Press(Key.Enter);
            picks[0].Chosen(sound);

            Assert.That(Skin.Hitsounds, Has.Count.EqualTo(1));
            Assert.That(Skin.Hitsounds["soft-hitclap"], Is.EqualTo("clap.ogg"));
        }

        [Test]
        public void ChoosingAFileWithoutAFilePickerLeavesTheSkinAlone()
        {
            using var noPicker = NewScreen(canPick: false);
            Assert.That(noPicker.Open(), Is.True);
            noPicker.SelectPage(Texts.Skins.SoundsPage());

            noPicker.HandleKey(Key.Enter, ModifierKeys.None);
            noPicker.HandleKey(Key.Down, ModifierKeys.None);
            noPicker.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(picks, Is.Empty);
            Assert.That(Skin.Sounds, Is.Empty);
        }

        [Test]
        public void OpeningVsrgShowsVsrgPagesWithoutChangingTypingPagesOrTypingOrtsExport()
        {
            screen.ExportOrts();
            string typingOrts = Path.Combine(dir, "Exports", "Custom skin.orts");
            Assert.That(File.Exists(typingOrts), Is.True);
            var typingRead = OpenRT.Formats.OrtsPackage.Read(typingOrts);
            Assert.That((typingRead.Skin.FormatMajorVersion, typingRead.Skin.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(typingRead.Skin.Vsrg, Is.Null);

            Assert.That(screen.OpenVsrg(), Is.True);
            Assert.That(screen.IsVsrgMode, Is.True);
            Assert.That(screen.PageNames, Is.EqualTo(new[]
            {
                Texts.Skins.PlayfieldPage(), Texts.Skins.LaneColoursPage(), Texts.Skins.NotesPage(), Texts.Common.JudgmentsHeading(),
                Texts.Skins.SoundsPage(), Texts.Skins.HitsoundsPage()
            }));

            // Re-opening Typing restores the exact 9 Typing pages.
            Assert.That(screen.Open(), Is.True);
            Assert.That(screen.IsVsrgMode, Is.False);
            Assert.That(screen.PageNames, Has.Count.EqualTo(9));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ThePagesWhoseFilesNoPlayUsesSayItAndTheOthersDoNot(bool lanes)
        {
            Assert.That(lanes ? screen.OpenVsrg() : screen.Open(), Is.True);

            var saying = screen.PageNames.Where(name =>
            {
                screen.SelectPage(name);
                return screen.ShownNote == Texts.Skins.PageFilesUnused();
            }).ToList();
            Assert.That(saying, Is.EqualTo(new[] { Texts.Common.JudgmentsHeading(), Texts.Skins.SoundsPage(), Texts.Skins.HitsoundsPage() }));

            // The files can still be chosen: a skin keeps them for other games and for later.
            foreach (string name in saying) Assert.That(screen.SettingsOf(name), Is.Not.Empty, name);
        }
    }
}
