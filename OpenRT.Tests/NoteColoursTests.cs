using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Skinning;

namespace OpenRT.Tests
{
    [TestFixture]
    public class NoteColoursTests
    {
        private static readonly Colour4 Red = Colour4.FromHex("#FF0000");
        private static readonly Colour4 Green = Colour4.FromHex("#00FF00");
        private static readonly Colour4 Blue = Colour4.FromHex("#0000FF");

        private static JObject Rgba(int r, int g, int b, double a) => new() { ["r"] = r, ["g"] = g, ["b"] = b, ["a"] = a };

        private static void AssertColour(Colour4 actual, Colour4 expected)
        {
            Assert.That(actual.R, Is.EqualTo(expected.R).Within(1e-3));
            Assert.That(actual.G, Is.EqualTo(expected.G).Within(1e-3));
            Assert.That(actual.B, Is.EqualTo(expected.B).Within(1e-3));
            Assert.That(actual.A, Is.EqualTo(expected.A).Within(1e-3));
        }

        [Test]
        public void CustomColourKeysUseTheCustomSkinLook()
        {
            var colours = new SkinColors
            {
                KeyColor = Rgba(5, 5, 5, 1),
                KeyBorderColor = Rgba(16, 16, 16, 1),
                KeyBorderThickness = 7,
                KeyPressedColor = Rgba(35, 35, 35, 1),
                KeyLabelColor = Rgba(40, 40, 40, 1),
                KeyLabelPressedColor = Rgba(255, 255, 255, 1),
                KeyLabelSize = 24
            };

            var normal = NoteColours.CustomKey(colours, pressed: false)!.Value;
            AssertColour(normal.Fill, new Colour4(5 / 255f, 5 / 255f, 5 / 255f, 1f));
            AssertColour(normal.Border, new Colour4(16 / 255f, 16 / 255f, 16 / 255f, 1f));
            Assert.That(normal.BorderWidth, Is.EqualTo(7f));
            Assert.That(normal.LabelSize, Is.EqualTo(24f));

            var pressed = NoteColours.CustomKey(colours, pressed: true)!.Value;
            AssertColour(pressed.Fill, new Colour4(35 / 255f, 35 / 255f, 35 / 255f, 1f));
            AssertColour(pressed.Border, normal.Border);
            AssertColour(pressed.Label, Colour4.White);
            Assert.That(pressed.LabelSize, Is.EqualTo(26f), "pressed labels are 2 px larger");
        }

        [Test]
        public void ATransparentPressedColourTurnsThePressedLookOff()
        {
            var colours = new SkinColors { KeyColor = Rgba(5, 5, 5, 1), KeyPressedColor = Rgba(35, 35, 35, 0) };
            Assert.That(NoteColours.HasPressedLook(colours), Is.False);
            AssertColour(NoteColours.CustomKey(colours, pressed: true)!.Value.Fill, new Colour4(5 / 255f, 5 / 255f, 5 / 255f, 1f));
        }

        [Test]
        public void PerKeySkinsHaveNoCustomLook()
        {
            Assert.That(NoteColours.CustomKey(new SkinColors(), pressed: false), Is.Null);
            Assert.That(NoteColours.HasPressedLook(new SkinColors()), Is.True);
        }

        [Test]
        public void ALegacyKeyFallsBackToTheGamesHardCodedColours()
        {
            var look = NoteColours.LegacyKey(new SkinColors(), "q", pressed: false);
            AssertColour(look.Fill, Colour4.FromHex("#2a2a3e"));
            AssertColour(look.Border, Colour4.FromHex("#444444"));
            Assert.That(look.BorderWidth, Is.EqualTo(2f));
            AssertColour(look.Label, Colour4.White);

            AssertColour(NoteColours.LegacyKey(new SkinColors(), "q", pressed: true).Fill, Colour4.FromHex("#6366f1"));
        }

