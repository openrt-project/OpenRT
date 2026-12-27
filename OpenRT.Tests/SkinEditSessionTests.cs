using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>The skin editor's data layer: edits, skin.json, the "Custom skin" a built-in preset opens, file copies and the .rts export. Invented skins in temporary folders only.</summary>
    [TestFixture]
    public class SkinEditSessionTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private readonly List<SkinEditSession> sessions = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skin-edit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var session in sessions) session.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SkinEditSession Track(SkinEditSession session)
        {
            sessions.Add(session);
            return session;
        }

        /// <summary>A folder skin with the game's custom-skin colours, selected, and its session.</summary>
        private SkinEditSession OpenFolderSkin(string name = "Invented skin", string? json = null)
        {
            string folder = Path.Combine(skins.SkinsDirectory, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), json ?? $$"""{ "name": "{{name}}", "colors": { "keyColor": "#102030" } }""");
            Assert.That(skins.LoadSkinFromDirectory(folder), Is.True);
            skins.SelectSkin(name);
            return Track(SkinEditSession.Open(skins)!);
        }

        private static JObject ReadDocument(SkinEditSession session) => SkinFile.ReadDocument(session.Folder!);

        private static SkinData Reload(SkinEditSession session)
        {
            session.Flush();
            var reloaded = new SkinManager(Path.Combine(Path.GetTempPath(), "openrt-skin-edit-reload-" + Guid.NewGuid().ToString("N")));
            try
            {
                Assert.That(reloaded.LoadSkinFromDirectory(session.Folder!), Is.True);
                return reloaded.FolderSkins.Single().Skin;
            }
            finally
            {
                Directory.Delete(reloaded.SkinsDirectory, true);
            }
        }

        private static void Near(Colour4 actual, Colour4 expected, float within = 0.003f)
        {
            Assert.That(actual.R, Is.EqualTo(expected.R).Within(within));
            Assert.That(actual.G, Is.EqualTo(expected.G).Within(within));
            Assert.That(actual.B, Is.EqualTo(expected.B).Within(within));
            Assert.That(actual.A, Is.EqualTo(expected.A).Within(within));
        }

        [Test]
        public void EveryEditedFieldSurvivesAWriteAndAReload()
        {
            var session = OpenFolderSkin();
            session.SetColour(SkinColourField.Key, HexColour.TryParse("#112233", out var key) ? key : default);
            session.SetOpacity(SkinColourField.Key, 0.7f);
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#445566"));
            session.SetBorderThickness(6);
            session.SetColour(SkinColourField.Pressed, Colour4.FromHex("#778899"));
            session.SetOpacity(SkinColourField.Pressed, 0.4f);
            session.SetLabelsShown(false);
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#AABBCC"));
            session.SetLabelSize(33);
            session.SetNoteThickness(9);
            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#123456"));
            session.SetColour(SkinColourField.HoldNote, Colour4.FromHex("#654321"));
            session.SetColour(SkinColourField.HoldNoteActive, Colour4.FromHex("#0F0F0F"));
            session.SetHoldOpacity(0.3f);
            session.SetSimultaneousNotes(true);
            session.SetIgnoreSimultaneousForHolds(true);
            session.SetColour(SkinColourField.Simultaneous, Colour4.FromHex("#C0FFEE"));
            session.SetOpacity(SkinColourField.Simultaneous, 0.5f);
            session.SetSnapColouring(true);
            session.SetSnapMode("global");
            session.SetHoldSnapColouring(false);
            session.SetSnapColour("4", Colour4.FromHex("#0A0B0C"));

            var reloaded = new SkinEditSession(Reload(session));

            Near(reloaded.Colour(SkinColourField.Key), new Colour4(0x11 / 255f, 0x22 / 255f, 0x33 / 255f, 0.7f));
            Assert.That(HexColour.Format(reloaded.Colour(SkinColourField.Border)), Is.EqualTo("#445566"));
            Assert.That(reloaded.BorderThickness, Is.EqualTo(6f));
            Near(reloaded.Colour(SkinColourField.Pressed), new Colour4(0x77 / 255f, 0x88 / 255f, 0x99 / 255f, 0.4f));
            Assert.That(reloaded.LabelsShown, Is.False);
            Assert.That(HexColour.Format(reloaded.Colour(SkinColourField.Label)), Is.EqualTo("#AABBCC"));
            Assert.That(reloaded.LabelSize, Is.EqualTo(33f));
            Assert.That(reloaded.NoteThickness, Is.EqualTo(9f));
            Assert.That(reloaded.Skin.Colors.HoldNoteThickness, Is.EqualTo(9f));
            Assert.That(HexColour.Format(reloaded.Colour(SkinColourField.Approach)), Is.EqualTo("#123456"));
            Assert.That(HexColour.Format(reloaded.Colour(SkinColourField.HoldNote)), Is.EqualTo("#654321"));
            Assert.That(HexColour.Format(Colour4.FromObject(reloaded.Skin.Colors.HoldNoteBorderColor, Colour4.Black)), Is.EqualTo("#654321"));
            Assert.That(HexColour.Format(reloaded.Colour(SkinColourField.HoldNoteActive)), Is.EqualTo("#0F0F0F"));
            Assert.That(reloaded.HoldOpacity, Is.EqualTo(0.3f).Within(0.001f));
            Assert.That(reloaded.SimultaneousNotes, Is.True);
            Assert.That(reloaded.IgnoreSimultaneousForHolds, Is.True);
            Near(reloaded.Colour(SkinColourField.Simultaneous), new Colour4(0xC0 / 255f, 0xFF / 255f, 0xEE / 255f, 0.5f));
            Near(Colour4.FromObject(reloaded.Skin.Colors.SimultaneousNoteGlowColor, Colour4.Black), reloaded.Colour(SkinColourField.Simultaneous));
            Assert.That(reloaded.SnapColouring, Is.True);
            Assert.That(reloaded.SnapMode, Is.EqualTo("global"));
            Assert.That(reloaded.HoldSnapColouring, Is.False);
            Assert.That(reloaded.SnapColours().Single(c => c.Divisor == "4").Hex, Is.EqualTo("#0a0b0c"));
            Assert.That(reloaded.SnapColours().Single(c => c.Divisor == "1").Hex, Is.EqualTo("#ff4444"));
        }

        [Test]
        public void JudgementsSoundsAndHitsoundsSurviveAWriteAndAReload()
        {
            var session = OpenFolderSkin();
            string picked = Path.Combine(dir, "picked");
            Directory.CreateDirectory(picked);
            File.WriteAllBytes(Path.Combine(picked, "perfect.png"), new byte[] { 1, 2, 3 });
            File.WriteAllBytes(Path.Combine(picked, "tick.wav"), new byte[] { 4, 5 });
            File.WriteAllBytes(Path.Combine(picked, "clap.ogg"), new byte[] { 6 });

            Assert.That(session.ChooseFile(SkinFileKind.Judgement, "perfect", Path.Combine(picked, "perfect.png")), Is.True);
            session.SetJudgementScale("perfect", 1.5f);
            Assert.That(session.ChooseFile(SkinFileKind.Sound, "hitsound", Path.Combine(picked, "tick.wav")), Is.True);
            Assert.That(session.ChooseFile(SkinFileKind.Hitsound, "soft-hitclap", Path.Combine(picked, "clap.ogg")), Is.True);

            var reloaded = new SkinEditSession(Reload(session), session.Folder);

            Assert.That(reloaded.FileOf(SkinFileKind.Judgement, "perfect"), Is.EqualTo("perfect.png"));
            Assert.That(reloaded.JudgementScale("perfect"), Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(reloaded.FileOf(SkinFileKind.Sound, "hitsound"), Is.EqualTo("tick.wav"));
            Assert.That(reloaded.FileOf(SkinFileKind.Hitsound, "soft-hitclap"), Is.EqualTo("clap.ogg"));
            Assert.That(reloaded.FileOf(SkinFileKind.Judgement, "good"), Is.Null);
        }

        [Test]
        public void ChoosingDefaultRemovesTheEntryAndAScaleOfOneIsStoredAsAPlainPath()
        {
            var session = OpenFolderSkin();
            string source = Path.Combine(dir, "ok.png");
            File.WriteAllBytes(source, new byte[] { 9 });
            session.ChooseFile(SkinFileKind.Judgement, "ok", source);

            session.Flush();
            Assert.That(ReadDocument(session)["judgments"]!["ok"]!.Type, Is.EqualTo(JTokenType.String));

            session.SetJudgementScale("ok", 2f);
            session.Flush();
            Assert.That(ReadDocument(session)["judgments"]!["ok"]!["scale"]!.Value<double>(), Is.EqualTo(2.0));

            session.ClearFile(SkinFileKind.Judgement, "ok");
            session.Flush();
            Assert.That(session.FileOf(SkinFileKind.Judgement, "ok"), Is.Null);
            Assert.That(ReadDocument(session)["judgments"], Is.Null);
        }

        [Test]
        public void ChoosingAFileCopiesItIntoTheSkinFolderAndKeepsADifferentFileOfTheSameName()
        {
            var session = OpenFolderSkin();
            string first = Path.Combine(dir, "a", "hit.wav");
            string second = Path.Combine(dir, "b", "hit.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(first)!);
            Directory.CreateDirectory(Path.GetDirectoryName(second)!);
            File.WriteAllBytes(first, new byte[] { 1, 1 });
            File.WriteAllBytes(second, new byte[] { 2, 2, 2 });

            session.ChooseFile(SkinFileKind.Sound, "hitsound", first);
            session.ChooseFile(SkinFileKind.Sound, "typesound", second);
            session.ChooseFile(SkinFileKind.Sound, "correctsound", first);

            Assert.That(File.ReadAllBytes(Path.Combine(session.Folder!, "hit.wav")), Is.EqualTo(new byte[] { 1, 1 }));
            Assert.That(session.FileOf(SkinFileKind.Sound, "hitsound"), Is.EqualTo("hit.wav"));
            Assert.That(session.FileOf(SkinFileKind.Sound, "typesound"), Is.EqualTo("hit (2).wav"));
            Assert.That(File.ReadAllBytes(Path.Combine(session.Folder!, "hit (2).wav")), Is.EqualTo(new byte[] { 2, 2, 2 }));
            Assert.That(session.FileOf(SkinFileKind.Sound, "correctsound"), Is.EqualTo("hit.wav"));
        }

        [Test]
        public void AChosenFileNamedLikeTheSkinFileNeverReplacesIt()
        {
            var session = OpenFolderSkin();
            string source = Path.Combine(dir, "other", "skin.json");
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            File.WriteAllText(source, "not a skin");

            session.ChooseFile(SkinFileKind.Sound, "hitsound", source);

            Assert.That(session.FileOf(SkinFileKind.Sound, "hitsound"), Is.EqualTo("skin (2).json"));
            Assert.That(File.ReadAllText(Path.Combine(session.Folder!, "skin.json")), Does.Contain("Invented skin"));
        }

        [Test]
        public void AFileThatCannotBeCopiedLeavesTheSkinAsItWasAndLogsTheError()
        {
            var lines = new List<string>();
            string folder = Path.Combine(skins.SkinsDirectory, "Copy test");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), """{ "name": "Copy test" }""");
            skins.LoadSkinFromDirectory(folder);
            skins.SelectSkin("Copy test");
            var session = Track(SkinEditSession.Open(skins, lines.Add)!);

            bool chosen = session.ChooseFile(SkinFileKind.Sound, "hitsound", Path.Combine(dir, "missing.wav"));

            Assert.That(chosen, Is.False);
            Assert.That(session.FileOf(SkinFileKind.Sound, "hitsound"), Is.Null);
            Assert.That(lines, Has.Some.Contains("ERR_SKIN_FILE_COPY_FAILED"));
        }

        [Test]
        public void PerKeyEditsReachTheChosenKeyItsRowOrEveryKey()
        {
            var session = OpenFolderSkin();
            var red = Colour4.FromHex("#FF0000");
            var green = Colour4.FromHex("#00FF00");
            var blue = Colour4.FromHex("#0000FF");

            session.SelectKey("g");
            session.SetKeyColour(KeyMap.Key, red);
            Assert.That(session.Skin.Colors.KeyColors.Keys, Is.EquivalentTo(new[] { "g" }));

            session.SetScope(KeyScope.Row);
            session.SetKeyColour(KeyMap.Border, green);
            Assert.That(session.Skin.Colors.KeyBorderColors.Keys, Is.EquivalentTo("asdfghjkl;".Select(ch => ch.ToString())));
            Assert.That(session.SelectedKeys, Is.EqualTo("asdfghjkl;".Select(ch => ch.ToString())));

            session.SetScope(KeyScope.All);
            session.SetKeyColour(KeyMap.HoldNote, blue);
            Assert.That(session.Skin.Colors.KeyHoldNotes, Has.Count.EqualTo(30));
            Assert.That(session.Skin.Colors.KeyHoldNotes["/"], Is.EqualTo("#0000FF"));
            Assert.That(session.Skin.Colors.KeyColors.Keys, Is.EquivalentTo(new[] { "g" }));

            Assert.That(session.HasOwnColour("g"), Is.True);
            Assert.That(session.HasOwnColour("a"), Is.True);
            Assert.That(session.HasOwnColour("q"), Is.True);

            var reloaded = new SkinEditSession(Reload(session));
            reloaded.SelectKey("g");
            Assert.That(HexColour.Format(reloaded.KeyColour(KeyMap.Key)), Is.EqualTo("#FF0000"));
            Assert.That(HexColour.Format(reloaded.KeyColour(KeyMap.Border)), Is.EqualTo("#00FF00"));
            Assert.That(HexColour.Format(reloaded.KeyColour(KeyMap.HoldNote)), Is.EqualTo("#0000FF"));
        }

        [Test]
        public void APerKeyEditKeepsTheOpacityAnEntryHad()
        {
            var session = OpenFolderSkin();
            session.Skin.Colors.KeyColors["q"] = CustomSkinDefaults.Rgba(new Colour4(1f, 1f, 1f, 0.5f));

            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#102030"));

            Near(Colour4.FromObject(session.Skin.Colors.KeyColors["q"], Colour4.Black), new Colour4(0x10 / 255f, 0x20 / 255f, 0x30 / 255f, 0.5f));
        }

        [Test]
        public void ReplacingAPerKeyTableLeavesTheTableAReaderHoldsUntouched()
        {
            var session = OpenFolderSkin();
            var before = session.Skin.Colors.KeyColors;

            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#FF0000"));

            Assert.That(before, Is.Empty);
            Assert.That(session.Skin.Colors.KeyColors, Has.Count.EqualTo(1));
        }

        [Test]
        public void AKeyWithoutAnEntryShowsWhatTheGameFallsBackTo()
        {
            var session = OpenFolderSkin();

            Assert.That(HexColour.Format(session.KeyColour(KeyMap.Key)), Is.EqualTo("#2A2A3E"));
            Assert.That(HexColour.Format(session.KeyColour(KeyMap.Border)), Is.EqualTo("#444444"));
            Assert.That(HexColour.Format(session.KeyColour(KeyMap.Approach)), Is.EqualTo("#00D9FF"));
            Assert.That(session.HasOwnColour("q"), Is.False);
        }

        [Test]
        public void ResetRestoresTheCustomSkinDefaultsAndKeepsPerKeyColoursAndFiles()
        {
            var session = OpenFolderSkin();
            string source = Path.Combine(dir, "t.wav");
            File.WriteAllBytes(source, new byte[] { 1 });
            session.ChooseFile(SkinFileKind.Sound, "hitsound", source);
            session.SelectKey("f");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#FF0000"));
            session.SetColour(SkinColourField.Key, Colour4.FromHex("#ABCDEF"));
            session.SetOpacity(SkinColourField.Key, 0.2f);
            session.SetBorderThickness(9);
            session.SetLabelsShown(false);
            session.SetLabelSize(11);
            session.SetNoteThickness(15);
            session.SetHoldOpacity(0.9f);
            session.SetSimultaneousNotes(true);
            session.SetSnapColouring(true);

            session.ResetToDefaults();

            Near(session.Colour(SkinColourField.Key), CustomSkinDefaults.Key);
            Near(session.Colour(SkinColourField.Border), CustomSkinDefaults.Border);
            Near(session.Colour(SkinColourField.Pressed), CustomSkinDefaults.Pressed);
            Near(session.Colour(SkinColourField.Label), CustomSkinDefaults.Label);
            Near(session.Colour(SkinColourField.Approach), CustomSkinDefaults.Approach);
            Near(session.Colour(SkinColourField.HoldNote), CustomSkinDefaults.HoldFill);
            Near(session.Colour(SkinColourField.HoldNoteActive), CustomSkinDefaults.HoldActive);
            Assert.That(session.BorderThickness, Is.EqualTo(2f));
            Assert.That(session.LabelsShown, Is.True);
            Assert.That(session.LabelSize, Is.EqualTo(28f));
            Assert.That(session.NoteThickness, Is.EqualTo(5f));
            Assert.That(session.HoldOpacity, Is.EqualTo(0.6f).Within(0.001f));
            Assert.That(session.Skin.Colors.SimultaneousNotesEnabled, Is.Null);
            Assert.That(session.Skin.SnapColoringEnabled, Is.Null);
            Assert.That(session.Skin.Colors.KeyColors.ContainsKey("f"), Is.True);
            Assert.That(session.FileOf(SkinFileKind.Sound, "hitsound"), Is.EqualTo("t.wav"));

            session.Flush();
            var document = ReadDocument(session);
            Assert.That(document["colors"]!["keyBorderThickness"]!.Value<int>(), Is.EqualTo(2));
            Assert.That(document["snapColoringEnabled"], Is.Null);
        }

        [Test]
        public void AKeyLookEditNeverGivesASkinWithoutCustomKeyColoursTheCustomFields()
        {
            var session = OpenFolderSkin("Legacy skin", """{ "name": "Legacy skin", "colors": { "border": "#888888", "label": "#FFFFFF", "keyColors": { "q": "#123456" } } }""");
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);

            session.SetBorderThickness(4);
            session.SetLabelSize(30);

            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);
            Assert.That(session.Skin.Colors.KeyBorderColor, Is.Null);
            Assert.That(session.Skin.Colors.KeyLabelSize, Is.Null);
            Assert.That(session.Skin.Colors.LabelSize, Is.EqualTo(30f));
            Assert.That(session.Skin.Colors.KeyBorderThickness, Is.EqualTo(4f));
        }

        [Test]
        public void SettingARingOrHoldColourClearsTheLegacyKeyThatWouldOverrideIt()
        {
            var session = OpenFolderSkin("Legacy skin", """{ "name": "Legacy skin", "colors": { "approachCircle": "#3399FF", "holdNote": "#FFA500", "holdNoteActive": "#FF3333" } }""");

            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#010203"));
            session.SetColour(SkinColourField.HoldNote, Colour4.FromHex("#040506"));
            session.SetColour(SkinColourField.HoldNoteActive, Colour4.FromHex("#070809"));

            Assert.That(HexColour.Format(NoteColours.TapRing(session.Skin.Colors, "q", null, null)), Is.EqualTo("#010203"));
            Assert.That(HexColour.Format(NoteColours.HoldFill(session.Skin.Colors, "q", false, null)), Is.EqualTo("#040506"));
            Assert.That(HexColour.Format(NoteColours.HoldFill(session.Skin.Colors, "q", true, null)), Is.EqualTo("#070809"));
        }

        [Test]
        public void TheSnapFieldsStartFromWhatAppliesNowAndTheSkinOwnsThemOnceOneIsEdited()
        {
            skins.SnapColoringEnabled.Value = true;
            skins.SnapMode.Value = OpenRT.Gameplay.RelativeSnapMode.Forward;
            skins.SimultaneousNotes.Value = true;
            var session = OpenFolderSkin();

            Assert.That(session.SnapColouring, Is.True);
            Assert.That(session.SnapMode, Is.EqualTo("forward"));
            Assert.That(session.SimultaneousNotes, Is.True);
            Assert.That(session.Skin.SnapColoringEnabled, Is.Null);

            session.SetSnapColour("2", Colour4.FromHex("#010101"));

            Assert.That(session.Skin.SnapColoringEnabled, Is.True);
            Assert.That(session.SnapMode, Is.EqualTo("forward"));
            Assert.That(session.HoldSnapColouring, Is.True);
        }

        [Test]
        public void AnEditWhoseSaveFailedIsWrittenByTheNextFlush()
        {
            var session = OpenFolderSkin("Blocked skin");
            string path = Path.Combine(session.Folder!, "skin.json");
            // A folder in the file's place fails every save, whatever the system allows for an open file.
            File.Delete(path);
            Directory.CreateDirectory(path);
            session.SetBorderThickness(7);
            session.Flush();
            Directory.Delete(path);

            session.Flush();

            Assert.That(JObject.Parse(File.ReadAllText(path))["colors"]!["keyBorderThickness"]!.Value<int>(), Is.EqualTo(7));
        }

        [Test]
        public void EditsReachSkinJsonThroughTheDebounceWithoutAFlushAndKeepFieldsTheEditorDoesNotKnow()
        {
            var session = OpenFolderSkin("Kept fields", """{ "name": "Kept fields", "author": "Someone", "colors": { "typingColor": "#abcdef" }, "extra": { "x": 1 } }""");

            session.SetBorderThickness(7);

            string path = Path.Combine(session.Folder!, "skin.json");
            HangGuard.Until(() =>
            {
                try { return File.ReadAllText(path).Contains("\"keyBorderThickness\": 7"); }
                // The save replaces the file through a temporary one; the next poll reads the result.
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }, "the debounced save to reach skin.json");
            var document = JObject.Parse(File.ReadAllText(path));
            Assert.That(document["colors"]!["keyBorderThickness"]!.Value<int>(), Is.EqualTo(7));
            Assert.That(document["colors"]!["typingColor"]!.Value<string>(), Is.EqualTo("#abcdef"));
            Assert.That(document["extra"]!["x"]!.Value<int>(), Is.EqualTo(1));
            Assert.That(document["author"]!.Value<string>(), Is.EqualTo("Someone"));
            Assert.That(File.Exists(path + ".tmp"), Is.False);
        }

        [Test]
        public void ASkinFileThatCannotBeWrittenLogsAnErrorCodeAndDoesNotThrow()
        {
            var lines = new List<string>();
            var skin = new SkinData { Name = "Unwritable" };
            string blocked = Path.Combine(dir, "blocked");
            File.WriteAllText(blocked, "a file where the folder should be");
            using var session = new SkinEditSession(skin, blocked, null, lines.Add);

            session.SetBorderThickness(3);
            Assert.DoesNotThrow(() => session.Flush());

            Assert.That(lines, Has.Some.Contains("ERR_SKIN_SAVE_FAILED"));
        }

        [Test]
        public void OpeningABuiltInPresetCreatesAndSelectsTheCustomSkinAndLeavesThePresetAlone()
        {
            var preset = skins.CurrentSkin.Value;
            Assert.That(preset.IsBuiltIn, Is.True);
            string presetJson = Newtonsoft.Json.JsonConvert.SerializeObject(preset);

            var session = Track(SkinEditSession.Open(skins)!);

            Assert.That(session.SkinName, Is.EqualTo("Custom skin"));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Custom skin"));
            Assert.That(skins.CurrentSkin.Value.IsBuiltIn, Is.False);
            Assert.That(skins.AvailableSkinNames, Contains.Item("Custom skin"));
            string folder = Path.Combine(skins.SkinsDirectory, "Custom skin");
            Assert.That(session.Folder, Is.EqualTo(folder));
            var document = JObject.Parse(File.ReadAllText(Path.Combine(folder, "skin.json")));
            Assert.That(document["name"]!.Value<string>(), Is.EqualTo("Custom skin"));
            var colors = (JObject)document["colors"]!;
            Assert.That(colors["keyColor"]!["r"]!.Value<int>(), Is.EqualTo(31));
            Assert.That(colors["keyColor"]!["b"]!.Value<int>(), Is.EqualTo(51));
            // The pressed key is the player's accent, here the default #C084FC.
            var pressed = colors["keyPressedColor"]!;
            Assert.That((pressed["r"]!.Value<int>(), pressed["g"]!.Value<int>(), pressed["b"]!.Value<int>()), Is.EqualTo((192, 132, 252)));
            Assert.That(colors["keyLabelSize"]!.Value<int>(), Is.EqualTo(28));
            Assert.That(colors["holdNoteColor"]!["a"]!.Value<double>(), Is.EqualTo(0.6).Within(0.001));
            Assert.That(colors["holdNoteActiveColor"]!["a"]!.Value<double>(), Is.EqualTo(0.8).Within(0.001));
            Assert.That(document["snapColoringEnabled"], Is.Null);
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.True);

            session.SetBorderThickness(8);
            session.Flush();
            Assert.That(Newtonsoft.Json.JsonConvert.SerializeObject(preset), Is.EqualTo(presetJson));
            Assert.That(preset.Colors.KeyColor, Is.Null);
            Assert.That(skins.AvailableSkinNames.Count(n => n == "OpenRT"), Is.EqualTo(1));
        }

        [Test]
        public void OpeningAPresetKeepsThePlayersShapeKeySizeAndEffects()
        {
            Assert.That(skins.ShapeType.Value, Is.EqualTo("rounded_square"));
            skins.KeySize.Value = 1.5f;
            skins.KeyLabelSize.Value = 40f;
            skins.KeyPressGlowIntensity.Value = 55f;
            skins.ParticlesEnabled.Value = true;

            var session = Track(SkinEditSession.Open(skins)!);

            Assert.That(session.SkinName, Is.EqualTo("Custom skin"));
            Assert.That(skins.ShapeType.Value, Is.EqualTo("rounded_square"));
            Assert.That(skins.KeySize.Value, Is.EqualTo(1.5f));
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(40f));
            Assert.That(skins.KeyPressGlowIntensity.Value, Is.EqualTo(55f));
            Assert.That(skins.ParticlesEnabled.Value, Is.True);
            Assert.That(skins.CurrentSkin.Value.Visual.ShapeType, Is.EqualTo("rounded_square"));
        }

        [Test]
        public void OpeningAPresetAgainReusesTheCustomSkinAndItsEdits()
        {
            var first = Track(SkinEditSession.Open(skins)!);
            first.SetBorderThickness(5);
            first.Flush();
            skins.SelectSkin("OpenRT");

            var second = Track(SkinEditSession.Open(skins)!);

            Assert.That(second.SkinName, Is.EqualTo("Custom skin"));
            Assert.That(second.BorderThickness, Is.EqualTo(5f));
            Assert.That(skins.FolderSkins.Count(f => f.Skin.Name == "Custom skin"), Is.EqualTo(1));
        }

        [Test]
        public void OpeningAFolderSkinEditsThatSkinInPlace()
        {
            var session = OpenFolderSkin();

            Assert.That(session.SkinName, Is.EqualTo("Invented skin"));
            Assert.That(skins.AvailableSkinNames, Does.Not.Contain("Custom skin"));
            Assert.That(ReferenceEquals(session.Skin, skins.CurrentSkin.Value), Is.True);
        }

        [Test]
        public void AFolderThatCannotBeCreatedForTheCustomSkinGivesNoSessionAndLogsTheError()
        {
            var lines = new List<string>();
            var manager = new SkinManager(Path.Combine(dir, "ok-skins"));
            Directory.Delete(manager.SkinsDirectory, true);
            File.WriteAllText(manager.SkinsDirectory, "a file where the skins folder was");

            var session = SkinEditSession.Open(manager, lines.Add);

            Assert.That(session, Is.Null);
            Assert.That(lines, Has.Some.Contains("ERR_SKIN_CUSTOM_CREATE_FAILED"));
        }

        [Test]
        public void TheExportIsAnRtsWithSkinJsonAtTheRootBothKeyStylesAndEveryReferencedFile()
        {
            var session = Track(SkinEditSession.Open(skins)!);
            session.SetColour(SkinColourField.Key, Colour4.FromHex("#102030"));
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#405060"));
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#708090"));
            session.SetLabelSize(31);
            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#111111"));
            session.SetColour(SkinColourField.HoldNote, Colour4.FromHex("#222222"));
            session.SetColour(SkinColourField.HoldNoteActive, Colour4.FromHex("#333333"));
            session.SelectKey("j");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#FF00AA"));
            session.SetSnapColouring(true);
            string source = Path.Combine(dir, "ping.wav");
            string image = Path.Combine(dir, "great.png");
            File.WriteAllBytes(source, new byte[] { 1, 2, 3 });
            File.WriteAllBytes(image, new byte[] { 4, 5, 6 });
            session.ChooseFile(SkinFileKind.Sound, "hitsound", source);
            session.ChooseFile(SkinFileKind.Judgement, "perfect", image);
            session.ChooseFile(SkinFileKind.Hitsound, "drum-hitclap", source);
            session.SetJudgementScale("perfect", 1.2f);
            string exports = Path.Combine(dir, "Exports");

            var result = session.Export(exports);

            Assert.That(result.Error, Is.Null);
            Assert.That(result.Path, Is.EqualTo(Path.Combine(exports, "Custom skin.rts")));
            using var zip = ZipFile.OpenRead(result.Path!);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.That(names, Does.Contain("skin.json"));
            Assert.That(names, Does.Contain("ping.wav"));
            Assert.That(names, Does.Contain("great.png"));
            Assert.That(names.Count(n => n == "ping.wav"), Is.EqualTo(1));
            using var reader = new StreamReader(zip.GetEntry("skin.json")!.Open());
            var export = JObject.Parse(reader.ReadToEnd());
            var colors = (JObject)export["colors"]!;

            // Custom-skin keys and the legacy keys carry the same values.
            Assert.That(HexColour.Format(Colour4.FromObject(colors["keyColor"], Colour4.Black)), Is.EqualTo("#102030"));
            Assert.That(HexColour.Format(Colour4.FromObject(colors["keyBorderColor"], Colour4.Black)), Is.EqualTo("#405060"));
            Assert.That(TextColour(colors["border"]), Is.EqualTo("#405060"));
            Assert.That(HexColour.Format(Colour4.FromObject(colors["keyLabelColor"], Colour4.Black)), Is.EqualTo("#708090"));
            Assert.That(TextColour(colors["label"]), Is.EqualTo("#708090"));
            Assert.That(colors["keyLabelSize"]!.Value<int>(), Is.EqualTo(31));
            Assert.That(colors["labelSize"]!.Value<int>(), Is.EqualTo(31));
            Assert.That(HexColour.Format(Colour4.FromObject(colors["approachCircleColor"], Colour4.Black)), Is.EqualTo("#111111"));
            Assert.That(TextColour(colors["approachCircle"]), Is.EqualTo("#111111"));
            Assert.That(HexColour.Format(Colour4.FromObject(colors["holdNoteColor"], Colour4.Black)), Is.EqualTo("#222222"));
            Assert.That(TextColour(colors["holdNote"]), Is.EqualTo("#222222"));
            Assert.That(HexColour.Format(Colour4.FromObject(colors["holdNoteActiveColor"], Colour4.Black)), Is.EqualTo("#333333"));
            Assert.That(TextColour(colors["holdNoteActive"]), Is.EqualTo("#333333"));
            Assert.That(colors["keyBorderThickness"]!.Value<int>(), Is.EqualTo(2));
            Assert.That(colors["keyPressedColor"], Is.Not.Null);

            // The legacy look has no base fill, so every key gets its own entry; a key's own colour is kept.
            var fills = (JObject)colors["keyColors"]!;
            Assert.That(fills.Count, Is.EqualTo(41), "number keys and the space bar too");
            Assert.That(fills["j"]!.Value<string>(), Is.EqualTo("#FF00AA"));
            Assert.That(TextColour(fills["q"]), Is.EqualTo("#102030"));
            Assert.That(TextColour(fills["1"]), Is.EqualTo("#102030"));
            Assert.That(TextColour(fills[" "]), Is.EqualTo("#102030"));
            Assert.That(fills.Properties().Select(p => p.Value.Type), Is.All.EqualTo(JTokenType.String));

            Assert.That(export["sounds"]!["hitsound"]!.Value<string>(), Is.EqualTo("ping.wav"));
            Assert.That(export["hitsounds"]!["drum-hitclap"]!.Value<string>(), Is.EqualTo("ping.wav"));
            Assert.That(export["judgments"]!["perfect"]!["image"]!.Value<string>(), Is.EqualTo("great.png"));
            Assert.That(export["judgments"]!["perfect"]!["scale"]!.Value<double>(), Is.EqualTo(1.2).Within(0.001));
            Assert.That(export["snapColoringEnabled"]!.Value<bool>(), Is.True);
            Assert.That(export["snapColors"]!["relativeSnapMode"]!.Value<string>(), Is.EqualTo("nearest"));
            Assert.That(export["snapColors"]!["1"]!.Value<string>(), Is.EqualTo("#ff4444"));
        }

        [Test]
        public void AnExportedSkinImportsBackWithTheSameFilesAndColours()
        {
            var session = Track(SkinEditSession.Open(skins)!);
            session.SetColour(SkinColourField.Key, Colour4.FromHex("#102030"));
            string source = Path.Combine(dir, "ping.wav");
            File.WriteAllBytes(source, new byte[] { 1, 2, 3 });
            session.ChooseFile(SkinFileKind.Sound, "hitsound", source);
            string exports = Path.Combine(dir, "Exports");
            var result = session.Export(exports);

            var other = new SkinManager(Path.Combine(dir, "Other skins"));
            Assert.That(other.TryImportSkin(result.Path!, replace: false, out string? imported), Is.True);

            Assert.That(File.ReadAllBytes(Path.Combine(imported!, "ping.wav")), Is.EqualTo(new byte[] { 1, 2, 3 }));
            var skin = other.FolderSkins.Single().Skin;
            Assert.That(skin.Name, Is.EqualTo("Custom skin"));
            Assert.That(HexColour.Format(Colour4.FromObject(skin.Colors.KeyColor, Colour4.Black)), Is.EqualTo("#102030"));
            Assert.That(skin.Sounds["hitsound"], Is.EqualTo("ping.wav"));
        }

        [Test]
        public void AnExportOfALegacySkinKeepsItsOwnKeyLookAndOnlyTheRingAndHoldKeysFollowTheEditor()
        {
            var session = OpenFolderSkin("Legacy skin", """{ "name": "Legacy skin", "colors": { "border": "#888888", "label": "#FFFFFF", "labelSize": 20, "keyColors": { "q": "#123456" }, "approachCircle": "#3399FF" } }""");

            var result = session.Export(Path.Combine(dir, "Exports"));

            using var zip = ZipFile.OpenRead(result.Path!);
            using var reader = new StreamReader(zip.GetEntry("skin.json")!.Open());
            var colors = (JObject)JObject.Parse(reader.ReadToEnd())["colors"]!;
            Assert.That(colors["border"]!.Value<string>(), Is.EqualTo("#888888"));
            Assert.That(colors["labelSize"]!.Value<int>(), Is.EqualTo(20));
            Assert.That(((JObject)colors["keyColors"]!).Count, Is.EqualTo(1));
            Assert.That(TextColour(colors["approachCircle"]), Is.EqualTo("#3399FF"));
        }

        // The game hands these colours to its canvas as they are, so the archive holds them as text.
        private static string TextColour(JToken? token)
        {
            Assert.That(token?.Type, Is.EqualTo(JTokenType.String));
            return token!.Value<string>()!;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangingTheSharedKeyColorLeavesNoKeyInTheOldOne(bool byOpacity)
        {
            // An .rts an export wrote: keyColor, and keyColors repeating it for every key without a colour of its own.
            var session = OpenFolderSkin("Exported skin",
                """{ "name": "Exported skin", "colors": { "keyColor": "#102030", "keyColors": { "q": "#102030", "w": "#102030", "j": "#FF00AA", " ": { "r": 16, "g": 32, "b": 48, "a": 1 } } } }""");

            if (byOpacity) session.SetOpacity(SkinColourField.Key, 0.5f);
            else session.SetColour(SkinColourField.Key, Colour4.FromHex("#405060"));
            string expected = byOpacity ? "rgba(16, 32, 48, 0.5)" : "#405060";

            var result = session.Export(Path.Combine(dir, "Exports"));
            using (var zip = ZipFile.OpenRead(result.Path!))
            using (var reader = new StreamReader(zip.GetEntry("skin.json")!.Open()))
            {
                var fills = (JObject)JObject.Parse(reader.ReadToEnd())["colors"]!["keyColors"]!;
                Assert.That(TextColour(fills["q"]), Is.EqualTo(expected));
                Assert.That(TextColour(fills[" "]), Is.EqualTo(expected));
                Assert.That(TextColour(fills["j"]), Is.EqualTo("#FF00AA"), "a key's own colour stays");
            }

            var orts = SkinFile.ExportOrts(session.Folder, session.Skin, Path.Combine(dir, "Packages"));
            var package = OrtsPackage.Read(orts.Path!).Skin;
            Assert.That(package.Keys.Fills.Keys, Is.EquivalentTo(new[] { FormatKeys.FromRhythmTyper("j") }));
        }

        [Test]
        public void TheExportNamesTheArchiveAfterTheSkinWithoutCharactersAFileSystemRejects()
        {
            Assert.That(SkinFile.ArchiveName("My skin"), Is.EqualTo("My skin.rts"));
            Assert.That(SkinFile.ArchiveName("a/b:c"), Is.EqualTo("a_b_c.rts"));
            Assert.That(SkinFile.ArchiveName("  "), Is.EqualTo("skin.rts"));
        }

        [Test]
        public void AFileOutsideTheSkinFolderOrMissingIsLeftOutOfTheArchive()
        {
            var session = OpenFolderSkin();
            session.Skin.Sounds = new Dictionary<string, string> { ["hitsound"] = "../outside.wav", ["typesound"] = "gone.wav" };
            File.WriteAllBytes(Path.Combine(skins.SkinsDirectory, "outside.wav"), new byte[] { 1 });

            var result = session.Export(Path.Combine(dir, "Exports"));

            using var zip = ZipFile.OpenRead(result.Path!);
            Assert.That(zip.Entries.Select(e => e.FullName), Is.EquivalentTo(new[] { "skin.json" }));
        }

        [Test]
        public void AnExportThatCannotBeWrittenReportsTheErrorInsteadOfThrowing()
        {
            var session = OpenFolderSkin();
            string blocked = Path.Combine(dir, "exports-file");
            File.WriteAllText(blocked, "a file where the folder should be");

            var result = session.Export(blocked);

            Assert.That(result.Path, Is.Null);
            Assert.That(result.Error, Is.Not.Null);
        }

        [TestCase("#1A2b3C", true, "#1A2B3C")]
        [TestCase("1a2b3c", true, "#1A2B3C")]
        [TestCase("#abc", true, "#AABBCC")]
        [TestCase("#12345", false, "")]
        [TestCase("#12345678", false, "")]
        [TestCase("#12345G", false, "")]
        [TestCase("", false, "")]
        public void HexTextIsReadAsSixOrThreeDigits(string text, bool valid, string formatted)
        {
            Assert.That(HexColour.TryParse(text, out var colour), Is.EqualTo(valid));
            if (valid) Assert.That(HexColour.Format(colour), Is.EqualTo(formatted));
        }

        [Test]
        public void ANewSkinEditedInMemoryNeverWritesAFile()
        {
            var skin = new SkinData { Name = "In memory" };
            using var session = new SkinEditSession(skin);

            session.SetBorderThickness(5);
            session.Flush();

            Assert.That(skin.Colors.KeyBorderThickness, Is.EqualTo(5f));
            Assert.That(session.ChooseFile(SkinFileKind.Sound, "hitsound", Path.Combine(dir, "x.wav")), Is.False);
            Assert.That(session.Export(dir).Path, Is.Null);
        }

        [Test]
        public void EditsRaiseChangedButSelectingKeysDoesNot()
        {
            var session = OpenFolderSkin();
            int changes = 0;
            session.Changed += () => changes++;

            session.SelectKey("w");
            session.SetScope(KeyScope.All);
            Assert.That(changes, Is.EqualTo(0));

            session.SetBorderThickness(3);
            Assert.That(changes, Is.EqualTo(1));
        }

        [Test]
        public void TheLanePlayfieldPageOffersNoDirectionOfItsOwn()
        {
            var session = Track(SkinEditSession.OpenVsrg(skins)!);

            // Settings decide which way notes travel, so no control of the page changes the skin's direction.
            foreach (var row in OpenRT.UI.Screens.SkinEditorCatalog.Rows(OpenRT.UI.Kit.EditorPage.VsrgPlayfield, session, skins))
            {
                row.Step(1, 0);
                Assert.That(session.Skin.Vsrg!.SafeScrollDirection, Is.EqualTo("down"), row.Label);
            }
        }

        [Test]
        public void ExportOrtsEmitsV10ForTypingSkinsAndALaterVersionForVsrgSkins()
        {
            var typingSession = OpenFolderSkin("Typing Orts Test");
            string exports = Path.Combine(dir, "Exports");
            var typingExport = typingSession.ExportOrts(exports);
            Assert.That(typingExport.Error, Is.Null);
            var typingRead = OpenRT.Formats.OrtsPackage.Read(typingExport.Path!);
            Assert.That((typingRead.Skin.FormatMajorVersion, typingRead.Skin.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(typingRead.Skin.Vsrg, Is.Null);

            var vsrgSession = Track(SkinEditSession.OpenVsrg(skins)!);
            vsrgSession.SetVsrgNoteHeight(34f);
            var reloaded = Reload(vsrgSession);
            Assert.That(reloaded.Vsrg, Is.Not.Null);
            Assert.That(reloaded.Vsrg!.NoteHeight, Is.EqualTo(34f));

            var vsrgExport = vsrgSession.ExportOrts(exports);
            Assert.That(vsrgExport.Error, Is.Null);
            var vsrgRead = OpenRT.Formats.OrtsPackage.Read(vsrgExport.Path!);
            // The built-in look's copy leaves its lane width to the keymode, which 1.3 says.
            Assert.That((vsrgRead.Skin.FormatMajorVersion, vsrgRead.Skin.FormatMinorVersion), Is.EqualTo((1, 3)));
            Assert.That(vsrgRead.Skin.Vsrg, Is.Not.Null);
            Assert.That(vsrgRead.Skin.Vsrg!.NoteHeight, Is.EqualTo(34.0));
        }
    }
}
