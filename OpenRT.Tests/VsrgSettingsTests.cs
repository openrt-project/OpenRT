using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Framework.Bindables;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.UI.Kit;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class VsrgSettingsTests
    {
        [Test]
        public void AnUpscrollSkinsHitLineIsReadFromTheEndTheNotesComeFrom()
        {
            var skin = VsrgSkinData.CreateDefault();
            skin.ScrollDirection = "up";
            skin.ReceptorPosition = 0.3f;

            Assert.That(VsrgHitLine.Position(null, skin), Is.EqualTo(0.7).Within(0.001));
        }

        private string dir = "";
        private readonly List<string> reports = new();

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-vsrg-settings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            reports.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private string SettingsPath => Path.Combine(dir, SettingsStore.FileName);

        [Test]
        public void CascadeMergesKeymodeOverridesOverDefaultsAndPersistsRoundTrip()
        {
            var km4 = KeymodeKey.Vsrg(4);
            var km7s = KeymodeKey.Vsrg(8, 1UL);

            using (var store = new SettingsStore(dir, reports.Add))
            {
                SettingsMigrations.Apply(store);
                var flatOffset = new BindableInt(0, -500, 500, 1);
                store.Bind("timing.audioOffset", flatOffset);

                var vsrg = new VsrgSettings(reports.Add);
                vsrg.BindTo(store);

                Assert.That(vsrg.TypingActiveRulesetId.Value, Is.EqualTo(RulesetLibrary.IdTypingRhythmJudge));
                var initial4 = vsrg.Resolve(km4);
                Assert.That(initial4.ScrollSpeedPxPerSec, Is.EqualTo(900.0));
                Assert.That(initial4.Upscroll, Is.False);
                Assert.That(initial4.ScratchSide, Is.EqualTo(ScratchSide.Left));
                Assert.That(initial4.ReceptorPosition, Is.EqualTo(0.85));
                Assert.That(initial4.ActiveSkin, Is.EqualTo("OpenRT VSRG"));
                Assert.That(initial4.ActiveRulesetId, Is.EqualTo(RulesetLibrary.IdVsrgRhythmJudge));

                flatOffset.Value = -15;
                vsrg.ScrollSpeed.Value = 1050.0;
                vsrg.Upscroll.Value = true;
                vsrg.SetProfileScrollSpeed(km4, 1200.0);
                vsrg.SetProfileUpscroll(km4, false);
                vsrg.SetProfileScratchSide(km7s, ScratchSide.Right);
                vsrg.SetProfileReceptorPosition(km7s, 0.78);
                vsrg.SplitPlayfield.Value = false;
                vsrg.SetProfileSplitPlayfield(km7s, true);
                vsrg.TypingActiveRulesetId.Value = "custom-typing";
                store.Flush();
            }

            var savedJson = JObject.Parse(File.ReadAllText(SettingsPath));
            Assert.That((int?)savedJson["timing.audioOffset"], Is.EqualTo(-15), "legacy flat keys remain untouched");
            Assert.That((string?)savedJson["modes"]?["typing"]?["activeRulesetId"], Is.EqualTo("custom-typing"));
            Assert.That((double?)savedJson["modes"]?["vsrg"]?["profiles"]?["4K"]?["scrollSpeedPxPerSec"], Is.EqualTo(1200.0));
            Assert.That((string?)savedJson["modes"]?["vsrg"]?["profiles"]?["7K+1"]?["scratchSide"], Is.EqualTo("Right"));

            using var nextStore = new SettingsStore(dir, reports.Add);
            var restored = new VsrgSettings(reports.Add);
            restored.BindTo(nextStore);

            var r4 = restored.Resolve(km4);
            Assert.That(r4.ScrollSpeedPxPerSec, Is.EqualTo(1200.0));
            Assert.That(r4.Upscroll, Is.False);
            Assert.That(r4.ScratchSide, Is.EqualTo(ScratchSide.Left));

            var r7s = restored.Resolve(km7s);
            Assert.That(r7s.ScrollSpeedPxPerSec, Is.EqualTo(1050.0), "inherits default speed");
            Assert.That(r7s.Upscroll, Is.True, "inherits default upscroll");
            Assert.That(r7s.ScratchSide, Is.EqualTo(ScratchSide.Right));
            Assert.That(r7s.ReceptorPosition, Is.EqualTo(0.78));
            Assert.That((r4.SplitPlayfield, r7s.SplitPlayfield), Is.EqualTo((false, true)));
            Assert.That(restored.TypingActiveRulesetId.Value, Is.EqualTo("custom-typing"));
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void KeybindMapPersistsCustomLanesDualScratchAndRejectsAltAndDuplicates()
        {
            var km7s = KeymodeKey.Vsrg(8, 1UL);
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var vsrg = new VsrgSettings(reports.Add);
                vsrg.BindTo(store);

                Assert.That(vsrg.TrySetLanePrimary(km7s, 0, Key.AltLeft, out string? altErr), Is.False);
                Assert.That(altErr, Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));
                Assert.That(vsrg.TrySetLaneAlternate(km7s, 0, Key.AltRight, out string? altRightErr), Is.False);
                Assert.That(altRightErr, Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));

                Assert.That(vsrg.TrySetLanePrimary(km7s, 0, Key.Z, out _), Is.True);
                Assert.That(vsrg.TrySetLaneAlternate(km7s, 0, Key.X, out _), Is.True);
                Assert.That(vsrg.TrySetLanePrimary(km7s, 1, Key.Z, out string? dupErr), Is.False);
                Assert.That(dupErr, Is.EqualTo(VsrgLaneKeyBindPolicy.DuplicateLaneNote));
                store.Flush();
            }

            using var next = new SettingsStore(dir, reports.Add);
            var restored = new VsrgSettings(reports.Add);
            restored.BindTo(next);
            VsrgKeybindMap map = restored.GetKeybindMap(km7s);
            Assert.That(map.GetBinding(0).PrimaryKey, Is.EqualTo(Key.Z));
            Assert.That(map.GetBinding(0).AlternateKey, Is.EqualTo(Key.X));
            Assert.That(map.TryResolveColumn(Key.Z, out byte c1) && c1 == 0, Is.True);
            Assert.That(map.TryResolveColumn(Key.X, out byte c2) && c2 == 0, Is.True);

            Assert.That(restored.TrySetLaneAlternate(km7s, 0, null, out _), Is.True);
            Assert.That(restored.GetKeybindMap(km7s).GetBinding(0).AlternateKey, Is.Null);
            Assert.That(reports, Is.Empty);
        }

        [TestCase("[ { \"primary\": \"D\" } ]")]
        [TestCase("[ { \"primary\": \"AltLeft\" }, { \"primary\": \"F\" }, { \"primary\": \"J\" }, { \"primary\": \"K\" } ]")]
        [TestCase("[ { \"primary\": \"D\" }, { \"primary\": \"D\" }, { \"primary\": \"J\" }, { \"primary\": \"K\" } ]")]
        [TestCase("[ { \"primary\": \"999\" }, { \"primary\": \"F\" }, { \"primary\": \"J\" }, { \"primary\": \"K\" } ]")]
        [TestCase("\"not-an-array\"")]
        public void CorruptStoredKeybindsFallBackToDefaultsAndLogFallbackCode(string corruptKeybindsJson)
        {
            File.WriteAllText(SettingsPath, $$"""
            {
              "modes": {
                "vsrg": {
                  "profiles": {
                    "4K": {
                      "keybinds": {{corruptKeybindsJson}}
                    }
                  }
                }
              }
            }
            """);

            using var store = new SettingsStore(dir, reports.Add);
            var vsrg = new VsrgSettings(reports.Add);
            vsrg.BindTo(store);

            VsrgKeybindMap map = vsrg.GetKeybindMap(KeymodeKey.Vsrg(4));
            Assert.That(map.Bindings.Select(b => b.PrimaryKey), Is.EqualTo(new[] { Key.D, Key.F, Key.J, Key.K }));
            Assert.That(reports, Has.Some.Contains("ERR_VSRG_KEYBIND_FALLBACK"));
        }

        [Test]
        public void CorruptKeybindsLogFallbackOncePerKeymodeUntilResetOrReload()
        {
            File.WriteAllText(SettingsPath, """
            {
              "modes": {
                "vsrg": {
                  "profiles": {
                    "4K": {
                      "keybinds": [ { "primary": "AltLeft" } ]
                    }
                  }
                }
              }
            }
            """);

            var km4 = KeymodeKey.Vsrg(4);
            using var store = new SettingsStore(dir, reports.Add);
            var vsrg = new VsrgSettings(reports.Add);
            vsrg.BindTo(store);

            for (int i = 0; i < 10; i++)
                _ = vsrg.GetKeybindMap(km4);

            Assert.That(reports.Count(r => r.Contains("ERR_VSRG_KEYBIND_FALLBACK")), Is.EqualTo(1));

            // Resetting keybinds clears the latch and stops fallback warnings.
            vsrg.ResetKeybinds(km4);
            _ = vsrg.GetKeybindMap(km4);
            Assert.That(reports.Count(r => r.Contains("ERR_VSRG_KEYBIND_FALLBACK")), Is.EqualTo(1));

            // Reloading corrupt data resets the latch and reports once again.
            using var reloadedStore = new SettingsStore(dir, reports.Add);
            vsrg.BindTo(reloadedStore);
            _ = vsrg.GetKeybindMap(km4);
            _ = vsrg.GetKeybindMap(km4);
            Assert.That(reports.Count(r => r.Contains("ERR_VSRG_KEYBIND_FALLBACK")), Is.EqualTo(2));
        }

        [Test]
        public void TheDefaultScratchKeyFollowsTheSideAndAPlayersOwnKeysStay()
        {
            var km = KeymodeKey.Vsrg(8, 1UL);
            var vsrg = new VsrgSettings(reports.Add);
            VsrgLaneBinding Scratch() => vsrg.GetKeybindMap(km).GetBinding(0);

            Assert.That(Scratch(), Is.EqualTo(new VsrgLaneBinding(Key.A, Key.ShiftLeft)));
            vsrg.ScratchSide.Value = ScratchSide.Right;
            Assert.That(Scratch(), Is.EqualTo(new VsrgLaneBinding(Key.Semicolon, Key.ShiftRight)));
            vsrg.SetProfileScratchSide(km, ScratchSide.Left);
            Assert.That(Scratch(), Is.EqualTo(new VsrgLaneBinding(Key.A, Key.ShiftLeft)));

            // One lane changed: the whole map is the player's from then on, the scratch lane included.
            Assert.That(vsrg.TrySetLanePrimary(km, 1, Key.Q, out _), Is.True);
            vsrg.SetProfileScratchSide(km, ScratchSide.Right);
            Assert.That(Scratch(), Is.EqualTo(new VsrgLaneBinding(Key.A, Key.ShiftLeft)));
            Assert.That(vsrg.GetKeybindMap(km).GetBinding(1).PrimaryKey, Is.EqualTo(Key.Q));

            vsrg.ResetKeybinds(km);
            Assert.That(Scratch(), Is.EqualTo(new VsrgLaneBinding(Key.Semicolon, Key.ShiftRight)));
        }

        [TestCase(6)]
        [TestCase(8)]
        [TestCase(16)]
        public void EveryLayoutOfANumberOfLanesGoesByOneRulesetAndKeepsItsOwnControlsAndLook(int lanes)
        {
            var vsrg = new VsrgSettings(_ => { });
            var layouts = KeymodeKey.LayoutsWith(lanes);
            var other = layouts.First(layout => layout != LaneLayouts.UsualLayout(lanes));
            string judge = VsrgRulesetChoice.IdOfJudge(4);

            vsrg.SetProfileActiveRulesetId(other, judge);
            vsrg.SetProfileScrollSpeed(other, 1500);

            foreach (var layout in layouts)
            {
                Assert.That(vsrg.Resolve(layout).ActiveRulesetId, Is.EqualTo(judge), layout.Label);
                Assert.That(vsrg.GetProfile(layout)?.ActiveRulesetId, Is.EqualTo(judge), layout.Label);
                Assert.That(vsrg.HasOverrides(layout), Is.True, layout.Label);
                Assert.That(vsrg.Resolve(layout).ScrollSpeedPxPerSec,
                    Is.EqualTo(layout == other ? 1500 : VsrgSettings.DefaultScrollSpeedPxPerSec), layout.Label);
            }
            Assert.That(vsrg.Resolve(KeymodeKey.Vsrg(4)).ActiveRulesetId, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId));

            vsrg.ResetProfileOverrides(layouts[^1]);

            foreach (var layout in layouts)
                Assert.That(vsrg.Resolve(layout).ActiveRulesetId, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId), layout.Label);
            Assert.That(vsrg.Resolve(other).ScrollSpeedPxPerSec, Is.EqualTo(other == layouts[^1] ? VsrgSettings.DefaultScrollSpeedPxPerSec : 1500));
        }

        [Test]
        public void ARulesetSavedWithAnotherThanTheUsualLayoutIsDroppedAndTheRestOfItStays()
        {
            string judge = VsrgRulesetChoice.IdOfJudge(4);
            File.WriteAllText(SettingsPath, $$"""
                {"modes":{"vsrg":{"profiles":{
                  "8K":{"activeRulesetId":"{{judge}}","scrollSpeedPxPerSec":1500.0},
                  "16K":{"activeRulesetId":"{{judge}}"},
                  "14K+2":{"activeRulesetId":"{{judge}}"}
                } } } }
                """);
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var vsrg = new VsrgSettings(reports.Add);
                vsrg.BindTo(store);

                Assert.That(vsrg.Resolve(KeymodeKey.Vsrg(8)).ActiveRulesetId, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId));
                Assert.That(vsrg.Resolve(KeymodeKey.Vsrg(8)).ScrollSpeedPxPerSec, Is.EqualTo(1500.0));
                Assert.That(vsrg.Resolve(KeymodeKey.Vsrg(16)).ActiveRulesetId, Is.EqualTo(judge), "the one of 14K+2");
                vsrg.Upscroll.Value = true;
                store.Flush();
            }

            var profiles = (JObject)JObject.Parse(File.ReadAllText(SettingsPath))["modes"]!["vsrg"]!["profiles"]!;
            Assert.That(profiles.Properties().Select(profile => profile.Name), Is.EquivalentTo(new[] { "8K", "14K+2" }));
            Assert.That(profiles["8K"]!["activeRulesetId"], Is.Null);
            Assert.That((string?)profiles["14K+2"]!["activeRulesetId"], Is.EqualTo(judge));
        }

        [Test]
        public void AResetLeavesNothingOfALayoutThatHadARulesetOfItsOwnSaved()
        {
            File.WriteAllText(SettingsPath, $$"""
                {"modes":{"vsrg":{"profiles":{"8K":{"activeRulesetId":"{{VsrgRulesetChoice.IdOfJudge(4)}}","upscroll":true} } } } }
                """);
            using (var store = new SettingsStore(dir, reports.Add))
            {
                var vsrg = new VsrgSettings(reports.Add);
                vsrg.BindTo(store);

                vsrg.ResetProfileOverrides(KeymodeKey.Vsrg(8));

                Assert.That(vsrg.ProfileKeys, Is.Empty);
                store.Flush();
            }
            Assert.That(JObject.Parse(File.ReadAllText(SettingsPath))["modes"]!["vsrg"]!["profiles"], Is.Empty);
        }

        [Test]
        public void TakingBackAResetGivesTheRulesetBackToEveryLayoutOfTheLanes()
        {
            var vsrg = new VsrgSettings(_ => { });
            var eight = KeymodeKey.Vsrg(8);
            string judge = VsrgRulesetChoice.IdOfJudge(4);
            vsrg.SetProfileActiveRulesetId(eight, judge);
            vsrg.SetProfileScrollSpeed(eight, 1500);
            var before = vsrg.GetProfile(eight)!;
            vsrg.ResetProfileOverrides(eight);

            vsrg.RestoreProfileOverrides(eight, before);

            Assert.That(vsrg.Resolve(eight).ScrollSpeedPxPerSec, Is.EqualTo(1500));
            Assert.That(KeymodeKey.LayoutsWith(8).Select(layout => vsrg.Resolve(layout).ActiveRulesetId), Is.All.EqualTo(judge));
        }

        [Test]
        public void ResetProfileOverridesKeepsCustomKeybinds()
        {
            var km4 = KeymodeKey.Vsrg(4);
            var vsrg = new VsrgSettings(reports.Add);
            vsrg.SetProfileScrollSpeed(km4, 1400.0);
            Assert.That(vsrg.TrySetLanePrimary(km4, 0, Key.A, out _), Is.True);

            vsrg.ResetProfileOverrides(km4);

            Assert.That(vsrg.HasOverrides(km4), Is.False);
            Assert.That(vsrg.Resolve(km4).ScrollSpeedPxPerSec, Is.EqualTo(900.0));
            Assert.That(vsrg.GetKeybindMap(km4).GetBinding(0).PrimaryKey, Is.EqualTo(Key.A));
        }

        [Test]
        public void ChartLibraryExternalFolderMutatorsPreserveChartFoldersAndUnknownKeys()
        {
            string libJsonPath = Path.Combine(dir, ChartLibrary.SettingsFileName);
            string extA = Path.Combine(dir, "ExternalA");
            string extB = Path.Combine(dir, "ExternalB");
            Directory.CreateDirectory(extA);
            Directory.CreateDirectory(extB);

            File.WriteAllText(libJsonPath, """
            {
              "chartFolders": [ "custom/charts" ],
              "futureFlag": true
            }
            """);

            Assert.That(ChartLibrary.AddExternalFolder(dir, Path.Combine(dir, "DoesNotExist")), Is.False);
            Assert.That(ChartLibrary.AddExternalFolder(dir, extA + Path.DirectorySeparatorChar), Is.True);
            Assert.That(ChartLibrary.AddExternalFolder(dir, extA), Is.False, "duplicate folder is a no-op");
            Assert.That(ChartLibrary.AddExternalFolder(dir, extB), Is.True);
            Assert.That(ChartLibrary.ExternalFolders(dir), Is.EqualTo(new[] { Path.GetFullPath(extA), Path.GetFullPath(extB) }));

            var saved = JObject.Parse(File.ReadAllText(libJsonPath));
            Assert.That(saved["chartFolders"]!.Values<string>().ToList(), Is.EqualTo(new[] { "custom/charts" }));
            Assert.That((bool?)saved["futureFlag"], Is.True);

            Assert.That(ChartLibrary.RemoveExternalFolder(dir, extA + Path.DirectorySeparatorChar), Is.True);
            Assert.That(ChartLibrary.RemoveExternalFolder(dir, extA), Is.False);
            Assert.That(ChartLibrary.ExternalFolders(dir), Is.EqualTo(new[] { Path.GetFullPath(extB) }));

            var afterRemove = JObject.Parse(File.ReadAllText(libJsonPath));
            Assert.That(afterRemove["chartFolders"]!.Values<string>().ToList(), Is.EqualTo(new[] { "custom/charts" }));
            Assert.That((bool?)afterRemove["futureFlag"], Is.True);
            Assert.That(Directory.GetFiles(dir, "*.tmp"), Is.Empty);
        }

        [Test]
        public void EachModeOffersTheSettingsItReads()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var audio = new AudioManager();
            var mode = GameMode.Vsrg;
            var env = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: new VsrgSettings(reports.Add), ActiveMode: () => mode, ActiveKeymode: () => KeymodeKey.Vsrg(7));
            var screen = new SettingsScreen(env, () => { });
            var sidebar = new SettingsSidebar(env, () => { }, (_, _) => { });
            string numbers = Texts.Settings.RhythmTyperNumbers();
            var both = new[]
            {
                Texts.Settings.JudgmentPosition(), Texts.Settings.JudgmentSize(), Texts.Settings.JudgmentNudge(),
                Texts.Settings.BestJudgmentsOff(), Texts.Settings.TopJudgmentShown()
            };
            List<string> Rows() => screen.Settings.Select(s => s.Label).ToList();

            Assert.That(Rows(), Does.Not.Contain(numbers));
            Assert.That(both, Is.SubsetOf(Rows()));
            Assert.That(screen.SectionNames, Does.Not.Contain(Texts.Settings.SectionDifficultyNumbers()));
            Assert.That(sidebar.SectionNames, Does.Not.Contain(Texts.Settings.SectionDifficultyNumbers()));

            // The search finds it only as a setting of the other mode.
            screen.SetQuery(numbers);
            sidebar.SetQuery(numbers);
            Assert.That(sidebar.ResultGroups, Is.Empty);
            Assert.That(screen.OtherModeMatchCount, Is.GreaterThan(0));
            Assert.That(sidebar.OtherModeMatchCount, Is.EqualTo(screen.OtherModeMatchCount));

            mode = GameMode.Typing;
            screen.SetQuery("");
            sidebar.SetQuery("");
            screen.Open();
            sidebar.Open();
            Assert.That(Rows(), Does.Contain(numbers));
            Assert.That(both, Is.SubsetOf(Rows()));
            Assert.That(sidebar.SectionNames, Does.Contain(Texts.Settings.SectionDifficultyNumbers()));
        }

        [Test]
        public void ModeScopedSettingsScreenFiltersSectionsAndReportsCrossModeMatches()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var audio = new AudioManager();
            var vsrg = new VsrgSettings(reports.Add);
            var activeMode = GameMode.Typing;
            var activeKeymode = KeymodeKey.Vsrg(7);
            var folders = new List<string> { Path.Combine(dir, "PacksA", "Songs"), Path.Combine(dir, "PacksB", "Songs") };
            string? removedFolder = null;

            var env = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: vsrg,
                ActiveMode: () => activeMode,
                ActiveKeymode: () => activeKeymode,
                VsrgSkinNames: () => new[] { "OpenRT VSRG" },
                VsrgSkin: () => vsrg.ActiveSkin.Value,
                SelectVsrgSkin: name => vsrg.ActiveSkin.Value = name,
                ExternalFolders: () => folders,
                AddExternalFolder: () => { },
                RemoveExternalFolder: p => removedFolder = p,
                OpenRulesets: () => { });

            var screen = new SettingsScreen(env, () => { });
            var sidebar = new SettingsSidebar(env, () => { }, (_, _) => { });

            Assert.That(screen.SectionNames, Does.Contain(Texts.Settings.SectionTypingKeyboard()));
            Assert.That(screen.SectionNames, Does.Not.Contain(Texts.Settings.SectionLaneModes()));
            Assert.That(screen.SectionNames, Does.Not.Contain(Texts.Settings.SectionLaneKeys()));

            screen.SetQuery("scroll speed");
            Assert.That(screen.OtherModeMatchCount, Is.GreaterThan(0));
            Assert.That(screen.ResultSummary, Does.Contain(Texts.Common.LaneMode()));

            sidebar.SetQuery("scroll speed");
            Assert.That(sidebar.OtherModeMatchCount, Is.GreaterThan(0));
            Assert.That(sidebar.ResultSummary, Does.Contain(Texts.Common.LaneMode()));

            activeMode = GameMode.Vsrg;
            screen.Open();
            sidebar.Open();
            Assert.That(screen.ModeFilter, Is.EqualTo(GameMode.Vsrg));
            Assert.That(screen.SectionNames, Does.Contain(Texts.Settings.SectionLaneModes()));
            Assert.That(screen.SectionNames, Does.Contain(Texts.Settings.SectionLaneKeys()));
            Assert.That(screen.SectionNames, Does.Not.Contain(Texts.Settings.SectionTypingKeyboard()));
            Assert.That(screen.SectionNames, Does.Not.Contain(Texts.Settings.SectionNoteColours()));
            Assert.That(sidebar.SectionNames, Does.Contain(Texts.Settings.SectionLaneModes()));
            Assert.That(sidebar.SectionNames, Does.Not.Contain(Texts.Settings.SectionTypingKeyboard()));

            // Duplicate leaf folder names receive unique labels and wire Remove callback.
            var importRows = screen.Settings.Where(s => s.Section == Texts.Settings.SectionBringOver()).Select(s => s.Label).ToList();
            Assert.That(importRows, Does.Contain(Texts.Settings.NewSongFolder()));
            Assert.That(importRows, Does.Contain("Song folder: Songs"));
            Assert.That(importRows, Does.Contain("Song folder: Songs (2)"));
            screen.SelectSection(Texts.Settings.SectionBringOver());
            for (int i = 0; i < 10 && screen.FocusedRow != "Song folder: Songs"; i++)
                screen.HandleKey(Key.Down, ModifierKeys.None);
            screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(removedFolder, Is.EqualTo(folders[0]));
        }

        [Test]
        public void KeybindsSectionBuildsRowsPerKeymodeEnforcesPolicyAndSupportsDualScratch()
        {
            var skins = new SkinManager(Path.Combine(dir, "Skins"));
            using var audio = new AudioManager();
            var vsrg = new VsrgSettings(reports.Add);
            var env = new SettingsEnvironment(
                skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => true, () => { }, () => { },
                Vsrg: vsrg,
                ActiveMode: () => GameMode.Vsrg,
                ActiveKeymode: () => KeymodeKey.Vsrg(8, 1UL));

            var screen = new SettingsScreen(env, () => { });
            screen.SelectSection(Texts.Settings.SectionLaneKeys());

            var labels7s = screen.Settings.Where(s => s.Section == Texts.Settings.SectionLaneKeys()).Select(s => s.Label).ToList();
            Assert.That(labels7s, Does.Contain(Texts.Settings.ScratchKey()));
            Assert.That(labels7s, Does.Contain(Texts.Settings.ScratchSecondKey()));
            Assert.That(labels7s, Does.Contain("Lane 1"));
            Assert.That(labels7s, Does.Contain("Lane 7"));
            Assert.That(labels7s, Does.Not.Contain("Lane 8"));

            // AltLeft and AltRight are refused by VsrgLaneKeyBindPolicy.
            Assert.That(screen.BeginKeyCapture(Texts.Settings.ScratchKey()), Is.True);
            Assert.That(screen.HandleCapturedKey(Key.AltLeft), Is.False);
            Assert.That(screen.IsCapturingKey, Is.True);
            Assert.That(screen.KeyBindingNote(Texts.Settings.ScratchKey()), Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));
            Assert.That(screen.HandleCapturedKey(Key.AltRight), Is.False);
            Assert.That(screen.KeyBindingNote(Texts.Settings.ScratchKey()), Is.EqualTo(VsrgLaneKeyBindPolicy.DisallowedKeyNote));

            // Primary lane cannot be cleared with Backspace.
            Assert.That(screen.HandleCapturedKey(Key.BackSpace), Is.False);
            Assert.That(screen.IsCapturingKey, Is.True);

            // Duplicate of another lane (S is Lane 1 in 7K+1) is refused.
            Assert.That(screen.HandleCapturedKey(Key.S), Is.False);
            Assert.That(screen.KeyBindingNote(Texts.Settings.ScratchKey()), Is.EqualTo(VsrgLaneKeyBindPolicy.DuplicateLaneNote));

            // Valid unused key binds cleanly.
            Assert.That(screen.HandleCapturedKey(Key.Z), Is.True);
            Assert.That(screen.KeyBindingText(Texts.Settings.ScratchKey()), Is.EqualTo("Z"));
            Assert.That(vsrg.GetKeybindMap(KeymodeKey.Vsrg(8, 1UL)).GetBinding(0).PrimaryKey, Is.EqualTo(Key.Z));

            // Dual-key scratch alternate binds and clears cleanly.
            Assert.That(screen.BeginKeyCapture(Texts.Settings.ScratchSecondKey()), Is.True);
            Assert.That(screen.HandleCapturedKey(Key.X), Is.True);
            Assert.That(screen.KeyBindingText(Texts.Settings.ScratchSecondKey()), Is.EqualTo("X"));
            Assert.That(screen.ClearKeyBinding(Texts.Settings.ScratchSecondKey()), Is.True);
            Assert.That(screen.KeyBindingText(Texts.Settings.ScratchSecondKey()), Is.EqualTo(Texts.Settings.KeyUnbound()));

            // Switching keymode to 4K updates the lane rows dynamically.
            screen.SelectKeymode(KeymodeKey.Vsrg(4));
            var labels4k = screen.Settings.Where(s => s.Section == Texts.Settings.SectionLaneKeys()).Select(s => s.Label).ToList();
            Assert.That(labels4k, Is.EqualTo(new[] { Texts.Settings.KeysKeymode(), "Lane 1", "Lane 2", "Lane 3", "Lane 4", Texts.Settings.LaneKeysReset() }));
            Assert.That(screen.KeyBindingText("Lane 1"), Is.EqualTo("D"));
        }

        [Test]
        public void ClearRulesetReferencesResetsSharedDefaultsAndNonActiveKeymodeOverrides()
        {
            var vsrg = new VsrgSettings(reports.Add);
            var km4 = KeymodeKey.Vsrg(4);
            var km7 = KeymodeKey.Vsrg(7);
            var km8 = KeymodeKey.Vsrg(8, 1UL);
            const string customId = "custom-stale-id";
            const string otherId = "custom-kept-id";

            vsrg.ActiveRulesetId.Value = customId;
            vsrg.TypingActiveRulesetId.Value = customId;
            vsrg.SetProfileActiveRulesetId(km4, customId);
            vsrg.SetProfileScrollSpeed(km7, 1100.0);
            vsrg.SetProfileActiveRulesetId(km7, customId);
            vsrg.SetProfileActiveRulesetId(km8, otherId);

            int notifications = 0;
            vsrg.Changed += () => notifications++;

            Assert.That(vsrg.ClearRulesetReferences(customId), Is.True);
            Assert.That(notifications, Is.GreaterThan(0));
            Assert.That(vsrg.ActiveRulesetId.Value, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId));
            Assert.That(vsrg.TypingActiveRulesetId.Value, Is.EqualTo(VsrgSettings.DefaultTypingActiveRulesetId));
            Assert.That(vsrg.GetProfile(km4), Is.Null, "empty 4K profile should be pruned after clearing its only override");
            Assert.That(vsrg.GetProfile(km7)?.ActiveRulesetId, Is.Null);
            Assert.That(vsrg.GetProfile(km7)?.ScrollSpeedPxPerSec, Is.EqualTo(1100.0), "other overrides on 7K must survive");
            Assert.That(vsrg.Resolve(km4).ActiveRulesetId, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId));
            Assert.That(vsrg.Resolve(km7).ActiveRulesetId, Is.EqualTo(VsrgSettings.DefaultActiveRulesetId));
            Assert.That(vsrg.Resolve(km8).ActiveRulesetId, Is.EqualTo(otherId), "unrelated custom ruleset on 7K+1 stays intact");

            // Deleting via RulesetManagerScreen triggers OnDeleted even when the active mode/keymode differs.
            var lib = new RulesetLibrary(dir);
            var cloned = lib.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Temporary Custom");
            vsrg.SetProfileActiveRulesetId(km4, cloned.Id);
            string? deletedCallbackId = null;
            var manager = new RulesetManagerScreen(new RulesetManagerEnvironment(
                lib,
                () => GameMode.Typing,
                mode => mode == GameMode.Vsrg ? vsrg.Resolve(km7).ActiveRulesetId : vsrg.TypingActiveRulesetId.Value,
                (_, _) => { },
                () => false,
                (_, _) => { },
                OnDeleted: id =>
                {
                    deletedCallbackId = id;
                    vsrg.ClearRulesetReferences(id);
                }), () => { });
            manager.Open(RulesetModeFilter.All);
            Assert.That(manager.SelectById(cloned.Id), Is.True);
            Assert.That(manager.RequestDeleteSelected(), Is.True);
            Assert.That(manager.ConfirmDelete(), Is.True);
            Assert.That(deletedCallbackId, Is.EqualTo(cloned.Id));
            Assert.That(vsrg.GetProfile(km4), Is.Null);
            Assert.That(vsrg.ClearRulesetReferences(cloned.Id), Is.False);
        }
    }
}
