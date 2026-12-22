using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    /// <summary>
    /// The skin editor must not change how a skin looks beyond the field edited, and every change must be undoable and
    /// recoverable. The skins are invented and live in temporary folders.
    /// </summary>
    [TestFixture]
    public class SkinEditSafetyTests
    {
        private const string LegacyName = "Invented per-key skin";

        private static readonly string[] CustomFields =
        {
            "keyColor", "keyBorderColor", "keyPressedColor", "keyLabelColor", "keyLabelPressedColor", "keyLabelSize",
            "approachCircleColor", "holdNoteColor", "holdNoteBorderColor", "holdNoteActiveColor"
        };

        private static readonly string[] AllKeys = SkinEditSession.KeyRows.SelectMany(row => row.Select(ch => ch.ToString())).ToArray();

        private string dir = "";
        private SkinManager skins = null!;
        private readonly List<SkinEditSession> sessions = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skin-safety-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var session in sessions) session.Dispose();
            sessions.Clear();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        /// <summary>A skin that colors every key one by one (the look of a skin made for Rhythm Typer), as compact JSON.</summary>
        private static string LegacyJson()
        {
            var fills = new JObject();
            var pressed = new JObject();
            for (int i = 0; i < AllKeys.Length; i++)
            {
                fills[AllKeys[i]] = $"#{40 + i * 6:X2}{90 + i * 3:X2}{200 - i * 4:X2}";
                pressed[AllKeys[i]] = $"#{200 - i * 5:X2}{60 + i:X2}{90 + i * 2:X2}";
            }
            var document = new JObject
            {
                ["name"] = LegacyName,
                ["colors"] = new JObject
                {
                    ["keyColors"] = fills,
                    ["keyPressedColors"] = pressed,
                    ["keyBorderColors"] = new JObject { ["q"] = "#FF0000" },
                    ["label"] = "#EEEEEE",
                    ["labelSize"] = 22,
                    ["border"] = "#556677",
                    ["keyBorderThickness"] = 3,
                    ["approachCircle"] = "#33AAFF"
                }
            };
            return document.ToString(Formatting.None);
        }

        private string LegacyFolder => Path.Combine(skins.SkinsDirectory, LegacyName);

        private string LegacyPath => Path.Combine(LegacyFolder, SkinFile.FileName);

        private SkinEditSession Track(SkinEditSession session)
        {
            sessions.Add(session);
            return session;
        }

        private SkinEditSession OpenLegacy(Action<string>? report = null)
        {
            Directory.CreateDirectory(LegacyFolder);
            File.WriteAllText(LegacyPath, LegacyJson());
            Assert.That(skins.LoadSkinFromDirectory(LegacyFolder), Is.True);
            skins.SelectSkin(LegacyName);
            return Track(SkinEditSession.Open(skins, report)!);
        }

        private SkinEditSession OpenCustom(string json)
        {
            string folder = Path.Combine(skins.SkinsDirectory, "Invented custom skin");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), json);
            Assert.That(skins.LoadSkinFromDirectory(folder), Is.True);
            skins.SelectSkin("Invented custom skin");
            return Track(SkinEditSession.Open(skins)!);
        }

        private static List<KeyLook> Looks(SkinData skin) =>
            AllKeys.SelectMany(key => new[] { NoteColours.KeyFor(skin, key, false)!.Value, NoteColours.KeyFor(skin, key, true)!.Value }).ToList();

        private static JObject ColorsOf(SkinEditSession session)
        {
            session.Flush();
            return (JObject)SkinFile.ReadDocument(session.Folder!)["colors"]!;
        }

        // A colour read from the document is a JValue for plain hex text, which the game reads as the string it holds.
        private static string Hex(object? colour) =>
            HexColour.Format(Colour4.FromObject(colour is JValue { Value: string text } ? text : colour, Colour4.Black));

        /// <summary>Runs <paramref name="edit"/> on the per-key skin and checks that it still draws every key it drew before, with no custom field added.</summary>
        private void AssertKeepsThePerKeyLook(Action<SkinEditSession> edit, Func<KeyLook, KeyLook, bool> sameKey, params string[] allowedFields)
        {
            var session = OpenLegacy();
            var before = Looks(session.Skin);

            edit(session);

            Assert.That(session.Style, Is.EqualTo(KeyStyle.PerKey));
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);
            var after = Looks(session.Skin);
            for (int i = 0; i < before.Count; i++)
            {
                Assert.That(sameKey(before[i], after[i]), Is.True, $"look {i} (key {AllKeys[i / 2]}) changed");
            }
            var colors = ColorsOf(session);
            foreach (string field in CustomFields.Except(allowedFields)) Assert.That(colors[field], Is.Null, field);
            foreach (string field in new[] { "keyLabelEnabled", "approachCircleThickness", "holdNoteOpacity" })
            {
                Assert.That(colors[field], Is.Null, $"{field} is a default the file never had");
            }
            Assert.That(((JObject)colors["keyColors"]!).Count, Is.EqualTo(30));
            Assert.That(((JObject)colors["keyPressedColors"]!).Count, Is.EqualTo(30));
        }

        [Test]
        public void EditingTheLabelSizeOfAPerKeySkinChangesOnlyTheLabelSize()
        {
            AssertKeepsThePerKeyLook(s => s.SetLabelSize(31), (a, b) => (a with { LabelSize = 0 }) == (b with { LabelSize = 0 }));

            var session = sessions.Single();
            Assert.That(session.Skin.Colors.LabelSize, Is.EqualTo(31f));
            Assert.That(ColorsOf(session)["labelSize"]!.Value<int>(), Is.EqualTo(31));
        }

        [Test]
        public void EditingTheLabelColorOfAPerKeySkinWritesTheSkinWideLabel()
        {
            AssertKeepsThePerKeyLook(s => s.SetColour(SkinColourField.Label, Colour4.FromHex("#112233")),
                (a, b) => (a with { Label = Colour4.Black }) == (b with { Label = Colour4.Black }));

            var colors = ColorsOf(sessions.Single());
            Assert.That(Hex(colors["label"]), Is.EqualTo("#112233"));
        }

        [Test]
        public void EditingTheBorderThicknessOfAPerKeySkinChangesOnlyTheThickness()
        {
            AssertKeepsThePerKeyLook(s => s.SetBorderThickness(6), (a, b) => (a with { BorderWidth = 0 }) == (b with { BorderWidth = 0 }));

            Assert.That(ColorsOf(sessions.Single())["keyBorderThickness"]!.Value<int>(), Is.EqualTo(6));
        }

        [Test]
        public void EditingTheBorderColorOfAPerKeySkinWritesTheSkinWideBorder()
        {
            var session = OpenLegacy();
            var before = Looks(session.Skin);

            session.SetColour(SkinColourField.Border, Colour4.FromHex("#0A0B0C"));

            var after = Looks(session.Skin);
            for (int i = 0; i < before.Count; i++)
            {
                // Key "q" has a border of its own, which the skin-wide one does not reach.
                bool ownBorder = AllKeys[i / 2] == "q";
                Assert.That(after[i].Border, ownBorder ? Is.EqualTo(before[i].Border) : Is.EqualTo(Colour4.FromHex("#0A0B0C")));
                Assert.That(after[i].Fill, Is.EqualTo(before[i].Fill));
            }
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);
            Assert.That(ColorsOf(session)["keyBorderColor"], Is.Null);
        }

        [Test]
        public void EditingTheApproachRingColorOfAPerKeySkinWritesTheLegacyRingField()
        {
            AssertKeepsThePerKeyLook(s => s.SetColour(SkinColourField.Approach, Colour4.FromHex("#445566")), (a, b) => a == b);

            var session = sessions.Single();
            Assert.That(Hex(ColorsOf(session)["approachCircle"]), Is.EqualTo("#445566"));
            Assert.That(HexColour.Format(NoteColours.TapRing(session.Skin.Colors, "g", null, null)), Is.EqualTo("#445566"));
        }

        [Test]
        public void EditingAPerKeyColorChangesOnlyThatKey()
        {
            var session = OpenLegacy();
            var before = Looks(session.Skin);

            session.SelectKey("g");
            session.SetKeyColour(KeyMap.Key, Colour4.FromHex("#778899"));

            var after = Looks(session.Skin);
            for (int i = 0; i < before.Count; i++)
            {
                if (AllKeys[i / 2] == "g" && i % 2 == 0) Assert.That(after[i].Fill, Is.EqualTo(Colour4.FromHex("#778899")));
                else Assert.That(after[i], Is.EqualTo(before[i]));
            }
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);
        }

        [Test]
        public void EditingThePressedColorOfAPerKeySkinWritesTheFallbackForKeysWithoutAnEntry()
        {
            var session = OpenLegacy();
            session.Skin.Colors.KeyPressedColors.Remove("h");
            session.SetColour(SkinColourField.Pressed, Colour4.FromHex("#123456"));

            Assert.That(NoteColours.KeyFor(session.Skin, "h", true)!.Value.Fill, Is.EqualTo(Colour4.FromHex("#123456")));
            Assert.That(session.Skin.Colors.UsesCustomColours, Is.False);
            Assert.That(ColorsOf(session)["keyColor"], Is.Null);
        }

        [Test]
        public void TheKeyColorOfAPerKeySkinCannotBeEditedWithoutTheSwitch()
        {
            var session = OpenLegacy();
            string before = File.ReadAllText(LegacyPath);

            session.SetColour(SkinColourField.Key, Colour4.FromHex("#FFFFFF"));
            session.SetOpacity(SkinColourField.Key, 0.5f);
            session.Flush();

            Assert.That(session.Skin.Colors.KeyColor, Is.Null);
            Assert.That(session.CanUndo, Is.False);
            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(before));
            Assert.That(Directory.Exists(SkinBackups.FolderOf(LegacyFolder)), Is.False);
        }

        [Test]
        public void ARingOrHoldColorOfACustomColorsSkinStaysInTheCustomFields()
        {
            var session = OpenCustom("""{ "name": "Invented custom skin", "colors": { "keyColor": "#102030", "approachCircle": "#3399FF" } }""");

            session.SetColour(SkinColourField.Approach, Colour4.FromHex("#010203"));
            session.SetColour(SkinColourField.Border, Colour4.FromHex("#040506"));
            session.SetLabelSize(33);

            Assert.That(session.Style, Is.EqualTo(KeyStyle.Custom));
            Assert.That(Hex(session.Skin.Colors.ApproachCircleColor), Is.EqualTo("#010203"));
            Assert.That(session.Skin.Colors.ApproachCircle, Is.Null);
            Assert.That(Hex(session.Skin.Colors.KeyBorderColor), Is.EqualTo("#040506"));
            Assert.That(session.Skin.Colors.KeyLabelSize, Is.EqualTo(33f));
            Assert.That(session.Skin.Colors.Border, Is.Null);
        }

        // ---------------------------------------------------------------- the switch

        [Test]
        public void TheKeyStyleChangesOnlyThroughTheSwitchAndSwitchingBackRestoresTheLook()
        {
            var session = OpenLegacy();
            var original = Looks(session.Skin);

            session.SwitchKeyStyle();

            Assert.That(session.Style, Is.EqualTo(KeyStyle.Custom));
            var colors = ColorsOf(session);
            Assert.That(colors["keyColor"], Is.Not.Null);
            Assert.That(((JObject)colors["keyColors"]!).Count, Is.EqualTo(30));
            Assert.That(((JObject)colors["keyPressedColors"]!).Count, Is.EqualTo(30));
            Assert.That(Hex(colors["keyBorderColor"]), Is.EqualTo("#556677"));
            Assert.That(Hex(colors["keyLabelColor"]), Is.EqualTo("#EEEEEE"));
            Assert.That(colors["keyLabelSize"]!.Value<int>(), Is.EqualTo(22));
            Assert.That(NoteColours.KeyFor(session.Skin, "g", false)!.Value.Fill, Is.EqualTo(CustomSkinDefaults.Key));

            session.SwitchKeyStyle();

            Assert.That(session.Style, Is.EqualTo(KeyStyle.PerKey));
            Assert.That(Looks(session.Skin), Is.EqualTo(original));
            Assert.That(((JObject)ColorsOf(session)["keyColors"]!).Count, Is.EqualTo(30));
        }

        [Test]
        public void SwitchingBackToCustomColorsBringsBackTheKeyColorTheSessionHad()
        {
            var session = OpenCustom("""{ "name": "Invented custom skin", "colors": { "keyColor": "#102030", "keyBorderColor": "#445566" } }""");

            session.SwitchKeyStyle();
            Assert.That(session.Skin.Colors.KeyColor, Is.Null);
            Assert.That(Hex(session.Skin.Colors.KeyBorderColor), Is.EqualTo("#445566"));
            session.SwitchKeyStyle();

            Assert.That(Hex(session.Skin.Colors.KeyColor), Is.EqualTo("#102030"));
        }

        [Test]
        public void ResetToDefaultsKeepsAPerKeySkinPerKeyAndIsUndone()
        {
            var session = OpenLegacy();
            string before = File.ReadAllText(LegacyPath);
            var original = Looks(session.Skin);

            session.ResetToDefaults();

            Assert.That(session.Style, Is.EqualTo(KeyStyle.PerKey));
            Assert.That(session.Skin.Colors.Label, Is.Null);
            Assert.That(session.Skin.Colors.Border, Is.Null);
            Assert.That(session.Skin.Colors.ApproachCircle, Is.Null);
            var colors = ColorsOf(session);
            Assert.That(colors["keyColor"], Is.Null);
            // The file had a label size, so it keeps one. A reset writes the original game's per-key default (18), not OpenRT's
            // model default (24), so both games draw the same size afterwards.
            Assert.That(colors["labelSize"]!.Value<int>(), Is.EqualTo(18));
            Assert.That(((JObject)colors["keyColors"]!).Count, Is.EqualTo(30));

            Assert.That(session.Undo(), Is.True);
            session.Flush();

            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(before));
            Assert.That(Looks(session.Skin), Is.EqualTo(original));
        }

        [Test]
        public void ResetToDefaultsOfACustomColorsSkinIsUndone()
        {
            var session = OpenCustom("""{ "name": "Invented custom skin", "colors": { "keyColor": "#102030" } }""");
            session.CoalesceWindowMs = 0;
            session.SetBorderThickness(7);
            session.SetLabelSize(40);

            session.ResetToDefaults();
            Assert.That(session.BorderThickness, Is.EqualTo(2f));
            Assert.That(session.LabelSize, Is.EqualTo(28f));

            session.Undo();
            Assert.That(session.BorderThickness, Is.EqualTo(7f));
            Assert.That(session.LabelSize, Is.EqualTo(40f));
        }

        // ---------------------------------------------------------------- undo and redo

        [Test]
        public void UndoAndRedoRestoreTheExactContentOfSkinJsonAtEveryStep()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 0;
            var original = Looks(session.Skin);
            string s0 = File.ReadAllText(LegacyPath);
            Assert.That(s0, Does.Not.Contain("\n"), "the invented file is compact, so a rewrite would change it");

            string Step(Action change)
            {
                change();
                session.Flush();
                return File.ReadAllText(LegacyPath);
            }
            string s1 = Step(() => session.SetBorderThickness(6));
            string s2 = Step(() => session.SetColour(SkinColourField.Label, Colour4.FromHex("#112233")));
            string s3 = Step(() => session.SwitchKeyStyle());
            string s4 = Step(() => session.SetColour(SkinColourField.Key, Colour4.FromHex("#ABCDEF")));
            Assert.That(new[] { s0, s1, s2, s3, s4 }.Distinct().Count(), Is.EqualTo(5));

            string Undone()
            {
                Assert.That(session.Undo(), Is.True);
                session.Flush();
                return File.ReadAllText(LegacyPath);
            }
            string Redone()
            {
                Assert.That(session.Redo(), Is.True);
                session.Flush();
                return File.ReadAllText(LegacyPath);
            }
            Assert.That(Undone(), Is.EqualTo(s3));
            Assert.That(Undone(), Is.EqualTo(s2));
            Assert.That(Undone(), Is.EqualTo(s1));
            Assert.That(Undone(), Is.EqualTo(s0));
            Assert.That(Looks(session.Skin), Is.EqualTo(original));
            Assert.That(session.Undo(), Is.False);
            Assert.That(session.CanUndo, Is.False);

            Assert.That(Redone(), Is.EqualTo(s1));
            Assert.That(Redone(), Is.EqualTo(s2));
            Assert.That(Redone(), Is.EqualTo(s3));
            Assert.That(Redone(), Is.EqualTo(s4));
            Assert.That(session.Redo(), Is.False);
        }

        [Test]
        public void ANewChangeAfterAnUndoClearsTheRedoSteps()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 0;
            session.SetBorderThickness(6);
            session.Undo();
            Assert.That(session.CanRedo, Is.True);

            session.SetBorderThickness(7);

            Assert.That(session.CanRedo, Is.False);
            Assert.That(session.BorderThickness, Is.EqualTo(7f));
        }

        [Test]
        public void RepeatedEditsOfOneControlAreOneStepAndARunBackToItsStartIsNone()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 60_000;
            string s0 = File.ReadAllText(LegacyPath);

            for (int value = 4; value <= 9; value++) session.SetBorderThickness(value);
            Assert.That(session.BorderThickness, Is.EqualTo(9f));
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(3f));
            Assert.That(session.CanUndo, Is.False);

            session.SetBorderThickness(5);
            session.SetBorderThickness(3);
            session.Flush();
            Assert.That(session.CanUndo, Is.False);
            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(s0));
        }

        [Test]
        public void AGroupBackAtItsStartLeavesSkinJsonExactlyAsItWas()
        {
            var session = OpenLegacy();
            string original = File.ReadAllText(LegacyPath);
            Assert.That(session.BorderThickness, Is.EqualTo(3f));

            session.BeginGroup();
            session.SetBorderThickness(5);
            session.SetBorderThickness(7);
            session.SetBorderThickness(3);
            Assert.That(session.EndGroup(), Is.Null);
            session.Flush();

            Assert.That(session.CanUndo, Is.False);
            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(original));
        }

        [Test]
        [CancelAfter(HangGuard.LimitMs)]
        public void ASaveOrExportDuringAGroupDoesNotEndIt()
        {
            var session = OpenLegacy();
            string original = File.ReadAllText(LegacyPath);

            session.BeginGroup();
            session.SetBorderThickness(5);
            HangGuard.Until(() => ReadOrEmpty(LegacyPath) is var text && text.Length > 0 && text != original, "the save timer to write the first edit");
            session.Export(Path.Combine(dir, "Exports"));
            session.SetBorderThickness(7);
            var token = session.EndGroup();

            Assert.That(token, Is.Not.Null, "neither the timer's save nor the export ended the group");
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.BorderThickness, Is.EqualTo(3f));
            Assert.That(session.CanUndo, Is.False, "the group was one step");
        }

        // The save replaces the file through a temporary one, so a read can land between the two.
        private static string ReadOrEmpty(string path)
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "";
            }
        }

        [Test]
        public void EachFilePickAndEachDifferentControlIsItsOwnStep()
        {
            var session = OpenLegacy();
            string sound = Path.Combine(dir, "tick.wav");
            File.WriteAllBytes(sound, new byte[] { 1, 2, 3 });

            session.SetBorderThickness(5);
            session.SetLabelSize(30);
            session.ChooseFile(SkinFileKind.Sound, "hitsound", sound);

            session.Undo();
            Assert.That(session.FileOf(SkinFileKind.Sound, "hitsound"), Is.Null);
            Assert.That(session.LabelSize, Is.EqualTo(30f));
            session.Undo();
            Assert.That(session.LabelSize, Is.EqualTo(22f));
            Assert.That(session.BorderThickness, Is.EqualTo(5f));
            session.Undo();
            Assert.That(session.BorderThickness, Is.EqualTo(3f));
        }

        [Test]
        public void AnEditThatLeavesTheFileAsItWasIsNotAStepAndTakesNoBackup()
        {
            var session = OpenLegacy();
            int changes = 0;
            session.Changed += () => changes++;

            session.SetBorderThickness(3);
            session.SetHoldOpacity(0.6f);
            session.SetLabelsShown(true);

            Assert.That(session.CanUndo, Is.False);
            Assert.That(changes, Is.EqualTo(0));
            Assert.That(Directory.Exists(SkinBackups.FolderOf(LegacyFolder)), Is.False);
        }

        // ---------------------------------------------------------------- backups

        [Test]
        public void TheFirstChangeOfASessionCopiesSkinJsonOnceAndLaterChangesDoNot()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 0;
            string s0 = File.ReadAllText(LegacyPath);

            session.SetBorderThickness(5);
            session.SetLabelSize(30);
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#112233"));
            session.Flush();

            var copies = Directory.GetFiles(SkinBackups.FolderOf(LegacyFolder));
            Assert.That(copies, Has.Length.EqualTo(1));
            Assert.That(Path.GetFileName(copies[0]), Does.Match(@"^skin-\d{8}T\d{9}Z\.json$"));
            Assert.That(File.ReadAllText(copies[0]), Is.EqualTo(s0));
            Assert.That(session.Backups().Single().Path, Is.EqualTo(copies[0]));
            Assert.That(File.ReadAllText(LegacyPath), Is.Not.EqualTo(s0));
        }

        [Test]
        public void ANewSessionTakesItsOwnBackup()
        {
            var first = OpenLegacy();
            first.SetBorderThickness(5);
            first.Flush();

            var second = Track(SkinEditSession.OpenFolder(skins, LegacyFolder)!);
            second.SetBorderThickness(8);
            second.Flush();

            Assert.That(second.Backups(), Has.Count.EqualTo(2));
        }

        [Test]
        public void ASkinKeepsTheNewestTwentyBackups()
        {
            var session = OpenLegacy();
            var start = DateTime.UtcNow.AddHours(-3);
            var seeded = Enumerable.Range(0, 25).Select(i => SkinBackups.Create(LegacyFolder, start.AddMinutes(i))!).ToList();
            Assert.That(session.Backups().Count, Is.EqualTo(SkinBackups.Keep), "seeding already prunes");

            session.SetBorderThickness(5);
            session.SetLabelSize(30);

            var kept = session.Backups();
            Assert.That(kept, Has.Count.EqualTo(SkinBackups.Keep));
            Assert.That(kept[0].TakenUtc, Is.GreaterThan(start.AddMinutes(30)), "the newest copy is the one this session took");
            Assert.That(kept.Select(b => b.Path), Does.Not.Contain(seeded[0].Path));
            Assert.That(Directory.GetFiles(SkinBackups.FolderOf(LegacyFolder)), Has.Length.EqualTo(SkinBackups.Keep));
        }

        [Test]
        public void AFileInTheHistoryFolderThatIsNotACopyIsIgnored()
        {
            var session = OpenLegacy();
            session.SetBorderThickness(5);
            File.WriteAllText(Path.Combine(SkinBackups.FolderOf(LegacyFolder), "notes.txt"), "x");
            File.WriteAllText(Path.Combine(SkinBackups.FolderOf(LegacyFolder), "skin-today.json"), "{}");

            Assert.That(session.Backups(), Has.Count.EqualTo(1));
        }

        [Test]
        public void RestoringABackupBringsBackItsSkinAndIsOneUndoStep()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 0;
            string s0 = File.ReadAllText(LegacyPath);
            var original = Looks(session.Skin);
            session.SetBorderThickness(7);
            session.SetColour(SkinColourField.Label, Colour4.FromHex("#112233"));
            session.Flush();
            string edited = File.ReadAllText(LegacyPath);
            var backup = session.Backups().Single();

            Assert.That(session.Restore(backup), Is.True);
            session.Flush();

            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(s0));
            Assert.That(Looks(session.Skin), Is.EqualTo(original));
            Assert.That(session.BorderThickness, Is.EqualTo(3f));

            Assert.That(session.Undo(), Is.True);
            session.Flush();
            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(edited));
            Assert.That(session.BorderThickness, Is.EqualTo(7f));
        }

        [Test]
        public void ABackupThatIsNotASkinIsNotRestoredAndLeavesTheSkinAlone()
        {
            var lines = new List<string>();
            var session = OpenLegacy(lines.Add);
            session.SetBorderThickness(5);
            string history = SkinBackups.FolderOf(LegacyFolder);
            string broken = Path.Combine(history, "skin-20200101T000000000Z.json");
            File.WriteAllText(broken, "this is not json");
            var backup = session.Backups().Single(b => b.Path == broken);

            Assert.That(session.Restore(backup), Is.False);

            Assert.That(session.BorderThickness, Is.EqualTo(5f));
            Assert.That(lines, Has.Some.Contains("ERR_SKIN_RESTORE_FAILED"));
        }

        [Test]
        public void ARestoreAsTheFirstChangeBacksUpTheSkinFirst()
        {
            var session = OpenLegacy();
            string s0 = File.ReadAllText(LegacyPath);
            string old = Path.Combine(dir, "old.json");
            var edited = JObject.Parse(s0);
            edited["colors"]!["keyBorderThickness"] = 9;
            File.WriteAllText(old, edited.ToString());
            Directory.CreateDirectory(SkinBackups.FolderOf(LegacyFolder));
            string target = Path.Combine(SkinBackups.FolderOf(LegacyFolder), "skin-20200101T000000000Z.json");
            File.Copy(old, target);

            Assert.That(session.Restore(session.Backups().Single()), Is.True);

            Assert.That(session.BorderThickness, Is.EqualTo(9f));
            var fresh = session.Backups().Single(b => b.Path != target);
            Assert.That(File.ReadAllText(fresh.Path), Is.EqualTo(s0));
        }

        // ---------------------------------------------------------------- saves

        [Test]
        public void ASaveLeavesNoTemporaryFileAndTheFileParses()
        {
            var session = OpenLegacy();
            session.SetBorderThickness(5);
            session.Flush();

            Assert.That(File.Exists(LegacyPath + ".tmp"), Is.False);
            Assert.DoesNotThrow(() => SkinFile.ReadDocument(LegacyFolder));
        }

        [Test]
        public void ASaveThatCannotStartLeavesTheOldFileWhole()
        {
            var lines = new List<string>();
            var session = OpenLegacy(lines.Add);
            string s0 = File.ReadAllText(LegacyPath);
            Directory.CreateDirectory(LegacyPath + ".tmp");

            session.SetBorderThickness(5);
            session.Flush();

            Assert.That(lines, Has.Some.Contains("ERR_SKIN_SAVE_FAILED"));
            Assert.That(File.ReadAllText(LegacyPath), Is.EqualTo(s0));
        }

        [Test]
        public void ASaveThatCannotFinishRemovesItsTemporaryFile()
        {
            string folder = Path.Combine(dir, "blocked-move");
            Directory.CreateDirectory(Path.Combine(folder, SkinFile.FileName));

            // Replacing an existing directory throws IOException on POSIX and UnauthorizedAccessException on Windows.
            Exception? ex = Assert.Catch(() => SkinFile.WriteText(folder, "{}"));
            Assert.That(ex is IOException or UnauthorizedAccessException, Is.True,
                $"Expected IOException or UnauthorizedAccessException, got {ex?.GetType().FullName ?? "none"}.");

            Assert.That(File.Exists(Path.Combine(folder, SkinFile.FileName + ".tmp")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(folder, SkinFile.FileName)), Is.True);
        }

        [Test]
        public void ASkinFileThatCannotBeReadIsNeverWrittenOver()
        {
            var lines = new List<string>();
            string folder = Path.Combine(dir, "unreadable");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), "{ not json");
            using var session = new SkinEditSession(new SkinData { Name = "Unreadable" }, folder, null, lines.Add);

            session.SetBorderThickness(5);
            session.Flush();

            Assert.That(File.ReadAllText(Path.Combine(folder, SkinFile.FileName)), Is.EqualTo("{ not json"));
            Assert.That(lines, Has.Some.Contains("ERR_SKIN_SAVE_FAILED"));
        }

        [Test]
        public void AnInMemoryEditSessionCanUndoWithoutAFolder()
        {
            var skin = new SkinData { Name = "In memory" };
            using var session = new SkinEditSession(skin);
            session.CoalesceWindowMs = 0;

            session.SetBorderThickness(5);
            session.SetBorderThickness(6);
            Assert.That(session.Undo(), Is.True);

            Assert.That(skin.Colors.KeyBorderThickness, Is.EqualTo(5f));
            Assert.That(session.Backups(), Is.Empty);
        }

        // ---------------------------------------------------------------- the label size setting follows the file

        // The Label size row sets the player's setting and the skin; this is the same pair of writes.
        private void SetLabelSizeEverywhere(SkinEditSession session, float size)
        {
            skins.KeyLabelSize.Value = size;
            session.SetLabelSize(size);
        }

        [Test]
        public void UndoAndRedoOfALabelSizeEditMoveTheSettingBothWays()
        {
            var session = OpenLegacy();
            session.CoalesceWindowMs = 0;
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(22f));

            SetLabelSizeEverywhere(session, 30);
            Assert.That(session.Undo(), Is.True);
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(22f));

            Assert.That(session.Redo(), Is.True);
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(30f));
        }

        [Test]
        public void RestoringABackupSetsTheSettingToTheFilesLabelSize()
        {
            var session = OpenLegacy();
            SetLabelSizeEverywhere(session, 30);
            session.Flush();
            var backup = session.Backups().Single();

            Assert.That(session.Restore(backup), Is.True);

            Assert.That(session.LabelSize, Is.EqualTo(22f));
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(22f));
        }

        [Test]
        public void ResetAllSetsTheSettingToTheLooksDefaultLabelSize()
        {
            var perKey = OpenLegacy();
            SetLabelSizeEverywhere(perKey, 40);
            perKey.ResetToDefaults();
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(NoteColours.LegacyLabelSize));
            Assert.That(perKey.LabelSize, Is.EqualTo(NoteColours.LegacyLabelSize));

            var custom = OpenCustom("""{ "name": "Invented custom skin", "colors": { "keyColor": "#102030" } }""");
            SetLabelSizeEverywhere(custom, 40);
            custom.ResetToDefaults();
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(CustomSkinDefaults.LabelSize));
        }

        [Test]
        public void ANewCustomSkinSwitchedToPerKeyColorsKeepsItsLabelSize()
        {
            var session = Track(SkinEditSession.Open(skins)!);
            Assert.That(session.LabelSize, Is.EqualTo(CustomSkinDefaults.LabelSize));

            session.SwitchKeyStyle();

            Assert.That(session.Style, Is.EqualTo(KeyStyle.PerKey));
            Assert.That(session.LabelSize, Is.EqualTo(CustomSkinDefaults.LabelSize));
        }
    }
}
