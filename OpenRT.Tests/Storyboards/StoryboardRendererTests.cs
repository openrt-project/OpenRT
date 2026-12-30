using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Beatmaps;
using OpenRT.Formats;
using OpenRT.Framework.Graphics;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Recording;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.Skinning;
using OpenRT.Storyboards;
using OpenRT.UI.Screens;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenRT.Tests.Storyboards
{
    [TestFixture]
    public class StoryboardRendererTests
    {
        private const long Sec = TimeSpan.TicksPerSecond;
        private const long Ms = TimeSpan.TicksPerMillisecond;

        private string root = "";

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-sbrender-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private sealed class InMemoryFileSource : IOrtbFileSource
        {
            private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);

            public InMemoryFileSource Add(string path, byte[] data)
            {
                files[path] = data;
                return this;
            }

            public bool Contains(string relativePath) => files.ContainsKey(relativePath);

            public bool TryReadAllBytes(string relativePath, out byte[] data, long maxBytes = PackageArchive.MaxUnpackedBytes)
            {
                if (!files.TryGetValue(relativePath, out byte[]? found))
                {
                    data = Array.Empty<byte>();
                    return false;
                }
                if (found.Length > maxBytes)
                    throw new InvalidDataException($"ERR_PACKAGE_SIZE_EXCEEDED: '{relativePath}' exceeds {maxBytes} bytes.");
                data = found;
                return true;
            }
        }

        private sealed class NullSamplePlayer : ISamplePlayer
        {
            public void PlaySample(string name, float volume = 1.0f) { }
        }

        private static byte[] EncodePng(int width, int height) =>
            TestImages.Png(new RgbaImage(width, height, new RgbaPixel(255, 128, 64, 255)));

        private static byte[] EncodeJpeg(int width, int height) =>
            TestImages.Jpeg(new RgbaImage(width, height, new RgbaPixel(64, 128, 255, 255)));

        private static byte[] LoadBundledFontBytes(string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Fonts", fileName);
            Assert.That(File.Exists(path), Is.True, $"Expected bundled font at {path}");
            return File.ReadAllBytes(path);
        }

        [Test]
        public void QuadTransformAppliesIdentityTranslationRotationAndMirrorScale()
        {
            Quad q = Quad.FromRectangle(10f, 20f, 100f, 50f);

            Quad id = q.Transform(Matrix3x2.Identity);
            Assert.That(id.TopLeft, Is.EqualTo(q.TopLeft));
            Assert.That(id.BottomRight, Is.EqualTo(q.BottomRight));

            Quad moved = q.Transform(Matrix3x2.CreateTranslation(5f, -10f));
            Assert.That(moved.TopLeft, Is.EqualTo(new Vector2(15f, 10f)));
            Assert.That(moved.BottomRight, Is.EqualTo(new Vector2(115f, 60f)));

            // 90 degrees clockwise about origin maps (x, y) -> (-y, x).
            Quad unit = Quad.FromRectangle(0f, 0f, 10f, 4f);
            Quad rotated = unit.Transform(Matrix3x2.CreateRotation(MathF.PI * 0.5f));
            Assert.That(rotated.TopLeft.X, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(rotated.TopLeft.Y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(rotated.TopRight.X, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(rotated.TopRight.Y, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(rotated.BottomLeft.X, Is.EqualTo(-4f).Within(1e-4f));
            Assert.That(rotated.BottomLeft.Y, Is.EqualTo(0f).Within(1e-4f));

            // Negative X scale mirrors horizontally.
            Quad mirrored = unit.Transform(Matrix3x2.CreateScale(-2f, 3f));
            Assert.That(mirrored.TopRight, Is.EqualTo(new Vector2(-20f, 0f)));
            Assert.That(mirrored.BottomRight, Is.EqualTo(new Vector2(-20f, 12f)));
        }

        [Test]
        public void Colour4FromRgbaUIntUnpacksExactChannels()
        {
            Colour4 orange = Colour4.FromRgbaUInt(0xFF8800FFu);
            Assert.That(orange.R, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(orange.G, Is.EqualTo(0x88 / 255f).Within(1e-6f));
            Assert.That(orange.B, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(orange.A, Is.EqualTo(1f).Within(1e-6f));

            Colour4 clear = Colour4.FromRgbaUInt(0x00000000u);
            Assert.That(clear, Is.EqualTo(Colour4.Transparent));

            Colour4 custom = Colour4.FromRgbaUInt(0x12345678u);
            Assert.That(custom.R, Is.EqualTo(0x12 / 255f).Within(1e-6f));
            Assert.That(custom.G, Is.EqualTo(0x34 / 255f).Within(1e-6f));
            Assert.That(custom.B, Is.EqualTo(0x56 / 255f).Within(1e-6f));
            Assert.That(custom.A, Is.EqualTo(0x78 / 255f).Within(1e-6f));
        }

        [Test]
        public void TextLayoutBuildFallbacksForPutsPrimaryFirstExcludesSelfAndDeduplicates()
        {
            var layout = new TextLayout();
            var customCollection = new FontCollection();
            using var ms = new MemoryStream(LoadBundledFontBytes("JetBrainsMono-Regular.ttf"), writable: false);
            FontFamily customFamily = customCollection.Add(ms);

            FontFamily[] forCustom = layout.BuildFallbacksFor(customFamily);
            Assert.That(forCustom, Is.Not.Empty);
            Assert.That(forCustom[0].Name, Is.EqualTo(layout.PrimaryFamily.Name));
            Assert.That(forCustom.Any(f => string.Equals(f.Name, customFamily.Name, StringComparison.Ordinal)), Is.False);
            Assert.That(forCustom.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(forCustom.Length));

            FontFamily[] forPrimary = layout.BuildFallbacksFor(layout.PrimaryFamily);
            Assert.That(forPrimary.Any(f => string.Equals(f.Name, layout.PrimaryFamily.Name, StringComparison.Ordinal)), Is.False);
            Assert.That(forPrimary.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(forPrimary.Length));
        }

        [Test]
        public void AssetStoreLoadsPngAndJpegAndRejectsOversizedOrUnsupportedImages()
        {
            var sb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset>
                {
                    new() { Kind = OrtbAssetKind.Image, Path = "images/logo.png" },
                    new() { Kind = OrtbAssetKind.Image, Path = "images/bg.jpg" },
                    new() { Kind = OrtbAssetKind.Shader, Path = "shaders/reserved.glsl" }
                }
            };
            var source = new InMemoryFileSource()
                .Add("images/logo.png", EncodePng(64, 32))
                .Add("images/bg.jpg", EncodeJpeg(128, 96));

            using (var store = new StoryboardAssetStore(sb, source, textureManager: null))
            {
                Assert.That(store.IsHeadless, Is.True);
                Assert.That(store.ImageAssetCount, Is.EqualTo(2));
                Assert.That(store.TryGetSprite(0, out var png), Is.True);
                Assert.That(png!.Width, Is.EqualTo(64));
                Assert.That(png.Height, Is.EqualTo(32));
                Assert.That(store.TryGetSprite(1, out var jpg), Is.True);
                Assert.That(jpg!.Width, Is.EqualTo(128));
                Assert.That(jpg.Height, Is.EqualTo(96));
                Assert.That(store.TryGetSprite(2, out _), Is.False);
            }

            // Image exceeding 4096x4096 limit is rejected cleanly before pixel allocation.
            var oversizedSb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/huge.png" } }
            };
            var oversizedSource = new InMemoryFileSource().Add("images/huge.png", EncodePng(4097, 2));
            var dimEx = Assert.Throws<InvalidDataException>(() => new StoryboardAssetStore(oversizedSb, oversizedSource, textureManager: null));
            Assert.That(dimEx!.Message, Does.Contain("ERR_ORTB_IMAGE_DIMENSION_EXCEEDED"));

            // Non-PNG/JPEG payload (e.g. BMP or arbitrary bytes) is rejected.
            var badFormatSb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/bad.bmp" } }
            };
            var badFormatSource = new InMemoryFileSource().Add("images/bad.bmp", Encoding.ASCII.GetBytes("BM00000000"));
            var fmtEx = Assert.Throws<InvalidDataException>(() => new StoryboardAssetStore(badFormatSb, badFormatSource, textureManager: null));
            Assert.That(fmtEx!.Message, Does.Contain("ERR_ORTB_IMAGE_FORMAT_UNSUPPORTED"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AssetStoreReportsAHeaderOnlyImageDeclaringTooLargeASideAsTooLarge(bool png)
        {
            // Nothing in these files can be decoded, so only the declared size can say why they are refused.
            byte[] headerOnly = png ? TestImages.PngHeaderOnly(16, 4097, withEndChunk: false) : TestImages.JpegHeaderOnly(4097, 16);
            var sb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/header-only" } }
            };
            var source = new InMemoryFileSource().Add("images/header-only", headerOnly);

            var ex = Assert.Throws<InvalidDataException>(() => new StoryboardAssetStore(sb, source, textureManager: null));

            Assert.That(ex!.Message, Does.Contain("ERR_ORTB_IMAGE_DIMENSION_EXCEEDED"));
        }

        [Test]
        public void AssetStoreLoadsCustomTtfWithFallbackAndPreRasterizesTextObjects()
        {
            var layout = new TextLayout();
            var sb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset>
                {
                    new() { Kind = OrtbAssetKind.Font, Path = "fonts/mono.ttf" }
                },
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Text, Text = "Hello OpenRT", AssetIndex = 0, FontSize = 48, Bold = true, Align = OrtbTextAlign.Center, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Text, Text = "Default Face", AssetIndex = null, FontSize = 36, Bold = false, Align = OrtbTextAlign.Right, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Text, Text = "", AssetIndex = 0, FontSize = 32, StartTicks = 0, EndTicks = Sec }
                }
            };
            var source = new InMemoryFileSource().Add("fonts/mono.ttf", LoadBundledFontBytes("JetBrainsMono-Regular.ttf"));

            using var store = new StoryboardAssetStore(sb, source, textureManager: null, textLayout: layout);
            Assert.That(store.FontAssetCount, Is.EqualTo(1));
            Assert.That(store.PreRasterizedTextCount, Is.EqualTo(3));

            Assert.That(store.TryGetFont(0, out var customFont), Is.True);
            Assert.That(customFont!.Fallbacks, Is.Not.Empty);
            Assert.That(customFont.Fallbacks[0].Name, Is.EqualTo(layout.PrimaryFamily.Name));
            Assert.That(customFont.Fallbacks.Any(f => string.Equals(f.Name, customFont.Family.Name, StringComparison.Ordinal)), Is.False);

            Assert.That(store.TryGetText(0, out var customText), Is.True);
            Assert.That(customText!.Width, Is.GreaterThan(100));
            Assert.That(customText.Height, Is.GreaterThan(30));

            Assert.That(store.TryGetText(1, out var defaultText), Is.True);
            Assert.That(defaultText!.Width, Is.GreaterThan(80));
            Assert.That(defaultText.Height, Is.GreaterThan(20));

            Assert.That(store.TryGetText(2, out var emptyText), Is.True);
            Assert.That(emptyText!.Width, Is.EqualTo(0));
            Assert.That(emptyText.Height, Is.EqualTo(0));
        }

        [Test]
        public void RendererMatrixBuildersMatchSpecGeometry()
        {
            Assert.That(StoryboardRenderer.BuildCameraMatrix(OrtbCameraState.Default).IsIdentity, Is.True);
            Assert.That(StoryboardRenderer.BuildPlayfieldMatrix(OrtbPlayfieldState.Default).IsIdentity, Is.True);
            Assert.That(StoryboardRenderer.BuildBackgroundMatrix(OrtbBackgroundState.Default).IsIdentity, Is.True);
            Assert.That(StoryboardRenderer.BuildHudMatrix(OrtbHudState.Default).IsIdentity, Is.True);

            // Camera positive X/Y moves the focus point right/down, so (960 + X, 540 + Y) maps to screen center (960, 540).
            var cam = new OrtbCameraState { X = 120f, Y = -40f, Rotation = 0f, Zoom = 2f };
            Matrix3x2 camM = StoryboardRenderer.BuildCameraMatrix(in cam);
            Vector2 focused = Vector2.Transform(new Vector2(960f + 120f, 540f - 40f), camM);
            Assert.That(focused.X, Is.EqualTo(960f).Within(1e-3f));
            Assert.That(focused.Y, Is.EqualTo(540f).Within(1e-3f));
            Vector2 offsetPt = Vector2.Transform(new Vector2(960f + 120f + 10f, 540f - 40f), camM);
            Assert.That(offsetPt.X, Is.EqualTo(980f).Within(1e-3f));

            // Playfield rotates and scales about (cx + PivotX, cy + PivotY), then translates by (X, Y).
            var pf = new OrtbPlayfieldState { X = 30f, Y = -20f, Rotation = 90f, Scale = 2f, ScaleX = 1f, ScaleY = 0.5f, PivotX = 100f, PivotY = 0f, Alpha = 1f };
            Matrix3x2 pfM = StoryboardRenderer.BuildPlayfieldMatrix(in pf);
            Vector2 pivot = Vector2.Transform(new Vector2(1060f, 540f), pfM);
            Assert.That(pivot.X, Is.EqualTo(1090f).Within(1e-3f));
            Assert.That(pivot.Y, Is.EqualTo(520f).Within(1e-3f));

            // Background and HUD rotate/scale about screen center (960, 540).
            var bg = new OrtbBackgroundState { X = 15f, Y = 25f, Rotation = 0f, Scale = 1.5f };
            Vector2 bgCenter = Vector2.Transform(new Vector2(960f, 540f), StoryboardRenderer.BuildBackgroundMatrix(in bg));
            Assert.That(bgCenter.X, Is.EqualTo(975f).Within(1e-3f));
            Assert.That(bgCenter.Y, Is.EqualTo(565f).Within(1e-3f));

            var hud = new OrtbHudState { X = -50f, Y = 10f, Rotation = 0f, Scale = 2f, ScaleX = 0.5f, ScaleY = 1.5f, Alpha = 1f };
            Vector2 hudPt = Vector2.Transform(new Vector2(960f + 10f, 540f + 10f), StoryboardRenderer.BuildHudMatrix(in hud));
            Assert.That(hudPt.X, Is.EqualTo(960f - 50f + 10f).Within(1e-3f));
            Assert.That(hudPt.Y, Is.EqualTo(540f + 10f + 30f).Within(1e-3f));

            // Object matrix aligns local origin onto canvas anchor + (X, Y).
            var objState = new OrtbObjectState { Visible = true, X = 40f, Y = -10f, Rotation = 0f, Scale = 1f, ScaleX = 1f, ScaleY = 1f, Alpha = 1f };
            Matrix3x2 objM = StoryboardRenderer.BuildObjectMatrix(OrtbAnchor.TopLeft, OrtbAnchor.BottomRight, 200f, 100f, in objState);
            Vector2 originOnCanvas = Vector2.Transform(new Vector2(200f, 100f), objM);
            Assert.That(originOnCanvas.X, Is.EqualTo(40f).Within(1e-3f));
            Assert.That(originOnCanvas.Y, Is.EqualTo(-10f).Within(1e-3f));
        }

        [Test]
        public void RendererSortsLayersByZThenCreationIndexAndSkipsUnknownObjects()
        {
            var sb = new OrtbStoryboard
            {
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Field, Z = 10, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Field, Z = -5, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Field, Z = 10, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec },
                    new() { RawKind = 99, Layer = OrtbLayer.Field, Z = -100, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Overlay, Z = 0, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Shape, Layer = OrtbLayer.Field, Z = 0, Width = 50, Height = 50, StartTicks = 0, EndTicks = Sec }
                }
            };

            using var sbRenderer = new StoryboardRenderer(sb);
            Assert.That(sbRenderer.GetLayerOrder((int)OrtbLayer.Background).ToArray(), Is.Empty);
            Assert.That(sbRenderer.GetLayerOrder((int)OrtbLayer.Field).ToArray(), Is.EqualTo(new[] { 1, 5, 0, 2 }));
            Assert.That(sbRenderer.GetLayerOrder((int)OrtbLayer.Foreground).ToArray(), Is.Empty);
            Assert.That(sbRenderer.GetLayerOrder((int)OrtbLayer.Overlay).ToArray(), Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void RendererResolvesTypingStylesDonutCutoutAndObjectDimensions()
        {
            var sb = new OrtbStoryboard
            {
                Assets = new List<OrtbAsset> { new() { Kind = OrtbAssetKind.Image, Path = "images/spr.png" } },
                Objects = new List<OrtbObject>
                {
                    new() { Kind = OrtbObjectKind.Shape, Shape = OrtbShapeKind.Donut, Width = 120, Height = 80, StartTicks = 0, EndTicks = Sec },
                    new() { Kind = OrtbObjectKind.Sprite, AssetIndex = 0, StartTicks = 0, EndTicks = Sec },
                    new() { RawKind = 99, StartTicks = 0, EndTicks = Sec }
                },
                TypingStyles = new List<OrtbTypingStyle>
                {
                    new() { Section = null, FontAssetIndex = null, FontSize = 48, Bold = false, Align = OrtbTextAlign.Left },
                    new() { Section = 1, FontSize = 64, Align = OrtbTextAlign.Center },
                    new() { Section = null, Bold = true },
                    new() { Section = 1, Align = OrtbTextAlign.Right }
                }
            };
            var source = new InMemoryFileSource().Add("images/spr.png", EncodePng(90, 45));

            using var sbRenderer = new StoryboardRenderer(sb, source, textureManager: null);

            Assert.That(StoryboardRenderer.DonutInnerCutout, Is.EqualTo(0.5f));
            Assert.That(sbRenderer.TryGetObjectDimensions(0, out float w0, out float h0), Is.True);
            Assert.That((w0, h0), Is.EqualTo((120f, 80f)));
            Assert.That(sbRenderer.TryGetObjectDimensions(1, out float w1, out float h1), Is.True);
            Assert.That((w1, h1), Is.EqualTo((90f, 45f)));
            Assert.That(sbRenderer.TryGetObjectDimensions(2, out _, out _), Is.False);

            // Section 0 inherits wildcard entries (later Bold=true wins over earlier Bold=false).
            ResolvedTypingStyle s0 = sbRenderer.ResolveTypingStyle(0);
            Assert.That(s0.HasAnyOverride, Is.True);
            Assert.That(s0.FontSize, Is.EqualTo(48));
            Assert.That(s0.Bold, Is.EqualTo(true));
            Assert.That(s0.Align, Is.EqualTo(OrtbTextAlign.Left));

            // Section 1 merges wildcard + section-1 entries in list order (FontSize=64, Bold=true, Align=Right).
            ResolvedTypingStyle s1 = sbRenderer.ResolveTypingStyle(1);
            Assert.That(s1.FontSize, Is.EqualTo(64));
            Assert.That(s1.Bold, Is.EqualTo(true));
            Assert.That(s1.Align, Is.EqualTo(OrtbTextAlign.Right));

            Assert.That(sbRenderer.ResolveTypingStyle(-1).HasAnyOverride, Is.False);
        }

        [Test]
        public void BackgroundDimStrictlyDarkensOnTopOfPlayerDim()
        {
            // Zero storyboard dim matches BackgroundBlend.ImageAlpha(playerDim) exactly.
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(40.0, 0f), Is.EqualTo(BackgroundBlend.ImageAlpha(40.0)).Within(1e-6f));
            // Negative storyboard dim is clamped to 0 and never brightens past player dim.
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(40.0, -0.5f), Is.EqualTo(BackgroundBlend.ImageAlpha(40.0)).Within(1e-6f));
            // Positive storyboard dim strictly darkens (reduces image alpha).
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(40.0, 0.25f), Is.EqualTo(BackgroundBlend.ImageAlpha(65.0)).Within(1e-6f));
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(40.0, 0.25f), Is.LessThan(Game.ComputeEffectiveBackgroundAlpha(40.0, 0f)));
            // Additive dim saturates at 100% (black / 0 image alpha).
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(40.0, 0.8f), Is.EqualTo(0f));
            Assert.That(Game.ComputeEffectiveBackgroundAlpha(0.0, 1.0f), Is.EqualTo(0f));
        }

        private (BeatmapSet Set, BeatmapDifficulty Diff, string ArchivePath) CreateOrtmWithStoryboard(string fileName, string? scriptCode)
        {
            var map = new OrtmMap
            {
                Title = "Storyboard Test Song",
                Artist = "Test Artist",
                Mapper = "Test Mapper",
                Audio = "audio.ogg",
                TimingPoints = new List<OrtmTimingPoint> { new() { TimeTicks = 0, Bpm = 120.0, MeterNumerator = 4, MeterDenominator = 4 } },
                Charts = new List<OrtmChart>
                {
                    new()
                    {
                        Name = "Normal",
                        OverallDifficulty = 5.0,
                        Notes = new List<OrtmNote> { new(Sec, 0, OrtmNoteKind.Tap) },
                        TypingSections = new List<OrtmTypingSection> { new(2 * Sec, Sec, "test") }
                    }
                }
            };

            var sb = new OrtbStoryboard { Scripts = new List<string> { "scripts/main.js" } };
            string ortmPath = Path.Combine(root, fileName);
            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("audio.ogg", Encoding.ASCII.GetBytes("synthetic-audio"), CompressionLevel.NoCompression);
                if (scriptCode != null)
                {
                    pkg.SetEntry(OrtbPackage.OrtmPrefix + OrtbPackage.EntryName, OrtbPackage.EncodeStoryboardCbor(sb), CompressionLevel.Optimal);
                    pkg.SetEntry(OrtbPackage.OrtmPrefix + "scripts/main.js", Encoding.UTF8.GetBytes(scriptCode), CompressionLevel.Optimal);
                }
                OrtmPackage.Write(ortmPath, map, pkg);
            }

            BeatmapSet? set = RtmParser.ReadArchive(ortmPath);
            Assert.That(set, Is.Not.Null);
            BeatmapDifficulty diff = set!.Difficulties[0];
            RtmParser.LoadDifficulty(diff);
            return (set, diff, ortmPath);
        }

        [Test]
        public void StoryboardVisualsDisabledCompletelyBypassesLoadAndRecordsReplayKey22False()
        {
            // A throwing script + invalid asset would error and log if the loader ever opened the storyboard.
            var (set, diff, _) = CreateOrtmWithStoryboard("bypass.ortm", "throw new Error('must never execute');");
            Assert.That(set.HasStoryboard, Is.True);

            var logs = new List<string>();
            var result = Game.TryLoadGameplayStoryboard(set, diff, root, storyboardVisualsEnabled: false, textureManager: null, log: logs.Add);

            Assert.That(result.Bypassed, Is.True);
            Assert.That(result.HasStoryboard, Is.True);
            Assert.That(result.Renderer, Is.Null);
            Assert.That(logs, Is.Empty, "bypass must not read .ortb, cache, scripts, or assets");
            Assert.That(Directory.Exists(Path.Combine(root, "Cache", "Storyboards")), Is.False);

            // ReplayRecorder still writes key 22 = false when the chart has a storyboard and StoryboardVisuals is off.
            var score = new ScoreProcessor { OverallDifficulty = 5.0 };
            var recorder = new ReplayRecorder();
            Assert.That(recorder.Start(set, diff, score.TickWindows, 1.0, 0, 0, 0, storyboardVisualsEnabled: false), Is.True);
            OrtrReplay? replay = recorder.Finish(score);
            Assert.That(replay, Is.Not.Null);
            Assert.That(replay!.StoryboardVisuals, Is.False);

            string ortrPath = Path.Combine(root, "bypass.ortr");
            OrtrPackage.Write(ortrPath, replay);
            OrtrReplay roundtrip = OrtrPackage.Read(ortrPath).Replay;
            Assert.That(roundtrip.StoryboardVisuals, Is.False);
        }

        [Test]
        public void StoryboardVisualsEnabledRunsScriptWritesExternalCacheAndRecordsReplayKey22True()
        {
            const string script = """
                sb.playfield.set("rotation", 12, 0);
                sb.background.set("dim", 0.35, 0);
                """;
            var (set, diff, _) = CreateOrtmWithStoryboard("active.ortm", script);

            var first = Game.TryLoadGameplayStoryboard(set, diff, root, storyboardVisualsEnabled: true, textureManager: null);
            Assert.That(first.Bypassed, Is.False);
            Assert.That(first.HasStoryboard, Is.True);
            Assert.That(first.Renderer, Is.Not.Null);
            using (first.Renderer!)
            {
                first.Renderer.Evaluate(Sec);
                Assert.That(first.Renderer.State.Playfield.Rotation, Is.EqualTo(12f).Within(1e-4f));
                Assert.That(first.Renderer.State.Background.Dim, Is.EqualTo(0.35f).Within(1e-4f));
            }

            string cacheDir = Path.Combine(root, "Cache", "Storyboards");
            Assert.That(Directory.Exists(cacheDir), Is.True);
            Assert.That(Directory.GetFiles(cacheDir, "*.cbor"), Has.Length.EqualTo(1));

            var score = new ScoreProcessor { OverallDifficulty = 5.0 };
            var recorder = new ReplayRecorder();
            Assert.That(recorder.Start(set, diff, score.TickWindows, 1.0, 0, 0, 0, storyboardVisualsEnabled: true), Is.True);
            OrtrReplay? replay = recorder.Finish(score);
            Assert.That(replay!.StoryboardVisuals, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AStoryboardsFolderThatCannotBeListedHoldsNoStoryboard(bool storyboardVisuals)
        {
            var (set, diff, _) = CreateOrtmWithStoryboard("plain.ortm", scriptCode: null);
            string data = Path.Combine(root, "data");
            Directory.CreateDirectory(Path.Combine(data, "Storyboards"));

            var result = Game.TryLoadGameplayStoryboard(set, diff, data, storyboardVisuals, textureManager: null,
                listFolder: _ => throw new UnauthorizedAccessException("not to be listed"));

            Assert.That(result.HasStoryboard, Is.False);
            Assert.That(result.SourcePath, Is.Null);
        }

        [Test]
        public void AStoryboardNamedAfterTheSetKeyIsFoundFirst()
        {
            var (set, diff, _) = CreateOrtmWithStoryboard("plain.ortm", scriptCode: null);
            string storyboards = Path.Combine(root, "data", "Storyboards");
            Directory.CreateDirectory(storyboards);
            OrtbPackage.Write(Path.Combine(storyboards, "00-another.ortb"), new OrtbStoryboard { Name = "Another" });
            string named = Path.Combine(storyboards, "Artist - Song (v2).ortb");
            OrtbPackage.Write(named, new OrtbStoryboard { Name = "Named" });
            set.SetKey = "Artist - Song (v2)";

            var bypassed = Game.TryLoadGameplayStoryboard(set, diff, Path.Combine(root, "data"), storyboardVisualsEnabled: false, textureManager: null);
            var loaded = Game.TryLoadGameplayStoryboard(set, diff, Path.Combine(root, "data"), storyboardVisualsEnabled: true, textureManager: null);
            loaded.Renderer?.Dispose();

            Assert.That(bypassed.HasStoryboard, Is.True);
            Assert.That(loaded.SourcePath, Is.EqualTo(Path.GetFullPath(named)));
        }

        [Test]
        public void AStoryboardNamedAfterTheChartsHashIsFoundFirst()
        {
            var (set, diff, _) = CreateOrtmWithStoryboard("plain.ortm", scriptCode: null);
            string storyboards = Path.Combine(root, "data", "Storyboards");
            Directory.CreateDirectory(storyboards);
            OrtbPackage.Write(Path.Combine(storyboards, "00-another.ortb"), new OrtbStoryboard { Name = "Another" });
            string named = Path.Combine(storyboards, ChartHashResolver.Resolve(set, diff) + ".ortb");
            OrtbPackage.Write(named, new OrtbStoryboard { Name = "Named" });

            var bypassed = Game.TryLoadGameplayStoryboard(set, diff, Path.Combine(root, "data"), storyboardVisualsEnabled: false, textureManager: null);
            var loaded = Game.TryLoadGameplayStoryboard(set, diff, Path.Combine(root, "data"), storyboardVisualsEnabled: true, textureManager: null);
            loaded.Renderer?.Dispose();

            Assert.That(bypassed.HasStoryboard, Is.True);
            Assert.That(loaded.SourcePath, Is.EqualTo(Path.GetFullPath(named)));
        }

        [Test]
        public void FileDropImportInstallsReplacesSkipsAndRejectsOrtbStoryboards()
        {
            string chartsDir = Path.Combine(root, "Beatmaps");
            string skinsDir = Path.Combine(root, "Skins");
            string storyboardsDir = Path.Combine(root, "Storyboards");
            string dropsDir = Path.Combine(root, "Drops");
            Directory.CreateDirectory(dropsDir);

            string validOrtb = Path.Combine(dropsDir, "fx.ortb");
            OrtbPackage.Write(validOrtb, new OrtbStoryboard { Name = "V1" });
            File.SetLastWriteTimeUtc(validOrtb, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var added = FileDropImport.Import(new[] { validOrtb }, chartsDir, skinsDir, storyboardsDir).Single();
            Assert.That(added.Kind, Is.EqualTo(DropKind.Storyboard));
            Assert.That(added.Outcome, Is.EqualTo(DropOutcome.Added));
            Assert.That(added.Destination, Is.EqualTo(Path.GetFullPath(Path.Combine(storyboardsDir, "fx.ortb"))));
            Assert.That(Directory.GetFiles(storyboardsDir, "*.part"), Is.Empty);
            Assert.That(DropImportWords.Summary(new[] { added }), Is.EqualTo(Texts.Import.SummaryStoryboardsAdded(1)));

            var duplicate = FileDropImport.Import(new[] { validOrtb }, chartsDir, skinsDir, storyboardsDir).Single();
            Assert.That(duplicate.Outcome, Is.EqualTo(DropOutcome.AlreadyPresent));

            string newerOrtb = Path.Combine(dropsDir, "newer", "fx.ortb");
            Directory.CreateDirectory(Path.GetDirectoryName(newerOrtb)!);
            OrtbPackage.Write(newerOrtb, new OrtbStoryboard { Name = "V2" });
            File.SetLastWriteTimeUtc(newerOrtb, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
            var replaced = FileDropImport.Import(new[] { newerOrtb }, chartsDir, skinsDir, storyboardsDir).Single();
            Assert.That(replaced.Outcome, Is.EqualTo(DropOutcome.Replaced));
            Assert.That(OrtbPackage.Read(replaced.Destination!).Storyboard!.Name, Is.EqualTo("V2"));

            // Corrupt .ortb is rejected cleanly with nothing copied.
            string corruptOrtb = Path.Combine(dropsDir, "broken.ortb");
            File.WriteAllText(corruptOrtb, "not a zip archive");
            var broken = FileDropImport.Import(new[] { corruptOrtb }, chartsDir, skinsDir, storyboardsDir).Single();
            Assert.That(broken.Kind, Is.EqualTo(DropKind.Storyboard));
            Assert.That(broken.Outcome, Is.EqualTo(DropOutcome.Unreadable));
            Assert.That(broken.Error!.Fault, Is.EqualTo(DropFault.StoryboardUnreadable));
            Assert.That(File.Exists(Path.Combine(storyboardsDir, "broken.ortb")), Is.False);
        }

        [Test]
        public void PlayfieldDrawableFeedsJudgedPressReleaseHitMissEventsAndClearsOnFlush()
        {
            var skinManager = new SkinManager(Path.Combine(root, "Skins"));
            var score = new ScoreProcessor { OverallDifficulty = 5.0 };
            var playfield = new PlayfieldDrawable(skinManager, new NullSamplePlayer(), score);

            var diff = new BeatmapDifficulty
            {
                Name = "Test",
                OverallDifficulty = 5.0,
                Notes = new List<HitNote>
                {
                    new() { Key = "a", Time = TimeSpan.FromMilliseconds(1000), TypeString = "tap" },
                    new() { Key = "s", Time = TimeSpan.FromMilliseconds(2000), TypeString = "tap" }
                }
            };
            playfield.LoadDifficulty(diff);

            var log = new StoryboardInputLog(new[] { new OrtbInputEvent(1000 * Ms, OrtbTrigger.Note, 10, OrtmNoteKind.Tap) });
            playfield.StoryboardInputLog = log;

            // Press and release 'a' right on time (1000 ms -> Marvelous = judgmentId 0).
            Assert.That(FormatKeys.TryFromPlayfield("a", out byte keyA), Is.True);
            Assert.That(FormatKeys.TryFromPlayfield("s", out byte keyS), Is.True);
            playfield.HandleKeyDown("a", 1000.0);
            playfield.HandleKeyUp("a", 1050.0, 1060.0);

            // Advance past second note's miss window so 's' expires as a Miss (judgmentId 5).
            playfield.Update(3000.0, 16.0);

            var live = log.LiveEvents.ToArray();
            Assert.That(live.Any(e => e.Trigger == OrtbTrigger.Press && e.KeyNumber == keyA && e.TimeTicks == 1000 * Ms), Is.True);
            Assert.That(live.Any(e => e.Trigger == OrtbTrigger.Hit && e.KeyNumber == keyA && e.NoteType == OrtmNoteKind.Tap && e.JudgmentId == 0 && e.TimeTicks == 1000 * Ms), Is.True);
            Assert.That(live.Any(e => e.Trigger == OrtbTrigger.Release && e.KeyNumber == keyA && e.TimeTicks == 1060 * Ms), Is.True);
            Assert.That(live.Any(e => e.Trigger == OrtbTrigger.Miss && e.KeyNumber == keyS && e.NoteType == OrtmNoteKind.Tap && e.JudgmentId == 5 && e.TimeTicks == 2000 * Ms + score.TickWindows.Miss), Is.True);

            // Flush (retry) clears live events while preserving immutable chart-scheduled events.
            playfield.Flush();
            Assert.That(log.LiveEventCount, Is.EqualTo(0));
            Assert.That(log.ChartEventCount, Is.EqualTo(1));
        }

        [Test]
        public void SteadyFramesOf512Objects20kKeyframes16ReactionsAllocateZeroBytes() => EvaluateAHeavyStoryboard(holdToBudget: false);

        [Test]
        [Category(SpeedClaims.Category), Explicit(SpeedClaims.Reason)]
        public void Benchmark512Objects20kKeyframes16ReactionsAllocatesZeroBytesAndRunsUnderOneMillisecond() => EvaluateAHeavyStoryboard(holdToBudget: true);

        private static void EvaluateAHeavyStoryboard(bool holdToBudget)
        {
            const int objectCount = OrtbLimits.DefaultMaxObjects; // 512
            const int targetKeyframes = 20_000;
            const int reactionCount = 16;

            var objects = new List<OrtbObject>(objectCount);
            var tracks = new List<OrtbTrack>(objectCount + 4);
            int totalKf = 0;

            for (int i = 0; i < objectCount; i++)
            {
                objects.Add(new OrtbObject
                {
                    Kind = OrtbObjectKind.Shape,
                    Shape = (OrtbShapeKind)((i % 9) + 1),
                    Layer = (OrtbLayer)(i & 3),
                    Z = (i % 17) - 8,
                    Width = 64,
                    Height = 64,
                    StartTicks = 0,
                    EndTicks = 120 * Sec
                });

                int kfForObj = i < 32 ? 40 : 39; // 32*40 + 480*39 = 1280 + 18720 = 20,000 keyframes
                var kfs = new List<OrtbKeyframe>(kfForObj);
                for (int k = 0; k < kfForObj; k++)
                {
                    kfs.Add(new OrtbKeyframe(
                        k * 2 * Sec,
                        500 * Ms,
                        (k & 1) == 0 ? 100_000L : -100_000L,
                        (OrtbEase)(k % 16)));
                }
                tracks.Add(new OrtbTrack
                {
                    Target = new OrtbTargetRef(OrtbTargetKind.Object, i),
                    Channel = (i & 1) == 0 ? OrtbChannel.X : OrtbChannel.Alpha,
                    Mode = (i % 5) == 0 ? OrtbTrackMode.Add : OrtbTrackMode.Set,
                    Keyframes = kfs
                });
                totalKf += kfForObj;
            }
            Assert.That(totalKf, Is.EqualTo(targetKeyframes));

            var reactions = new List<OrtbReaction>(reactionCount);
            for (int r = 0; r < reactionCount; r++)
            {
                OrtbTrigger trig = (r & 3) switch
                {
                    0 => OrtbTrigger.Note,
                    1 => OrtbTrigger.Hit,
                    2 => OrtbTrigger.Press,
                    _ => OrtbTrigger.Release
                };
                reactions.Add(new OrtbReaction
                {
                    Trigger = trig,
                    Effects = new List<OrtbEffect>
                    {
                        new()
                        {
                            Target = new OrtbTargetRef(OrtbTargetKind.Key, -1),
                            Channel = (r & 1) == 0 ? OrtbChannel.Scale : OrtbChannel.Fill,
                            Amount = (r & 1) == 0 ? 120L : 0xFF8800FFL,
                            AttackTicks = 20 * Ms,
                            HoldTicks = 30 * Ms,
                            ReleaseTicks = 150 * Ms,
                            Ease = OrtbEase.CubicOut
                        }
                    }
                });
            }

            var chartEvents = new List<OrtbInputEvent>(200);
            for (int i = 0; i < 200; i++)
                chartEvents.Add(new OrtbInputEvent(i * 500 * Ms, OrtbTrigger.Note, i % FormatKeys.KeyCount, OrtmNoteKind.Tap));

            var log = new StoryboardInputLog(chartEvents, initialLiveCapacity: 512);
            for (int i = 0; i < 200; i++)
            {
                long t = i * 500 * Ms;
                byte k = (byte)(i % FormatKeys.KeyCount);
                log.RecordPress(t, k);
                log.RecordHit(t, k, OrtmNoteKind.Tap, 0);
                log.RecordRelease(t + 60 * Ms, k);
            }

            var sb = new OrtbStoryboard { Objects = objects, Tracks = tracks, Reactions = reactions };
            using var sbRenderer = new StoryboardRenderer(sb, inputLog: log);

            // Warm up JIT and caches before measuring steady-state allocations and throughput.
            for (int i = 0; i < 64; i++)
                sbRenderer.Evaluate(i * 100 * Ms);

            const int allocFrames = 256;
            long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < allocFrames; i++)
                sbRenderer.Evaluate(10 * Sec + i * 7 * Ms);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            Assert.That(allocated, Is.EqualTo(0L), $"Expected 0 bytes allocated per steady-state frame, saw {allocated} bytes over {allocFrames} frames.");

            if (!holdToBudget) return;

            const int timedFrames = 512;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < timedFrames; i++)
                sbRenderer.Evaluate(10 * Sec + i * 7 * Ms);
            sw.Stop();

            double meanMs = sw.Elapsed.TotalMilliseconds / timedFrames;
            TestContext.Out.WriteLine($"[BENCH] 512 objects / 20k keyframes / 16 reactions: mean={meanMs:F4} ms/frame, alloc={allocated} B");
            Assert.That(meanMs, Is.LessThan(1.0), $"Expected < 1.0 ms mean frame eval for 144+ fps headroom, got {meanMs:F4} ms.");
        }

        [Test]
        public void StoryboardAssetStoreBoundsCombiningMarkRunsInTextObjects()
        {
            var storyboard = new OrtbStoryboard
            {
                Objects = new List<OrtbObject>
                {
                    new()
                    {
                        Kind = OrtbObjectKind.Text,
                        Text = "°" + new string('\u034C', 1020),
                        FontSize = 24
                    },
                    new()
                    {
                        Kind = OrtbObjectKind.Text,
                        Text = "A" + new string('\u034C', 50_000),
                        FontSize = 24
                    }
                }
            };

            var watch = Stopwatch.StartNew();
            using var store = new StoryboardAssetStore(storyboard);
            watch.Stop();

            Assert.That(store.PreRasterizedTextCount, Is.EqualTo(2));
            Assert.That(store.TryGetText(0, out var first), Is.True);
            Assert.That(store.TryGetText(1, out var second), Is.True);
            Assert.That(first!.Width, Is.InRange(1, OrtbLimits.DefaultMaxImageDimension));
            Assert.That(first.Height, Is.InRange(1, OrtbLimits.DefaultMaxImageDimension));
            Assert.That(second!.Width, Is.InRange(1, OrtbLimits.DefaultMaxImageDimension));
            Assert.That(second.Height, Is.InRange(1, OrtbLimits.DefaultMaxImageDimension));
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(2000));
        }
    }
}
