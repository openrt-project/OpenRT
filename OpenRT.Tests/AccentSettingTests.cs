using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Configuration;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>The default colours, the accent setting, and which skins follow it.</summary>
    [TestFixture]
    public class AccentSettingTests
    {
        private static readonly Colour4 LightPurple = Colour4.FromHex("#9333EA");
        private static readonly Colour4 DarkPurple = Colour4.FromHex("#C084FC");
        private static readonly Colour4 Orange = Colour4.FromHex("#FF6A3D");
        private static readonly ThemeMode[] Modes = { ThemeMode.Light, ThemeMode.Dark };

        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-accent-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static UiSkin Shipped() => UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory, _ => { })["default"];

        private SkinManager Skins() => new(Path.Combine(dir, "Skins"));

        private static UiPreferences Ready(string name, ThemeMode mode) => new() { Mode = mode, Accent = AccentSource.Preset, Preset = name };

        private static UiPreferences Own(string hex, ThemeMode mode) => new() { Mode = mode, Accent = AccentSource.Custom, Custom = Colour4.FromHex(hex) };

        [Test]
        public void SettingsWrittenWithoutAnAccentLoadWithThePurpleDefault()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName), "{ \"ui.mode\": \"Dark\" }");
            var skins = Skins();
            using var store = new SettingsStore(dir, _ => { });

            skins.Accent.Bind(store);

            var ui = Shipped();
            Assert.Multiple(() =>
            {
                Assert.That(skins.Accent.Source.Value, Is.EqualTo(AccentSource.Preset));
                Assert.That(skins.Accent.Preset.Value, Is.Empty);
                Assert.That(ui.AccentFor(skins.Accent.Preferences(ThemeMode.Light), null), Is.EqualTo(LightPurple));
                Assert.That(ui.AccentFor(skins.Accent.Preferences(ThemeMode.Dark), null), Is.EqualTo(DarkPurple));
                Assert.That(ui.AccentPresets.Keys.First(), Is.EqualTo("purple"));
            });
        }

        [Test]
        public void AReadyColourAndAnOwnColourSurviveARestart()
        {
            using (var store = new SettingsStore(dir, _ => { }))
            {
                var skins = Skins();
                skins.Accent.Bind(store);
                skins.Accent.Preset.Value = "teal";
                skins.Accent.Own.Value = "#123ABC";
            }

            var restarted = Skins();
            using (var store = new SettingsStore(dir, _ => { }))
            {
                restarted.Accent.Bind(store);
                Assert.That(restarted.Accent.Preset.Value, Is.EqualTo("teal"));
                Assert.That(restarted.Accent.Own.Value, Is.EqualTo("#123ABC"));
                restarted.Accent.Source.Value = AccentSource.Custom;
            }

            var again = Skins();
            using var last = new SettingsStore(dir, _ => { });
            again.Accent.Bind(last);
            Assert.That(again.Accent.Source.Value, Is.EqualTo(AccentSource.Custom));
            Assert.That(again.Accent.OwnColour, Is.EqualTo(Colour4.FromHex("#123ABC")));
        }

        [Test]
        public void TheFiveReadyColoursAreOfferedInOrderAndNoneIsShadedOnLightPanels()
        {
            var ui = Shipped();

            Assert.That(ui.AccentPresets.Keys, Is.EqualTo(new[] { "purple", "blue", "teal", "orange", "magenta" }));
            Assert.That(ui.AccentPresets.Values,
                Is.EqualTo(new[] { "#9333EA", "#256FF5", "#0E9384", "#E2521F", "#C935B8" }.Select(Colour4.FromHex)));
            Assert.Multiple(() =>
            {
                foreach (var (name, colour) in ui.AccentPresets)
                    Assert.That(ui.AccentFor(Ready(name, ThemeMode.Light), null), Is.EqualTo(colour), name);
            });
        }

        [Test]
        public void EveryReadyColourReadsOnBothThemesWithReadableTextOnIt()
        {
            var ui = Shipped();
            Assert.Multiple(() =>
            {
                foreach (var name in ui.AccentPresets.Keys)
                foreach (var mode in Modes)
                {
                    var themed = ui.Themed(mode, ui.AccentFor(Ready(name, mode), null));
                    var c = themed.Colours;
                    Assert.That(UiColourMath.ContrastRatio(c.Accent, c.Surface), Is.GreaterThanOrEqualTo(3.0f), $"{name} {mode} on surface");
                    Assert.That(UiColourMath.ContrastRatio(c.Accent, c.Raised), Is.GreaterThanOrEqualTo(3.0f), $"{name} {mode} on raised");
                    Assert.That(UiColourMath.ContrastRatio(c.OnAccent, c.Accent), Is.GreaterThanOrEqualTo(4.5f), $"text on {name} {mode}");
                }
            });
        }

        [Test]
        public void AColourThatReadsIsKeptAndOneThatDoesNotIsShadedInItsOwnHue()
        {
            var ui = Shipped();

            Assert.That(ui.AccentFor(Own("#FF6A3D", ThemeMode.Dark), null), Is.EqualTo(Orange), "reads on dark panels as picked");
            var light = ui.AccentFor(Own("#FF6A3D", ThemeMode.Light), null);
            Assert.That(light, Is.Not.EqualTo(Orange));
            Assert.That(UiColourMath.ToHsl(light).H, Is.EqualTo(UiColourMath.ToHsl(Orange).H).Within(1.5f));

            var navy = ui.AccentFor(Own("#101060", ThemeMode.Dark), null);
            Assert.That(UiColourMath.ContrastRatio(navy, ui.Dark!.Raised), Is.GreaterThanOrEqualTo(3.0f));
        }

        [Test]
        public void EveryAccentKeepsTextOnItAndAccentTextElsewhereReadable(
            [Values("purple", "blue", "teal", "orange", "magenta", "#FFFF00", "#101010", "#808080")] string accent,
            [Values(ThemeMode.Light, ThemeMode.Dark)] ThemeMode mode)
        {
            var ui = Shipped();
            var preferences = accent.StartsWith('#') ? Own(accent, mode) : Ready(accent, mode);
            var c = PreviewTheme.For(ui, preferences)(PreviewData.Samples().Charts[0]).Colours;
            // Lane previews and the dimmed song art stay dark in the light theme.
            var lane = Colour4.FromHex("#2B2A2A");

            Assert.Multiple(() =>
            {
                Assert.That(UiColourMath.ContrastRatio(c.OnAccent, c.Accent), Is.GreaterThanOrEqualTo(4.5f), "text on the accent");
                Assert.That(UiColourMath.ContrastRatio(UiColourMath.Faded(c.OnAccent, c.Accent, 0.78f), c.Accent), Is.GreaterThanOrEqualTo(4.5f), "secondary text on the accent");
                Assert.That(UiColourMath.ContrastRatio(c.AccentOn(c.Raised, 4.5), c.Raised), Is.GreaterThanOrEqualTo(4.5f), "accent text on a panel");
                Assert.That(UiColourMath.ContrastRatio(c.AccentOn(lane, 4.5), lane), Is.GreaterThanOrEqualTo(4.5f), "accent text on a dark lane");
                Assert.That(UiColourMath.ContrastRatio(c.AccentOn(lane), lane), Is.GreaterThanOrEqualTo(3.0f), "an accent line on a dark lane");
            });
        }

        [Test]
        public void ADarkSurfaceInTheLightThemeTakesTheDarkThemesAccent()
        {
            var ui = Shipped();
            var chart = PreviewData.Samples().Charts[0];
            var lane = Colour4.FromHex("#2B2A2A");

            var purple = PreviewTheme.For(ui, new UiPreferences())(chart).Colours;
            Assert.That(purple.AccentOn(lane), Is.EqualTo(DarkPurple));
            Assert.That(purple.AccentOn(purple.Surface), Is.EqualTo(LightPurple));

            // Yellow is shaded for light panels; on a dark surface it is the yellow that was picked.
            var yellow = PreviewTheme.For(ui, Own("#FFFF00", ThemeMode.Light))(chart).Colours;
            Assert.That(yellow.Accent, Is.Not.EqualTo(Colour4.FromHex("#FFFF00")));
            Assert.That(yellow.AccentOn(lane), Is.EqualTo(Colour4.FromHex("#FFFF00")));
        }

        [Test]
        public void SecondaryTextOnTheAccentIsOnlyAsFaintAsStaysReadable()
        {
            var purple = UiColourMath.Faded(Colour4.White, LightPurple, 0.78f);
            var tight = UiColourMath.Faded(Colour4.Black, Colour4.FromHex("#E2521F"), 0.78f);

            Assert.That(tight.A, Is.GreaterThan(0.78f), "the usual opacity would leave 4.46:1");
            Assert.That(UiColourMath.ContrastRatio(tight, Colour4.FromHex("#E2521F")), Is.GreaterThanOrEqualTo(4.5f));
            Assert.That(purple.A, Is.GreaterThanOrEqualTo(0.78f));
            for (int r = 0; r <= 255; r += 15)
            for (int g = 0; g <= 255; g += 15)
            for (int b = 0; b <= 255; b += 15)
            {
                var accent = new Colour4(r / 255f, g / 255f, b / 255f, 1f);
                var faded = UiColourMath.Faded(UiColourMath.ContrastText(accent), accent, 0.78f);
                Assert.That(UiColourMath.ContrastRatio(faded, accent), Is.GreaterThanOrEqualTo(4.5f), $"rgb({r}, {g}, {b})");
            }
        }

        [Test]
        public void TheShippedJudgmentColoursHaveALightAndADarkSet()
        {
            var ui = Shipped();
            var light = ui.Themed(ThemeMode.Light, LightPurple).Judgements;
            var dark = ui.Themed(ThemeMode.Dark, DarkPurple).Judgements;

            Assert.That(new[] { light.Marvelous, light.Perfect, light.Great, light.Good, light.Bad, light.Miss },
                Is.EqualTo(new[] { "#0B7285", "#8F6B00", "#17804A", "#2360D8", "#C01F7C", "#CC2B2B" }.Select(Colour4.FromHex)));
            Assert.That(new[] { dark.Marvelous, dark.Perfect, dark.Great, dark.Good, dark.Bad, dark.Miss },
                Is.EqualTo(new[] { "#2EF0F5", "#FFCB3D", "#34D17F", "#3F8CFF", "#FF4FB8", "#FF4B4B" }.Select(Colour4.FromHex)));
            Assert.That(UiContrastCheck.Report(ui), Is.Empty);
        }

        [Test]
        public void ASkinWithItsOwnJudgmentColoursKeepsThemInBothThemes()
        {
            File.WriteAllText(Path.Combine(dir, "default.json"), File.ReadAllText(Path.Combine(UiSkinLoader.DefaultDirectory, "default.json")));
            File.WriteAllText(Path.Combine(dir, "mine.json"), "{ 'name': 'mine', 'judgements': { 'miss': '#010203' } }");

            var mine = UiSkinLoader.LoadAll(dir, _ => { })["mine"];

            Assert.That(mine.ModeJudgements(ThemeMode.Light).Miss, Is.EqualTo(Colour4.FromHex("#010203")));
            Assert.That(mine.ModeJudgements(ThemeMode.Dark).Miss, Is.EqualTo(Colour4.FromHex("#010203")));
            Assert.That(mine.ModeJudgements(ThemeMode.Dark).Great, Is.EqualTo(Colour4.FromHex("#34D17F")), "the rest follows the default");
        }

        [Test]
        public void TheHintNamesOnlyBadOrMiss()
        {
            var ui = Shipped();

            Assert.Multiple(() =>
            {
                Assert.That(ui.MistakeLookalike(Ready("orange", ThemeMode.Light)), Is.EqualTo("Miss"));
                Assert.That(ui.MistakeLookalike(Ready("magenta", ThemeMode.Light)), Is.EqualTo("Bad"));
                Assert.That(ui.MistakeLookalike(Own("#FF6A3D", ThemeMode.Dark)), Is.EqualTo("Miss"));
                Assert.That(ui.MistakeLookalike(new UiPreferences()), Is.Null, "the default purple");
                Assert.That(ui.MistakeLookalike(Ready("purple", ThemeMode.Dark)), Is.Null);
                Assert.That(ui.MistakeLookalike(Ready("blue", ThemeMode.Light)), Is.Null, "near Good, which is no mistake");
                Assert.That(ui.MistakeLookalike(Ready("teal", ThemeMode.Light)), Is.Null, "near Great");
                Assert.That(ui.MistakeLookalike(Own("#3F8CFF", ThemeMode.Dark)), Is.Null, "the Good blue itself");
            });
        }

        [Test]
        public void AnUnknownReadyColourAndADamagedOwnColourFallBackToTheDefault()
        {
            File.WriteAllText(Path.Combine(dir, SettingsStore.FileName),
                "{ \"ui.accentSource\": \"preset\", \"ui.accentPreset\": \"sparkle\", \"ui.accentColour\": \"not a colour\" }");
            var skins = Skins();
            using var store = new SettingsStore(dir, _ => { });
            var ui = Shipped();

            skins.Accent.Bind(store);

            Assert.That(ui.AccentFor(skins.Accent.Preferences(ThemeMode.Light), null), Is.EqualTo(LightPurple), "unknown ready color");
            Assert.That(ui.AccentFor(skins.Accent.Preferences(ThemeMode.Dark), null), Is.EqualTo(DarkPurple));
            skins.Accent.Source.Value = AccentSource.Custom;
            Assert.That(skins.Accent.OwnColour, Is.EqualTo(LightPurple), "damaged own color");
            Assert.That(ui.AccentFor(skins.Accent.Preferences(ThemeMode.Dark), null), Is.EqualTo(DarkPurple));
        }

        private const string StatedColors = "\"accent\": \"#112233\", \"judgmentMarvelous\": \"#010203\", \"judgmentMiss\": \"#040506\"";

        // A lane skin as a folder or a package holds it, naming the accent and two judgment colours, or none of them.
        private void WriteLaneSkin(string format, bool states)
        {
            string skinsDirectory = Path.Combine(dir, "Skins");
            Directory.CreateDirectory(skinsDirectory);
            if (format == "skin.json")
            {
                string folder = Path.Combine(skinsDirectory, "Lanes");
                Directory.CreateDirectory(folder);
                string colors = states ? $"\"colors\": {{ {StatedColors} }}, " : "";
                File.WriteAllText(Path.Combine(folder, "skin.json"), $"{{ \"name\": \"Lanes\", {colors}\"vsrg\": {{}} }}");
                return;
            }

            string named = states ? "\"accent\": \"#112233\", \"judgments\": { \"colors\": { \"marvelous\": \"#010203\", \"miss\": \"#040506\" } }, " : "";
            using var package = PackageArchive.Create();
            package.SetEntry(OrtsPackage.SkinEntryName, Encoding.UTF8.GetBytes($"{{ \"version\": [1, 1], \"name\": \"Lanes\", {named}\"vsrg\": {{}} }}"),
                CompressionLevel.Optimal);
            package.Save(Path.Combine(skinsDirectory, "Lanes.orts"));
        }

        [TestCase("skin.json", "#2EF0F5")]
        [TestCase(".orts", "#C3B5FF")]
        public void ALaneSkinThatNamesNoColoursLooksAsItDidInPlay(string format, string textDefault)
        {
            WriteLaneSkin(format, states: false);
            var skins = Skins();
            skins.ApplyAccent(Colour4.FromHex("#0E9384"));
            skins.SelectVsrgSkin("Lanes");
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());

            Assert.Multiple(() =>
            {
                Assert.That(playfield.ScoreHUD.AccentColour, Is.EqualTo(Colour4.FromHex("#0E9384")), "the typing skin's accent");
                Assert.That(playfield.URBar.TickColour(HitResult.Marvelous), Is.EqualTo(Colour4.FromHex("#2EF0F5")));
                Assert.That(playfield.URBar.TickColour(HitResult.Great), Is.EqualTo(Colour4.FromHex("#34D17F")));
                Assert.That(playfield.URBar.TickColour(HitResult.Miss), Is.EqualTo(Colour4.FromHex("#FF4B4B")));
                Assert.That(playfield.URBar.GetActiveBands()[0].Color, Is.EqualTo(Colour4.FromHex("#2EF0F5")));
                Assert.That(skins.CurrentVsrgSkin.Value.Colors.JudgmentMarvelousHex, Is.EqualTo(textDefault), "the judgment text is as it was");
            });
        }

        [TestCase("skin.json", "#38BDF8")]
        [TestCase(".orts", "#7BE495")]
        public void ALaneSkinThatNamesColoursShowsThemInPlay(string format, string ownGreat)
        {
            WriteLaneSkin(format, states: true);
            var skins = Skins();
            skins.SelectVsrgSkin("Lanes");
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());

            Assert.Multiple(() =>
            {
                Assert.That(playfield.ScoreHUD.AccentColour, Is.EqualTo(Colour4.FromHex("#112233")));
                Assert.That(playfield.URBar.TickColour(HitResult.Marvelous), Is.EqualTo(Colour4.FromHex("#010203")));
                Assert.That(playfield.URBar.TickColour(HitResult.Miss), Is.EqualTo(Colour4.FromHex("#040506")));
                Assert.That(playfield.URBar.TickColour(HitResult.Great), Is.EqualTo(Colour4.FromHex(ownGreat)),
                    "not named: the skin's own default, as its judgment text shows it");
            });
        }

        [Test]
        public void PerfectAndGreatStayApartOnTheTimingBarWithASkinOfNearColors()
        {
            string folder = Path.Combine(dir, "Skins", "Green");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), "{ \"name\": \"Green\", \"colors\": { \"judgment300\": \"#34D399\", \"judgment100\": \"#60A5FA\" } }");
            var skins = Skins();
            skins.SelectSkin("Green");
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Green"));
            var bar = new URBarDrawable(new ScoreProcessor(), skins);

            var perfect = bar.TickColour(HitResult.Perfect);
            var great = bar.TickColour(HitResult.Great);

            Assert.That(UiColourMath.PerceptualDistance(perfect, great), Is.GreaterThan(0.1f), $"{perfect} and {great}");
        }

        [Test]
        public void TypedCharactersReadInTheBoxAndOnTheGlowsHalos(
            [Values("purple", "blue", "teal", "orange", "magenta", "#FFFF00", "#101010", "#808080")] string accent,
            [Values(ThemeMode.Light, ThemeMode.Dark)] ThemeMode mode,
            [Values(null, "#FFFFFF80")] string? skinGlow)
        {
            var ui = Shipped();
            var preferences = accent.StartsWith('#') ? Own(accent, mode) : Ready(accent, mode);
            var c = PreviewTheme.For(ui, preferences)(PreviewData.Samples().Charts[0]).Colours;

            var style = TypingStyle.Section(c, 9f, new SkinColors { TypingGlowColor = skinGlow });

            // The box lies on the dark playfield; a letter beside the current one lies on all of the glow's halos.
            var box = UiPainter.Over(style.Background, Colour4.Black);
            var lit = box;
            for (int i = 0; i < TypingStyle.GlowHalos; i++)
                lit = UiPainter.Over(style.Glow.MultiplyAlpha(TypingStyle.GlowHaloAlpha * style.GlowStrength), lit);
            Assert.That(UiColourMath.ContrastRatio(style.Correct, box), Is.GreaterThanOrEqualTo(4.5f), "in the box");
            Assert.That(UiColourMath.ContrastRatio(style.Correct, lit), Is.GreaterThanOrEqualTo(4.5f), "on the halos");
        }

        [Test]
        public void TheSettingsRowsOfferTheReadyColoursAndShowTheHint()
        {
            var skins = Skins();
            var ui = Shipped();
            using var audio = new AudioManager();
            var environment = new SettingsEnvironment(skins, audio, () => new[] { "default" }, () => "default", _ => { }, () => false,
                () => { }, () => { }, AccentSkin: () => ui);
            var screen = new SettingsScreen(environment, () => { });
            var sidebar = new SettingsSidebar(environment, () => { }, (_, _) => { });
            string[] Appearance(System.Collections.Generic.IReadOnlyList<SettingInfo> settings) =>
                settings.Where(s => s.Section == Texts.Settings.SectionMenuLook()).Select(s => s.Label).Take(3).ToArray();
            void Focus(string label)
            {
                screen.SelectSection(Texts.Settings.SectionMenuLook());
                for (int i = 0; i < 20 && screen.FocusedRow != label; i++) screen.HandleKey(Key.Down, ModifierKeys.None);
                Assert.That(screen.FocusedRow, Is.EqualTo(label));
            }
            void Step(Key key, int times)
            {
                for (int i = 0; i < times; i++) screen.HandleKey(key, ModifierKeys.None);
            }

            var without = new[] { Texts.Settings.MenuTheme(), Texts.Settings.HighlightColour(), Texts.Settings.MenuSkin() };
            var with = new[] { Texts.Settings.MenuTheme(), Texts.Settings.HighlightColour(), Texts.Settings.OwnHighlightColour() };
            Assert.That(Appearance(screen.Settings), Is.EqualTo(without), "not listed while a ready color is in use");
            Assert.That(Appearance(sidebar.Settings), Is.EqualTo(without));

            // Purple is the first option and the one shown before any choice, so three steps right is the fourth.
            Focus(Texts.Settings.HighlightColour());
            Step(Key.Right, 3);
            Assert.That(skins.Accent.Preset.Value, Is.EqualTo("orange"));
            Assert.That(screen.ChoiceNote(Texts.Settings.HighlightColour()), Is.EqualTo(Texts.Settings.HighlightLikeJudgment(Texts.Common.SixthTier())));
            Step(Key.Left, 3);
            Assert.That(skins.Accent.Preset.Value, Is.EqualTo("purple"));
            Assert.That(screen.ChoiceNote(Texts.Settings.HighlightColour()), Is.Null);

            // Past the last ready colour is the player's own.
            Step(Key.Right, ui.AccentPresets.Count);
            Assert.That(skins.Accent.Source.Value, Is.EqualTo(AccentSource.Custom));
            Assert.That(screen.FocusedRow, Is.EqualTo(Texts.Settings.HighlightColour()), "the focus stays on the row that was changed");
            Assert.That(Appearance(screen.Settings), Is.EqualTo(with));
            Assert.That(Appearance(sidebar.Settings), Is.EqualTo(with));
            Assert.That(screen.OpenColourPicker(Texts.Settings.OwnHighlightColour()), Is.True);
            screen.CloseColourPicker();
            skins.Accent.Own.Value = "#FF6A3D";
            Assert.That(screen.ChoiceNote(Texts.Settings.OwnHighlightColour()), Is.EqualTo(Texts.Settings.HighlightLikeJudgment(Texts.Common.SixthTier())));
            Assert.That(screen.ChoiceNote(Texts.Settings.HighlightColour()), Is.Null, "the hint sits under the row holding the color");

            Focus(Texts.Settings.HighlightColour());
            Step(Key.Left, 1);
            Assert.That(Appearance(screen.Settings), Is.EqualTo(without), "gone again with a ready color");
        }

        [Test]
        public void TheBuiltInSkinsForTypingAndLanesFollowTheAccentAndEveryOtherSkinKeepsItsColours()
        {
            string folder = Path.Combine(dir, "Skins", "Mine");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), "{ \"name\": \"Mine\", \"colors\": { \"accent\": \"#112233\", \"keyPressed\": \"#445566\" }, \"vsrg\": {} }");
            var skins = Skins();
            var typing = skins.CurrentSkin.Value;
            var lanes = skins.CurrentVsrgSkin.Value;

            Assert.That(typing.Colors.AccentHex, Is.EqualTo("#C084FC"), "purple before any choice");
            Assert.That(lanes.Vsrg!.ResolveReceptorPressedColor(), Is.EqualTo(DarkPurple));

            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            Assert.Multiple(() =>
            {
                Assert.That(typing.Colors.AccentHex, Is.EqualTo("#1F9E8E"));
                Assert.That(typing.Colors.KeyPressedHex, Is.EqualTo("#1F9E8E"));
                Assert.That(lanes.Colors.AccentHex, Is.EqualTo("#1F9E8E"));
                Assert.That(lanes.Vsrg!.ResolveReceptorPressedColor(), Is.EqualTo(Colour4.FromHex("#1F9E8E")));
                Assert.That(lanes.Vsrg.ResolveColumnColor(KeymodeKey.Vsrg(8, 1UL), 0), Is.EqualTo(Colour4.FromHex("#FF4040")), "the scratch lane");

                skins.SelectSkin("Mine");
                Assert.That(skins.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#112233"));
                Assert.That(skins.CurrentSkin.Value.Colors.KeyPressedHex, Is.EqualTo("#445566"));
                skins.SelectSkin("Classic");
                Assert.That(skins.CurrentSkin.Value.Colors.AccentHex, Is.EqualTo("#00D9FF"));
            });
        }

        [Test]
        public void ThePressGlowOfTheBuiltInOpenRtKeysFollowsTheAccent()
        {
            var skins = Skins();
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            Assert.That(NoteColours.PressGlow(skins.CurrentSkin.Value, 100f)!.Value.Colour, Is.EqualTo(Colour4.FromHex("#1F9E8E")));
            skins.SelectSkin("Classic");
            Assert.That(NoteColours.PressGlow(skins.CurrentSkin.Value, 100f)!.Value.Colour, Is.EqualTo(NoteColours.DefaultGlowColour));
        }

        [Test]
        public void TheBuiltInSkinsUseTheStandardJudgmentColours()
        {
            var skins = Skins();

            foreach (var skin in new[] { skins.CurrentSkin.Value, skins.CurrentVsrgSkin.Value })
            {
                var c = skin.Colors;
                Assert.That(new[] { c.JudgmentMarvelousHex, c.Judgment300Hex, c.Judgment200Hex, c.Judgment100Hex, c.Judgment50Hex, c.JudgmentMissHex },
                    Is.EqualTo(new[] { "#2EF0F5", "#FFCB3D", "#34D17F", "#3F8CFF", "#FF4FB8", "#FF4B4B" }), skin.Name);
            }
        }

        [Test]
        public void ASavedBuiltInSkinKeepsTheColoursItShowed()
        {
            var skins = Skins();
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            var typing = SkinFile.ToOrtsSkin(skins.CurrentSkin.Value);

            Assert.That(typing.Accent, Is.EqualTo("#1F9E8E"));
            Assert.That(typing.Keys.PressedFill, Is.EqualTo("#1F9E8E"));
            Assert.That(typing.Judgments.Colors.Marvelous, Is.EqualTo("#2EF0F5"));
            Assert.That(typing.Judgments.Colors.Miss, Is.EqualTo("#FF4B4B"));
        }

        [Test]
        public void ASkinFileThatLeavesColoursOutLooksAsItDidBefore()
        {
            string folder = Path.Combine(dir, "Skins", "Bare");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), "{ \"name\": \"Bare\", \"vsrg\": {} }");
            var skins = Skins();
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));
            var bare = skins.FolderSkins.Single().Skin;

            Assert.Multiple(() =>
            {
                Assert.That(bare.Colors.AccentHex, Is.EqualTo("#8B5CF6"));
                Assert.That(bare.Colors.KeyPressedHex, Is.EqualTo("#8B5CF6"));
                Assert.That(bare.Colors.JudgmentMarvelousHex, Is.EqualTo("#2EF0F5"));
                Assert.That(bare.Colors.JudgmentMissHex, Is.EqualTo("#EF4444"));
                Assert.That(bare.Vsrg!.ReceptorPressedColor, Is.EqualTo("#FF6A3D"));
                Assert.That(bare.Vsrg.ScratchColor, Is.EqualTo("#FF6A3D"));

                // What an .orts package means where it leaves a colour out.
                var orts = new OrtsSkin();
                Assert.That(orts.Accent, Is.EqualTo("#FF6A3D"));
                Assert.That(orts.Judgments.Colors.Marvelous, Is.EqualTo("#C3B5FF"));
                Assert.That(orts.Judgments.Colors.Miss, Is.EqualTo("#FF5C6C"));
            });
        }

        [Test]
        public void ANewCustomSkinTakesTheNewColoursAndThenKeepsThem()
        {
            var skins = Skins();
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            var typing = SkinEditSession.Open(skins, _ => { })!.Skin;
            var lanes = SkinEditSession.OpenVsrg(skins, _ => { })!.Skin;
            skins.ApplyAccent(Orange);

            Assert.Multiple(() =>
            {
                Assert.That(typing.IsBuiltIn, Is.False);
                Assert.That(typing.Colors.AccentHex, Is.EqualTo("#1F9E8E"));
                Assert.That(typing.Colors.JudgmentMarvelousHex, Is.EqualTo("#2EF0F5"));
                Assert.That(typing.Colors.JudgmentMissHex, Is.EqualTo("#FF4B4B"));
                foreach (var custom in new[] { typing, lanes })
                {
                    Assert.That(NoteColours.CustomKey(custom.Colors, pressed: true)!.Value.Fill, Is.EqualTo(Colour4.FromHex("#1F9E8E")), custom.Name);
                    Assert.That(NoteColours.PressGlow(custom, 100f)!.Value.Colour, Is.EqualTo(Colour4.FromHex("#1F9E8E")), custom.Name);
                }
                Assert.That(lanes.Colors.AccentHex, Is.EqualTo("#1F9E8E"));
                Assert.That(lanes.Colors.Judgment300Hex, Is.EqualTo("#FFCB3D"));
                Assert.That(lanes.Vsrg!.ReceptorPressedColor, Is.EqualTo("#1F9E8E"));
                Assert.That(lanes.Vsrg.ResolveColumnColor(KeymodeKey.Vsrg(8, 1UL), 0), Is.EqualTo(Colour4.FromHex("#FF4040")));
            });
        }

        [Test]
        public void TheTimingBarTakesItsColoursFromTheSkin()
        {
            var skins = Skins();
            var skin = skins.CurrentSkin.Value;
            var scores = new ScoreProcessor();
            var bar = new URBarDrawable(scores, skins);
            skin.Colors.JudgmentMarvelousHex = "#010203";
            skin.Colors.JudgmentMissHex = "#040506";
            var marvelous = Colour4.FromHex("#010203");

            Assert.That(bar.TickColour(HitResult.Marvelous), Is.EqualTo(marvelous));
            Assert.That(bar.TickColour(HitResult.Miss), Is.EqualTo(Colour4.FromHex("#040506")));
            Assert.That(bar.GetActiveBands()[0].Color, Is.EqualTo(marvelous), "score processor windows");

            bar.SetActiveRuleset(CustomRulesetPresets.VsrgContinuous(4));
            Assert.That(bar.GetActiveBands()[0].Color, Is.EqualTo(marvelous), "the play's ruleset");
        }

        [Test]
        public void PresetRulesetsStateTheStandardColoursWithoutChangingWhatTheyJudge()
        {
            var preset = CustomRulesetPresets.VsrgContinuous(4);

            Assert.That(preset.Judgements.Select(t => t.ColorHex),
                Is.EqualTo(new[] { "#2EF0F5", "#FFCB3D", "#34D17F", "#3F8CFF", "#FF4FB8", "#FF4B4B" }));
            var recoloured = preset.Clone();
            recoloured.Judgements[0].ColorHex = "#66E6FF";
            Assert.That(recoloured.CalculateFunctionalHash(), Is.EqualTo(preset.CalculateFunctionalHash()));
        }
    }
}
