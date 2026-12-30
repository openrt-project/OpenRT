using System.Numerics;
using System.Reflection;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Bindables;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Localization;
using OpenRT.Threading;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    /// <summary>
    /// The screens of a play drawn again after the words change: the new ones show, also those of data that was loaded or
    /// built before.
    /// </summary>
    [TestFixture]
    public class PlayScreensTextsTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            UiPainter.Audit = null;
            canvas?.Dispose();
            canvas = null;
        }

        private static PreviewChart Chart => UiCapture.BuildVsrgSampleCharts()[0];

        private static Func<PreviewChart, UiSkin> Theme => PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });

        private static List<string> Drawn(string name, Action<OpenRT.Graphics.VeldridRenderer> draw) =>
            canvas!.DrawAndRecord(name, draw).Texts.Select(t => t.Text).ToList();

        // The words the game has, with those of the given files in their place.
        private static IDisposable Words(TextFolder folder) =>
            TextStore.Use(TextSet.Read(folder.Path, TextSet.English, _ => { }, FluentFiles.ReadBuiltIn()));

        [Test]
        public void TheResultsOfASavedPlayAreWordedAsTheyAreDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var record = new PlayRecord
            {
                ReplayPath = "Replays/2026-07/play.ortr",
                PlayedAtUtc = "2026-07-15T11:50:00Z",
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                RulesVersion = TickJudge.OpenRtRulesVersion,
                Grade = "A",
                Score = 7_500_000,
                Accuracy = 94.2,
                MaxCombo = 412,
                Perfect = 90,
                JudgeLevel = 7,
                RatePermille = 1500,
                Mods = "hidden"
            };
            var result = Game.BuildPastPlayResult(record, preferR7: false, canExport: true,
                new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));
            List<string> Draw() => Drawn("play-results-words", r =>
                PreviewScreens.Results(r, Theme, Chart, result, canvas!.Images, UiCapture.Width, UiCapture.Height));

            Assert.That(Draw(), Has.Member(Texts.Common.JudgeLevel(7)).And.Member(Texts.Results.PlayRating())
                .And.Member(Texts.Common.RatingMissing()).And.Member(Texts.Results.ErrorGraphPending())
                .And.Member(Texts.Results.ViewReplay()));

            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-judge-level = Step { $level }\ncommon-age-minutes = { $minutes } min back\n" +
                "common-speed-factor = by { $speed }\ncommon-rating-missing = No worth\n");
            folder.Write("en", "mods", "mods-fading-notes-badge = Veiled\n");
            folder.Write("en", "results",
                "results-finished-earlier = Seen { $when }\nresults-play-rating = Worth\n" +
                "results-error-graph-pending = Reading it\nresults-view-replay = Look again\n");
            using var used = Words(folder);

            Assert.That(Draw(), Has.Member("Step 7").And.Member("Veiled by 1.50").And.Member("Seen 10 min back").And.Member("Worth")
                .And.Member("No worth").And.Member("Reading it").And.Member("Look again"));
        }

        [Test]
        public void TheResultsCallAnUnnamedPlayerByTheWordsInUse()
        {
            const string profileId = "0123456789abcdef0123456789abcdef";
            var record = new PlayRecord { ReplayPath = "Replays/2026-07/play.ortr", ProfileId = profileId, Grade = "A", RatePermille = 1000 };
            var result = Game.BuildPastPlayResult(record, preferR7: false, canExport: false, DateTimeOffset.UtcNow, currentProfileId: profileId);
            Assert.That(result.PlayerName, Is.EqualTo(Texts.Common.PlayerUnnamed()));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-player-unnamed = Somebody\n");
            using var used = Words(folder);

            Assert.That(result.PlayerName, Is.EqualTo("Somebody"));
        }

        [Test]
        public void TheModMenuIsWordedAsItIsDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var manager = new ModManager { OfficialMode = true };
            manager.ToggleMod(OdOverrideMod.Id);
            var official = new ModSelectScreen(manager);
            var rhythm = new ModSelectScreen(new ModManager(), new BindableInt(7, RhythmJudgeRules.MinLevel, RhythmJudgeRules.MaxLevel));
            official.Open();
            rhythm.Open();
            List<string> Draw(ModSelectScreen screen) =>
                Drawn("play-mods-words", r => screen.Draw(r, Theme, canvas!.Images, Chart));

            Assert.That(Draw(official), Has.Member(Texts.Common.OdValue("5.0")).And.Member(Texts.Common.AutomaticPlay()));
            Assert.That(Draw(rhythm), Has.Member(Texts.Common.RhythmJudgeLevel(7)));

            using var folder = new TextFolder();
            folder.Write("en", "common",
                "common-od-value = Force { $od }\ncommon-rhythm-judge-level = Beat { $level }\ncommon-open-modifiers = Switches\n" +
                "common-close-view = Away\ncommon-automatic-play = Bot Play\n");
            folder.Write("en", "mods",
                "mods-automatic-play-badge = BT\nmods-automatic-play-tip = Plays on its own\n" +
                "mods-other-group = Extras\nmods-remove-all = Clear them\n");
            using var used = Words(folder);

            var shown = Draw(official);
            Assert.That(shown, Has.Member("Force 5.0").And.Member("Bot Play").And.Member("BT").And.Member("Plays on its own")
                .And.Member("Switches").And.Member("Away").And.Member("Clear them"));
            Assert.That(shown, Has.Some.EqualTo("Extras").IgnoreCase);
            Assert.That(Draw(rhythm), Has.Member("Beat 7"));
        }

        [Test]
        public void ThePauseMenuIsWordedAsItIsDrawn()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var menu = new PauseMenu();
            List<string> Draw() => Drawn("play-pause-words", r =>
            {
                r.SetVirtualViewport(PauseMenu.CanvasWidth, PauseMenu.CanvasHeight);
                menu.Paint(new UiPainter(r, Theme(Chart), canvas!.Images), ringVisible: false);
            });

            Assert.That(Draw(), Has.Member(Texts.Pause.HaltedHeading()).And.Member(Texts.Pause.LeaveSong()));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-play-again = Once more\ncommon-pick-highlighted = Take\n");
            folder.Write("en", "pause",
                "pause-halted-heading = Waiting\npause-continue-song = Go on\npause-leave-song = Walk off\n");
            using var used = Words(folder);

            Assert.That(Draw(), Has.Member("Waiting").And.Member("Go on").And.Member("Once more").And.Member("Walk off")
                .And.Member("Take"));
        }

        [Test]
        public void TheHudOfARunningPlayFollowsNewWords()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var skins = new SkinManager("TestSkins");
            var scores = new ScoreProcessor();
            scores.ApplyJudgment(HitResult.Marvelous, 0.0, 0.0, "");
            var hud = new ScoreHUDDrawable(scores, skins)
            {
                ReplayBadge = new TextBuilt<string>(() => Texts.Play.ReplayBadgeRules(Texts.Common.JudgeLevel(7)))
            };
            var keyboard = new VirtualKeyboardDrawable(skins);
            keyboard.ConfigureKeysForBeatmap(new[] { new OpenRT.Beatmaps.HitNote { Key = "SPACE" } });
            void Frame()
            {
                Drawn("play-hud-words", hud.Draw);
                keyboard.UpdateLayout(new Vector2(UiCapture.Width, UiCapture.Height), Vector2.Zero);
            }

            Frame();
            Assert.That(hud.CountsShown, Does.StartWith(Texts.Play.FirstTierCount("1")));
            Assert.That(hud.AccuracyShown, Is.EqualTo(Texts.Common.PercentValue($"{hud.DisplayedAccuracy:F2}")));
            Assert.That(hud.ComboShown, Is.EqualTo(Texts.Play.ComboCounter("1")));
            Assert.That(keyboard.Keys["SPACE"].Label, Is.EqualTo(Texts.Play.SpaceBar()));
            Assert.That(hud.ReplayBadgeText, Is.EqualTo(Texts.Play.ReplayBadgeRules(Texts.Common.JudgeLevel(7))));

            using var folder = new TextFolder();
            folder.Write("en", "common", "common-judge-level = Step { $level }\ncommon-percent-value = { $value } per cent\n");
            folder.Write("en", "play",
                "play-first-tier-count = Best { $count }\nplay-space-bar = WIDE\nplay-replay-badge-rules = AGAIN { $rules }\n" +
                "play-combo-counter = { $count } in a row\n");
            using var used = Words(folder);

            // No note was judged in between: the new words alone rebuild what is shown.
            Frame();
            Assert.That(hud.CountsShown, Does.StartWith("Best 1"));
            Assert.That(hud.ComboShown, Is.EqualTo("1 in a row"));
            Assert.That(hud.AccuracyShown, Is.EqualTo($"{hud.DisplayedAccuracy:F2} per cent"));
            Assert.That(keyboard.Keys["SPACE"].Label, Is.EqualTo("WIDE"));
            Assert.That(hud.ReplayBadgeText, Is.EqualTo("AGAIN Step 7"));
        }

        // The readout at the bottom right, which is on unless the player turns it off and stays during a play.
        [TestCase(false)]
        [TestCase(true)]
        public void TheFrameReadoutFollowsNewWords(bool detailed)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            string root = Path.Combine(Path.GetTempPath(), "openrt-readout-words-" + Guid.NewGuid().ToString("N"));
            var skins = new SkinManager(Path.Combine(root, "Skins"));
            skins.ShowThreadMetrics.Value = detailed;
            var game = new Game(new StorageLocation(root, StorageKind.Temporary));
            void Set(string field, object? value) =>
                typeof(Game).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);
            string Shown()
            {
                // As long after the last change as the readout waits before it is made again.
                Set("readoutUpdatedTicks", 0L);
                typeof(Game).GetMethod("UpdateReadout", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, null);
                return (string)typeof(Game).GetField("readoutText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
            }
            try
            {
                Set("skinManager", skins);
                Set("threadRunner", new ThreadRunner(_ => { }, _ => { }, _ => { }));
                Set("renderer", canvas!.Renderer);
                // No frame was counted and no thread runs: 60 frames a second, and nothing for the threads.
                string time = $"{1000.0 / 60.0:F1}", none = $"{0.0:F1}";
                Assert.That(Shown(), Is.EqualTo(detailed
                    ? Texts.Common.ThreadReadout("0", none, "60", time)
                    : Texts.Common.FrameRate("60", time)));

                using var folder = new TextFolder();
                folder.Write("en", "common",
                    "common-frame-rate = Drawn { $fps } in { $frame_time }\n" +
                    "common-thread-readout = Heard { $update_rate } in { $update_time }, drawn { $fps } in { $frame_time }\n");
                using var used = Words(folder);

                Assert.That(Shown(), Is.EqualTo(detailed ? $"Heard 0 in {none}, drawn 60 in {time}" : $"Drawn 60 in {time}"));
            }
            finally
            {
                // The renderer belongs to the canvas, which other tests draw on.
                Set("renderer", null);
                game.Dispose();
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }
    }
}
