using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Mods;
using OpenRT.Localization;
using OpenRT.Tests.Localization;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ModManagerTests
    {
        private static readonly string[] SelectableIds =
        {
            "autoplay", "od-override"
        };

        [Test]
        public void TestDefaultModRegistration()
        {
            var manager = new ModManager();
            var all = manager.GetAllMods();

            Assert.That(all.Select(m => m.Id), Is.EquivalentTo(SelectableIds));
            Assert.That(manager.IsModActive("autoplay"), Is.False);
        }

        [Test]
        public void TestSpeedModsAreNotRegisteredInAnyMode()
        {
            var manager = new ModManager();
            string[] retiredSpeedIds = { "half-time", "daycore", "double-time", "nightcore", "ht", "dc", "dt", "nc" };

            foreach (var mode in new[] { OpenRT.Beatmaps.GameMode.Typing, OpenRT.Beatmaps.GameMode.Vsrg })
            {
                manager.ActiveMode = mode;
                var listedIds = manager.GetAllMods().Select(m => m.Id).ToList();
                foreach (string id in retiredSpeedIds)
                {
                    Assert.That(listedIds, Does.Not.Contain(id));
                    Assert.That(manager.ToggleMod(id), Is.False);
                    Assert.That(manager.IsModActive(id), Is.False);
                }
            }
        }

        [Test]
        public void TestEveryCategoryHasExpectedMods()
        {
            var manager = new ModManager();

            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyReduction), Is.Empty);
            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyIncrease), Is.Empty);
            Assert.That(manager.GetModsByCategory(ModCategory.Special).Select(m => m.Id), Is.EqualTo(new[] { "autoplay", OdOverrideMod.Id }));
            Assert.That(manager.GetModsByCategory(ModCategory.Special).Select(m => ModWords.ShortNameOf(m.Id)),
                Is.EqualTo(new[] { Texts.Mods.AutomaticPlayBadge(), Texts.Mods.FixedDifficultyBadge() }));

            manager.ActiveMode = OpenRT.Beatmaps.GameMode.Vsrg;
            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyReduction).Select(m => m.Id),
                Is.EqualTo(new[] { VsrgModIds.NoLongNotes, VsrgModIds.NoMines }));
            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyReduction).Select(m => ModWords.ShortNameOf(m.Id)),
                Is.EqualTo(new[] { Texts.Mods.TapsOnlyBadge(), Texts.Mods.MineFreeBadge() }));
            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyIncrease), Is.Empty);
            Assert.That(manager.GetModsByCategory(ModCategory.Special).Select(m => m.Id),
                Is.EqualTo(new[] { "autoplay", VsrgModIds.Mirror, VsrgModIds.Random }));
            Assert.That(manager.GetModsByCategory(ModCategory.Special).Select(m => ModWords.ShortNameOf(m.Id)),
                Is.EqualTo(new[] { Texts.Mods.AutomaticPlayBadge(), Texts.Mods.ReversedLanesBadge(), Texts.Mods.MixedLanesBadge() }));
        }

        [Test]
        public void TestModToggleAndIncompatibility()
        {
            var manager = new ModManager { ActiveMode = OpenRT.Beatmaps.GameMode.Vsrg };

            manager.ToggleMod(VsrgModIds.Mirror);
            Assert.That(manager.IsModActive(VsrgModIds.Mirror), Is.True);

            // Toggling Random should deactivate Mirror
            manager.ToggleMod(VsrgModIds.Random);
            Assert.That(manager.IsModActive(VsrgModIds.Random), Is.True);
            Assert.That(manager.IsModActive(VsrgModIds.Mirror), Is.False);
        }

        [TestCase("easy")]
        [TestCase("hard-rock")]
        [TestCase("half-time")]
        [TestCase("daycore")]
        [TestCase("double-time")]
        [TestCase("nightcore")]
        public void TestRemovedModsAreNotRegistered(string id)
        {
            var manager = new ModManager();

            Assert.That(manager.ToggleMod(id), Is.False);
            Assert.That(manager.GetActiveMods(), Is.Empty);
        }

        [Test]
        public void TestCompatibleModsStack()
        {
            var manager = new ModManager { ActiveMode = OpenRT.Beatmaps.GameMode.Vsrg };

            manager.ToggleMod(VsrgModIds.Mirror);
            manager.ToggleMod("autoplay");

            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EquivalentTo(new[] { VsrgModIds.Mirror, "autoplay" }));

            manager.ClearMods();
            Assert.That(manager.GetActiveMods().Count, Is.EqualTo(0));
        }

        [Test]
        public void TestOdOverrideIsOffByDefault()
        {
            var manager = new ModManager { OfficialMode = true };

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.False);
            Assert.That(manager.OdOverride, Is.Null);

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.True);
            Assert.That(manager.OdOverride, Is.EqualTo(OdOverrideMod.DefaultValue));
        }

        [Test]
        public void TestFirstEnableTakesTheSelectedChartsOd()
        {
            var manager = new ModManager { OfficialMode = true, ChartOd = () => 7.3 };

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.OdOverride, Is.EqualTo(7.3));
            Assert.That(manager.OdValue, Is.EqualTo(7.3));
        }

        [Test]
        public void TestFirstEnableRoundsAndClampsTheChartsOd()
        {
            var high = new ModManager { OfficialMode = true, ChartOd = () => 12.34 };
            high.ToggleMod(OdOverrideMod.Id);
            Assert.That(high.OdOverride, Is.EqualTo(11.0));

            var odd = new ModManager { OfficialMode = true, ChartOd = () => 6.66 };
            odd.ToggleMod(OdOverrideMod.Id);
            Assert.That(odd.OdOverride, Is.EqualTo(6.7));
        }

        [Test]
        public void TestWithNoSelectedChartTheFieldStartsAtTheDefault()
        {
            var manager = new ModManager { OfficialMode = true, ChartOd = () => null };

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.OdOverride, Is.EqualTo(OdOverrideMod.DefaultValue));
        }

        [Test]
        public void TestLaterEnablesKeepTheValueThePlayerLeftAndNotTheChartsOd()
        {
            double chartOd = 4.0;
            var manager = new ModManager { OfficialMode = true, ChartOd = () => chartOd };
            manager.ToggleMod(OdOverrideMod.Id);
            manager.SetOd(9.5);
            manager.ToggleMod(OdOverrideMod.Id);
            chartOd = 2.0;

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.OdOverride, Is.EqualTo(9.5));
        }

        [Test]
        public void TestAValueSetBeforeTheFirstEnableIsNotReplacedByTheChartsOd()
        {
            var manager = new ModManager { OfficialMode = true, ChartOd = () => 3.0 };
            manager.SetOd(8.0);

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.OdOverride, Is.EqualTo(8.0));
        }

        [TestCase(-3.0, 0.0)]
        [TestCase(0.04, 0.0)]
        [TestCase(8.25, 8.3)]
        [TestCase(10.94, 10.9)]
        [TestCase(11.0, 11.0)]
        [TestCase(40.0, 11.0)]
        [TestCase(double.NaN, OdOverrideMod.DefaultValue)]
        public void TestTheValueIsClampedToZeroToElevenInTenths(double raw, double expected)
        {
            var manager = new ModManager { OfficialMode = true };
            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.SetOd(raw), Is.EqualTo(expected));
            Assert.That(manager.OdOverride, Is.EqualTo(expected));
        }

        [Test]
        public void TestChangingTheValueRaisesTheModsChangedEventOnlyWhileTheModIsOn()
        {
            var manager = new ModManager { OfficialMode = true };
            int changes = 0;
            manager.OnModsChanged += () => changes++;

            manager.SetOd(6.0);
            Assert.That(changes, Is.EqualTo(0), "off: nothing shown depends on the value");

            manager.ToggleMod(OdOverrideMod.Id);
            Assert.That(changes, Is.EqualTo(1));

            manager.SetOd(7.0);
            Assert.That(changes, Is.EqualTo(2));

            manager.SetOd(7.0);
            Assert.That(changes, Is.EqualTo(2), "the same value changes nothing");
        }

        [Test]
        public void TestRhythmRatingModeMakesTheOverrideInertAndHidesItsChip()
        {
            var manager = new ModManager { OfficialMode = true };
            manager.ToggleMod(OdOverrideMod.Id);
            manager.SetOd(8.5);
            manager.ToggleMod("autoplay");

            manager.OfficialMode = false;

            Assert.That(manager.OdOverride, Is.Null);
            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EqualTo(new[] { "autoplay" }));

            manager.OfficialMode = true;

            Assert.That(manager.OdOverride, Is.EqualTo(8.5), "switching back restores it");
            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EquivalentTo(new[] { "autoplay", "od-override" }));
        }

        [Test]
        public void TestSwitchingTheRatingModeRaisesTheModsChangedEvent()
        {
            var manager = new ModManager();
            int changes = 0;
            manager.OnModsChanged += () => changes++;

            manager.OfficialMode = true;
            manager.OfficialMode = true;
            manager.OfficialMode = false;

            Assert.That(changes, Is.EqualTo(2));
        }

        [Test]
        public void TestTheChipShowsTheValueOnlyWhileTheModIsOn()
        {
            var manager = new ModManager { OfficialMode = true };
            var mod = manager.GetAllMods().Single(m => m.Id == OdOverrideMod.Id);

            Assert.That(ModWords.ChipOf(manager, mod), Is.EqualTo(Texts.Mods.FixedDifficultyBadge()));

            manager.SetOd(8.5);
            manager.ToggleMod(OdOverrideMod.Id);
            Assert.That(ModWords.ChipOf(manager, mod), Is.EqualTo(Texts.Common.OdValue("8.5")));

            manager.SetOd(10);
            Assert.That(ModWords.ChipOf(manager, mod), Is.EqualTo(Texts.Common.OdValue("10.0")));
            Assert.That(ModWords.ChipOf(manager, manager.GetAllMods().Single(m => m.Id == "autoplay")), Is.EqualTo(Texts.Mods.AutomaticPlayBadge()));
        }

        [Test]
        public void TestModWordsResolvesNamesBadgesAndDescriptionsForEveryRegisteredMod()
        {
            var manager = new ModManager();
            var ids = manager.GetModsForMode(OpenRT.Beatmaps.GameMode.Typing)
                .Concat(manager.GetModsForMode(OpenRT.Beatmaps.GameMode.Vsrg))
                .Select(m => m.Id)
                .Distinct()
                .ToList();

            foreach (string id in ids)
            {
                Assert.That(ModWords.NameOf(id), Is.Not.Empty, id);
                Assert.That(ModWords.ShortNameOf(id), Is.Not.Empty, id);
                Assert.That(ModWords.DescriptionOf(id), Is.Not.Empty, id);
            }

            Assert.That(ModWords.NameOf("unknown-mod"), Is.Empty);
            Assert.That(ModWords.ShortNameOf("unknown-mod"), Is.Empty);
            Assert.That(ModWords.DescriptionOf("unknown-mod"), Is.Empty);
        }

        [Test]
        public void TestModWordsFollowsLanguageChangesDynamically()
        {
            var manager = new ModManager { OfficialMode = true };
            manager.SetOd(8.5);
            manager.ToggleMod(OdOverrideMod.Id);
            var odMod = manager.GetAllMods().Single(m => m.Id == OdOverrideMod.Id);
            var autoMod = manager.GetAllMods().Single(m => m.Id == "autoplay");

            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-automatic-play = Bot Mode\n" +
                "common-od-value = Diff { $od }\n" +
                "common-speed-factor = { $speed }×\n");
            folder.Write("en", "mods",
                "mods-automatic-play-badge = BM\n" +
                "mods-automatic-play-tip = Plays automatically\n");
            using var used = TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

            Assert.Multiple(() =>
            {
                Assert.That(ModWords.NameOf(autoMod.Id), Is.EqualTo("Bot Mode"));
                Assert.That(ModWords.ShortNameOf(autoMod.Id), Is.EqualTo("BM"));
                Assert.That(ModWords.DescriptionOf(autoMod.Id), Is.EqualTo("Plays automatically"));
                Assert.That(ModWords.ChipOf(manager, autoMod), Is.EqualTo("BM"));
                Assert.That(ModWords.OdChip(8.5), Is.EqualTo("Diff 8.5"));
                Assert.That(ModWords.ChipOf(manager, odMod), Is.EqualTo("Diff 8.5"));
                Assert.That(ModWords.FormatSpeed(1250), Is.EqualTo("1.25×"));
                Assert.That(ModWords.FormatSpeed(1.25), Is.EqualTo("1.25×"));
            });
        }

        [Test]
        public void TestOdOverrideNormalizeMatchesUiNumberRangeAcrossSweep()
        {
            var range = new OpenRT.UI.Kit.NumberRange(OdOverrideMod.Min, OdOverrideMod.Max, OdOverrideMod.Step);
            double[] probes =
            {
                double.NegativeInfinity, -10.0, -0.05, 0.0, 0.04, 0.05, 0.15, 0.25, 0.35, 0.45,
                4.95, 5.0, 6.66, 8.25, 9.95, 10.94, 10.95, 11.0, 11.05, 99.0, double.PositiveInfinity
            };

            foreach (double value in probes)
                Assert.That(OdOverrideMod.Normalize(value), Is.EqualTo(range.Normalize(value)), $"value={value}");
        }

        [Test]
        public void TestEnablingByImportDoesNotTouchOtherMods()
        {
            var manager = new ModManager { OfficialMode = false };
            manager.ToggleMod("autoplay");

            manager.SetOd(6.0);
            manager.SetOdEnabled(true);

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.True);
            Assert.That(manager.IsModActive("autoplay"), Is.True);
            Assert.That(manager.OdOverride, Is.Null, "inert until the official mode is on");

            manager.SetOdEnabled(false);
            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.False);
        }

        [Test]
        public void TestDeselectAllTurnsTheOverrideOffAndKeepsItsValue()
        {
            var manager = new ModManager { OfficialMode = true };
            manager.SetOd(9.0);
            manager.ToggleMod(OdOverrideMod.Id);

            manager.ClearMods();

            Assert.That(manager.OdOverride, Is.Null);
            Assert.That(manager.OdValue, Is.EqualTo(9.0));
        }

        [Test]
        public void TestTheSelectedFlagFollowsToggleClearAndImportInEitherRatingMode()
        {
            var manager = new ModManager();
            Assert.That(manager.OdOverrideSelected, Is.False);

            manager.ToggleMod(OdOverrideMod.Id);
            Assert.That(manager.OdOverrideSelected, Is.True, "selected in Rhythm Rating mode too, though inert");

            manager.OfficialMode = true;
            Assert.That(manager.OdOverrideSelected, Is.True);

            manager.ToggleMod("autoplay");
            Assert.That(manager.OdOverrideSelected, Is.True, "another mod does not clear it");

            manager.ClearMods();
            Assert.That(manager.OdOverrideSelected, Is.False);

            manager.SetOdEnabled(true);
            Assert.That(manager.OdOverrideSelected, Is.True, "an import turns it on");

            manager.SetOdEnabled(false);
            Assert.That(manager.OdOverrideSelected, Is.False);
        }

        [Test]
        public void TestTheSelectedFlagIsAlreadyCurrentWhenTheChangeEventRuns()
        {
            var manager = new ModManager();
            var seen = new System.Collections.Generic.List<bool>();
            manager.OnModsChanged += () => seen.Add(manager.OdOverrideSelected);

            manager.ToggleMod(OdOverrideMod.Id);
            manager.ClearMods();

            Assert.That(seen, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void TestDeselectAllInALaneModeLeavesTheOdOverrideOfTheTypingMode()
        {
            var manager = new ModManager { OfficialMode = true };
            manager.ToggleMod("od-override");
            manager.SetOd(3.5);
            manager.ActiveMode = OpenRT.Beatmaps.GameMode.Vsrg;
            int changes = 0;
            manager.OnModsChanged += () => changes++;

            manager.ClearMods();
            Assert.That(changes, Is.EqualTo(0), "nothing the lane mode may deselect was on");

            manager.ToggleMod("mirror");
            changes = 0;
            manager.ClearMods();
            Assert.That((manager.IsModActive("mirror"), manager.OdOverrideSelected, changes), Is.EqualTo((false, true, 1)));

            manager.ActiveMode = OpenRT.Beatmaps.GameMode.Typing;
            Assert.That(manager.OdOverride, Is.EqualTo(3.5));

            manager.ClearMods();
            Assert.That((manager.IsModActive("od-override"), manager.OdOverrideSelected), Is.EqualTo((false, false)));
        }

        [TestCase("hidden")]
        [TestCase("mirror")]
        [TestCase("no-fail")]
        [TestCase("sudden-death")]
        [TestCase("perfect")]
        [TestCase("not-a-mod")]
        public void TestUnknownModIdsAreIgnored(string id)
        {
            var manager = new ModManager();
            int changes = 0;
            manager.OnModsChanged += () => changes++;

            Assert.That(manager.ToggleMod(id), Is.False);

            Assert.That(manager.IsModActive(id), Is.False);
            Assert.That(manager.GetActiveMods().Count, Is.EqualTo(0));
            Assert.That(changes, Is.EqualTo(0));
        }

        [TestCase(0, 500)]
        [TestCase(499, 500)]
        [TestCase(500, 500)]
        [TestCase(524, 500)]
        [TestCase(525, 550)]
        [TestCase(1000, 1000)]
        [TestCase(1150, 1150)]
        [TestCase(1975, 2000)]
        [TestCase(2000, 2000)]
        [TestCase(3000, 2000)]
        public void TestPlaybackSpeedClampsAndSnapsPermilleToFiftyStepGrid(int raw, int expected)
        {
            Assert.That(PlaybackSpeed.NormalizePermille(raw), Is.EqualTo(expected));
        }

        [Test]
        public void TestPlaybackSpeedSteppingAndBounds()
        {
            Assert.That(PlaybackSpeed.DefaultPermille, Is.EqualTo(1000));
            Assert.That(PlaybackSpeed.StepCount, Is.EqualTo(31));
            Assert.That(PlaybackSpeed.DefaultPreservePitch, Is.True);

            Assert.That(PlaybackSpeed.StepPermilleBy(1000, 3), Is.EqualTo(1150));
            Assert.That(PlaybackSpeed.StepPermilleBy(1000, -5), Is.EqualTo(750));
            Assert.That(PlaybackSpeed.StepPermilleBy(500, -10), Is.EqualTo(500));
            Assert.That(PlaybackSpeed.StepPermilleBy(2000, 10), Is.EqualTo(2000));
            Assert.That(PlaybackSpeed.StepPermilleBy(1000, int.MaxValue), Is.EqualTo(2000));
            Assert.That(PlaybackSpeed.StepPermilleBy(1000, int.MinValue), Is.EqualTo(500));
        }

        [TestCase(500, "0.50", "0.50x")]
        [TestCase(750, "0.75", "0.75x")]
        [TestCase(1000, "1.00", "1.00x")]
        [TestCase(1150, "1.15", "1.15x")]
        [TestCase(1500, "1.50", "1.50x")]
        [TestCase(2000, "2.00", "2.00x")]
        public void TestPlaybackSpeedUsesCanonicalTwoDecimalFormat(int permille, string expectedNumber, string expected)
        {
            Assert.That(PlaybackSpeed.FormatNumber(permille), Is.EqualTo(expectedNumber));
            Assert.That(PlaybackSpeed.FormatNumber(PlaybackSpeed.ToRate(permille)), Is.EqualTo(expectedNumber));
            Assert.That(ModWords.FormatSpeed(permille), Is.EqualTo(expected));
            Assert.That(ModWords.FormatSpeed(PlaybackSpeed.ToRate(permille)), Is.EqualTo(expected));
        }

        [Test]
        public void TestPlaybackSpeedIdentifiesAndStripsRetiredSpeedModNames()
        {
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("DT", out int dt) && dt == 1500, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("double-time", out int dtFull) && dtFull == 1500, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("NC", out int nc) && nc == 1500, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("nightcore", out int ncFull) && ncFull == 1500, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("HT", out int ht) && ht == 750, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("half_time", out int htFull) && htFull == 750, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("DC", out int dc) && dc == 750, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("Daycore", out int dcFull) && dcFull == 750, Is.True);
            Assert.That(PlaybackSpeed.TrySpeedPermilleFromModName("mirror", out _), Is.False);

            Assert.That(
                PlaybackSpeed.StripSpeedMods(new[] { "DT", "mirror", "half-time", "od-override=8.5", "NC", "DC", "no-ln" }),
                Is.EqualTo(new[] { "mirror", "od-override=8.5", "no-ln" }));
            Assert.That(
                PlaybackSpeed.StripSpeedModsCsv("double-time, mirror, HT, no-mines, NC"),
                Is.EqualTo("mirror,no-mines"));
        }
    }
}
