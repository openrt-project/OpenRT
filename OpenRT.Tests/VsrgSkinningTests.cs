using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Input;
using OpenRT.Skinning;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class VsrgSkinningTests
    {
        private string dir = "";
        private SkinManager skins = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "openrt-vsrg-skin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            skins = new SkinManager(Path.Combine(dir, "Skins"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        // ---------------------------------------------------------------- VsrgSkinData & SkinData

        [Test]
        public void VsrgSkinData_DefaultPalettesAndSafeFallbacksHandleCorruptInput()
        {
            var def = VsrgSkinData.CreateDefault();
            Assert.That(def.SafeScrollDirection, Is.EqualTo("down"));
            Assert.That(def.IsUpscroll, Is.False);
            Assert.That(def.SafeReceptorPosition, Is.EqualTo(0.85f).Within(0.001f));
            Assert.That(def.SafeColumnWidth, Is.Null, "the built-in look's width depends on the keymode");
            Assert.That(def.ColumnWidthFor(KeymodeKey.Vsrg(4)), Is.EqualTo(144f));
            Assert.That(def.ColumnWidthFor(VsrgSkinData.ParseKeymodeLabel("7K+1")), Is.EqualTo(112f));
            Assert.That(new VsrgSkinData().SafeColumnWidth, Is.EqualTo(96f), "a file that names no width");
            Assert.That(def.SafeColumnSpacing, Is.EqualTo(4f));
            Assert.That(def.SafeNoteHeight, Is.Null, "the built-in look's bars go by the keymode");
            Assert.That(def.NoteHeightFor(KeymodeKey.Vsrg(4)), Is.EqualTo(42f));
            Assert.That(def.ShapeNoteHeight, Is.EqualTo(28f));
            Assert.That(new VsrgSkinData().SafeNoteHeight, Is.EqualTo(28f), "a file that names no height");
            Assert.That(def.SafeNoteShape, Is.EqualTo("bar"));
            Assert.That(def.ColumnColors["4K"], Has.Count.EqualTo(4));
            Assert.That(def.ColumnColors["7K"], Has.Count.EqualTo(7));
            Assert.That(def.ColumnColors["7K+1"], Has.Count.EqualTo(8));
            Assert.That(def.ColumnColors["7K+1"][0], Is.EqualTo(OrtsDefaults.VsrgScratchColor));

            // Arbitrary keymodes fall back symmetrically without throwing.
            var keymode10 = KeymodeKey.Vsrg(10);
            Assert.That(VsrgSkinData.DefaultPaletteForKeymode(keymode10), Has.Count.EqualTo(10));
            Assert.That(VsrgSkinData.ParseKeymodeLabel("7K+1"), Is.EqualTo(KeymodeKey.Vsrg(8, 1UL)));
            Assert.That(VsrgSkinData.ParseKeymodeLabel("garbage"), Is.EqualTo(KeymodeKey.Vsrg(4)));

            // Corrupt values fall back cleanly and never throw.
            var corrupt = new VsrgSkinData
            {
                ScrollDirection = "sideways",
                ReceptorPosition = float.NaN,
                ColumnWidth = -999f,
                ColumnSpacing = float.PositiveInfinity,
                NoteHeight = 5000f,
                NoteShape = "octagon",
                LaneDividerWidth = -5f,
                ScratchWidthMultiplier = 99f,
                HitLightingIntensity = -10f,
                ReceptorColor = "not-a-color",
                ReceptorPressedColor = "#ZZZ",
                LaneBackground = "",
                LaneDividerColor = "rgb(1,2,3)",
                MineColor = "invalid",
                ScratchColor = "#12345",
                HoldBodyColor = "bad",
                HoldTailColor = "bad"
            };

            Assert.That(corrupt.SafeScrollDirection, Is.EqualTo("down"));
            Assert.That(corrupt.SafeReceptorPosition, Is.EqualTo((float)OrtsDefaults.VsrgReceptorPosition).Within(0.001f));
            Assert.That(corrupt.SafeColumnWidth, Is.EqualTo(VsrgSkinData.MinColumnWidth));
            Assert.That(corrupt.SafeColumnSpacing, Is.EqualTo((float)OrtsDefaults.VsrgColumnSpacing));
            Assert.That(corrupt.SafeNoteHeight, Is.EqualTo(VsrgSkinData.MaxNoteHeight));
            Assert.That(corrupt.SafeNoteShape, Is.EqualTo("bar"));
            Assert.That(corrupt.SafeLaneDividerWidth, Is.EqualTo(VsrgSkinData.MinLaneDividerWidth));
            Assert.That(corrupt.SafeScratchWidthMultiplier, Is.EqualTo(VsrgSkinData.MaxScratchWidthMultiplier));
            Assert.That(corrupt.SafeHitLightingIntensity, Is.EqualTo(VsrgSkinData.MinHitLightingIntensity));
            Assert.That(corrupt.ResolveReceptorColor(), Is.EqualTo(Colour4.FromHex(OrtsDefaults.VsrgReceptorColor)));
            Assert.That(corrupt.ResolveMineColor(), Is.EqualTo(Colour4.FromHex(OrtsDefaults.VsrgMineColor)));
            Assert.That(corrupt.ResolveScratchColor(), Is.EqualTo(Colour4.FromHex(OrtsDefaults.VsrgScratchColor)));
            Assert.That(corrupt.ResolveHoldBodyColor(), Is.Null);
            Assert.That(corrupt.ResolveHoldTailColor(), Is.Null);
        }

        private static readonly string[] PmsColours =
        {
            "#E8E8EC", "#FFE014", "#17B355", "#3D86FF", "#FF4040", "#3D86FF", "#17B355", "#FFE014", "#E8E8EC"
        };

        [Test]
        public void NineKeysHaveThePmsLaneColorsUnlessTheSkinNamesItsOwn()
        {
            var nine = KeymodeKey.Vsrg(9);

            Assert.That(VsrgSkinData.CreateDefault().ColumnColors["9K"], Is.EqualTo(PmsColours));
            Assert.That(Enumerable.Range(0, 9).Select(c => new VsrgSkinData().ResolveColumnHex(nine, c)), Is.EqualTo(PmsColours),
                "a skin file without 9K colors");

            var own = new VsrgSkinData();
            own.ColumnColors["9K"] = Enumerable.Repeat("#123456", 9).ToList();
            Assert.That(Enumerable.Range(0, 9).Select(c => own.ResolveColumnHex(nine, c)), Is.All.EqualTo("#123456"));
        }

        [Test]
        public void NineLanesWithAScratchLaneKeepTheUsualColors()
        {
            var eightAndScratch = VsrgSkinData.ParseKeymodeLabel("8K+1");

            Assert.That(VsrgSkinData.DefaultPaletteForKeymode(eightAndScratch), Has.None.EqualTo("#17B355"));
            Assert.That(VsrgSkinData.DefaultPalette("7K")[0], Is.EqualTo(VsrgSkinData.DefaultOuterLaneHex));
        }

        [Test]
        public void SkinData_PureTypingOmitsVsrgAndVsrgSkinRoundTrips()
        {
            var typing = new SkinData { Name = "Typing Only" };
            Assert.That(typing.Vsrg, Is.Null);
            string typingJson = JsonConvert.SerializeObject(typing);
            Assert.That(typingJson, Does.Not.Contain("\"vsrg\""));

            var vsrgSkin = new SkinData { Name = "Lane Skin", Vsrg = VsrgSkinData.CreateDefault() };
            vsrgSkin.Vsrg.NoteShape = "diamond";
            vsrgSkin.Vsrg.ScratchColor = "#22CCAA";
            string vsrgJson = JsonConvert.SerializeObject(vsrgSkin);
            Assert.That(vsrgJson, Does.Contain("\"vsrg\""));

            var deserialized = JsonConvert.DeserializeObject<SkinData>(vsrgJson)!;
            Assert.That(deserialized.Vsrg, Is.Not.Null);
            Assert.That(deserialized.Vsrg!.NoteShape, Is.EqualTo("diamond"));
            Assert.That(deserialized.Vsrg.ScratchColor, Is.EqualTo("#22CCAA"));
        }

        // ---------------------------------------------------------------- SkinManager partitioning

        [Test]
        public void SkinManager_PartitionsTypingAndVsrgSkinsIndependently()
        {
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("OpenRT"));
            Assert.That(skins.CurrentSkin.Value.Vsrg, Is.Null);
            Assert.That(skins.CurrentTypingSkin, Is.SameAs(skins.CurrentSkin));

            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo(SkinManager.DefaultVsrgSkinName));
            Assert.That(skins.CurrentVsrgSkin.Value.IsBuiltIn, Is.True);
            Assert.That(skins.CurrentVsrgSkin.Value.Vsrg, Is.Not.Null);

            Assert.That(skins.AvailableTypingSkinNames, Contains.Item("OpenRT"));
            Assert.That(skins.AvailableTypingSkinNames, Does.Not.Contain(SkinManager.DefaultVsrgSkinName));
            Assert.That(skins.AvailableSkinNames, Does.Not.Contain(SkinManager.DefaultVsrgSkinName));

            Assert.That(skins.AvailableVsrgSkinNames, Contains.Item(SkinManager.DefaultVsrgSkinName));
            Assert.That(skins.AvailableVsrgSkinNames, Does.Not.Contain("OpenRT"));
            Assert.That(skins.AvailableVsrgSkinNames, Does.Not.Contain("Classic"));

            // Selecting a Typing skin leaves CurrentVsrgSkin untouched.
            skins.SelectSkin("Classic");
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo(SkinManager.DefaultVsrgSkinName));

            // Selecting an unknown or Typing-only skin into VSRG is ignored safely.
            skins.SelectVsrgSkin("Classic");
            skins.SelectVsrgSkin("Nonexistent");
            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo(SkinManager.DefaultVsrgSkinName));

            // Importing a [1, 1] .orts registers in AvailableVsrgSkinNames and selects into CurrentVsrgSkin without changing Typing.
            var custom = new SkinData { Name = "Neon Lanes", Vsrg = VsrgSkinData.CreateDefault() };
            custom.Vsrg.NoteShape = "circle";
            custom.Vsrg.ScratchColor = "#FF2288";
            string ortsPath = Path.Combine(dir, "Neon Lanes.orts");
            OrtsPackage.Write(OrtsPackage.FromSkinData(custom), ortsPath);

            Assert.That(skins.ImportSkin(ortsPath, replace: true, select: true), Is.True);
            Assert.That(skins.AvailableVsrgSkinNames, Contains.Item("Neon Lanes"));
            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo("Neon Lanes"));
            Assert.That(skins.CurrentVsrgSkin.Value.Vsrg!.NoteShape, Is.EqualTo("circle"));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
        }

        // ---------------------------------------------------------------- .orts [1, 0] vs [1, 1] parity

        [Test]
        public void OrtsPackage_FromSkinData_EmitsV10ForTypingAndV11ForVsrg()
        {
            var typingSkin = new SkinData { Name = "Pure Typing" };
            var typingOrts = OrtsPackage.FromSkinData(typingSkin);
            Assert.That((typingOrts.FormatMajorVersion, typingOrts.FormatMinorVersion), Is.EqualTo((1, 0)));
            Assert.That(typingOrts.Vsrg, Is.Null);

            byte[] typingJsonBytes = OrtsPackage.EncodeSkinJson(typingOrts);
            using (var doc = JsonDocument.Parse(typingJsonBytes))
            {
                Assert.That(doc.RootElement.GetProperty("version")[0].GetInt32(), Is.EqualTo(1));
                Assert.That(doc.RootElement.GetProperty("version")[1].GetInt32(), Is.EqualTo(0));
                Assert.That(doc.RootElement.TryGetProperty("vsrg", out _), Is.False);
            }

            var vsrgData = VsrgSkinData.CreateDefault();
            vsrgData.ScrollDirection = "up";
            vsrgData.ReceptorPosition = 0.18f;
            vsrgData.ColumnWidth = 84f;
            vsrgData.ColumnSpacing = 6f;
            vsrgData.NoteHeight = 32f;
            vsrgData.NoteShape = "arrow";
            vsrgData.ReceptorColor = "#AABBCC88";
            vsrgData.ReceptorPressedColor = "#00FFAA";
            vsrgData.LaneBackground = "#10121AE6";
            vsrgData.LaneDividerColor = "#33445580";
            vsrgData.LaneDividerWidth = 2f;
            vsrgData.MineColor = "#FF1133";
            vsrgData.ScratchColor = "#FF8800";
            vsrgData.ScratchWidthMultiplier = 1.65f;
            vsrgData.HitLightingEnabled = false;
            vsrgData.HitLightingIntensity = 1.4f;
            vsrgData.HoldBodyColor = "#3399FF";
            vsrgData.HoldTailColor = "#99DDFF";
            vsrgData.ColumnColors["4K"] = new List<string> { "#111111", "#222222", "#333333", "#444444" };
            vsrgData.MineImage = new VsrgSkinImage { Hidden = true };

            var vsrgSkin = new SkinData { Name = "Full Vsrg", Vsrg = vsrgData };
            var vsrgOrts = OrtsPackage.FromSkinData(vsrgSkin);
            Assert.That((vsrgOrts.FormatMajorVersion, vsrgOrts.FormatMinorVersion), Is.EqualTo((1, 1)));
            Assert.That(vsrgOrts.Vsrg, Is.Not.Null);

            string archivePath = Path.Combine(dir, "full-vsrg.orts");
            OrtsPackage.Write(vsrgOrts, archivePath);

            var read = OrtsPackage.Read(archivePath);
            Assert.That(read.Warnings, Is.Empty);
            Assert.That((read.Skin.FormatMajorVersion, read.Skin.FormatMinorVersion), Is.EqualTo((1, 1)));

            var projected = OrtsPackage.ToSkinData(read.Skin);
            Assert.That(projected.Vsrg, Is.Not.Null);
            var pv = projected.Vsrg!;
            Assert.That((pv.ScrollDirection, pv.NoteShape, pv.ColumnWidth, pv.ColumnSpacing, pv.NoteHeight, pv.LaneDividerWidth),
                Is.EqualTo(("up", "arrow", 84f, 6f, 32f, 2f)));
            Assert.That(pv.ReceptorPosition, Is.EqualTo(0.18f).Within(0.001f));
            Assert.That((pv.ReceptorColor, pv.ReceptorPressedColor, pv.LaneBackground, pv.LaneDividerColor, pv.MineColor, pv.ScratchColor),
                Is.EqualTo(("#AABBCC88", "#00FFAA", "#10121AE6", "#33445580", "#FF1133", "#FF8800")));
            Assert.That((pv.HoldBodyColor, pv.HoldTailColor), Is.EqualTo(("#3399FF", "#99DDFF")));
            Assert.That(pv.ColumnColors["4K"], Is.EqualTo(new[] { "#111111", "#222222", "#333333", "#444444" }));
            Assert.That(pv.ScratchWidthMultiplier, Is.EqualTo(1.65f).Within(0.001f));
            Assert.That(pv.HitLightingEnabled, Is.False);
            Assert.That(pv.HitLightingIntensity, Is.EqualTo(1.4f).Within(0.001f));
            Assert.That(pv.MineImage?.Hidden, Is.True);
        }

        // ---------------------------------------------------------------- VsrgPlayfieldDrawable & VsrgSkinDiagram

        [Test]
        public void VsrgPlayfieldDrawable_ResolvesActiveVsrgSkinAndUpdatesLayout()
        {
            var customVsrg = VsrgSkinData.CreateDefault();
            customVsrg.ColumnWidth = 110f;
            customVsrg.ColumnSpacing = 0f;
            customVsrg.NoteHeight = 36f;
            customVsrg.NoteShape = "diamond";
            customVsrg.ReceptorPosition = 0.80f;
            customVsrg.ScratchWidthMultiplier = 1.8f;
            customVsrg.HitLightingEnabled = false;
            customVsrg.HoldBodyColor = "#1188FF";
            customVsrg.HoldTailColor = "#88DDFF";
            customVsrg.MineColor = "#EE1144";
            customVsrg.ScratchColor = "#FF5500";
            customVsrg.ColumnColors["4K"] = new List<string> { "#102030", "#405060", "#708090", "#A0B0C0" };

            var skin = new SkinData { Name = "Stage Test", Vsrg = customVsrg };
            string path = Path.Combine(dir, "Stage Test.orts");
            OrtsPackage.Write(OrtsPackage.FromSkinData(skin), path);
            Assert.That(skins.ImportSkin(path, replace: true, select: true), Is.True);

            var resolved = VsrgPlayfieldDrawable.ResolveSkinStyle(skins.CurrentVsrgSkin.Value, KeymodeKey.Vsrg(4));
            Assert.That(resolved.NoteShape, Is.EqualTo("diamond"));
            Assert.That(resolved.HitLightingEnabled, Is.False);
            Assert.That(resolved.ColumnColors[0], Is.EqualTo(Colour4.FromHex("#102030")));
            Assert.That(resolved.ColumnColors[3], Is.EqualTo(Colour4.FromHex("#A0B0C0")));
            Assert.That(resolved.HoldBodyColor, Is.EqualTo(Colour4.FromHex("#1188FF")));
            Assert.That(resolved.HoldTailColor, Is.EqualTo(Colour4.FromHex("#88DDFF")));
            Assert.That(resolved.MineColor, Is.EqualTo(Colour4.FromHex("#EE1144")));

            // Null skin falls back safely without throwing.
            var fallback = VsrgPlayfieldDrawable.ResolveSkinStyle(null, KeymodeKey.Vsrg(7));
            Assert.That(fallback.ColumnColors, Has.Count.EqualTo(7));
            Assert.That(fallback.NoteShape, Is.EqualTo("bar"));

            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            playfield.UpdateLayout(1920, 1080);
            Assert.That(playfield.Layout.ColumnGap, Is.EqualTo(0f));
            Assert.That(playfield.Layout.VisualColumns[0].Width, Is.EqualTo(110f).Within(1f));
            Assert.That(playfield.Layout.ReceptorY, Is.EqualTo(MathF.Round(1080f * 0.80f)).Within(1f));

            // Flipping player upscroll mirrors downscroll skin receptor position to the top.
            playfield.Upscroll = true;
            playfield.UpdateLayout(1920, 1080);
            Assert.That(playfield.Layout.ReceptorY, Is.EqualTo(MathF.Round(1080f * 0.20f)).Within(1f));
        }

        [Test]
        public void VsrgSkinDiagram_ComputesCenteredNonOverlappingLanesWithWiderScratch()
        {
            var vsrg = VsrgSkinData.CreateDefault();
            var area = new RectangleF(100f, 200f, 800f, 232f);
            var km7p1 = KeymodeKey.Vsrg(8, 1UL);

            var leftLanes = VsrgSkinDiagram.ComputeInteractiveLanes(vsrg, km7p1, area, ScratchSide.Left);
            Assert.That(leftLanes, Has.Count.EqualTo(8));
            Assert.That(leftLanes[0].IsScratch, Is.True);
            Assert.That(leftLanes[0].Label, Is.EqualTo(Texts.Skins.ScratchMark()));
            Assert.That(leftLanes[1].Label, Is.EqualTo("1"));
            Assert.That(leftLanes[7].Label, Is.EqualTo("7"));
            Assert.That(leftLanes[0].LaneRect.Width, Is.GreaterThan(leftLanes[1].LaneRect.Width));

            for (int i = 0; i < leftLanes.Count; i++)
            {
                Assert.That(leftLanes[i].LaneRect.X, Is.GreaterThanOrEqualTo(area.X));
                Assert.That(leftLanes[i].LaneRect.Right, Is.LessThanOrEqualTo(area.Right));
                if (i > 0)
                    Assert.That(leftLanes[i].LaneRect.X, Is.GreaterThanOrEqualTo(leftLanes[i - 1].LaneRect.Right));
            }

            // Upscroll moves receptors above the mid-lane notes.
            vsrg.ScrollDirection = "up";
            var upLanes = VsrgSkinDiagram.ComputeInteractiveLanes(vsrg, KeymodeKey.Vsrg(4), area);
            Assert.That(upLanes[0].ReceptorRect.Y, Is.LessThan(upLanes[0].NoteRect.Y));
        }

        // ---------------------------------------------------------------- the scratch lane's color

        private static readonly string[] ScratchKeymodes = { "5K+1", "7K+1", "10K+2", "14K+2" };

        private static void AssertScratchLanes(SkinData skin, string hex)
        {
            var expected = Colour4.FromHex(hex);
            foreach (string label in ScratchKeymodes)
            {
                var keymode = VsrgSkinData.ParseKeymodeLabel(label);
                var style = VsrgPlayfieldDrawable.ResolveSkinStyle(skin, keymode);
                Assert.That(style.ScratchColor, Is.EqualTo(expected), $"{label}: the lane ground and receptor");
                for (int c = 0; c < keymode.KeyCount; c++)
                {
                    if (keymode.RoleOf(c) == LaneRole.Scratch)
                        Assert.That(style.ColumnColors[c], Is.EqualTo(expected), $"{label}: the notes of lane {c}");
                }
                var drawn = VsrgSkinDiagram.ComputeInteractiveLanes(skin.Vsrg, keymode, new RectangleF(0f, 0f, 1200f, 232f));
                Assert.That(drawn.Where(lane => lane.IsScratch).Select(lane => lane.NoteColor), Is.All.EqualTo(expected), $"{label}: the diagram");
            }
        }

        [TestCase("#1F9E8E")]
        [TestCase("#FF3B30")]
        public void TheBuiltInLookDrawsTheScratchLaneRedUnderAnyAccent(string accent)
        {
            skins.ApplyAccent(Colour4.FromHex(accent));

            AssertScratchLanes(skins.CurrentVsrgSkin.Value, "#FF4040");
        }

        [Test]
        public void ANewLaneSkinStartsWithARedScratchLane()
        {
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            using var session = SkinEditSession.OpenVsrg(skins)!;

            Assert.That(session.VsrgScratchColor, Is.EqualTo(Colour4.FromHex("#FF4040")));
            AssertScratchLanes(session.Skin, "#FF4040");
        }

        [Test]
        public void ResettingTheLaneColorsOrTheWholeSkinMakesTheScratchLaneRed()
        {
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));
            using var session = SkinEditSession.OpenVsrg(skins)!;
            session.SelectVsrgKeymode("7K+1");

            session.SetVsrgScratchColor(Colour4.FromHex("#12AAFF"));
            session.ResetVsrgPalette();
            Assert.That(session.VsrgColumnColor("7K+1", 0), Is.EqualTo(Colour4.FromHex("#FF4040")));
            AssertScratchLanes(session.Skin, "#FF4040");

            session.SetVsrgScratchColor(Colour4.FromHex("#12AAFF"));
            session.ResetToDefaults();
            AssertScratchLanes(session.Skin, "#FF4040");
        }

        [TestCase("{}", "#FF6A3D")]
        [TestCase("{ \"scratchColor\": \"#FF6A3D\", \"columnColors\": { \"7K+1\": [\"#FF6A3D\", \"#111111\", \"#222222\", \"#333333\", \"#444444\", \"#555555\", \"#666666\", \"#777777\"] } }", "#FF6A3D")]
        [TestCase("{ \"scratchColor\": \"#22CCAA\" }", "#22CCAA")]
        [TestCase("{ \"scratchColor\": \"#FF4040\" }", "#FF4040")]
        public void AStoredSkinKeepsItsScratchColor(string vsrg, string hex)
        {
            string folder = Path.Combine(dir, "Stored");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "skin.json"), "{ \"name\": \"Stored\", \"vsrg\": " + vsrg + " }");

            Assert.That(skins.ImportSkin(folder, replace: true, select: true), Is.True);
            skins.ApplyAccent(Colour4.FromHex("#1F9E8E"));

            AssertScratchLanes(skins.CurrentVsrgSkin.Value, hex);
        }

        [TestCase("#FF6A3D")]
        [TestCase("#FF4040")]
        public void AChosenScratchColorIsKeptThroughAnOrtsPackage(string hex)
        {
            using var session = SkinEditSession.OpenVsrg(skins)!;
            session.SelectVsrgKeymode("7K+1");
            session.SelectVsrgColumn(0);
            session.SetVsrgSelectedColumnColor(Colour4.FromHex(hex));

            var exported = session.ExportOrts(Path.Combine(dir, "Exports"));
            Assert.That(exported.Error, Is.Null);
            var readBack = OrtsPackage.ToSkinData(OrtsPackage.Read(exported.Path!).Skin);

            AssertScratchLanes(readBack, hex);
        }

        // ---------------------------------------------------------------- SkinEditSession & SkinEditorScreen VSRG

        [Test]
        public void SkinEditSession_OpenVsrg_SupportsUndoRedoPersistenceAndOrtsExport()
        {
            var typingBefore = skins.CurrentSkin.Value;
            var presetBefore = JsonConvert.SerializeObject(skins.CurrentVsrgSkin.Value);

            using var session = SkinEditSession.OpenVsrg(skins)!;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.IsVsrg, Is.True);
            Assert.That(session.SkinName, Is.EqualTo(SkinEditSession.CustomVsrgSkinName));
            Assert.That(skins.CurrentSkin.Value, Is.SameAs(typingBefore));
            Assert.That(skins.CurrentVsrgSkin.Value, Is.SameAs(session.Skin));
            Assert.That(skins.AvailableTypingSkinNames, Does.Not.Contain(SkinEditSession.CustomVsrgSkinName));

            session.SetVsrgNoteShape("circle");
            session.SetVsrgColumnWidth(88f);
            session.SelectVsrgKeymode("7K+1");
            session.SelectVsrgColumn(0);
            session.SetVsrgSelectedColumnColor(Colour4.FromHex("#12AAFF"));
            Assert.That(session.Skin.Vsrg!.ScratchColor, Is.EqualTo("#12AAFF"));

            // Undo & Redo
            Assert.That(session.Undo(), Is.True);
            Assert.That(session.Skin.Vsrg.ScratchColor, Is.EqualTo(DefaultColours.ScratchLane), "a new lane skin starts with the built-in scratch lane");
            Assert.That(session.Redo(), Is.True);
            Assert.That(session.Skin.Vsrg.ScratchColor, Is.EqualTo("#12AAFF"));

            // The copy of the built-in look leaves its sizes to the keymode, which .orts [1, 3] says.
            string exportsDir = Path.Combine(dir, "Exports");
            var exported = session.ExportOrts(exportsDir);
            Assert.That(exported.Error, Is.Null);
            Assert.That(exported.Path, Does.EndWith(".orts"));
            var readBack = OrtsPackage.Read(exported.Path!);
            Assert.That(readBack.Warnings, Is.Empty);
            Assert.That((readBack.Skin.FormatMajorVersion, readBack.Skin.FormatMinorVersion), Is.EqualTo((1, 3)));
            Assert.That(readBack.Skin.Vsrg!.NoteShape, Is.EqualTo("circle"));
            Assert.That(readBack.Skin.Vsrg.ScratchColor, Is.EqualTo("#12AAFF"));

            // Built-in preset remains untouched.
            skins.SelectVsrgSkin(SkinManager.DefaultVsrgSkinName);
            Assert.That(JsonConvert.SerializeObject(skins.CurrentVsrgSkin.Value), Is.EqualTo(presetBefore));
        }

        [Test]
        public void SkinEditorScreen_VsrgMode_NavigatesInteractiveDiagramExportsAndKeepsPlayerWordingClean()
        {
            using var screen = new SkinEditorScreen(
                new SkinEditorEnvironment(skins, Path.Combine(dir, "Exports"), () => true, (_, _) => { }),
                () => { });

            Assert.That(screen.OpenVsrg(), Is.True);
            Assert.That(screen.IsVsrgMode, Is.True);
            Assert.That(screen.PageNames, Is.EqualTo(new[]
            {
                Texts.Skins.PlayfieldPage(), Texts.Skins.LaneColoursPage(), Texts.Skins.NotesPage(), Texts.Common.JudgmentsHeading(),
                Texts.Skins.SoundsPage(), Texts.Skins.HitsoundsPage()
            }));

            // Verify zero internal/error jargon in every VSRG page's labels and descriptions.
            string[] forbiddenTerms = { "ERR_", "SQLite", "KeymodeKey", "ScratchMask", "OrtsVsrgSkin", "Stage 3", "Telemetry" };
            foreach (string pageName in screen.PageNames)
            {
                foreach (var info in screen.SettingsOf(pageName))
                {
                    foreach (string term in forbiddenTerms)
                    {
                        Assert.That(info.Label, Does.Not.Contain(term));
                        Assert.That(info.Description, Does.Not.Contain(term));
                    }
                }
            }

            // Navigate to Lane & scratch colors, switch to 7K+1, select lane 1, and edit its color via keyboard.
            screen.SelectPage(Texts.Skins.LaneColoursPage());
            Assert.That(screen.FocusedControl, Is.EqualTo("@vsrg-keymode"));
            screen.HandleKey(Key.Right, ModifierKeys.None); // 5K
            screen.HandleKey(Key.Right, ModifierKeys.None); // 6K
            screen.HandleKey(Key.Right, ModifierKeys.None); // 7K
            screen.HandleKey(Key.Right, ModifierKeys.None); // 7K+1
            screen.HandleKey(Key.Down, ModifierKeys.None);  // @vsrg-diagram
            Assert.That(screen.FocusedControl, Is.EqualTo("@vsrg-diagram"));
            screen.HandleKey(Key.Right, ModifierKeys.None); // column 1
            screen.HandleKey(Key.Down, ModifierKeys.None);  // the lane colour row
            Assert.That(screen.FocusedControl, Is.EqualTo(Texts.Skins.LaneColour()));

            foreach (char ch in "#00CC88") screen.HandleText(ch);
            screen.HandleKey(Key.Enter, ModifierKeys.None);
            Assert.That(skins.CurrentVsrgSkin.Value.Vsrg!.ColumnColors["7K+1"][1], Is.EqualTo("#00CC88"));

            // Ctrl+Z undoes the edit cleanly.
            screen.HandleKey(Key.Z, ModifierKeys.Control);
            Assert.That(skins.CurrentVsrgSkin.Value.Vsrg!.ColumnColors["7K+1"][1], Is.Not.EqualTo("#00CC88"));
            screen.HandleKey(Key.Y, ModifierKeys.Control);
            Assert.That(skins.CurrentVsrgSkin.Value.Vsrg!.ColumnColors["7K+1"][1], Is.EqualTo("#00CC88"));

            // Export writes a valid [1, 3] .orts package.
            screen.Export();
            string archive = Path.Combine(dir, "Exports", $"{SkinEditSession.CustomVsrgSkinName}.orts");
            Assert.That(File.Exists(archive), Is.True);
            var verified = OrtsPackage.Read(archive);
            Assert.That((verified.Skin.FormatMajorVersion, verified.Skin.FormatMinorVersion), Is.EqualTo((1, 3)));
            Assert.That(verified.Skin.Vsrg!.ColumnColors["7K+1"][1], Is.EqualTo("#00CC88"));
        }

        [Test]
        public void SkinGallery_StaticInvariantPassesAndVsrgPreviewStatesAreSeparate()
        {
            Assert.That(() => SkinGallery.Screens, Throws.Nothing);
            Assert.That(SkinGallery.Screens.Count, Is.GreaterThan(0));
            Assert.That(Enum.GetValues<SkinEditorState>(), Has.Length.EqualTo(11));
            Assert.That(Enum.GetValues<VsrgSkinEditorState>(), Is.EqualTo(new[]
            {
                VsrgSkinEditorState.Playfield,
                VsrgSkinEditorState.Lanes,
                VsrgSkinEditorState.Notes
            }));
        }

        [Test]
        public void SkinManager_GuardsVsrgOnlySelectSkinAndRoutesFolderAndZipVsrgImportsToVsrg()
        {
            skins.SelectSkin("Classic");
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));

            // VSRG-only skins cannot be selected into Typing CurrentSkin.
            skins.SelectSkin(SkinManager.DefaultVsrgSkinName);
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));

            using (var customSession = SkinEditSession.OpenVsrg(skins)!)
            {
                skins.SelectSkin(SkinEditSession.CustomVsrgSkinName);
                Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
            }

            // Directory import of a VSRG skin with select:true updates CurrentVsrgSkin without clobbering CurrentSkin.
            string folderSkinDir = Path.Combine(dir, "FolderVsrg");
            Directory.CreateDirectory(folderSkinDir);
            File.WriteAllText(
                Path.Combine(folderSkinDir, "skin.json"),
                """{ "name": "Folder Vsrg", "vsrg": { "noteShape": "diamond", "scratchColor": "#FF3366" } }""");

            Assert.That(skins.ImportSkin(folderSkinDir, replace: true, select: true), Is.True);
            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo("Folder Vsrg"));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));

            // Zip archive import of a VSRG skin with select:true also routes to CurrentVsrgSkin.
            string zipPath = Path.Combine(dir, "ZipVsrg.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("skin.json");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("""{ "name": "Zip Vsrg", "vsrg": { "noteShape": "arrow", "scratchColor": "#22DDAA" } }""");
            }

            Assert.That(skins.ImportSkin(zipPath, replace: true, select: true), Is.True);
            Assert.That(skins.CurrentVsrgSkin.Value.Name, Is.EqualTo("Zip Vsrg"));
            Assert.That(skins.CurrentSkin.Value.Name, Is.EqualTo("Classic"));
        }

        [Test]
        public void SkinEditSession_ExportOrts_BundlesVsrgImageAssetsAndSkipsHiddenRefs()
        {
            using var session = SkinEditSession.OpenVsrg(skins)!;
            byte[] pngBytes = TestImages.Png(new RgbaImage(2, 2, new RgbaPixel(0x40, 0xA0, 0xFF, 0xFF)));
            string imagesDir = Path.Combine(session.Folder!, "images");
            Directory.CreateDirectory(imagesDir);
            File.WriteAllBytes(Path.Combine(imagesDir, "note.png"), pngBytes);
            File.WriteAllBytes(Path.Combine(imagesDir, "receptor.png"), pngBytes);

            session.Skin.Vsrg!.NoteImage = new VsrgSkinImage { File = "images/note.png", Scale = 1.25 };
            session.Skin.Vsrg.ReceptorImage = new VsrgSkinImage { File = "images/receptor.png", Scale = 1.0 };
            session.Skin.Vsrg.MineImage = new VsrgSkinImage { File = "images/unused.png", Hidden = true };

            var result = session.ExportOrts(Path.Combine(dir, "Exports"));
            Assert.That(result.Error, Is.Null);

            var read = OrtsPackage.Read(result.Path!);
            Assert.That(read.Warnings, Is.Empty);
            Assert.That(read.Skin.ExtraEntries.ContainsKey("images/note.png"), Is.True);
            Assert.That(read.Skin.ExtraEntries.ContainsKey("images/receptor.png"), Is.True);
            Assert.That(read.Skin.ExtraEntries.ContainsKey("images/unused.png"), Is.False);
            Assert.That(read.Skin.Vsrg!.NoteImage.Value!.File, Is.EqualTo("images/note.png"));
            Assert.That(read.Skin.Vsrg.MineImage.IsNull, Is.True);
        }

        // ---------------------------------------------------------------- sizes that go by the keymode

        [Test]
        public void ASkinFileSaysThatASizeGoesByTheKeymodeAndWritesNoNull()
        {
            var written = JObject.FromObject(VsrgSkinData.CreateDefault());

            Assert.That(written.Property("columnWidth"), Is.Null);
            Assert.That(written.Property("noteHeight"), Is.Null);
            Assert.That((bool?)written["columnWidthByKeymode"], Is.True);
            Assert.That((bool?)written["noteHeightByKeymode"], Is.True);
            Assert.That(written.DescendantsAndSelf().Any(token => token.Type == JTokenType.Null), Is.False);

            var read = written.ToObject<VsrgSkinData>()!;
            Assert.That((read.ColumnWidth, read.NoteHeight), Is.EqualTo(((float?)null, (float?)null)));
        }

        // A game that does not know the two words finds no number in the file, and so reads the format's defaults.
        [TestCase("{}", 96f, 28f)]
        [TestCase("""{ "columnWidth": 96, "noteHeight": 28 }""", 96f, 28f)]
        [TestCase("""{ "columnWidth": 96, "columnWidthByKeymode": true, "noteHeightByKeymode": true, "noteHeight": 30 }""", 96f, 30f)]
        [TestCase("""{ "columnWidthByKeymode": false, "noteHeightByKeymode": false }""", 96f, 28f)]
        public void ASizeASkinFileNamesWinsAndAFileWithoutOneHasTheDefault(string json, float width, float height)
        {
            var read = JsonConvert.DeserializeObject<VsrgSkinData>(json)!;

            Assert.That((read.ColumnWidth, read.NoteHeight), Is.EqualTo(((float?)width, (float?)height)));
            var written = JObject.FromObject(read);
            Assert.That((float?)written["columnWidth"], Is.EqualTo(width));
            Assert.That(written.Property("columnWidthByKeymode"), Is.Null);
        }

        [TestCase(null)]
        [TestCase(96f)]
        public void AnOrtsPackageKeepsWhetherASizeGoesByTheKeymode(float? named)
        {
            var vsrg = VsrgSkinData.CreateDefault();
            vsrg.ColumnWidth = named;
            vsrg.NoteHeight = named is null ? null : 28f;
            string path = Path.Combine(dir, "Sizes.orts");
            OrtsPackage.Write(OrtsPackage.FromSkinData(new SkinData { Name = "Sizes", Vsrg = vsrg }), path);

            string json;
            using (var zip = ZipFile.OpenRead(path))
            using (var reader = new StreamReader(zip.GetEntry("skin.json")!.Open()))
                json = reader.ReadToEnd();
            Assert.That(json.Contains("\"columnWidthByKeymode\""), Is.EqualTo(named is null));
            Assert.That(json.Contains("\"columnWidth\":"), Is.EqualTo(named is not null));
            Assert.That(json.Contains("\"noteHeightByKeymode\""), Is.EqualTo(named is null));

            var package = OrtsPackage.Read(path);
            Assert.That(package.Warnings, Is.Empty);
            var back = OrtsPackage.ToSkinData(package.Skin).Vsrg!;
            Assert.That(back.ColumnWidth, Is.EqualTo(named));
            Assert.That(back.NoteHeight, Is.EqualTo(vsrg.NoteHeight));
        }
    }
}
