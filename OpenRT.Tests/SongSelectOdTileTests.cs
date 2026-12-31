using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Autoplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Mods;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Rating;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Tests.Gameplay;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests
{
    [TestFixture]
    public class SongSelectOdTileTests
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

        [Test]
        public void CustomRulesetDefinitionReportsOdUsageAccurately()
        {
            Assert.Multiple(() =>
            {
                Assert.That(OfficialRtRules.Preset(8.0).UsesOverallDifficulty, Is.True, "Official RT uses OD");
                Assert.That(CustomRulesetPresets.VsrgTimedOd(8.0).UsesOverallDifficulty, Is.True, "osu!mania uses OD");
                Assert.That(CustomRulesetPresets.ResolveForChartOd(7.5).UsesOverallDifficulty, Is.True, "osu!mania chart OD uses OD");

                for (int r = RhythmJudgeRules.MinLevel; r <= RhythmJudgeRules.MaxLevel; r++)
                {
                    Assert.That(CustomRulesetPresets.RhythmJudge(r, GameMode.Typing).UsesOverallDifficulty, Is.False, $"Typing R{r}");
                    Assert.That(CustomRulesetPresets.RhythmJudge(r, GameMode.Vsrg).UsesOverallDifficulty, Is.False, $"Mania R{r}");
                }

                for (int j = JudgeLevels.Min; j <= JudgeLevels.Max; j++)
                {
                    Assert.That(CustomRulesetPresets.VsrgContinuous(j).UsesOverallDifficulty, Is.False, $"Etterna J{j}");
                    Assert.That(CustomRulesetPresets.TypingStandard(j).UsesOverallDifficulty, Is.False, $"Typing J{j}");
                }

                Assert.That(CustomRulesetTests.MakeCustomDiscreteRuleset().UsesOverallDifficulty, Is.False, "Fixed-window custom ruleset");
                Assert.That(CustomRulesetPresets.VsrgTimedOd(9.0).Clone("Cloned Fixed Windows").UsesOverallDifficulty, Is.False,
                    "Cloned osu!mania preset becomes a fixed-window custom ruleset");
            });
        }

        [Test]
        public void ScoringPopoverViewInfersOdUsageForEveryRulesetFamily()
        {
            static ScoringPopoverView MakePopover(
                ScoringPopoverTab tab,
                bool isTyping,
                CustomRulesetDefinition? barDef = null) => new(
                IsOpen: false,
                ActiveTab: tab,
                IsRhythmTyperMode: isTyping,
                ActiveModeLabel: isTyping ? "RhythmTyper" : "4K",
                TotalInstalledCount: 13,
                ActivePillLabel: "Rules",
                ActiveEtternaLevel: "J4",
                UseChartOd: true,
                ChartOd: 8.0,
                OverrideOd: null,
                ActiveRulesetForBar: barDef);

            var customFixed = CustomRulesetTests.MakeCustomDiscreteRuleset();
            Assert.Multiple(() =>
            {
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(null), Is.False);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.OfficialRt, isTyping: true, OfficialRtRules.Preset(8.0))), Is.True);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.OsuMania, isTyping: false, CustomRulesetPresets.VsrgTimedOd(8.0))), Is.True);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.RhythmJudge, isTyping: true, CustomRulesetPresets.RhythmJudge(7, GameMode.Typing))), Is.False);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.RhythmJudge, isTyping: false, CustomRulesetPresets.RhythmJudge(7, GameMode.Vsrg))), Is.False);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.Etterna, isTyping: false, CustomRulesetPresets.VsrgContinuous(4))), Is.False);
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.OsuMania, isTyping: false, customFixed)), Is.False,
                    "Fixed-window custom ruleset hides OD even when bar def is custom");
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.OfficialRt, isTyping: false)), Is.False,
                    "Sanitized OfficialRt tab in Mania falls back to Rhythm Judge");
                Assert.That(ScoringPopoverView.UsesOverallDifficulty(
                    MakePopover(ScoringPopoverTab.OsuMania, isTyping: true)), Is.False,
                    "Sanitized OsuMania tab in RhythmTyper falls back to Rhythm Judge");
            });

            var charts = UiCapture.BuildVsrgSampleCharts();
            var osuView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.OsuMania);
            var rjView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.RhythmJudge);
            Assert.Multiple(() =>
            {
                Assert.That(osuView.EffectiveShowOverallDifficulty, Is.True);
                Assert.That(rjView.EffectiveShowOverallDifficulty, Is.False);
                Assert.That((osuView with { ShowOverallDifficulty = false }).EffectiveShowOverallDifficulty, Is.False);
                Assert.That((rjView with { ShowOverallDifficulty = true }).EffectiveShowOverallDifficulty, Is.True);
            });
        }

        [Test]
        public void StatTileGeometrySpansFullWidthAndKeepsOffsetAnchored()
        {
            var bounds = new RectangleF(100f, 300f, 800f, 104f);
            const float gap = 12f;
            const float depth = 4f;

            var fourEven = PreviewScreens.SongSelectStatTileRects(bounds, gap, depth, showOd: false, showOffset: false);
            var fiveEven = PreviewScreens.SongSelectStatTileRects(bounds, gap, depth, showOd: true, showOffset: false);
            var fiveWithOffset = PreviewScreens.SongSelectStatTileRects(bounds, gap, depth, showOd: false, showOffset: true);
            var sixWithOffset = PreviewScreens.SongSelectStatTileRects(bounds, gap, depth, showOd: true, showOffset: true);

            static void AssertSpansBounds(RectangleF[] rects, RectangleF r, float g, float d, int expectedCount, string label)
            {
                Assert.That(rects, Has.Length.EqualTo(expectedCount), label);
                Assert.That(rects[0].X, Is.EqualTo(r.X).Within(0.01f), $"{label} left edge");
                Assert.That(rects[^1].Right, Is.EqualTo(r.Right).Within(0.01f), $"{label} right edge");
                for (int i = 0; i < rects.Length; i++)
                {
                    Assert.That(rects[i].Y, Is.EqualTo(r.Y).Within(0.01f), $"{label}[{i}] Y");
                    Assert.That(rects[i].Height, Is.EqualTo(r.Height - d).Within(0.01f), $"{label}[{i}] height");
                    Assert.That(rects[i].Width, Is.GreaterThan(0f), $"{label}[{i}] positive width");
                    if (i > 0)
                        Assert.That(rects[i].X - rects[i - 1].Right, Is.EqualTo(g).Within(0.01f), $"{label} gap {i - 1}->{i}");
                }
            }

            Assert.Multiple(() =>
            {
                AssertSpansBounds(fourEven, bounds, gap, depth, 4, "4 tiles without offset");
                AssertSpansBounds(fiveEven, bounds, gap, depth, 5, "5 tiles without offset");
                AssertSpansBounds(fiveWithOffset, bounds, gap, depth, 5, "4 stat tiles + offset");
                AssertSpansBounds(sixWithOffset, bounds, gap, depth, 6, "5 stat tiles + offset");

                // Without offset, all 4 tiles have identical widths.
                for (int i = 1; i < fourEven.Length; i++)
                    Assert.That(fourEven[i].Width, Is.EqualTo(fourEven[0].Width).Within(0.01f), $"4-tile equal width [{i}]");

                // With offset, the offset tile stays at the exact same X and width whether OD is shown or hidden.
                Assert.That(fiveWithOffset[^1].X, Is.EqualTo(sixWithOffset[^1].X).Within(0.01f), "Offset X unchanged");
                Assert.That(fiveWithOffset[^1].Width, Is.EqualTo(sixWithOffset[^1].Width).Within(0.01f), "Offset width unchanged");
            });
        }

        [TestCase(ThemeMode.Light, "official-rt", true)]
        [TestCase(ThemeMode.Dark, "official-rt", true)]
        [TestCase(ThemeMode.Light, "osu-mania", true)]
        [TestCase(ThemeMode.Dark, "osu-mania", true)]
        [TestCase(ThemeMode.Light, "rhythm-judge-typing", false)]
        [TestCase(ThemeMode.Dark, "rhythm-judge-typing", false)]
        [TestCase(ThemeMode.Light, "rhythm-judge-mania", false)]
        [TestCase(ThemeMode.Dark, "rhythm-judge-mania", false)]
        [TestCase(ThemeMode.Light, "etterna", false)]
        [TestCase(ThemeMode.Dark, "etterna", false)]
        [TestCase(ThemeMode.Light, "custom-fixed", false)]
        [TestCase(ThemeMode.Dark, "custom-fixed", false)]
        public void SongSelectDrawsOdTileOnlyForOdBasedRulesets(ThemeMode mode, string scenario, bool expectOd)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var charts = UiCapture.BuildVsrgSampleCharts();
            var baseView = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.RhythmJudge);
            var closedPop = baseView.ScoringPopover! with { IsOpen = false };

            SongSelectView view = scenario switch
            {
                "official-rt" => baseView with
                {
                    ScoringPopover = closedPop with
                    {
                        IsRhythmTyperMode = true,
                        ActiveTab = ScoringPopoverTab.OfficialRt,
                        ActivePillLabel = StandInWords.Say("Official RT · OD 8.0"),
                        ActiveRulesetForBar = OfficialRtRules.Preset(8.0)
                    }
                },
                "osu-mania" => UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.OsuMania) with
                {
                    ScoringPopover = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.OsuMania).ScoringPopover! with { IsOpen = false }
                },
                "rhythm-judge-typing" => baseView with
                {
                    ScoringPopover = closedPop with
                    {
                        IsRhythmTyperMode = true,
                        ActiveTab = ScoringPopoverTab.RhythmJudge,
                        ActivePillLabel = StandInWords.Say("Rhythm Judge · R7"),
                        ActiveRulesetForBar = CustomRulesetPresets.RhythmJudge(7, GameMode.Typing)
                    }
                },
                "rhythm-judge-mania" => baseView with { ScoringPopover = closedPop },
                "etterna" => UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.Etterna) with
                {
                    ScoringPopover = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.Etterna).ScoringPopover! with { IsOpen = false }
                },
                "custom-fixed" => baseView with
                {
                    ScoringPopover = closedPop with
                    {
                        IsRhythmTyperMode = false,
                        ActiveTab = ScoringPopoverTab.OsuMania,
                        ActivePillLabel = StandInWords.Say("Asymmetric Test Ruleset"),
                        ActiveRulesetForBar = CustomRulesetTests.MakeCustomDiscreteRuleset()
                    }
                },
                _ => throw new ArgumentOutOfRangeException(nameof(scenario))
            };

            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(mode).First();
            var (audit, texts) = canvas.DrawAndRecord($"song-select-od-tile-{scenario}-{mode}", r =>
                PreviewScreens.SongSelect(r, theme, view, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(audit, ignoreContrast: f => ratingChips.Contains(f.Text));

            var rendered = texts.Select(t => t.Text).ToList();
            string odLabel = Texts.SongSelect.OverallDifficulty();
            Assert.Multiple(() =>
            {
                Assert.That(rendered, Has.Some.EqualTo(Texts.Common.SongLength()).IgnoreCase);
                Assert.That(rendered, Has.Some.EqualTo(Texts.Common.SongTempo()).IgnoreCase);
                Assert.That(rendered, Has.Some.EqualTo(Texts.SongSelect.NoteCount()).IgnoreCase);
                Assert.That(rendered.Any(t => string.Equals(t, odLabel, StringComparison.OrdinalIgnoreCase)),
                    Is.EqualTo(expectOd), $"OD label visibility for {scenario}");
            });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void HidingOdTileDoesNotShiftSurroundingControls(bool withLocalOffset)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var charts = UiCapture.BuildVsrgSampleCharts();
            var osuBase = UiCapture.BuildVsrgSongSelectView(charts, ScoringPopoverTab.OsuMania);
            var withOd = osuBase with
            {
                ScoringPopover = osuBase.ScoringPopover! with { IsOpen = false },
                LocalOffsetMs = withLocalOffset ? 15 : null,
                ShowOverallDifficulty = true
            };
            var withoutOd = withOd with { ShowOverallDifficulty = false };

            var ratingChips = new HashSet<string>(charts.Select(c => PreviewScreens.RatingChip(c.Rating)), StringComparer.Ordinal);
            var (_, theme) = canvas.ThemesFor(ThemeMode.Dark).First();

            IReadOnlyList<SongSelectHit> hitsWithOd = Array.Empty<SongSelectHit>();
            var (auditWithOd, textsWithOd) = canvas.DrawAndRecord($"song-select-surrounding-with-od-{withLocalOffset}", r =>
                hitsWithOd = PreviewScreens.SongSelect(r, theme, withOd, canvas.Images, UiCapture.Width, UiCapture.Height));

            IReadOnlyList<SongSelectHit> hitsWithoutOd = Array.Empty<SongSelectHit>();
            var (auditWithoutOd, textsWithoutOd) = canvas.DrawAndRecord($"song-select-surrounding-no-od-{withLocalOffset}", r =>
                hitsWithoutOd = PreviewScreens.SongSelect(r, theme, withoutOd, canvas.Images, UiCapture.Width, UiCapture.Height));

            Stage3UiAuditTests.AssertAuditClean(auditWithOd, ignoreContrast: f => ratingChips.Contains(f.Text));
            Stage3UiAuditTests.AssertAuditClean(auditWithoutOd, ignoreContrast: f => ratingChips.Contains(f.Text));

            string odLabel = Texts.SongSelect.OverallDifficulty();
            Assert.Multiple(() =>
            {
                Assert.That(textsWithOd.Any(t => string.Equals(t.Text, odLabel, StringComparison.OrdinalIgnoreCase)), Is.True);
                Assert.That(textsWithoutOd.Any(t => string.Equals(t.Text, odLabel, StringComparison.OrdinalIgnoreCase)), Is.False);

                var pillsWith = hitsWithOd.Where(h => h.Action == SongSelectHit.PillAction).Select(h => h.Rect).ToList();
                var pillsWithout = hitsWithoutOd.Where(h => h.Action == SongSelectHit.PillAction).Select(h => h.Rect).ToList();
                Assert.That(pillsWithout, Is.EqualTo(pillsWith), "Difficulty pill rects must not shift");

                var scoresWith = hitsWithOd.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
                var scoresWithout = hitsWithoutOd.Single(h => h.Action == SongSelectHit.ScoresAreaAction).Rect;
                Assert.That(scoresWithout, Is.EqualTo(scoresWith), "Scores panel rect must not shift");

                if (withLocalOffset)
                {
                    foreach (string action in new[]
                    {
                        SongSelectHit.OffsetAreaAction,
                        SongSelectHit.OffsetDecreaseAction,
                        SongSelectHit.OffsetResetAction,
                        SongSelectHit.OffsetIncreaseAction
                    })
                    {
                        var rWith = hitsWithOd.Single(h => h.Action == action).Rect;
                        var rWithout = hitsWithoutOd.Single(h => h.Action == action).Rect;
                        Assert.That(rWithout.X, Is.EqualTo(rWith.X).Within(0.01f), $"{action}.X");
                        Assert.That(rWithout.Y, Is.EqualTo(rWith.Y).Within(0.01f), $"{action}.Y");
                        Assert.That(rWithout.Width, Is.EqualTo(rWith.Width).Within(0.01f), $"{action}.Width");
                        Assert.That(rWithout.Height, Is.EqualTo(rWith.Height).Within(0.01f), $"{action}.Height");
                    }
                }
            });
        }

        [Test]
        public void GameSongSelectInputShowsOdOnlyWhenActiveRulesetUsesOd()
        {
            string root = Path.Combine(Path.GetTempPath(), "openrt-od-tile-game-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            using var audio = new AudioManager();
            try
            {
                var game = new Game(new StorageLocation(root, StorageKind.Temporary));
                var skins = new SkinManager(Path.Combine(root, "Skins"));
                var mods = new ModManager();
                var scores = new ScoreProcessor();
                var playfield = new PlayfieldDrawable(skins, audio, scores);
                var rulesetLibrary = new RulesetLibrary(root);
                var vsrgSettings = (VsrgSettings)typeof(Game).GetField("vsrgSettings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
                var keymodeTabs = (SongSelectKeymodeTabs)typeof(Game).GetField("keymodeTabs", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;

                void SetField(string name, object? value) =>
                    typeof(Game).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(game, value);
                object? Call(string name, params object[] args) =>
                    typeof(Game).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(game, args);

                SetField("audioManager", audio);
                SetField("skinManager", skins);
                SetField("scoreProcessor", scores);
                SetField("modManager", mods);
                SetField("playfield", playfield);
                SetField("autoplay", new AutoplayEngine(playfield, null!, scores) { IsEnabled = false });
                SetField("rulesetLibrary", rulesetLibrary);
                SetField("vsrgGameMode", new VsrgGameMode(skins, audio, scores));
                Call("CreateChartList");

                var typingDiff = new BeatmapDifficulty { Name = "Typing", Mode = GameMode.Typing, OverallDifficulty = 7.5 };
                var typingSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "T" }, Difficulties = new List<BeatmapDifficulty> { typingDiff } };
                typingDiff.ParentSet = typingSet;

                var maniaDiff = new BeatmapDifficulty { Name = "4K", Mode = GameMode.Vsrg, KeyCount = 4, OverallDifficulty = 8.0 };
                var maniaSet = new BeatmapSet { Meta = new BeatmapMeta { SongName = "M" }, Difficulties = new List<BeatmapDifficulty> { maniaDiff } };
                maniaDiff.ParentSet = maniaSet;

                keymodeTabs.Rebuild(new[] { typingSet, maniaSet }, KeymodeKey.Typing);

                bool ShowOdNow()
                {
                    Call("PublishKeymodeTabSnapshot");
                    Call("RefreshSongSelectRulesetSnapshot");
                    var input = (SongSelectInput)Call("SongSelectInputNow")!;
                    return input.ShowOverallDifficulty!.Value;
                }

                // RhythmTyper mode: Rhythm Judge hides OD; Official RT (chart OD or override OD) shows OD.
                keymodeTabs.SelectKeymode(KeymodeKey.Typing);
                skins.ShowOfficialRatings.Value = false;
                Assert.That(ShowOdNow(), Is.False, "RhythmTyper Rhythm Judge hides OD");

                skins.ShowOfficialRatings.Value = true;
                mods.OfficialMode = true;
                mods.SetOdEnabled(false);
                Assert.That(ShowOdNow(), Is.True, "RhythmTyper Official RT (chart OD) shows OD");

                mods.SetOd(9.0);
                mods.SetOdEnabled(true);
                Assert.That(ShowOdNow(), Is.True, "RhythmTyper Official RT (override OD) shows OD");

                // Mania 4K mode: Rhythm Judge (R1-R13) and Etterna (J4-J9) hide OD; osu!mania shows OD; custom fixed hides OD.
                keymodeTabs.SelectKeymode(KeymodeKey.Vsrg(4));
                vsrgSettings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfRhythmJudge(1);
                Assert.That(ShowOdNow(), Is.False, "Mania Rhythm Judge R1 hides OD");

                vsrgSettings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfRhythmJudge(13);
                Assert.That(ShowOdNow(), Is.False, "Mania Rhythm Judge R13 hides OD");

                vsrgSettings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(4);
                Assert.That(ShowOdNow(), Is.False, "Mania Etterna J4 hides OD");

                vsrgSettings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfJudge(9);
                Assert.That(ShowOdNow(), Is.False, "Mania Etterna J9 hides OD");

                vsrgSettings.ActiveRulesetId.Value = RulesetLibrary.IdVsrgTimedChartOd;
                Assert.That(ShowOdNow(), Is.True, "Mania osu!mania chart OD shows OD");

                vsrgSettings.ActiveRulesetId.Value = VsrgRulesetChoice.IdOfOd(8);
                Assert.That(ShowOdNow(), Is.True, "Mania osu!mania override OD 8 shows OD");

                var custom = rulesetLibrary.Clone(RulesetLibrary.IdVsrgContinuousJ4, "Fixed Custom");
                vsrgSettings.ActiveRulesetId.Value = custom.Id;
                Assert.That(ShowOdNow(), Is.False, "Mania custom fixed-window ruleset hides OD");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }
    }
}
