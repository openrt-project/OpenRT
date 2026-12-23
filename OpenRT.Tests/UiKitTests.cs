using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiKitTests
    {
        private string dir = "";

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-skins-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static string Ids(IReadOnlyList<SectionSlot> slots) => string.Join(",", slots.Select(s => s.ToString()));

        [Test]
        public void ASkinOverridesOnlyWhatItSets()
        {
            var skin = UiSkinLoader.Parse("{ 'name': 'mine', 'colors': { 'accent': '#FF0000' }, 'shape': { 'radius': 4 } }");

            Assert.That(skin.Colours.Accent, Is.EqualTo(Colour4.FromHex("#FF0000")));
            Assert.That(skin.Shape.Radius, Is.EqualTo(4f));
            Assert.That(skin.Colours.Background, Is.EqualTo(UiSkin.CreateDefault().Colours.Background));
            Assert.That(skin.Shape.Gap, Is.EqualTo(UiSkin.CreateDefault().Shape.Gap));
        }

        [Test]
        public void ColoursReadHexWithAlphaAndSkinObjects()
        {
            var skin = UiSkinLoader.Parse("{ 'colors': { 'edge': '#FFFFFF80', 'text': { 'r': 255, 'g': 0, 'b': 0, 'a': 1 } } }");

            Assert.That(skin.Colours.Edge.A, Is.EqualTo(128f / 255f).Within(1e-6));
            Assert.That(skin.Colours.Text, Is.EqualTo(new Colour4(1f, 0f, 0f, 1f)));
        }

        [Test]
        public void ASkinRoundTripsThroughJson()
        {
            var skin = UiSkinLoader.Parse("{ 'name': 'trip', 'tintFromSong': true, 'shape': { 'style': 'keycap' }, 'type': { 'numberFace': 'mono' } }");
            var json = JObject.FromObject(skin, UiSkinLoader.Serializer).ToString();

            var again = UiSkinLoader.Parse(json);

            Assert.That(again.Name, Is.EqualTo("trip"));
            Assert.That(again.TintFromSong, Is.True);
            Assert.That(again.Shape.Style, Is.EqualTo(SurfaceStyle.Keycap));
            Assert.That(again.Type.NumberFace, Is.EqualTo(FontFace.Mono));
            Assert.That(again.Colours.Accent, Is.EqualTo(skin.Colours.Accent));
            Assert.That(Ids(again.Layout("songSelect").Region("left")), Is.EqualTo(Ids(skin.Layout("songSelect").Region("left"))));
        }

        [Test]
        public void ExtendsLaysASkinOverItsBaseAndReplacesRegionsWhole()
        {
            File.WriteAllText(Path.Combine(dir, "base.json"), "{ 'name': 'base', 'colors': { 'accent': '#00FF00', 'text': '#111111' }, 'layouts': { 'songSelect': { 'left': ['hero', 'stats'] } } }");
            File.WriteAllText(Path.Combine(dir, "child.json"), "{ 'name': 'child', 'extends': 'base', 'colors': { 'text': '#222222' }, 'layouts': { 'songSelect': { 'left': ['stats'] } } }");

            var skins = UiSkinLoader.LoadAll(dir, _ => { });
            var child = skins["child"];

            Assert.That(child.Colours.Accent, Is.EqualTo(Colour4.FromHex("#00FF00")), "inherited from base");
            Assert.That(child.Colours.Text, Is.EqualTo(Colour4.FromHex("#222222")), "overridden");
            Assert.That(Ids(child.Layout("songSelect").Region("left")), Is.EqualTo("stats"));
            Assert.That(child.Layout("songSelect").Region("right").Count, Is.GreaterThan(0), "regions the skin does not set come from the default");
        }

        [Test]
        public void BrokenSkinsAreReportedAndLeftOut()
        {
            File.WriteAllText(Path.Combine(dir, "loop-a.json"), "{ 'name': 'a', 'extends': 'b' }");
            File.WriteAllText(Path.Combine(dir, "loop-b.json"), "{ 'name': 'b', 'extends': 'a' }");
            File.WriteAllText(Path.Combine(dir, "orphan.json"), "{ 'name': 'orphan', 'extends': 'nowhere' }");
            File.WriteAllText(Path.Combine(dir, "typo.json"), "{ 'name': 'typo', 'colours': { } }");
            File.WriteAllText(Path.Combine(dir, "garbage.json"), "{ not json");
            var reports = new List<string>();

            var skins = UiSkinLoader.LoadAll(dir, reports.Add);

            Assert.That(skins.Keys, Is.EquivalentTo(new[] { UiSkinLoader.DefaultName }));
            Assert.That(reports.Any(r => r.Contains("ERR_UI_SKIN_EXTENDS_CYCLE")), Is.True);
            Assert.That(reports.Any(r => r.Contains("ERR_UI_SKIN_BASE_MISSING")), Is.True);
            Assert.That(reports.Any(r => r.Contains("ERR_UI_SKIN_INVALID")), Is.True, "an unknown key such as 'colours' is a typo, not ignored");
            Assert.That(reports.Any(r => r.Contains("ERR_UI_SKIN_UNREADABLE")), Is.True);
        }

        [Test]
        public void WithoutAnySkinFilesTheDefaultIsAvailable()
        {
            var skins = UiSkinLoader.LoadAll(Path.Combine(dir, "missing"), _ => { });

            Assert.That(skins[UiSkinLoader.DefaultName].Layout("results").Region("left").Count, Is.GreaterThan(0));
        }

        [Test]
        public void TheBundledSkinsLoadWithoutErrors()
        {
            var reports = new List<string>();
            var skins = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory, reports.Add);

            Assert.That(reports, Is.Empty);
            Assert.That(skins.ContainsKey(UiSkinLoader.DefaultName), Is.True);
        }

        [Test]
        public void SlotsParseTheirSizes()
        {
            Assert.That(SectionSlot.Parse("list:fill").Fill, Is.True);
            Assert.That(SectionSlot.Parse("stats:180").Height, Is.EqualTo(180f));
            Assert.That(SectionSlot.Parse("stats:0.25").Height, Is.EqualTo(0.25f));
            Assert.That(SectionSlot.Parse("hero").Height, Is.Null);
            Assert.Throws<FormatException>(() => SectionSlot.Parse("hero:tall"));
        }

        [Test]
        public void CodeCanReorderMoveAndHideSections()
        {
            var layout = ScreenLayout.Default("songSelect").Clone();

            layout.Move("list", "left", 0).Hide("scores").Set("bottom");

            Assert.That(layout.Region("left")[0].Id, Is.EqualTo("list"));
            Assert.That(layout.Region("left")[0].Fill, Is.True, "a moved section keeps its size");
            Assert.That(layout.Find("scores"), Is.Null);
            Assert.That(layout.Region("right").Any(s => s.Id == "list"), Is.False);
            Assert.That(layout.Region("bottom"), Is.Empty);
            Assert.That(ScreenLayout.Default("songSelect").Find("scores"), Is.Not.Null, "the default is not changed");
            Assert.Throws<ArgumentException>(() => layout.Set("middle", "hero"));
        }

        [Test]
        public void StackingGivesFixedFractionalNaturalAndFillHeights()
        {
            var slots = new[] { SectionSlot.Parse("a:100"), SectionSlot.Parse("b:0.25"), SectionSlot.Parse("c"), SectionSlot.Parse("empty"), SectionSlot.Parse("d:fill") };
            var area = new RectangleF(0, 0, 300, 1000);

            var placed = ScreenLayout.Stack(area, slots, 10f, (id, _) => id == "c" ? 50f : 0f);

            Assert.That(placed.Select(p => p.Slot.Id), Is.EqualTo(new[] { "a", "b", "c", "d" }), "a section with nothing to show takes no space");
            Assert.That(placed.Select(p => p.Rect.Height), Is.EqualTo(new[] { 100f, 250f, 50f, 1000f - 100f - 250f - 50f - 30f }));
            Assert.That(placed[3].Rect.Bottom, Is.EqualTo(1000f).Within(1e-3));
        }

        [Test]
        public void BackdropListStyleAndAccentFillAreRead()
        {
            var skin = UiSkinLoader.Parse("{ 'accentFill': true, 'listStyle': 'cover', 'backdrop': { 'show': true, 'dim': 0.4, 'blur': 3 }, 'colors': { 'onBackdrop': '#FFFFFF' } }");

            Assert.That(skin.AccentFill, Is.True);
            Assert.That(skin.ListStyle, Is.EqualTo(ListStyle.Cover));
            Assert.That(skin.Backdrop.Show, Is.True);
            Assert.That(skin.Backdrop.Dim, Is.EqualTo(0.4f));
            Assert.That(skin.Backdrop.Blur, Is.EqualTo(3f));
            Assert.That(skin.Colours.OnBackdrop, Is.EqualTo(Colour4.White));
            Assert.That(UiSkinLoader.Parse("{ }").Backdrop.Show, Is.False, "the backdrop is off unless a skin turns it on");
        }

        [Test]
        public void ATintedSkinTakesItsColoursFromTheSong()
        {
            var tinted = UiSkinLoader.Parse("{ 'tintFromSong': true }");
            var plain = UiSkinLoader.Parse("{ }");
            var art = Colour4.FromHex("#2BB3A3");

            Assert.That(tinted.ForSong(art).Colours.Background, Is.Not.EqualTo(tinted.Colours.Background));
            Assert.That(tinted.ForSong(art).Colours.Background.G, Is.GreaterThan(tinted.ForSong(art).Colours.Background.R), "a teal song gives a teal background");
            Assert.That(plain.ForSong(art), Is.SameAs(plain));
        }

        [Test]
        public void RowArtShadeIsInterpolatedAndReplacesTheDefault()
        {
            var style = UiSkinLoader.Parse("{ 'listStyle': 'banner', 'rowArt': { 'shade': [[0.2, 1], [0.6, 0]], 'tone': 'surface', 'width': 0.5 } }").RowArt;

            Assert.That(style.Shade, Has.Count.EqualTo(2), "a skin's shade replaces the default pairs instead of adding to them");
            Assert.That(style.ShadeAt(0f), Is.EqualTo(1f), "held before the first pair");
            Assert.That(style.ShadeAt(0.4f), Is.EqualTo(0.5f).Within(1e-5));
            Assert.That(style.ShadeAt(1f), Is.EqualTo(0f), "held after the last pair");
            Assert.That(style.Tone, Is.EqualTo(ShadeTone.Surface));

            var art = new UiRowArt();
            Assert.That(art.ShadeAt(0.2f), Is.EqualTo(0.5f), "the default is a song panel shade: flat 0.5 behind the text");
            Assert.That(art.ShadeAt(0.5f), Is.EqualTo(0.4f).Within(1e-5));
            Assert.That(art.ShadeAt(1f), Is.EqualTo(0.2f).Within(1e-5));
        }

        [Test]
        public void ComposedRowBakesTheShadeOverTheArt()
        {
            var white = new RgbaImage(64, 36, new RgbaPixel(255, 255, 255, 255));
            var tone = new Colour4(0.2f, 0.4f, 0.6f, 1f);
            var style = new UiRowArt { Shade = new List<float[]> { new[] { 0f, 1f }, new[] { 0.5f, 0f } } };

            var row = UiImageCache.ComposeRow(white, 40, 10, style, tone);
            var left = row[0, 5];
            var right = row[39, 5];
            Assert.That(left.R, Is.EqualTo(51).Within(1), "full shade is exactly the tone, so a banner fades in from the panel's colour");
            Assert.That(left.B, Is.EqualTo(153).Within(1));
            Assert.That(right.R, Is.EqualTo(255).Within(1), "no shade leaves the art untouched");
            Assert.That(left.A, Is.EqualTo(255), "rows are opaque");

            style.Slant = 1f;
            var slanted = UiImageCache.ComposeRow(white, 40, 10, style, tone);
            Assert.That(slanted[12, 0].R, Is.LessThan(slanted[12, 9].R), "a slant leans the shade: the top line is darker further right than the bottom");

            style.Slant = 0f;
            var over = UiImageCache.ComposeRow(white, 40, 10, style, null);
            Assert.That(over[0, 5].A, Is.EqualTo(0).Within(1), "without a tone, full shade is transparent so the face under the art shows");
            Assert.That(over[39, 5].A, Is.EqualTo(255).Within(1));
            Assert.That(over[39, 5].R, Is.EqualTo(255).Within(1));
        }

        private const string RowsSetting = "{ 'name': 'withSettings', 'settings': { 'songRows': { 'label': 'Song rows', 'default': 'thumbnail', 'choices': {"
            + " 'thumbnail': { 'label': 'Thumbnail', 'patch': { 'listStyle': 'thumbnail' } },"
            + " 'cover': { 'label': 'Full card', 'patch': { 'listStyle': 'cover', 'rowArt': { 'height': 92, 'glow': true } } } } } } }";

        [Test]
        public void ASkinSettingChoicePatchesTheSkinAndUnchosenSettingsUseTheirDefault()
        {
            File.WriteAllText(Path.Combine(dir, "withSettings.json"), RowsSetting);
            var skin = UiSkinLoader.LoadAll(dir)["withSettings"];

            var byDefault = UiSkinLoader.ApplySettings(skin, null);
            var cover = UiSkinLoader.ApplySettings(skin, new Dictionary<string, string> { ["songRows"] = "cover" });
            var unknown = UiSkinLoader.ApplySettings(skin, new Dictionary<string, string> { ["songRows"] = "nope" });

            Assert.That(byDefault.ListStyle, Is.EqualTo(ListStyle.Thumbnail));
            Assert.That(cover.ListStyle, Is.EqualTo(ListStyle.Cover));
            Assert.That(cover.RowArt.Height, Is.EqualTo(92f));
            Assert.That(cover.RowArt.Glow, Is.True);
            Assert.That(unknown.ListStyle, Is.EqualTo(ListStyle.Thumbnail), "an unknown choice falls back to the default");
            Assert.That(cover.Settings.ContainsKey("songRows"), Is.True, "the applied skin still lists its settings");
        }

        [Test]
        public void SettingChoicesThatCannotApplyAreDroppedWhenSkinsLoad()
        {
            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ 'name': 'bad', 'settings': { 'rows': { 'label': 'Rows', 'default': 'missing', 'choices': {"
                + " 'ok': { 'label': 'Ok', 'patch': { 'listStyle': 'banner' } },"
                + " 'broken': { 'label': 'Broken', 'patch': { 'noSuchField': 1 } } } } } }");
            var problems = new List<string>();

            var setting = UiSkinLoader.LoadAll(dir, problems.Add)["bad"].Settings["rows"];

            Assert.That(setting.Choices.Keys, Is.EqualTo(new[] { "ok" }));
            Assert.That(setting.Default, Is.EqualTo("ok"), "a default that is not a choice becomes the first choice");
            Assert.That(problems, Has.Some.Contains("ERR_UI_SKIN_SETTING_INVALID"));
            Assert.That(problems, Has.Some.Contains("ERR_UI_SKIN_SETTING_DEFAULT"));
        }

        [Test]
        public void ContrastRatiosFollowTheWcagFormula()
        {
            Assert.That(UiColourMath.ContrastRatio(Colour4.Black, Colour4.White), Is.EqualTo(21f).Within(0.01f));
            Assert.That(UiColourMath.ContrastRatio(Colour4.White, Colour4.White), Is.EqualTo(1f).Within(0.001f));
            Assert.That(UiColourMath.ContrastRatio(Colour4.FromHex("#767676"), Colour4.White), Is.EqualTo(4.54f).Within(0.01f), "#767676 is the lightest grey that passes AA on white");
            Assert.That(UiColourMath.ContrastRatio(new Colour4(0f, 0f, 0f, 0.5f), Colour4.White), Is.EqualTo(UiColourMath.ContrastRatio(Colour4.FromHex("#808080"), Colour4.White)).Within(0.05f), "translucent text is composited first");
        }

        [Test]
        public void EveryColourPairOfTheShippedSkinMeetsWcagInBothModes()
        {
            var shipped = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory)[UiSkinLoader.DefaultName];
            foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
            {
                var textIssues = UiContrastCheck.Check(shipped, mode);
                Assert.That(textIssues, Is.Empty, $"{mode}: {string.Join("; ", textIssues)}");
            }
        }

        [Test]
        public void TheContrastCheckReportsAFailingPair()
        {
            var skin = UiSkinLoader.Parse("{ 'colors': { 'surface': '#FFFFFF', 'raised': '#FFFFFF', 'background': '#FFFFFF', 'faint': '#CCCCCC' } }");

            var issues = UiContrastCheck.Check(skin, ThemeMode.Light);

            Assert.That(issues.Select(i => (i.Foreground, i.Background)), Does.Contain(("faint", "surface")));
            Assert.That(issues.First(i => i.Foreground == "faint").Ratio, Is.LessThan(UiContrastCheck.NormalText));
        }

        [Test]
        public void TheShippedSkinOffersEverySongRowStyle()
        {
            var shipped = UiSkinLoader.LoadAll(UiSkinLoader.DefaultDirectory)[UiSkinLoader.DefaultName];
            var rows = shipped.Settings["songRows"];

            Assert.That(rows.Default, Is.EqualTo("thumbnail"));
            Assert.That(rows.Choices.Keys, Is.EqualTo(new[] { "thumbnail", "cover", "frosted", "banner", "spotlight" }));
            Assert.That(UiSkinLoader.ApplySettings(shipped, new Dictionary<string, string> { ["songRows"] = "spotlight" }).ListStyle, Is.EqualTo(ListStyle.Spotlight));
        }

        [TestCase("{ 'r': 'x', 'g': 1, 'b': 1 }")]
        [TestCase("{ 'r': null }")]
        public void ADamagedColourLeavesOutTheSkinOrTheSettingChoiceItIsIn(string colour)
        {
            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ 'name': 'bad', 'colors': { 'background': " + colour + " } }");
            File.WriteAllText(Path.Combine(dir, "half.json"), "{ 'name': 'half', 'settings': { 'rows': { 'label': 'Rows', 'default': 'ok', 'choices': {"
                + " 'ok': { 'label': 'Ok', 'patch': { 'listStyle': 'banner' } },"
                + " 'broken': { 'label': 'Broken', 'patch': { 'colors': { 'background': " + colour + " } } } } } } }");
            var problems = new List<string>();

            var skins = UiSkinLoader.LoadAll(dir, problems.Add);

            Assert.That(skins.ContainsKey("bad"), Is.False);
            Assert.That(problems, Has.Some.Contains("ERR_UI_SKIN_INVALID"));
            Assert.That(skins["half"].Settings["rows"].Choices.Keys, Is.EqualTo(new[] { "ok" }));
            Assert.That(problems, Has.Some.Contains("ERR_UI_SKIN_SETTING_INVALID"));
        }

        [Test]
        public void MalformedShadePairsAreRejectedWhenTheSkinLoads()
        {
            File.WriteAllText(Path.Combine(dir, "bad.json"), "{ 'name': 'bad', 'rowArt': { 'shade': [[0.5]] } }");
            var problems = new List<string>();

            var skins = UiSkinLoader.LoadAll(dir, problems.Add);

            Assert.That(skins.ContainsKey("bad"), Is.False);
            Assert.That(problems, Has.Some.Contains("ERR_UI_SKIN_INVALID"));
        }

        [Test]
        public void CropFollowsTheFocus()
        {
            // Top half red, bottom half blue; a wide crop focused high shows red, focused low shows blue.
            var image = new RgbaImage(100, 100);
            for (int y = 0; y < image.Height; y++)
            {
                var colour = y < 50 ? new RgbaPixel(255, 0, 0, 255) : new RgbaPixel(0, 0, 255, 255);
                Array.Fill(image.Pixels, colour, y * image.Width, image.Width);
            }

            var high = UiImageCache.CropAround(image, 100, 20, 0.2f);
            var low = UiImageCache.CropAround(image, 100, 20, 0.8f);
            var outside = UiImageCache.CropAround(image, 100, 20, 1f);
            Assert.That(high[50, 10].R, Is.GreaterThan(200));
            Assert.That(low[50, 10].B, Is.GreaterThan(200));
            Assert.That(outside.Height, Is.EqualTo(20), "a focus at the edge keeps the crop inside the image");
        }

        [Test]
        public void SquareKeysUseAShapeThatCanBeOutlined()
        {
            // Shape 0 is a plain quad, which has no outline: approach indicators and borders would draw solid.
            Assert.That(new OpenRT.Skinning.SkinVisual { ShapeType = "square" }.GetShapeTypeIndex(), Is.EqualTo(9f));
            Assert.That(new OpenRT.Skinning.SkinVisual { ShapeType = "rectangle" }.GetShapeTypeIndex(), Is.EqualTo(9f));
        }
    }
}
