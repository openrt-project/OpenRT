using System.Numerics;
using OpenRT.Configuration;
using OpenRT.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;
using OpenRT.UI.Screens;

namespace OpenRT.Tests.Localization
{
    /// <summary>The hint over an open text, on the Music screen drawn by the real renderer with no words at all.</summary>
    [TestFixture]
    public class OpenTextHintTests
    {
        [TearDown]
        public void TearDown()
        {
            UiPainter.OpenTexts = null;
            UiPainter.Audit = null;
        }

        [Test]
        public void HoveringAnOpenTextShowsItsKeyAndNote()
        {
            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            using var folder = new TextFolder();
            var texts = TextSet.Read(folder.Path, TextSet.English, _ => { });
            using var used = TextStore.Use(texts);
            var chart = UiCapture.BuildVsrgSampleCharts()[0];
            var theme = PreviewTheme.For(canvas!.Shipped, new UiPreferences { Mode = ThemeMode.Dark });
            var hints = new OpenTextHints(texts);
            UiPainter.OpenTexts = hints;
            var view = new MusicView();

            void Draw(Vector2? pointer)
            {
                canvas.DrawAndRecord("open-texts", r =>
                {
                    r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                    var p = new UiPainter(r, theme(chart), canvas.Images);
                    hints.BeginFrame();
                    view.Draw(p, MusicScenes.NoSongs(), 0, null, null);
                    if (pointer is { } at) hints.Draw(p, at);
                });
            }

            Draw(null);
            // The canvas and the window have the same size here, so canvas points are window points.
            var found = new Dictionary<string, Vector2>();
            for (float y = 0f; y < MusicView.Height; y += 6f)
            {
                for (float x = 0f; x < MusicView.Width; x += 12f)
                {
                    if (hints.At(new Vector2(x, y)) is { } entry) found.TryAdd(entry.FullKey, new Vector2(x, y));
                }
            }
            Assert.That(found.Keys, Is.SupersetOf(new[] { "common-music-screen", "music-library-empty", "music-add-songs" }));
            Assert.That(hints.At(new Vector2(MusicView.Width - 4f, MusicView.Height - 4f)), Is.Null);

            var recorder = canvas.DrawAndRecord("open-text-hint", r =>
            {
                r.SetVirtualViewport(MusicView.Width, MusicView.Height);
                var p = new UiPainter(r, theme(chart), canvas.Images);
                hints.BeginFrame();
                view.Draw(p, MusicScenes.NoSongs(), 0, null, null);
                hints.Draw(p, found["music-add-songs"]);
            });

            var shown = recorder.Texts.Select(t => t.Text).ToList();
            Assert.That(shown, Has.Member("music-add-songs"));
            Assert.That(shown, Has.Some.StartsWith("Means: opens the panel"));
        }
    }
}