        [Test]
        public void ALegacyKeyPrefersItsOwnColoursThenTheSkinWideOnes()
        {
            var colours = new SkinColors { Border = "#00FF00", Label = "#0000FF", KeyPressedColor = "#00FF00", KeyBorderThickness = 5f, LabelSize = 20f };
            colours.KeyColors["Q"] = "#FF0000";
            colours.KeyPressedColors["q"] = "#0000FF";
            colours.KeyBorderColors["q"] = "#FF0000";
            colours.KeyLabelColors["q"] = "#FF0000";

            var q = NoteColours.LegacyKey(colours, "Q", pressed: false);
            AssertColour(q.Fill, Red);
            AssertColour(q.Border, Red);
            AssertColour(q.Label, Red);
            Assert.That(q.BorderWidth, Is.EqualTo(5f));
            Assert.That(q.LabelSize, Is.EqualTo(20f));
            AssertColour(NoteColours.LegacyKey(colours, "Q", pressed: true).Fill, Blue);

            // A key without entries takes the skin-wide border, label and pressed colour.
            var w = NoteColours.LegacyKey(colours, "W", pressed: false);
            AssertColour(w.Fill, Colour4.FromHex("#2a2a3e"));
            AssertColour(w.Border, Green);
            AssertColour(w.Label, Blue);
            AssertColour(NoteColours.LegacyKey(colours, "W", pressed: true).Fill, Green);
        }

        [Test]
        public void ALegacyPressedKeyKeepsItsBorderLabelAndLabelSize()
        {
            var colours = new SkinColors { Border = "#00FF00", Label = "#0000FF", KeyLabelPressedColor = "#FF0000", LabelSize = 20f };
            var normal = NoteColours.LegacyKey(colours, "q", pressed: false);
            var pressed = NoteColours.LegacyKey(colours, "q", pressed: true);

            AssertColour(pressed.Border, normal.Border);
            AssertColour(pressed.Label, normal.Label);
            Assert.That(pressed.LabelSize, Is.EqualTo(normal.LabelSize));
        }

        [Test]
        public void ALegacyLabelSizeOfZeroIsTheGamesEighteen()
        {
            Assert.That(NoteColours.LegacyKey(new SkinColors { LabelSize = 0f }, "q", pressed: false).LabelSize, Is.EqualTo(18f));
        }

        [Test]
        public void TheSkinKindPicksTheKeyLook()
        {
            var builtIn = new SkinData { IsBuiltIn = true };
            Assert.That(NoteColours.KeyFor(builtIn, "q", pressed: false), Is.Null, "a built-in skin keeps its own look");

            var custom = new SkinData { Colors = new SkinColors { KeyColor = Rgba(5, 5, 5, 1) } };
            AssertColour(NoteColours.KeyFor(custom, "q", pressed: false)!.Value.Fill, new Colour4(5 / 255f, 5 / 255f, 5 / 255f, 1f));

            var legacy = new SkinData();
            legacy.Colors.KeyColors["q"] = "#FF0000";
            AssertColour(NoteColours.KeyFor(legacy, "q", pressed: false)!.Value.Fill, Red);
        }

        [Test]
        public void TheShippedSkinsAreBuiltIn()
        {
            var skins = new SkinManager("TestSkins");

            Assert.That(skins.CurrentSkin.Value.IsBuiltIn, Is.True);
            Assert.That(JsonConvert.DeserializeObject<SkinData>("{\"name\":\"x\"}")!.IsBuiltIn, Is.False, "a skin file is never built in");
        }

        [Test]
        public void ACustomSkinGlowsInItsPressedColourWithABlurFollowingItsAlpha()
        {
            var skin = new SkinData { Colors = new SkinColors { KeyColor = Rgba(5, 5, 5, 1), KeyPressedColor = Rgba(255, 0, 0, 0.5) } };

            var glow = NoteColours.PressGlow(skin, 40f)!.Value;
            AssertColour(glow.Colour, new Colour4(1f, 0f, 0f, 0.5f));
            Assert.That(glow.BlurPx, Is.EqualTo(75f * 0.5f * 0.4f).Within(1e-4));

            skin.Colors.KeyPressedColor = Rgba(255, 0, 0, 0);
            Assert.That(NoteColours.PressGlow(skin, 100f), Is.Null, "a transparent pressed colour has no glow");
            Assert.That(NoteColours.PressGlow(new SkinData { Colors = new SkinColors { KeyColor = Rgba(5, 5, 5, 1) } }, 0f), Is.Null);
        }

