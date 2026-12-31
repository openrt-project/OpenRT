using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenRT.Beatmaps;
using OpenRT.Gameplay;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Typing;
using OpenRT.Graphics;
using OpenRT.Localization;
using OpenRT.Skinning;
using OpenRT.Tests.Localization;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    [TestFixture]
    public class GameplayAdjustmentOsdDrawTests
    {
        private static Stage3UiAuditTests.HeadlessCanvas? canvas;

        private static readonly (string Name, GameplayAdjustmentSnapshot Snapshot)[] Variants =
        {
            ("scroll-speed", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.ScrollSpeed, 925.0, GameplayAdjustmentNotice.None, null, 1f, 0f)),
            ("approach-time", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.ApproachTime, 1250.0, GameplayAdjustmentNotice.None, null, 1f, 0f)),
            ("local-offset", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.LocalOffset, 15.0, GameplayAdjustmentNotice.None, null, 1f, 0f)),
            ("local-offset-total", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.LocalOffset, 15.0, GameplayAdjustmentNotice.None, 35, 1f, 0f)),
            ("local-offset-next-play", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.LocalOffset, 0.0, GameplayAdjustmentNotice.AppliesNextPlay, null, 1f, 0f)),
            ("local-offset-pause", new GameplayAdjustmentSnapshot(GameplayAdjustmentKind.LocalOffset, -10.0, GameplayAdjustmentNotice.PauseToAdjust, null, 1f, 0f))
        };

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

        [SetUp]
        public void SetUp() => UiPainter.Audit = null;

        [TearDown]
        public void TearDown() => UiPainter.Audit = null;

        [TestCase(1920, 1080)]
        [TestCase(1280, 720)]
        [TestCase(1440, 1080)]
        [TestCase(1024, 768)]
        [TestCase(800, 600)]
        public void CardLayoutAvoidsTypingBoxJudgmentsAndManiaHitLinesAcrossViewports(int viewportWidth, int viewportHeight)
        {
            float scale = VolumeControlLayout.CanvasScale(viewportWidth, viewportHeight);
            float canvasW = viewportWidth / scale;
            float canvasH = viewportHeight / scale;

            foreach (bool hasSubline in new[] { false, true })
            {
                // Standard upper-center placement (RhythmTyper & Mania downscroll).
                var card = GameplayAdjustmentOsdLayout.CardRect(canvasW, canvasH, contentWidth: 210f, hasSubline);
                var cardWindow = new RectangleF(card.X * scale, card.Y * scale, card.Width * scale, card.Height * scale);

                Assert.That(cardWindow.X, Is.GreaterThanOrEqualTo(0f));
                Assert.That(cardWindow.Right, Is.LessThanOrEqualTo(viewportWidth));
                Assert.That(cardWindow.Y, Is.GreaterThanOrEqualTo(0f));
                Assert.That(cardWindow.Bottom, Is.LessThanOrEqualTo(viewportHeight));

                // RhythmTyper: clear of TypingBox TopReserve (130), top judgment (240), and skip button (0.30 * H).
                float letterboxScale = Math.Min(viewportWidth / 1920f, viewportHeight / 1080f);
                float letterboxOffsetY = (viewportHeight - 1080f * letterboxScale) * 0.5f;
                float typingBoxTopPx = letterboxOffsetY + TypingBoxLayout.TopReserve * letterboxScale;
                var (judgmentCentre, _) = JudgmentIndicator.Placement(null, viewportWidth, viewportHeight);
                float judgmentTopPx = judgmentCentre.Y - 31f * letterboxScale;
                float skipTopPx = viewportHeight * 0.30f;

                Assert.That(cardWindow.Bottom, Is.LessThan(typingBoxTopPx), $"overlaps TypingBox at {viewportWidth}x{viewportHeight}");
                Assert.That(cardWindow.Bottom, Is.LessThan(judgmentTopPx), $"overlaps RhythmTyper judgment at {viewportWidth}x{viewportHeight}");
                Assert.That(cardWindow.Bottom, Is.LessThan(skipTopPx), $"overlaps skip intro at {viewportWidth}x{viewportHeight}");

                // Mania downscroll: clear of hit line and center judgment (0.40 * H).
                var downscroll = VsrgPlayfieldLayout.Compute(viewportWidth, viewportHeight, keyCount: 4, upscroll: false);
                float downscrollReceptorTop = downscroll.ReceptorY - downscroll.NoteExtent * 0.5f;
                float downscrollJudgmentTop = viewportHeight * 0.40f - 28f * letterboxScale;
                Assert.That(cardWindow.Bottom, Is.LessThan(downscrollReceptorTop), "overlaps downscroll hit line");
                Assert.That(cardWindow.Bottom, Is.LessThan(downscrollJudgmentTop), "overlaps downscroll judgment");

                // Mania upscroll (default 0.14 receptor): clear of receptor and center judgment (0.56 * H).
                var upscrollDefault = VsrgPlayfieldLayout.Compute(viewportWidth, viewportHeight, keyCount: 4, upscroll: true);
                float upscrollReceptorTopCanvas = (upscrollDefault.ReceptorY - upscrollDefault.NoteExtent * 0.5f) / scale;
                var upscrollCard = GameplayAdjustmentOsdLayout.CardRect(canvasW, canvasH, contentWidth: 210f, hasSubline,
                    avoidTopReceptorCanvas: upscrollReceptorTopCanvas);
                var upscrollCardWin = new RectangleF(upscrollCard.X * scale, upscrollCard.Y * scale, upscrollCard.Width * scale, upscrollCard.Height * scale);
                float upscrollReceptorTop = upscrollDefault.ReceptorY - upscrollDefault.NoteExtent * 0.5f;
                float upscrollReceptorBottom = upscrollDefault.ReceptorY + upscrollDefault.NoteExtent * 0.5f;
                bool avoidsDefaultUpscrollReceptor = upscrollCardWin.Bottom < upscrollReceptorTop || upscrollCardWin.Y > upscrollReceptorBottom;
                Assert.That(avoidsDefaultUpscrollReceptor, Is.True, $"overlaps default upscroll receptor at {viewportWidth}x{viewportHeight}");

                // Mania upscroll with extreme high custom receptor (0.06 * H): flips to bottom-center, clear of receptor and judgment.
                var upscrollHigh = VsrgPlayfieldLayout.Compute(viewportWidth, viewportHeight, keyCount: 4, upscroll: true, receptorPosition: 0.06f);
                float highReceptorTopCanvas = (upscrollHigh.ReceptorY - upscrollHigh.NoteExtent * 0.5f) / scale;
                var flippedCard = GameplayAdjustmentOsdLayout.CardRect(canvasW, canvasH, contentWidth: 210f, hasSubline,
                    avoidTopReceptorCanvas: highReceptorTopCanvas);
                float highReceptorBottomCanvas = (upscrollHigh.ReceptorY + upscrollHigh.NoteExtent * 0.5f) / scale;
                float upscrollJudgmentBottomCanvas = (viewportHeight * 0.56f + 64f * letterboxScale) / scale;
                Assert.That(flippedCard.Y, Is.GreaterThan(highReceptorBottomCanvas), "flipped card must sit below high upscroll receptor");
                Assert.That(flippedCard.Y, Is.GreaterThan(upscrollJudgmentBottomCanvas), "flipped card must sit below upscroll judgment");
                Assert.That(flippedCard.Bottom, Is.LessThanOrEqualTo(canvasH), "flipped card stays inside canvas");
            }
        }

        [Test]
        public void DrawnOsdPassesUiAuditInDarkAndLightThemesForEveryVariant()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var chart = PreviewData.Samples().Charts[0];
            foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light })
            {
                foreach (var (accent, theme) in canvas.ThemesFor(mode))
                {
                    var skin = theme(chart);
                    foreach (var (name, snapshot) in Variants)
                    {
                        var (audit, texts) = canvas.DrawAndRecord($"osd-{mode}-{accent}-{name}", r =>
                        {
                            float scale = VolumeControlLayout.CanvasScale(r.ViewportWidth, r.ViewportHeight);
                            float width = r.ViewportWidth / scale;
                            float height = r.ViewportHeight / scale;
                            r.SetVirtualViewport(width, height);
                            var p = new UiPainter(r, skin);
                            p.Fill(new RectangleF(0f, 0f, width, height), skin.Colours.Background);
                            var card = GameplayAdjustmentOsdView.Draw(p, width, height, snapshot);
                            Assert.That(card.Width, Is.GreaterThanOrEqualTo(GameplayAdjustmentOsdLayout.MinCardWidth));
                            Assert.That(card.Width, Is.LessThanOrEqualTo(GameplayAdjustmentOsdLayout.MaxCardWidth));
                            r.ResetViewport();
                        });

                        Assert.That(texts.Count, Is.GreaterThanOrEqualTo(2), $"{mode}/{accent}/{name} drew title and value");
                        Stage3UiAuditTests.AssertAuditClean(audit);
                    }
                }
            }
        }

        [Test]
        public void DrawnOsdUsesOnlyFluentTextFilesWithZeroHardcodedWords()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var chart = PreviewData.Samples().Charts[0];
            var skin = canvas.ThemesFor(ThemeMode.Dark).First().Theme(chart);
            using var accented = TextStore.Use(AccentedTexts.Read());

            var strays = new List<string>();
            foreach (var (name, snapshot) in Variants)
            {
                var (_, texts) = canvas.DrawAndRecord($"osd-accented-{name}", r =>
                {
                    float scale = VolumeControlLayout.CanvasScale(r.ViewportWidth, r.ViewportHeight);
                    float width = r.ViewportWidth / scale;
                    float height = r.ViewportHeight / scale;
                    r.SetVirtualViewport(width, height);
                    var p = new UiPainter(r, skin);
                    GameplayAdjustmentOsdView.Draw(p, width, height, snapshot);
                    r.ResetViewport();
                });

                foreach (var record in texts)
                {
                    if (record.Text.Any(char.IsAsciiLetter))
                        strays.Add($"{name}: \"{record.Text}\"");
                }
            }

            Assert.That(strays, Is.Empty, "Every OSD word must come from OpenRT/Resources/Texts.");
        }

        [TestCase(1920u, 1080u)]
        [TestCase(800u, 600u)]
        public void DrawnOsdRendersCleanlyAtStandardAndNarrowViewports(uint width, uint height)
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");

            var chart = PreviewData.Samples().Charts[0];
            var skin = canvas.ThemesFor(ThemeMode.Dark).First().Theme(chart);
            using var target = Stage3UiAuditTests.HeadlessCanvas.ReducedTarget(canvas.Device, width, height);
            var originalSize = canvas.Renderer.WindowSize;
            canvas.Renderer.Resize(width, height);
            try
            {
                RectangleF drawnCard = default;
                var (audit, texts) = canvas.DrawAndRecord($"osd-{width}x{height}", r =>
                {
                    float scale = VolumeControlLayout.CanvasScale(r.ViewportWidth, r.ViewportHeight);
                    float cw = r.ViewportWidth / scale;
                    float ch = r.ViewportHeight / scale;
                    r.SetVirtualViewport(cw, ch);
                    var p = new UiPainter(r, skin);
                    p.Fill(new RectangleF(0f, 0f, cw, ch), skin.Colours.Background);
                    drawnCard = GameplayAdjustmentOsdView.Draw(p, cw, ch, Variants[3].Snapshot);
                    r.ResetViewport();
                }, into: target);

                float s = VolumeControlLayout.CanvasScale(width, height);
                Assert.That(drawnCard.X * s, Is.GreaterThanOrEqualTo(0f));
                Assert.That(drawnCard.Right * s, Is.LessThanOrEqualTo(width));
                Assert.That(drawnCard.Bottom * s, Is.LessThan(height * 0.30f));
                Assert.That(texts.Count, Is.EqualTo(3));
                Stage3UiAuditTests.AssertAuditClean(audit);

                // With a high upscroll receptor intruding into the upper band, drawn card flips cleanly to the lower band.
                RectangleF flippedCard = default;
                var (flippedAudit, flippedTexts) = canvas.DrawAndRecord($"osd-flipped-{width}x{height}", r =>
                {
                    float scale = VolumeControlLayout.CanvasScale(r.ViewportWidth, r.ViewportHeight);
                    float cw = r.ViewportWidth / scale;
                    float ch = r.ViewportHeight / scale;
                    r.SetVirtualViewport(cw, ch);
                    var p = new UiPainter(r, skin);
                    p.Fill(new RectangleF(0f, 0f, cw, ch), skin.Colours.Background);
                    flippedCard = GameplayAdjustmentOsdView.Draw(p, cw, ch, Variants[0].Snapshot, avoidTopReceptorCanvas: 60f);
                    r.ResetViewport();
                }, into: target);

                Assert.That(flippedCard.Y * s, Is.GreaterThan(height * 0.70f));
                Assert.That(flippedCard.Bottom * s, Is.LessThanOrEqualTo(height));
                Assert.That(flippedTexts.Count, Is.EqualTo(2));
                Stage3UiAuditTests.AssertAuditClean(flippedAudit);
            }
            finally
            {
                canvas.Renderer.Resize(originalSize.X, originalSize.Y);
            }
        }
    }
}
