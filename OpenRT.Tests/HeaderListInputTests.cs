using System.IO;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The two lists song select's header opens, the rules and the modes without a tab, and what acts while one is open.</summary>
    [TestFixture]
    public class HeaderListInputTests
    {
        private static readonly RectangleF RulesButton = new(1200f, 16f, 160f, 32f);
        private static readonly RectangleF MoreButton = new(700f, 16f, 70f, 32f);
        private static readonly RectangleF ModsButton = new(1400f, 16f, 100f, 32f);
        private static readonly RectangleF ChosenRow = new(900f, 400f, 800f, 72f);

        private ScreenRig rig = null!;
        private int started;

        [SetUp]
        public void SetUp()
        {
            rig = new ScreenRig();
            started = 0;
            rig.Charts.PopulateBeatmaps(rig.Sets);
            var item = rig.Charts.Items[0];
            rig.Set("currentDifficulty", item.Difficulty);
            rig.Charts.OnStartGame += (_, _) => started++;
            rig.ShowSongSelectControls(new[]
            {
                new SongSelectHit(SongSelectHit.RulesetAction, -1, RulesButton),
                new SongSelectHit(SongSelectHit.ModeMoreAction, -1, MoreButton),
                new SongSelectHit(SongSelectHit.ModsAction, -1, ModsButton),
                new SongSelectHit(SongSelectHit.RowAction, 0, ChosenRow)
            }, new ChartListItem[] { item });
        }

        [TearDown]
        public void TearDown() => rig?.Dispose();

        private bool ListOpen => rig.Get<bool>("rulesetMenuOpen") || rig.SongSelect.IsModeMenuOpen;

        [TestCase("rules", "chosen song")]
        [TestCase("rules", "mods")]
        [TestCase("modes", "chosen song")]
        [TestCase("modes", "mods")]
        public void APressBesideAnOpenListOnlyClosesIt(string list, string beside)
        {
            rig.Click(list == "rules" ? RulesButton : MoreButton);
            Assert.That(ListOpen, Is.True);
            var target = beside == "mods" ? ModsButton : ChosenRow;

            rig.Click(target);

            Assert.That((ListOpen, started, rig.Mods.IsOpen), Is.EqualTo((false, 0, false)));

            // With the list gone the same press does what it points at.
            rig.Click(target);

            Assert.That((started, rig.Mods.IsOpen), Is.EqualTo(beside == "mods" ? (0, true) : (1, false)));
        }

        private static RectangleF RailButton(RailDestination destination, MenuRailStyle style) =>
            MenuRail.EntryRect(MenuRail.IndexOf(destination), style, 1080f);

        private bool ProfileOpen => rig.Get<ProfileScreen>("profileScreen").IsOpen;

        [Test]
        public void APressOnTheMenuRailOnlyClosesTheOpenList([Values("rules", "modes")] string list, [Values] bool overThePanel)
        {
            var profile = RailButton(RailDestination.Profile, rig.Skins.MenuRail.Value);
            // Without the panel the rail's buttons are song select's own; beside it the panel passes the press on.
            if (overThePanel) rig.Press(Key.O, ModifierKeys.Control);
            rig.ShowSongSelectControls(new[]
            {
                new SongSelectHit(SongSelectHit.RulesetAction, -1, RulesButton),
                new SongSelectHit(SongSelectHit.ModeMoreAction, -1, MoreButton),
                new SongSelectHit(SongSelectHit.RailAction, MenuRail.IndexOf(RailDestination.Profile), profile)
            }, System.Array.Empty<ChartListItem>());
            rig.Click(list == "rules" ? RulesButton : MoreButton);
            Assert.That(ListOpen, Is.True);

            rig.Click(profile);

            Assert.That((ListOpen, ProfileOpen, rig.PanelOpen), Is.EqualTo((false, false, overThePanel)));

            rig.Click(profile);

            Assert.That((ProfileOpen, rig.PanelOpen), Is.EqualTo((true, false)));
        }

        // The page covers song select, so a list left open under it could not be seen and would take the first press.
        [TestCase("rules")]
        [TestCase("modes")]
        public void ADroppedFileLeavesNoListUnderThePageItOpens(string list)
        {
            string file = Path.Combine(rig.Root, "exported.json");
            File.WriteAllText(file, """{ "version": 1, "exportDate": "2030-01-02T03:04:05.000Z", "audio": { "masterVolume": 37 } }""");
            rig.Click(list == "rules" ? RulesButton : MoreButton);
            Assert.That(ListOpen, Is.True);

            rig.Drop(file);
            Assert.That((rig.PageOpen, ListOpen), Is.EqualTo((true, false)));

            rig.Click(RailButton(RailDestination.Profile, rig.Skins.MenuRail.Value));

            Assert.That((ProfileOpen, rig.PageOpen), Is.EqualTo((true, false)));
        }

        [TestCase("rules")]
        [TestCase("modes")]
        public void TheButtonThatOpenedAListClosesItAgain(string list)
        {
            var button = list == "rules" ? RulesButton : MoreButton;
            rig.Click(button);

            rig.Click(button);

            Assert.That(ListOpen, Is.False);
        }

        [TestCase("rules")]
        [TestCase("modes")]
        public void TheModsKeyClosesTheOpenListAsItOpensTheMods(string list)
        {
            rig.Click(list == "rules" ? RulesButton : MoreButton);
            Assert.That(ListOpen, Is.True);

            rig.Press(Key.F1);

            Assert.That((rig.Mods.IsOpen, ListOpen), Is.EqualTo((true, false)));
        }
    }
}