        [Test]
        public void ABuiltInSkinGlowsBlueAndAPerKeySkinNotAtAll()
        {
            var glow = NoteColours.PressGlow(new SkinData { IsBuiltIn = true }, 100f)!.Value;
            AssertColour(glow.Colour, Colour4.FromHex("#3b82f6"));
            Assert.That(glow.BlurPx, Is.EqualTo(75f));

            Assert.That(NoteColours.PressGlow(new SkinData(), 100f), Is.Null);
        }

        [Test]
        public void AHitGlowTakesTheSimultaneousColourThenSnapThenTheRing()
        {
            var colours = new SkinColors { ApproachCircleColor = "#FFFFFF", HoldNoteColor = "#0000FF" };
            AssertColour(NoteColours.HitGlow(colours, "q", false, Red, Green), Red);
            AssertColour(NoteColours.HitGlow(colours, "q", false, null, Green), Green);
            AssertColour(NoteColours.HitGlow(colours, "q", false, null, null), Colour4.White);
            AssertColour(NoteColours.HitGlow(colours, "q", true, Red, Green), Red);
            AssertColour(NoteColours.HitGlow(colours, "q", true, null, Green), Green);
            // A hold with no snap or simultaneous colour glows in its hold ring colour, not the tap's approach colour.
            AssertColour(NoteColours.HitGlow(colours, "q", true, null, null), Blue);
        }

        [Test]
        public void ATransparentSimultaneousColourGivesNoHitGlowColour()
        {
            var colours = new SkinColors { ApproachCircleColor = "#FFFFFF" };
            var clear = new Colour4(1f, 0f, 0f, 0f);
            AssertColour(NoteColours.HitGlow(colours, "q", false, clear, Green), Green);
            AssertColour(NoteColours.HitGlow(colours, "q", false, clear, null), Colour4.White);
            AssertColour(NoteColours.HitGlow(colours, "q", true, clear, null), Colour4.White);
        }

        [Test]
        public void SimultaneousBeatsSnapWhichBeatsTheSkin()
        {
            var colours = new SkinColors { ApproachCircleColor = "#FFFFFF" };
            AssertColour(NoteColours.TapRing(colours, "q", Red, Green), Red);
            AssertColour(NoteColours.TapRing(colours, "q", null, Green), Green);
            AssertColour(NoteColours.TapRing(colours, "q", null, null), Colour4.White);
        }

        [Test]
        public void TheSkinApproachColourPrefersPerKeyThenLegacyThenCustom()
        {
            var colours = new SkinColors { ApproachCircle = "#00FF00", ApproachCircleColor = "#0000FF" };
            colours.KeyApproachCircles["q"] = "#FF0000";
            AssertColour(NoteColours.SkinApproach(colours, "Q"), Red);
            AssertColour(NoteColours.SkinApproach(colours, "w"), Green);
            AssertColour(NoteColours.SkinApproach(new SkinColors { ApproachCircleColor = "#0000FF" }, "w"), Blue);
            AssertColour(NoteColours.SkinApproach(new SkinColors(), "w"), new SkinColors().Accent);
        }

        [Test]
        public void HoldColoursFollowTheGamesOrder()
        {
            var colours = new SkinColors { HoldNoteColor = "#00FF00", HoldNoteActiveColor = "#0000FF" };
            AssertColour(NoteColours.SkinHold(colours, "q", active: false)!.Value, Green);
            AssertColour(NoteColours.SkinHold(colours, "q", active: true)!.Value, Blue);

            // A per-key approach colour beats the hold colours.
            colours.KeyApproachCircles["q"] = "#FF0000";
            AssertColour(NoteColours.SkinHold(colours, "q", active: true)!.Value, Red);

            // A key's held colour counts only beside that key's own hold colour.
            colours.KeyHoldNotesActive["q"] = "#00FF00";
            AssertColour(NoteColours.SkinHold(colours, "q", active: true)!.Value, Red);
            colours.KeyHoldNotes["q"] = "#0000FF";
            AssertColour(NoteColours.SkinHold(colours, "q", active: true)!.Value, Green);
            AssertColour(NoteColours.SkinHold(colours, "q", active: false)!.Value, Blue);

            Assert.That(NoteColours.SkinHold(new SkinColors(), "q", active: false), Is.Null);
        }

