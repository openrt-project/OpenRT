using System.Linq;
using NUnit.Framework;
using OpenRT.Gameplay.Mods;

namespace OpenRT.Tests
{
    [TestFixture]
    public class ModManagerTests
    {
        private static readonly string[] SelectableIds =
        {
            "half-time", "daycore", "double-time", "nightcore", "autoplay", "od-override"
        };

        [Test]
        public void TestDefaultModRegistration()
        {
            var manager = new ModManager();
            var all = manager.GetAllMods();

            Assert.That(all.Select(m => m.Id), Is.EquivalentTo(SelectableIds));
            Assert.That(manager.IsModActive("double-time"), Is.False);
            Assert.That(manager.IsModActive("autoplay"), Is.False);
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(1.0).Within(0.001));
            Assert.That(manager.PreservesPitch(), Is.True);
        }

        [Test]
        public void TestEveryCategoryHasMods()
        {
            var manager = new ModManager();

            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyReduction).Select(m => m.ShortName), Is.EqualTo(new[] { Texts.Mods.SlowerSpeedBadge(), Texts.Mods.SlowerLowerPitchBadge() }));
            Assert.That(manager.GetModsByCategory(ModCategory.DifficultyIncrease).Select(m => m.ShortName), Is.EqualTo(new[] { Texts.Mods.FasterSpeedBadge(), Texts.Mods.FasterHigherPitchBadge() }));
            Assert.That(manager.GetModsByCategory(ModCategory.Special).Select(m => m.ShortName), Is.EqualTo(new[] { Texts.Mods.AutomaticPlayBadge(), Texts.Mods.FixedDifficultyBadge() }));
        }

        [Test]
        public void TestModToggleAndIncompatibility()
        {
            var manager = new ModManager();

            manager.ToggleMod("double-time");
            Assert.That(manager.IsModActive("double-time"), Is.True);
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(1.5).Within(0.001));

            // Toggling Half Time should deactivate Double Time
            manager.ToggleMod("half-time");
            Assert.That(manager.IsModActive("half-time"), Is.True);
            Assert.That(manager.IsModActive("double-time"), Is.False);
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(0.75).Within(0.001));
        }

        [Test]
        public void TestPitchFollowsTheSpeedMod()
        {
            var manager = new ModManager();

            manager.ToggleMod("nightcore");
            Assert.That(manager.PreservesPitch(), Is.False);
            manager.ToggleMod("double-time");
            Assert.That(manager.PreservesPitch(), Is.True);
            manager.ToggleMod("daycore");
            Assert.That(manager.PreservesPitch(), Is.False);
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(0.75).Within(0.001));
        }

        [TestCase("easy")]
        [TestCase("hard-rock")]
        public void TestRemovedDifficultyModsAreNotRegistered(string id)
        {
            var manager = new ModManager();

            Assert.That(manager.ToggleMod(id), Is.False);
            Assert.That(manager.GetActiveMods(), Is.Empty);
        }

        [Test]
        public void TestCompatibleModsStack()
        {
            var manager = new ModManager();

            manager.ToggleMod("double-time");
            manager.ToggleMod("autoplay");

            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EquivalentTo(new[] { "double-time", "autoplay" }));

            manager.ClearMods();
            Assert.That(manager.GetActiveMods().Count, Is.EqualTo(0));
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(1.0).Within(0.001));
        }

        [Test]
        public void TestOdOverrideIsOffByDefaultAndHasNoEffectOnSpeed()
        {
            var manager = new ModManager { OfficialMode = true };

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.False);
            Assert.That(manager.OdOverride, Is.Null);

            manager.ToggleMod(OdOverrideMod.Id);

            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(1.0));
            Assert.That(manager.PreservesPitch(), Is.True);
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
            manager.ToggleMod("double-time");

            manager.OfficialMode = false;

            Assert.That(manager.OdOverride, Is.Null);
            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EqualTo(new[] { "double-time" }));
            Assert.That(manager.GetPlaybackRate(), Is.EqualTo(1.5), "speed mods still apply");

            manager.OfficialMode = true;

            Assert.That(manager.OdOverride, Is.EqualTo(8.5), "switching back restores it");
            Assert.That(manager.GetActiveMods().Select(m => m.Id), Is.EquivalentTo(new[] { "double-time", "od-override" }));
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

            Assert.That(manager.ChipOf(mod), Is.EqualTo(Texts.Mods.FixedDifficultyBadge()));

            manager.SetOd(8.5);
            manager.ToggleMod(OdOverrideMod.Id);
            Assert.That(manager.ChipOf(mod), Is.EqualTo(Texts.Common.OdValue("8.5")));

            manager.SetOd(10);
            Assert.That(manager.ChipOf(mod), Is.EqualTo(Texts.Common.OdValue("10.0")));
            Assert.That(manager.ChipOf(manager.GetAllMods().Single(m => m.Id == "double-time")), Is.EqualTo(Texts.Mods.FasterSpeedBadge()));
        }

        [Test]
        public void TestEnablingByImportDoesNotTouchTheSpeedMods()
        {
            var manager = new ModManager { OfficialMode = false };
            manager.ToggleMod("nightcore");

            manager.SetOd(6.0);
            manager.SetOdEnabled(true);

            Assert.That(manager.IsModActive(OdOverrideMod.Id), Is.True);
            Assert.That(manager.IsModActive("nightcore"), Is.True);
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

            manager.ToggleMod("double-time");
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
    }
}
