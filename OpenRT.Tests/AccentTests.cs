using System;
using System.IO;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class AccentTests
    {
        private static readonly Colour4 Orange = Colour4.FromHex("#FF6A3D");
        private static readonly Colour4 Teal = Colour4.FromHex("#1F9E8E");
        private static readonly Colour4 Blue = Colour4.FromHex("#3D7BFF");

        private static AccentTransition Transition() => new(Orange) { CooldownMs = 300, DurationMs = 400 };

        [Test]
        public void AChangeWaitsForTheCooldownThenBlends()
        {
            var accent = Transition();
            accent.Update(0, Teal);

            Assert.That(accent.Update(299, Teal), Is.EqualTo(Orange), "still waiting");
            accent.Update(300, Teal);
            var halfway = accent.Update(500, Teal);
            Assert.That(halfway, Is.Not.EqualTo(Orange));
            Assert.That(halfway, Is.Not.EqualTo(Teal));
            Assert.That(accent.Update(700, Teal), Is.EqualTo(Teal));
        }

        [Test]
        public void ScrollingPastMapsOnlyBlendsToTheLastOne()
        {
            var accent = Transition();
            accent.Update(0, Teal);
            accent.Update(100, Blue);
            accent.Update(200, Teal);
            accent.Update(350, Blue);

            Assert.That(accent.Update(600, Blue), Is.EqualTo(Orange), "each change restarts the wait");
            accent.Update(650, Blue);
            Assert.That(accent.Update(1050, Blue), Is.EqualTo(Blue));
        }

        [Test]
        public void ReturningToTheShownColourDuringTheWaitChangesNothing()
        {
            var accent = Transition();
            accent.Update(0, Teal);
            accent.Update(100, Orange);

            Assert.That(accent.Update(1000, Orange), Is.EqualTo(Orange));
        }

        [Test]
        public void AChangeMidBlendFreezesTheColourThenBlendsOnFromThere()
        {
            var accent = Transition();
            accent.Update(0, Teal);
            accent.Update(300, Teal);
            var frozen = accent.Update(500, Blue);

            Assert.That(accent.Update(700, Blue), Is.EqualTo(frozen), "held while waiting");
            accent.Update(800, Blue);
            Assert.That(accent.Update(1200, Blue), Is.EqualTo(Blue));
        }

        [Test]
        public void TheAccentIsMovingFromAChangeUntilTheBlendEnds()
        {
            var accent = Transition();
            Assert.That(accent.IsMoving, Is.False, "nothing has changed yet");

            accent.Update(0, Teal);
            Assert.That(accent.IsMoving, Is.True, "waiting out the cooldown");
            accent.Update(300, Teal);
            accent.Update(500, Teal);
            Assert.That(accent.IsMoving, Is.True, "blending");
            accent.Update(700, Teal);
            Assert.That(accent.IsMoving, Is.False, "the blend has reached the target");
        }

        [Test]
        public void TheAccentIsStillAfterAChangeIsTakenBackDuringTheWait()
        {
            var accent = Transition();
            accent.Update(0, Teal);
            accent.Update(100, Orange);

            Assert.That(accent.IsMoving, Is.False);
        }

        [Test]
        public void SnapJumpsStraightToAColour()
        {
            var accent = Transition();
            accent.Snap(Blue);

            Assert.That(accent.Current, Is.EqualTo(Blue));
            Assert.That(accent.Update(10, Blue), Is.EqualTo(Blue));
        }

        [Test]
        public void HslRoundTrips()
        {
            foreach (var hex in new[] { "#FF6A3D", "#1F9E8E", "#3D7BFF", "#808080", "#000000", "#FFFFFF" })
            {
                var colour = Colour4.FromHex(hex);
                var (h, s, l) = UiColourMath.ToHsl(colour);
                var back = UiColourMath.FromHsl(h, s, l);
                Assert.That(back.R, Is.EqualTo(colour.R).Within(1e-4), hex);
                Assert.That(back.G, Is.EqualTo(colour.G).Within(1e-4), hex);
                Assert.That(back.B, Is.EqualTo(colour.B).Within(1e-4), hex);
            }
        }

        [Test]
        public void ADullArtColourBecomesAUsableAccent()
        {
            var muddy = Colour4.FromHex("#6B5E50");
            var (h, s, l) = UiColourMath.ToHsl(UiColourMath.AsAccent(muddy));
            var (originalHue, _, _) = UiColourMath.ToHsl(muddy);

            Assert.That(h, Is.EqualTo(originalHue).Within(0.5f), "the hue is kept");
            Assert.That(s, Is.GreaterThanOrEqualTo(0.45f - 1e-4f));
            Assert.That(l, Is.InRange(0.42f - 1e-4f, 0.58f + 1e-4f));
        }

        [Test]
        public void AccentTextIsWhiteOrBlackWhicheverContrastsMore()
        {
            Assert.That(UiColourMath.ContrastText(Orange), Is.EqualTo(Colour4.Black), "white on #FF6A3D is only 2.85:1");
            Assert.That(UiColourMath.ContrastText(Blue), Is.EqualTo(Colour4.Black), "white on #3D7BFF is only 3.84:1");
            Assert.That(UiColourMath.ContrastText(Colour4.FromHex("#1F3A93")), Is.EqualTo(Colour4.White));
            Assert.That(UiColourMath.ContrastText(Colour4.Black), Is.EqualTo(Colour4.White));
        }

        [Test]
        public void AccentTextMeetsWcagAaOnEveryColour()
        {
            for (int r = 0; r <= 255; r += 15)
            for (int g = 0; g <= 255; g += 15)
            for (int b = 0; b <= 255; b += 15)
            {
                var accent = new Colour4(r / 255f, g / 255f, b / 255f, 1f);
                float ratio = UiColourMath.ContrastRatio(UiColourMath.ContrastText(accent), accent);
                Assert.That(ratio, Is.GreaterThanOrEqualTo(4.5f), $"rgb({r}, {g}, {b})");
            }
        }

        [Test]
        public void PreferencesPickTheAccentAndMode()
        {
            var skin = UiSkinLoader.Parse(@"{ 'colors': { 'accent': '#FF6A3D', 'background': '#EEEEEE' },
                'dark': { 'accent': '#FF7A4D', 'background': '#111111' },
                'accentPresets': { 'teal': '#1F9E8E' } }");
            var song = Colour4.FromHex("#2050C0");

            Assert.That(skin.AccentFor(new UiPreferences { Accent = AccentSource.Preset, Preset = "teal" }, song), Is.EqualTo(Teal));
            Assert.That(skin.AccentFor(new UiPreferences { Accent = AccentSource.Preset, Preset = "missing" }, song), Is.EqualTo(Orange), "an unknown preset falls back to the skin's accent");
            Assert.That(skin.AccentFor(new UiPreferences { Accent = AccentSource.Custom, Custom = Blue }, song), Is.EqualTo(Blue));
            Assert.That(skin.AccentFor(new UiPreferences { Accent = AccentSource.Song }, song), Is.EqualTo(UiColourMath.AsAccent(song)));
            Assert.That(skin.AccentFor(new UiPreferences { Accent = AccentSource.Song, Mode = ThemeMode.Dark }, null), Is.EqualTo(Colour4.FromHex("#FF7A4D")), "no art: the mode's own accent");

            var dark = skin.Themed(ThemeMode.Dark, Teal);
            Assert.That(dark.Colours.Background, Is.EqualTo(Colour4.FromHex("#111111")));
            Assert.That(dark.Colours.Accent, Is.EqualTo(Teal));
            Assert.That(skin.Colours.Accent, Is.EqualTo(Orange), "theming does not change the skin");
            Assert.That(skin.Themed(ThemeMode.Light, Teal).Colours.Background, Is.EqualTo(Colour4.FromHex("#EEEEEE")));
        }

        [Test]
        public void ADefaultFileLaysOverTheBuiltInDefaultAndOtherSkinsStartFromIt()
        {
            string dir = Path.Combine(Path.GetTempPath(), "openrt-default-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "default.json"), "{ 'name': 'default', 'accentFill': true, 'colors': { 'accent': '#1F9E8E' } }");
                File.WriteAllText(Path.Combine(dir, "other.json"), "{ 'name': 'other', 'shape': { 'radius': 3 } }");

                var skins = UiSkinLoader.LoadAll(dir, _ => { });

                Assert.That(skins["default"].AccentFill, Is.True);
                Assert.That(skins["default"].Colours.Accent, Is.EqualTo(Teal));
                Assert.That(skins["other"].Colours.Accent, Is.EqualTo(Teal), "inherited from default.json");
                Assert.That(skins["other"].Shape.Radius, Is.EqualTo(3f));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public void TheShippedDefaultSkinHasBothModesAndPresets()
        {
            var skin = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory, _ => { })["default"];

            Assert.That(skin.Dark, Is.Not.Null);
            Assert.That(skin.AccentPresets.Count, Is.EqualTo(5));
            Assert.That(skin.Shape.Style, Is.EqualTo(SurfaceStyle.Keycap));
            Assert.That(skin.ListStyle, Is.EqualTo(ListStyle.Thumbnail));
        }
    }
}
