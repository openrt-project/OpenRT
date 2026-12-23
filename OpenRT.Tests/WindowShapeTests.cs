using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Configuration;
using OpenRT.Graphics;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;
using Veldrid;

namespace OpenRT.Tests
{
    /// <summary>Screens drawn on the game's canvas in windows of another shape, by the real renderer: no black beside them.</summary>
    [TestFixture]
    public class WindowShapeTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;
        private string dir = "";
        private AudioManager audio = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            canvas?.Dispose();
            canvas = null;
        }

        [SetUp]
        public void SetUp()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            UiPainter.Audit = null;
            dir = Path.Combine(Path.GetTempPath(), "openrt-window-shape-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            audio = new AudioManager(AudioManager.NoSoundDevice);
        }

        [TearDown]
        public void TearDown()
        {
            audio?.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }

        // The pixels a little inside the four corners of the window: top left, top right, bottom left, bottom right.
        private static RgbaPixel[] Corners(uint width, uint height, RgbaFloat clear, Action<VeldridRenderer> draw)
        {
            using var target = new OffscreenTarget(canvas!.Device, width, height);
            using var renderer = new VeldridRenderer(canvas.Device, width, height, target.Framebuffer.OutputDescription);
            renderer.Begin(target.Framebuffer, clear);
            draw(renderer);
            renderer.End(present: false);
            var pixels = target.ReadPixels();
            RgbaPixel At(uint x, uint y) => pixels[y * width + x];
            return new[] { At(2, 2), At(width - 3, 2), At(2, height - 3), At(width - 3, height - 3) };
        }

        private static int Light(RgbaPixel pixel) => Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));

        private Dictionary<string, RgbaPixel[]> DrawShapes() =>
            WindowShapeScenes.All(canvas!.Shipped, audio, dir).ToDictionary(s => s.Name, s => Corners(s.Width, s.Height, s.Clear, s.Draw));

        [Test]
        public void EveryScreenReachesTheCornersOfAWideAndATallWindow()
        {
            var drawn = DrawShapes();

            Assert.That(drawn, Has.Count.EqualTo(26), "thirteen screens in two shapes");
            Assert.Multiple(() =>
            {
                foreach (var (name, corners) in drawn)
                    Assert.That(corners.Select(Light), Has.All.GreaterThan(20), name);
            });
        }

        [Test]
        public void WhatDimsAScreenDimsItsMarginsToo()
        {
            var drawn = DrawShapes();

            Assert.Multiple(() =>
            {
                foreach (var (shape, _, _) in WindowShapeScenes.Shapes)
                {
                    var open = drawn[$"shape-song-select-{shape}"];
                    var mods = drawn[$"shape-mods-{shape}"];
                    for (int i = 0; i < 4; i++) Assert.That(Light(mods[i]), Is.LessThan(Light(open[i]) * 0.6f), $"mods, {shape}, corner {i}");
                    // The profile leaves the menu rail at the left as it is.
                    var profile = drawn[$"shape-profile-{shape}"];
                    foreach (int i in new[] { 1, 3 }) Assert.That(Light(profile[i]), Is.LessThan(Light(open[i]) * 0.6f), $"profile, {shape}, corner {i}");
                    Assert.That(drawn[$"shape-pause-{shape}"].Select(Light), Has.All.LessThan(100), $"pause, {shape}");
                }
            });
        }

        [Test]
        public void TheSettingsPanelsEdgeGoesOnToTheFootOfATallWindow()
        {
            var scene = WindowShapeScenes.All(canvas!.Shipped, audio, dir).Single(s => s.Name == "shape-settings-panel-tall");
            using var target = new OffscreenTarget(canvas.Device, scene.Width, scene.Height);
            using var renderer = new VeldridRenderer(canvas.Device, scene.Width, scene.Height, target.Framebuffer.OutputDescription);
            renderer.Begin(target.Framebuffer, scene.Clear);
            scene.Draw(renderer);
            renderer.End(present: false);
            var pixels = target.ReadPixels();

            // The canvas fills the window's width, so it is drawn at this scale and ends above the window's foot.
            float scale = scene.Width / 1920f;
            int edge = (int)MathF.Floor(SettingsSidebar.PanelRect.Right * scale);
            int onCanvas = (int)(scene.Height - (scene.Height - 1080f * scale) / 2f) - 20;
            RgbaPixel[] Across(int y) => Enumerable.Range(edge - 3, 4).Select(x => pixels[y * (int)scene.Width + x]).ToArray();

            Assert.That(Across((int)scene.Height - 20), Is.EqualTo(Across(onCanvas)));
        }

        [Test]
        public void TheSongsPictureCoversTheMarginsToo()
        {
            var image = new RgbaImage(64, 36, new RgbaPixel(255, 0, 0, 255));
            string path = Path.Combine(dir, "red.png");
            PngFile.Write(path, image.Pixels, image.Width, image.Height);
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var chart = UiCapture.BuildVsrgSampleCharts()[0] with { BackgroundPath = path };
            var skin = theme(chart);
            Assume.That(skin.Backdrop.Show, "the shipped skin shows the song's picture");

            foreach (var (shape, width, height) in WindowShapeScenes.Shapes)
            {
                var corners = Corners(width, height, new RgbaFloat(0f, 0f, 0f, 1f), r =>
                {
                    using var images = new UiImageCache(r.TextureManager);
                    images.BeginFrame();
                    r.SetVirtualViewport(1920f, 1080f);
                    var p = new UiPainter(r, skin, images);
                    p.FillScreen(skin.Colours.Background);
                    p.Backdrop(chart.BackgroundPath);
                });

                Assert.That(corners.Select(c => c.R - c.G), Has.All.GreaterThan(20), shape);
            }
        }
    }
}
