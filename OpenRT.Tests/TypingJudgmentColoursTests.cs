using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.Storage;
using OpenRT.Timing;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>
    /// Judgment colour selection in RhythmTyper across gameplay popups, the UR bar, typing-section popups,
    /// replays, and the Results screen for official Rhythm Typer scoring vs Rhythm Judge.
    /// </summary>
    [TestFixture]
    public class TypingJudgmentColoursTests
    {
        private static readonly HitResult[] SixTiers =
        {
            HitResult.Marvelous,
            HitResult.Perfect,
            HitResult.Great,
            HitResult.Good,
            HitResult.Bad,
            HitResult.Miss
        };

        private static readonly Colour4[] ManiaPalette =
        {
            Colour4.FromHex("#2EF0F5"),
            Colour4.FromHex("#FFCB3D"),
            Colour4.FromHex("#34D17F"),
            Colour4.FromHex("#3F8CFF"),
            Colour4.FromHex("#FF4FB8"),
            Colour4.FromHex("#FF4B4B")
        };

        private static readonly Colour4[] OfficialRtPalette =
        {
            Colour4.FromHex("#2EF0F5"),
            Colour4.FromHex("#4ADE80"),
            Colour4.FromHex("#38BDF8"),
            Colour4.FromHex("#3B82F6"),
            Colour4.FromHex("#F59E0B"),
            Colour4.FromHex("#EF4444")
        };

        private string dir = "";
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-typing-judgments-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            audio.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private SkinManager Skins() => new(Path.Combine(dir, "Skins"));

        private static UiSkin ShippedUi() => UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory, _ => { })["default"];

        [Test]
        public void SkinColorsDefaultMarvelousIsCyanNotPink()
        {
            var colors = new SkinColors();

            Assert.Multiple(() =>
            {
                Assert.That(colors.JudgmentMarvelousHex, Is.EqualTo(DefaultColours.Marvelous));
                Assert.That(colors.JudgmentMarvelous, Is.EqualTo(Colour4.FromHex("#2EF0F5")));
                Assert.That(colors.StatedJudgments, Is.EqualTo(0));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BuiltInSkinFollowsOfficialRatingsAcrossPlayfieldUrBarAndTypingBox(bool showOfficial)
        {
            var skins = Skins();
            skins.ShowOfficialRatings.Value = showOfficial;
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            var expected = showOfficial ? OfficialRtPalette : ManiaPalette;

            var playfieldColours = SixTiers.Select(playfield.JudgmentColour).ToArray();
            var tickColours = SixTiers.Select(playfield.URBar.TickColour).ToArray();
            var bandColours = playfield.URBar.GetActiveBands().Select(b => b.Color).ToArray();
            var typingBoxColours = SixTiers
                .Select(r => TypingBoxView.JudgmentColour(skins.CurrentSkin.Value.Colors, r, playfield.UsesOfficialJudgmentColours))
                .ToArray();

            Assert.Multiple(() =>
            {
                Assert.That(playfield.UsesOfficialJudgmentColours, Is.EqualTo(showOfficial));
                Assert.That(playfieldColours, Is.EqualTo(expected), "playfield judgment popups");
                Assert.That(tickColours, Is.EqualTo(expected), "UR bar error ticks");
                Assert.That(bandColours, Is.EqualTo(expected), "UR bar timing bands");
                Assert.That(typingBoxColours, Is.EqualTo(expected), "typing section judgment popups");
            });

            // Flipping ShowOfficialRatings updates cached colours immediately without rebuilding drawables.
            skins.ShowOfficialRatings.Value = !showOfficial;
            var flipped = !showOfficial ? OfficialRtPalette : ManiaPalette;
            Assert.Multiple(() =>
            {
                Assert.That(SixTiers.Select(playfield.JudgmentColour).ToArray(), Is.EqualTo(flipped), "playfield after toggle");
                Assert.That(SixTiers.Select(playfield.URBar.TickColour).ToArray(), Is.EqualTo(flipped), "UR bar after toggle");
            });
        }

        [TestCase("skin.json", false)]
        [TestCase("skin.json", true)]
        [TestCase(".orts", false)]
        [TestCase(".orts", true)]
        public void ImportedSkinWithoutJudgmentOverridesFollowsOfficialRatings(string format, bool showOfficial)
        {
            string skinsDir = Path.Combine(dir, "Skins");
            Directory.CreateDirectory(skinsDir);
            if (format == "skin.json")
            {
                string folder = Path.Combine(skinsDir, "ImportedRT");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "skin.json"), "{ \"name\": \"ImportedRT\", \"colors\": { \"keyColor\": \"#1E293B\" } }");
            }
            else
            {
                using var package = PackageArchive.Create();
                package.SetEntry(OrtsPackage.SkinEntryName, Encoding.UTF8.GetBytes("{ \"version\": [1, 1], \"name\": \"ImportedRT\" }"), CompressionLevel.Optimal);
                package.Save(Path.Combine(skinsDir, "ImportedRT.orts"));
            }

            var skins = Skins();
            skins.SelectSkin("ImportedRT");
            skins.ShowOfficialRatings.Value = showOfficial;
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            var expected = showOfficial ? OfficialRtPalette : ManiaPalette;

            Assert.Multiple(() =>
            {
                Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("ImportedRT"));
                Assert.That(SixTiers.Select(playfield.JudgmentColour).ToArray(), Is.EqualTo(expected), "playfield");
                Assert.That(SixTiers.Select(playfield.URBar.TickColour).ToArray(), Is.EqualTo(expected), "UR bar ticks");
                Assert.That(playfield.URBar.GetActiveBands().Select(b => b.Color).ToArray(), Is.EqualTo(expected), "UR bar bands");
                Assert.That(
                    SixTiers.Select(r => TypingBoxView.JudgmentColour(skins.CurrentSkin.Value.Colors, r, playfield.UsesOfficialJudgmentColours)).ToArray(),
                    Is.EqualTo(expected), "typing box");
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CustomSkinWithExplicitJudgmentOverridesKeepsItsOverridesAndUsesCyanMarvelousFallback(bool showOfficial)
        {
            string folder = Path.Combine(dir, "Skins", "CustomJudgments");
            Directory.CreateDirectory(folder);
            File.WriteAllText(
                Path.Combine(folder, "skin.json"),
                "{ \"name\": \"CustomJudgments\", \"colors\": { \"judgment300\": \"#112233\", \"judgmentMiss\": \"#445566\" } }");

            var skins = Skins();
            skins.SelectSkin("CustomJudgments");
            skins.ShowOfficialRatings.Value = showOfficial;
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);

            Assert.Multiple(() =>
            {
                Assert.That(playfield.JudgmentColour(HitResult.Marvelous), Is.EqualTo(Colour4.FromHex("#2EF0F5")), "unnamed Marvelous falls back to cyan");
                Assert.That(playfield.JudgmentColour(HitResult.Perfect), Is.EqualTo(Colour4.FromHex("#112233")), "explicit Perfect kept");
                Assert.That(playfield.JudgmentColour(HitResult.Miss), Is.EqualTo(Colour4.FromHex("#445566")), "explicit Miss kept");
                Assert.That(playfield.URBar.TickColour(HitResult.Marvelous), Is.EqualTo(Colour4.FromHex("#2EF0F5")));
                Assert.That(playfield.URBar.TickColour(HitResult.Perfect), Is.EqualTo(Colour4.FromHex("#112233")));
                Assert.That(playfield.URBar.TickColour(HitResult.Miss), Is.EqualTo(Colour4.FromHex("#445566")));
                Assert.That(
                    TypingBoxView.JudgmentColour(skins.CurrentSkin.Value.Colors, HitResult.Marvelous, playfield.UsesOfficialJudgmentColours),
                    Is.EqualTo(Colour4.FromHex("#2EF0F5")));
            });
        }

        [Test]
        public void ReplayOverridesMatchTheReplayedScoringModeInsteadOfCurrentSetting()
        {
            var skins = Skins();
            var scores = new ScoreProcessor();
            var playfield = new PlayfieldDrawable(skins, audio, scores);
            var officialWindows = TickJudgeWindows.FromMilliseconds(19.4, 49.0, 82.0, 112.0, 136.0, 173.0);
            var r7Windows = RhythmJudgeRules.PressWindows(RhythmJudgeRules.DefaultLevel, InputTiming.RatePermilleScale);

            // Watching an official replay while ShowOfficialRatings is false still uses official RT colours.
            skins.ShowOfficialRatings.Value = false;
            scores.SetReplayOverride(officialWindows, InputTiming.RatePermilleScale, rhythmJudgeLevel: null);
            playfield.URBar.SetActiveRuleset(null);
            Assert.Multiple(() =>
            {
                Assert.That(playfield.UsesOfficialJudgmentColours, Is.True);
                Assert.That(SixTiers.Select(playfield.JudgmentColour).ToArray(), Is.EqualTo(OfficialRtPalette));
                Assert.That(SixTiers.Select(playfield.URBar.TickColour).ToArray(), Is.EqualTo(OfficialRtPalette));
            });

            // Watching a Rhythm Judge replay while ShowOfficialRatings is true still uses the Mania 6-tier palette.
            skins.ShowOfficialRatings.Value = true;
            scores.SetReplayOverride(r7Windows, InputTiming.RatePermilleScale, rhythmJudgeLevel: RhythmJudgeRules.DefaultLevel);
            playfield.URBar.SetActiveRuleset(null);
            Assert.Multiple(() =>
            {
                Assert.That(playfield.UsesOfficialJudgmentColours, Is.False);
                Assert.That(SixTiers.Select(playfield.JudgmentColour).ToArray(), Is.EqualTo(ManiaPalette));
                Assert.That(SixTiers.Select(playfield.URBar.TickColour).ToArray(), Is.EqualTo(ManiaPalette));
            });

            // Watching an older J4 Typing replay while ShowOfficialRatings is true uses the Mania 6-tier palette.
            scores.SetReplayOverride(officialWindows, InputTiming.RatePermilleScale, rhythmJudgeLevel: null);
            playfield.URBar.SetActiveRuleset(CustomRulesetPresets.TypingStandard(4));
            Assert.Multiple(() =>
            {
                Assert.That(playfield.UsesOfficialJudgmentColours, Is.False);
                Assert.That(SixTiers.Select(playfield.JudgmentColour).ToArray(), Is.EqualTo(ManiaPalette));
                Assert.That(SixTiers.Select(playfield.URBar.TickColour).ToArray(), Is.EqualTo(ManiaPalette));
            });
        }

        [Test]
        public void ManiaUrBarAlwaysUsesManiaSixTierPaletteEvenWhenOfficialRatingsEnabled()
        {
            var skins = Skins();
            skins.ShowOfficialRatings.Value = true;
            var scores = new ScoreProcessor();
            var vsrgBar = new URBarDrawable(scores, skins, GameMode.Vsrg, () => skins.CurrentVsrgSkin.Value);

            Assert.Multiple(() =>
            {
                Assert.That(SixTiers.Select(vsrgBar.TickColour).ToArray(), Is.EqualTo(ManiaPalette));
                Assert.That(vsrgBar.GetActiveBands().Select(b => b.Color).ToArray(), Is.EqualTo(ManiaPalette));
            });
        }

        [Test]
        public void ResultsJudgmentColoursMatchOfficialRtAndManiaPalettesAndRespectR7Toggle()
        {
            var ui = ShippedUi();
            var dark = ui.Themed(ThemeMode.Dark, Colour4.FromHex(DefaultColours.AccentDark));
            var light = ui.Themed(ThemeMode.Light, Colour4.FromHex(DefaultColours.AccentLight));

            var baseResult = PreviewSamples.Result() with { Marvelous = 100, MarvelousWindowMs = 22.5 };
            var rhythmJudgeResult = baseResult with { UseOfficialJudgmentColours = false };
            var officialResult = baseResult with
            {
                UseOfficialJudgmentColours = true,
                AlternateR7 = new PlayResultR7View("S", 1000, 98.0, 90, 10, 0, 0, 0, 0),
                IsR7Selected = false
            };

            var rjDark = PreviewScreens.ResolveResultsJudgements(dark, rhythmJudgeResult);
            var offDark = PreviewScreens.ResolveResultsJudgements(dark, officialResult);
            var offLight = PreviewScreens.ResolveResultsJudgements(light, officialResult);
            var offR7Dark = PreviewScreens.ResolveResultsJudgements(dark, officialResult with { IsR7Selected = true });
            var rescorePreview = new PlayResultRescoreView(
                "builtin:typing-rhythm-judge", "Rhythm Judge (R7)", "S", 1000, 98.0, 2, 100, null,
                Array.Empty<PlayResultJudgementRow>(), Array.Empty<double>(), 0.0, 0.0, 180.0, 45.0, 90.0, 135.0,
                BuiltIn: true, MarvelousWindowMs: 22.5);
            var offRescoreDark = PreviewScreens.ResolveResultsJudgements(dark, officialResult with { TemporaryRescore = rescorePreview });

            Assert.Multiple(() =>
            {
                Assert.That(new[] { rjDark.Marvelous, rjDark.Perfect, rjDark.Great, rjDark.Good, rjDark.Bad, rjDark.Miss },
                    Is.EqualTo(ManiaPalette), "Rhythm Judge dark results use Mania 6-tier palette");
                Assert.That(new[] { offDark.Marvelous, offDark.Perfect, offDark.Great, offDark.Good, offDark.Bad, offDark.Miss },
                    Is.EqualTo(OfficialRtPalette), "Official dark results use official RT palette");
                Assert.That(new[] { offR7Dark.Marvelous, offR7Dark.Perfect, offR7Dark.Great, offR7Dark.Good, offR7Dark.Bad, offR7Dark.Miss },
                    Is.EqualTo(ManiaPalette), "Toggling to R7 on an official play switches to Mania 6-tier palette");
                Assert.That(new[] { offRescoreDark.Marvelous, offRescoreDark.Perfect, offRescoreDark.Great, offRescoreDark.Good, offRescoreDark.Bad, offRescoreDark.Miss },
                    Is.EqualTo(ManiaPalette), "Temporary rescore on an official play switches to Mania 6-tier palette");

                // Light theme official colours stay accessible (>= 3:1 contrast on light surface) and keep distinct official hues.
                foreach (var colour in new[] { offLight.Marvelous, offLight.Perfect, offLight.Great, offLight.Good, offLight.Bad, offLight.Miss })
                    Assert.That(UiColourMath.ContrastRatio(colour, light.Colours.Surface), Is.GreaterThanOrEqualTo(UiContrastCheck.LargeTextAndShapes));
                Assert.That(offLight.Perfect, Is.Not.EqualTo(light.Judgements.Perfect), "official Perfect is green rather than gold");
            });
        }

        [Test]
        public void ResultsErrorGraphBinsUseMarvelousAndOfficialOrManiaColours()
        {
            var ui = ShippedUi();
            var dark = ui.Themed(ThemeMode.Dark, Colour4.FromHex(DefaultColours.AccentDark));
            var rj = PreviewScreens.ResolveResultsJudgements(dark, PreviewSamples.Result() with { UseOfficialJudgmentColours = false });
            var off = PreviewScreens.ResolveResultsJudgements(dark, PreviewSamples.Result() with { UseOfficialJudgmentColours = true });

            Assert.Multiple(() =>
            {
                Assert.That(PreviewScreens.ResultsErrorBinColour(rj, 10.0, 22.5, 45.0, 90.0, 135.0, hasMarvelous: true), Is.EqualTo(ManiaPalette[0]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(rj, 30.0, 22.5, 45.0, 90.0, 135.0, hasMarvelous: true), Is.EqualTo(ManiaPalette[1]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(rj, 60.0, 22.5, 45.0, 90.0, 135.0, hasMarvelous: true), Is.EqualTo(ManiaPalette[2]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(rj, 110.0, 22.5, 45.0, 90.0, 135.0, hasMarvelous: true), Is.EqualTo(ManiaPalette[3]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(rj, 160.0, 22.5, 45.0, 90.0, 135.0, hasMarvelous: true), Is.EqualTo(ManiaPalette[4]));

                Assert.That(PreviewScreens.ResultsErrorBinColour(off, 30.0, 19.4, 49.0, 82.0, 112.0, hasMarvelous: false), Is.EqualTo(OfficialRtPalette[1]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(off, 65.0, 19.4, 49.0, 82.0, 112.0, hasMarvelous: false), Is.EqualTo(OfficialRtPalette[2]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(off, 100.0, 19.4, 49.0, 82.0, 112.0, hasMarvelous: false), Is.EqualTo(OfficialRtPalette[3]));
                Assert.That(PreviewScreens.ResultsErrorBinColour(off, 130.0, 19.4, 49.0, 82.0, 112.0, hasMarvelous: false), Is.EqualTo(OfficialRtPalette[4]));
            });
        }

        [Test]
        public void BuildPastPlayResultSetsOfficialPaletteFlagOnlyForOfficialTypingPlays()
        {
            var now = DateTimeOffset.UtcNow;
            var officialTyping = new PlayRecord
            {
                Mode = GameMode.Typing,
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                JudgeLevel = null,
                OverallDifficulty = 5.0,
                Accuracy = 98.0,
                Grade = "S"
            };
            var legacySixTierOfficialTyping = new PlayRecord
            {
                Mode = GameMode.Typing,
                Ruleset = (int)OrtrReplay.RulesetOpenRt,
                JudgeLevel = null,
                OverallDifficulty = 5.0,
                Marvelous = 10,
                Accuracy = 98.0,
                Grade = "S"
            };
            var rhythmJudgeTyping = new PlayRecord
            {
                Mode = GameMode.Typing,
                Ruleset = (int)OrtrReplay.RulesetRhythmJudgeTyping,
                RhythmJudgeLevel = 7,
                Accuracy = 98.0,
                Grade = "S"
            };
            var maniaPlay = new PlayRecord
            {
                Mode = GameMode.Vsrg,
                Ruleset = (int)OrtrReplay.RulesetVsrgTimedOd,
                OverallDifficulty = 8.0,
                Accuracy = 98.0,
                Grade = "S"
            };

            var officialRes = Game.BuildPastPlayResult(officialTyping, preferR7: false, canExport: false, now);
            var legacyOfficialRes = Game.BuildPastPlayResult(legacySixTierOfficialTyping, preferR7: false, canExport: false, now);
            var rjRes = Game.BuildPastPlayResult(rhythmJudgeTyping, preferR7: false, canExport: false, now);
            var maniaRes = Game.BuildPastPlayResult(maniaPlay, preferR7: false, canExport: false, now);

            Assert.Multiple(() =>
            {
                Assert.That(officialRes.UseOfficialJudgmentColours, Is.True);
                Assert.That(officialRes.IsOfficialRt, Is.True);
                Assert.That(officialRes.MarvelousWindowMs, Is.EqualTo(0.0));
                Assert.That(legacyOfficialRes.UseOfficialJudgmentColours, Is.True);
                Assert.That(legacyOfficialRes.IsOfficialRt, Is.False);
                Assert.That(legacyOfficialRes.MarvelousWindowMs, Is.GreaterThan(0.0));
                Assert.That(rjRes.UseOfficialJudgmentColours, Is.False);
                Assert.That(rjRes.MarvelousWindowMs, Is.GreaterThan(0.0));
                Assert.That(maniaRes.UseOfficialJudgmentColours, Is.False);
            });
        }
    }
}
