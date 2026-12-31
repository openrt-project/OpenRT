using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Skinning;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>
    /// Finding a setting: keywords and section names in the search, the settings the skin editor offers a second time, and the
    /// one label size every skin is drawn with.
    /// </summary>
    [TestFixture]
    public class SettingsFindabilityTests
    {
        private string dir = "";
        private SkinManager skins = null!;
        private AudioManager audio = null!;
        private SettingsScreen settings = null!;
        private SkinEditorScreen editor = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-findability-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
            audio = new AudioManager();
            var names = new[] { "default" };
            settings = new SettingsScreen(new SettingsEnvironment(skins, audio, () => names, () => "default", _ => { }, () => true, () => { }, () => { }), () => { });
            editor = new SkinEditorScreen(new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }), () => { });
            Assert.That(editor.Open(), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            editor.Dispose();
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static string[] AliasPages => new[]
        {
            Texts.Skins.KeysPage(), Texts.Skins.LabelsPage(), Texts.Skins.NotesEffectsPage(), Texts.Skins.NoteColouringPage()
        };

        private static readonly string[] Aliases =
        {
            Texts.Settings.KeyShape(), Texts.Settings.KeySize(), Texts.Settings.KeySpacing(), Texts.Settings.IdleKeyOpacity(), Texts.Settings.PressedKeyLight(), Texts.Settings.NoteHitLight(), Texts.Settings.HitParticles(), Texts.Settings.KeyLetterSize(), Texts.Settings.TogetherIgnoreHolds()
        };

        private IEnumerable<SettingInfo> EditorSettings() => AliasPages.SelectMany(editor.SettingsOf);

        private static void AssertSameNumber(SettingNumber? expected, SettingNumber? actual, string label)
        {
            Assert.That(actual == null, Is.EqualTo(expected == null), $"{label}: both have a number or neither does");
            if (expected == null || actual == null) return;
            Assert.That(actual.Min, Is.EqualTo(expected.Min), $"{label}: minimum");
            Assert.That(actual.Max, Is.EqualTo(expected.Max), $"{label}: maximum");
            Assert.That(actual.Step, Is.EqualTo(expected.Step), $"{label}: step");
            Assert.That(actual.Entry, Is.EqualTo(expected.Entry), $"{label}: unit");
        }

        private void TypeIntoEditorNumber(string label, string text)
        {
            Assert.That(editor.EditNumber(label), Is.True, $"{label} takes a typed number");
            foreach (char character in text) editor.HandleText(character);
            editor.HandleKey(Key.Enter, ModifierKeys.None);
        }

        private void TypeIntoSettingsNumber(string label, string text)
        {
            Assert.That(settings.EditNumber(label), Is.True, $"{label} takes a typed number");
            foreach (char character in text) settings.HandleText(character);
            settings.HandleKey(Key.Enter, ModifierKeys.None);
        }

        // ---------------------------------------------------------------- search

        [Test]
        public void SettingLabelsAreUniqueOnTheSettingsScreen()
        {
            var labels = settings.Settings.Select(s => s.Label).ToList();

            Assert.That(labels, Is.Unique);
        }

        [Test]
        public void EveryEditorPageHasUniqueLabels()
        {
            foreach (string page in editor.PageNames)
            {
                var labels = editor.SettingsOf(page).Select(s => s.Label).ToList();
                Assert.That(labels, Is.Unique, page);
            }
        }

        [Test]
        public void EverySettingHasUpToSixLowerCaseKeywords()
        {
            foreach (var setting in settings.Settings)
            {
                Assert.That(setting.Keywords, Is.Not.Empty, setting.Label);
                Assert.That(setting.Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords), setting.Label);
                foreach (string word in setting.Keywords)
                {
                    Assert.That(word, Is.Not.Empty, setting.Label);
                    Assert.That(word, Is.EqualTo(word.ToLowerInvariant()), $"{setting.Label}: {word}");
                    Assert.That(word.Any(char.IsWhiteSpace), Is.False, $"{setting.Label}: {word}");
                }
            }
        }

        [Test]
        public void AKeywordFindsTheSetting()
        {
            settings.SetQuery("transparent");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.IdleKeyOpacity()));
        }

        [Test]
        public void TheOldNameOfTheRenamedSettingStillFindsIt()
        {
            settings.SetQuery("appearing");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.IdleKeyOpacity()));
        }

        [Test]
        public void ASectionNameListsItsSettings()
        {
            settings.SetQuery("ratings");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.RhythmTyperNumbers()));
        }

        [Test]
        public void AJudgementKeywordBelongsToTheRowNotToItsLabel()
        {
            settings.SetQuery("marvellous");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.BestJudgmentsOff()));
        }

        [Test]
        public void TheRowNamedForTheWholeQueryComesFirstAndTakesTheFocus()
        {
            settings.SetQuery("hidden fade");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.RingVanishPoint()));
        }

        [Test]
        public void TheWordsOfAQueryMayBeFoundInDifferentPlacesOfARow()
        {
            settings.SetQuery("strict windows");

            Assert.That(settings.FocusedRow, Is.EqualTo(Texts.Settings.JudgingStrictness()), "\"strict\" is in its description, \"windows\" in its keywords");
        }

        // ---------------------------------------------------------------- the renamed row

        [Test]
        public void UnpressedKeyOpacityFollowsLabelSizeInTheKeyboardSection()
        {
            var keyboard = settings.Settings.Where(s => s.Section == Texts.Settings.SectionTypingKeyboard()).Select(s => s.Label).ToList();

            Assert.That(keyboard.IndexOf(Texts.Settings.IdleKeyOpacity()), Is.EqualTo(keyboard.IndexOf(Texts.Settings.KeyLetterSize()) + 1));
            Assert.That(settings.Settings.Select(s => s.Label), Does.Not.Contain("Appearing keys opacity"));
        }

        [Test]
        public void UnpressedKeyOpacityEditsTheSettingTheGameSavesAsNoteOpacity()
        {
            TypeIntoSettingsNumber(Texts.Settings.IdleKeyOpacity(), "35");

            Assert.That(skins.NoteOpacity.Value, Is.EqualTo(35f));
        }

        // ---------------------------------------------------------------- aliases

        [Test]
        public void EveryAliasReadsTheSameOnTheSettingsScreenAndInTheEditor()
        {
            var home = settings.Settings.ToDictionary(s => s.Label);
            var second = EditorSettings().ToDictionary(s => s.Label);

            foreach (string label in Aliases)
            {
                Assert.That(home.ContainsKey(label), Is.True, $"{label} is in Settings");
                Assert.That(second.ContainsKey(label), Is.True, $"{label} is in the editor");
                Assert.That(second[label].Description, Is.EqualTo(home[label].Description), $"{label}: description");
                Assert.That(second[label].Keywords, Is.EqualTo(home[label].Keywords), $"{label}: keywords");
                AssertSameNumber(home[label].Number, second[label].Number, label);
            }
        }

        [Test]
        public void TheAliasesSitWhereTheProposalPutsThem()
        {
            Assert.That(editor.SettingsOf(Texts.Skins.KeysPage()).Select(s => s.Label).ToList(), Is.EqualTo(new[]
            {
                Texts.Settings.KeyShape(), Texts.Settings.KeySize(), Texts.Settings.KeySpacing(), Texts.Skins.KeyColour(), Texts.Skins.KeyOpacity(),
                Texts.Skins.BorderColour(), Texts.Skins.BorderThickness(), Texts.Skins.PressedColour(), Texts.Skins.PressedOpacity(),
                Texts.Settings.IdleKeyOpacity(), Texts.Skins.KeyLook()
            }));
            Assert.That(editor.SettingsOf(Texts.Skins.LabelsPage()).Select(s => s.Label).ToList(),
                Is.EqualTo(new[] { Texts.Skins.LabelsVisible(), Texts.Skins.LabelColour(), Texts.Settings.KeyLetterSize() }));
            Assert.That(editor.SettingsOf(Texts.Skins.NotesEffectsPage()).Select(s => s.Label).ToList(), Is.EqualTo(new[]
            {
                Texts.Skins.NoteThickness(), Texts.Skins.TimingRingColour(), Texts.Skins.HoldFill(), Texts.Skins.HoldActive(),
                Texts.Skins.HoldOpacity(), Texts.Settings.PressedKeyLight(), Texts.Settings.NoteHitLight(), Texts.Settings.HitParticles()
            }));
            Assert.That(editor.SettingsOf(Texts.Skins.NoteColouringPage()).Select(s => s.Label), Does.Contain(Texts.Settings.TogetherIgnoreHolds()));
            Assert.That(editor.SettingsOf(Texts.Skins.NoteColouringPage()).Select(s => s.Label), Does.Not.Contain("Ignore simultaneous for hold notes"));
        }

        [Test]
        public void RowSpacingIsNotOfferedInTheEditor()
        {
            Assert.That(EditorSettings().Select(s => s.Label), Does.Not.Contain(Texts.Settings.RowSpacing()));
        }

        [Test]
        public void ANumberTypedIntoAnEditorAliasChangesThePlayersSettingAtOnce()
        {
            TypeIntoEditorNumber(Texts.Settings.KeySize(), "1.5");

            Assert.That(skins.KeySize.Value, Is.EqualTo(1.5f), "the value play reads");
            Assert.That(skins.CurrentSkin.Value.Keyboard.Size, Is.EqualTo(1.5f), "the skin in play");
            settings.EditNumber(Texts.Settings.KeySize());
            Assert.That(settings.NumberDraft, Is.EqualTo("1.50"), "the settings screen shows it");
        }

        [Test]
        public void AToggleAliasInTheEditorFlipsThePlayersSetting()
        {
            bool before = skins.ParticlesEnabled.Value;
            editor.SelectPage(Texts.Skins.NotesEffectsPage());

            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            editor.HandleKey(Key.Down, ModifierKeys.None);
            Assert.That(editor.FocusedControl, Is.EqualTo(Texts.Settings.HitParticles()));
            editor.HandleKey(Key.Enter, ModifierKeys.None);

            Assert.That(skins.ParticlesEnabled.Value, Is.EqualTo(!before));
            Assert.That(skins.CurrentSkin.Value.Visual.ParticlesEnabled, Is.EqualTo(!before));
        }

        [Test]
        public void AChangeThroughAnEditorAliasIsNotAnUndoStep()
        {
            TypeIntoEditorNumber(Texts.Settings.KeySize(), "2");

            editor.HandleKey(Key.Z, ModifierKeys.Control);

            Assert.That(skins.KeySize.Value, Is.EqualTo(2f));
        }

        [Test]
        public void TheEditorsLabelSizeIsTheSettingAndAlsoWritesTheSkinFile()
        {
            editor.SelectPage(Texts.Skins.LabelsPage());
            TypeIntoEditorNumber(Texts.Settings.KeyLetterSize(), "40");
            editor.Flush();

            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(40f));
            var skin = skins.CurrentSkin.Value;
            var file = JObject.Parse(File.ReadAllText(Path.Combine(skins.SkinsDirectory, skin.Name, SkinFile.FileName)));
            Assert.That(file["colors"]!["keyLabelSize"]!.Value<int>(), Is.EqualTo(40), "an exported skin carries the size");
            settings.EditNumber(Texts.Settings.KeyLetterSize());
            Assert.That(settings.NumberDraft, Is.EqualTo("40"));
        }

        [Test]
        public void LabelSizeStopsAtFiftyInBothPlaces()
        {
            editor.SelectPage(Texts.Skins.LabelsPage());
            TypeIntoEditorNumber(Texts.Settings.KeyLetterSize(), "99");
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(50f));

            TypeIntoSettingsNumber(Texts.Settings.KeyLetterSize(), "99");
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(50f));

            TypeIntoSettingsNumber(Texts.Settings.KeyLetterSize(), "1");
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(10f));
        }

        // ---------------------------------------------------------------- override wording

        [Test]
        public void SkinRowsThatReplaceAPlayerSettingSaySo()
        {
            var rows = editor.SettingsOf(Texts.Skins.NoteColouringPage()).ToDictionary(s => s.Label, s => s.Description);

            Assert.That(rows[Texts.Skins.TogetherNotesSwitch()], Is.EqualTo(Texts.Skins.SettingOverridden("Simultaneous notes")));
            Assert.That(rows[Texts.Skins.TogetherNoteColour()], Is.EqualTo(Texts.Skins.TogetherColourOverridden()));
            Assert.That(rows[Texts.Skins.TogetherNoteOpacity()], Is.EqualTo(Texts.Skins.TogetherColourOverridden()));
            Assert.That(rows[Texts.Skins.BeatColouringSwitch()], Is.EqualTo(Texts.Skins.SettingOverridden("Snap coloring")));
            Assert.That(rows[Texts.Skins.BeatRounding()], Is.EqualTo(Texts.Skins.SettingOverridden("Snap mode")));
            Assert.That(rows[Texts.Skins.BeatColourList()], Is.EqualTo(""));
            Assert.That(rows[Texts.Skins.HoldBeatColouring()], Is.EqualTo(Texts.Skins.SettingOverridden("Hold note snap coloring")));
        }

        // ---------------------------------------------------------------- one label size

        private string AddSkin(string name, string colours)
        {
            string folder = Path.Combine(skins.SkinsDirectory, name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, SkinFile.FileName), $$"""{ "name": "{{name}}", "colors": { {{colours}} } }""");
            Assert.That(skins.LoadSkinFromDirectory(folder), Is.True);
            return name;
        }

        [Test]
        public void AllThreeLooksDrawTheSettingsLabelSize()
        {
            var custom = new SkinData { Name = "Invented custom", Colors = { KeyColor = "#102030", KeyLabelSize = 20f } };
            var legacy = new SkinData { Name = "Invented per-key", Colors = { LabelSize = 22f } };

            Assert.That(NoteColours.KeyFor(custom, "q", pressed: false, 36f)!.Value.LabelSize, Is.EqualTo(36f));
            Assert.That(NoteColours.KeyFor(custom, "q", pressed: true, 36f)!.Value.LabelSize, Is.EqualTo(38f), "a pressed custom label is 2 px larger");
            Assert.That(NoteColours.KeyFor(legacy, "q", pressed: false, 36f)!.Value.LabelSize, Is.EqualTo(36f));
            Assert.That(NoteColours.KeyFor(legacy, "q", pressed: true, 36f)!.Value.LabelSize, Is.EqualTo(36f));
            Assert.That(NoteColours.KeyFor(new SkinData { IsBuiltIn = true }, "q", pressed: false, 36f), Is.Null, "a built-in look is drawn from the setting directly");
        }

        [Test]
        public void ChoosingASkinCopiesTheLabelSizeItsKeyLookReads()
        {
            AddSkin("Invented custom", "\"keyColor\": \"#102030\", \"keyLabelSize\": 36, \"labelSize\": 20");
            AddSkin("Invented per-key", "\"labelSize\": 22, \"border\": \"#556677\"");

            skins.SelectSkin("Invented custom");
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(36f), "a custom-colors skin reads keyLabelSize");

            skins.SelectSkin("Invented per-key");
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(22f), "a per-key skin reads labelSize");

            skins.SelectSkin(skins.AvailableSkinNames[0]);
            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(skins.CurrentSkin.Value.Colors.LabelSize));
        }

        [Test]
        public void AChosenSkinsLabelSizeAboveFiftyClampsToFifty()
        {
            AddSkin("Invented custom", "\"keyColor\": \"#102030\", \"keyLabelSize\": 64");

            skins.SelectSkin("Invented custom");

            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(50f));
        }

        [Test]
        public void ASavedLabelSizeAboveFiftyClampsToFifty()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), """{ "skin.keyLabelSize": 64 }""");
            using var store = new SettingsStore(dir, _ => { });

            store.Bind("skin.keyLabelSize", skins.KeyLabelSize);

            Assert.That(skins.KeyLabelSize.Value, Is.EqualTo(50f));
        }

        [Test]
        public void ChangingTheSettingLeavesTheSkinsOwnLabelSizeAlone()
        {
            AddSkin("Invented per-key", "\"labelSize\": 22, \"border\": \"#556677\"");
            skins.SelectSkin("Invented per-key");

            skins.KeyLabelSize.Value = 44f;

            Assert.That(skins.CurrentSkin.Value.Colors.LabelSize, Is.EqualTo(22f));
        }

        [Test]
        public void AllModesCatalogHasUniqueLabelsValidKeywordsAndFindableVsrgRows()
        {
            var vsrg = new VsrgSettings();
            var fullEnv = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: vsrg,
                ActiveMode: () => OpenRT.Beatmaps.GameMode.Vsrg,
                ActiveKeymode: () => OpenRT.Beatmaps.KeymodeKey.Vsrg(8, 1UL),
                VsrgSkinNames: () => new[] { "OpenRT VSRG" },
                VsrgSkin: () => "OpenRT VSRG",
                SelectVsrgSkin: _ => { },
                ExternalFolders: () => new[] { Path.Combine(dir, "Packs") },
                AddExternalFolder: () => { },
                RemoveExternalFolder: _ => { },
                OpenRulesets: () => { });

            var fullScreen = new SettingsScreen(fullEnv, () => { });
            fullScreen.SetModeFilter(null);

            var allSettings = fullScreen.Settings;
            Assert.That(allSettings.Select(s => s.Label).ToList(), Is.Unique);
            foreach (var setting in allSettings)
            {
                Assert.That(setting.Keywords, Is.Not.Empty, setting.Label);
                Assert.That(setting.Keywords.Count, Is.LessThanOrEqualTo(SettingsSearch.MaxKeywords), setting.Label);
                foreach (string word in setting.Keywords)
                {
                    Assert.That(word, Is.Not.Empty, setting.Label);
                    Assert.That(word, Is.EqualTo(word.ToLowerInvariant()), $"{setting.Label}: {word}");
                    Assert.That(word.Any(char.IsWhiteSpace), Is.False, $"{setting.Label}: {word}");
                }
            }

            fullScreen.SetQuery("scroll speed");
            Assert.That(fullScreen.FocusedRow, Is.EqualTo(Texts.Settings.ScrollSpeed()));

            fullScreen.SetQuery("song folder");
            Assert.That(fullScreen.FocusedRow, Is.EqualTo(Texts.Settings.NewSongFolder()));

            fullScreen.SetQuery("rulesets");
            Assert.That(fullScreen.FocusedRow, Is.EqualTo(Texts.Settings.ScoringRuleSets()));
        }

        [Test]
        public void SettingsModeLabelsAndCrossModeHintsUseRhythmTyper()
        {
            Assert.That(SettingsLabels.ModeFilterLabel(OpenRT.Beatmaps.GameMode.Typing), Is.EqualTo("Mode: RhythmTyper"));
            Assert.That(SettingsLabels.ModeShortName(OpenRT.Beatmaps.GameMode.Typing), Is.EqualTo("RhythmTyper"));
            Assert.That(SettingsLabels.ModeFilterLabel(OpenRT.Beatmaps.GameMode.Vsrg), Is.EqualTo("Mode: Mania"));

            var vsrg = new VsrgSettings();
            var fullEnv = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: vsrg,
                ActiveMode: () => OpenRT.Beatmaps.GameMode.Vsrg,
                ActiveKeymode: () => OpenRT.Beatmaps.KeymodeKey.Vsrg(4));

            var fullScreen = new SettingsScreen(fullEnv, () => { });
            fullScreen.SetModeFilter(OpenRT.Beatmaps.GameMode.Vsrg);
            fullScreen.SetQuery("approach time");
            Assert.That(fullScreen.OtherModeMatchCount, Is.GreaterThan(0));
            Assert.That(fullScreen.ResultSummary, Does.Contain("RhythmTyper"));
            Assert.That(fullScreen.ResultSummary, Does.Not.Contain("Mode: Typing"));

            var fullSidebar = new SettingsSidebar(fullEnv, () => { }, (_, _) => { });
            fullSidebar.SetModeFilter(OpenRT.Beatmaps.GameMode.Vsrg);
            fullSidebar.SetQuery("approach time");
            Assert.That(fullSidebar.OtherModeMatchCount, Is.GreaterThan(0));
            Assert.That(fullSidebar.ResultSummary, Does.Contain("RhythmTyper"));
        }

        [Test]
        public void ProfileChangeAvatarQueryFindsAvatarAndPlayerNameAndPictureKeywordStillWorks()
        {
            var env = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                AvatarFileNames: () => Array.Empty<string>(),
                ImportAvatar: () => { },
                OpenAvatarsFolder: () => { });
            var screenWithAvatar = new SettingsScreen(env, () => { });
            string query = Texts.Profile.PictureSearchQuery();

            screenWithAvatar.SetQuery(query);
            Assert.That(screenWithAvatar.FocusedRow, Is.EqualTo(Texts.Settings.ProfilePicture()));
            Assert.That(
                screenWithAvatar.Settings.Where(s => SettingsSearch.Matches(s.Label, s.Description, s.Section, s.Keywords, query)).Select(s => s.Label),
                Is.SupersetOf(new[] { Texts.Settings.ProfilePicture(), Texts.Settings.PictureFile(), Texts.Settings.PictureFolder(), Texts.Settings.PlayerName() }));

            screenWithAvatar.SetQuery("picture");
            Assert.That(
                screenWithAvatar.Settings.Where(s => SettingsSearch.Matches(s.Label, s.Description, s.Section, s.Keywords, "picture")).Select(s => s.Label),
                Is.SupersetOf(new[] { Texts.Settings.ProfilePicture(), Texts.Settings.PictureFile(), Texts.Settings.PictureFolder() }));
        }
    }
}