        [Test]
        public void HoldRingsNeverTakeTheHeldColour()
        {
            var colours = new SkinColors { HoldNoteColor = "#00FF00", HoldNoteActiveColor = "#0000FF" };
            AssertColour(NoteColours.HoldRing(colours, "q", null, null), Green);
            AssertColour(NoteColours.HoldFill(colours, "q", true, null), Blue);
        }

        [Test]
        public void NonHexWordsReadAsWhiteInsteadOfThrowing()
        {
            AssertColour(Colour4.FromHex("global"), Colour4.White);
            AssertColour(Colour4.FromHex("orange"), Colour4.White);
            AssertColour(Colour4.FromHex("#12345g"), Colour4.White);
        }

        [Test]
        public void ColourObjectsUseChannelsFrom0To255()
        {
            var nearBlack = Colour4.FromObject(Rgba(1, 1, 1, 1), Colour4.White);
            AssertColour(nearBlack, new Colour4(1 / 255f, 1 / 255f, 1 / 255f, 1f));
        }

        [Test]
        public void HoldRingsFallBackToTheApproachColourAndFillsToTheAccent()
        {
            var colours = new SkinColors { ApproachCircleColor = "#0000FF" };
            AssertColour(NoteColours.HoldRing(colours, "q", null, null), Blue);
            AssertColour(NoteColours.HoldRing(colours, "q", null, Green), Green);
            AssertColour(NoteColours.HoldFill(colours, "q", false, null), colours.Accent.MultiplyAlpha(0.6f));
            AssertColour(NoteColours.HoldFill(colours, "q", true, null), colours.Accent.MultiplyAlpha(0.8f));
            AssertColour(NoteColours.HoldFill(colours, "q", false, Red), Red);
        }

        [Test]
        public void CssAndShortHexColoursAreRead()
        {
            AssertColour(Colour4.FromHex("rgba(255, 0, 255, 0.6)"), new Colour4(1f, 0f, 1f, 0.6f));
            AssertColour(Colour4.FromHex("rgb(0,217,255)"), new Colour4(0f, 217 / 255f, 1f, 1f));
            AssertColour(Colour4.FromHex("#f0a"), new Colour4(1f, 0f, 170 / 255f, 1f));
            AssertColour(Colour4.FromHex("rgba(nonsense)"), Colour4.White);
        }

        [Test]
        public void ASkinFileCarriesCustomColoursAndSnapOverrides()
        {
            const string json = @"{
  ""name"": ""Custom"",
  ""snapColoringEnabled"": true,
  ""snapColors"": { ""1"": ""#b1ebfe"", ""relativeSnapMode"": ""forward"" },
  ""colors"": {
    ""keyColor"": { ""r"": 5, ""g"": 5, ""b"": 5, ""a"": 1 },
    ""keyLabelSize"": 24,
    ""holdNoteColor"": ""#FFFFFF"",
    ""simultaneousNotesEnabled"": true,
    ""simultaneousNoteColor"": { ""r"": 188, ""g"": 185, ""b"": 255, ""a"": 1 }
  }
}";
            var skin = JsonConvert.DeserializeObject<SkinData>(json)!;
            Assert.That(skin.Colors.UsesCustomColours, Is.True);
            Assert.That(skin.Colors.KeyLabelSize, Is.EqualTo(24f));
            Assert.That(skin.Colors.SimultaneousNotesEnabled, Is.True);
            Assert.That(skin.SnapColoringEnabled, Is.True);
            Assert.That(skin.SnapColors!["relativeSnapMode"].ToString(), Is.EqualTo("forward"));
        }
    }
}
