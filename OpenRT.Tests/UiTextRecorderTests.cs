using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Fonts;
using OpenRT.UI.Audit;
using OpenRT.UI.Kit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class UiTextRecorderTests
    {
        private static readonly RectangleF Screen = new(0, 0, 1920, 1080);
        private static readonly Colour4 Paper = new(0.9f, 0.9f, 0.9f, 1f);
        private static readonly Colour4 Ink = new(0.1f, 0.1f, 0.1f, 1f);

        /// <summary>A line as the atlas would give it, without a texture: 24 px tall with its baseline 19 px down and 14 px capitals.</summary>
        internal static TextGlyph Glyph(float width = 100f) => new()
        {
            Width = width,
            LineHeight = 24f,
            Baseline = 19f,
            CapHeight = 14f,
            TextureWidth = width + 4f,
            TextureHeight = 28f,
            Padding = 2f
        };

        private readonly UiTextRecorder recorder = new();

        [SetUp]
        public void StartFrame() => recorder.Begin();

        /// <summary>Fetches and draws a line the way the painter does: noted when fetched, noted again when drawn.</summary>
        private TextGlyph Draw(string text, Colour4 colour, float x = 100f, float top = 100f, float size = 20f, UiTextRole role = UiTextRole.Text)
        {
            var glyph = Glyph();
            recorder.NoteLine(glyph, text, size, FontFace.Text, FontWeight.Regular, size * 0.9775f, role: role);
            recorder.NoteDraw(glyph, x, top, colour);
            return glyph;
        }

        [Test]
        public void ATextOnAnOpaqueFillHasThatFillAsItsBackground()
        {
            recorder.NoteFill(Screen, Paper);

            Draw("Hello", Ink);
            var record = recorder.End().Single();

            Assert.That(record.Background.Kind, Is.EqualTo(UiBackgroundKind.Flat));
            Assert.That(record.Background.Colour, Is.EqualTo(Paper));
            Assert.That(record.Colour.R, Is.EqualTo(Ink.R).Within(1e-5));
        }

        [Test]
        public void TheLatestFillThatContainsTheTextWins()
        {
            var card = new Colour4(0.2f, 0.4f, 0.8f, 1f);
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFill(new RectangleF(50, 50, 300, 200), card);
            recorder.NoteFill(new RectangleF(500, 500, 100, 100), Colour4.Black);

            Draw("Hello", Colour4.White);
            var record = recorder.End().Single();

            Assert.That(record.Background.Colour, Is.EqualTo(card));
        }

        [Test]
        public void AFillThatDoesNotContainTheTextIsIgnored()
        {
            // The text sticks out of the narrow fill, so what lies behind all of it is the page.
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFill(new RectangleF(100, 90, 40, 40), Colour4.Black);

            Draw("A long line", Ink);

            Assert.That(recorder.End().Single().Background.Colour, Is.EqualTo(Paper));
        }

        [Test]
        public void ATextWithNoFillBehindItHasAnUnknownBackground()
        {
            Draw("Hello", Ink);

            var record = recorder.End().Single();

            Assert.That(record.Background.Kind, Is.EqualTo(UiBackgroundKind.Unknown));
        }

        [Test]
        public void ATranslucentFillIsCompositedOverTheOpaqueOneUnderIt()
        {
            var wash = new Colour4(0.2f, 0.4f, 0.8f, 0.25f);
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFill(new RectangleF(50, 50, 300, 200), wash);

            Draw("Hello", Ink);

            Assert.That(recorder.End().Single().Background.Colour, Is.EqualTo(UiPainter.Over(wash, Paper)));
        }

        [Test]
        public void SeveralTranslucentFillsCompositeInDrawOrder()
        {
            var first = new Colour4(1f, 0f, 0f, 0.5f);
            var second = new Colour4(0f, 0f, 1f, 0.5f);
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFill(Screen, first);
            recorder.NoteFill(Screen, second);

            Draw("Hello", Ink);

            Assert.That(recorder.End().Single().Background.Colour, Is.EqualTo(UiPainter.Over(second, UiPainter.Over(first, Paper))));
        }

        [Test]
        public void ATranslucentFillWithNothingOpaqueUnderItLeavesTheBackgroundUnknown()
        {
            recorder.NoteFill(Screen, new Colour4(0f, 0f, 0f, 0.4f));

            Draw("Hello", Ink);

            Assert.That(recorder.End().Single().Background.Kind, Is.EqualTo(UiBackgroundKind.Unknown));
        }

        [Test]
        public void TranslucentTextIsRecordedAsTheOpaqueColourTheViewerSees()
        {
            var drawn = new Colour4(1f, 1f, 1f, 0.5f);
            recorder.NoteFill(Screen, Ink);

            Draw("Hello", drawn);
            var record = recorder.End().Single();

            Assert.That(record.Colour, Is.EqualTo(UiPainter.Over(drawn, Ink)));
            Assert.That(record.Colour.A, Is.EqualTo(1f));
        }

        [Test]
        public void ATextOverAPictureHasAnImageBackground()
        {
            recorder.NoteFill(Screen, Paper);
            recorder.NoteImage(new RectangleF(50, 50, 300, 200));

            Draw("Hello", Colour4.White);

            Assert.That(recorder.End().Single().Background.Kind, Is.EqualTo(UiBackgroundKind.Image));
        }

        [Test]
        public void ATranslucentDimmingOverAPictureIsStillAPicture()
        {
            recorder.NoteImage(Screen);
            recorder.NoteFill(Screen, new Colour4(0f, 0f, 0f, 0.5f));

            Draw("Hello", Colour4.White);

            Assert.That(recorder.End().Single().Background.Kind, Is.EqualTo(UiBackgroundKind.Image));
        }

        [Test]
        public void AnOpaqueFillDrawnOverAPictureIsFlatAgain()
        {
            recorder.NoteImage(Screen);
            recorder.NoteFill(new RectangleF(50, 50, 300, 200), Paper);

            Draw("Hello", Ink);

            Assert.That(recorder.End().Single().Background.Colour, Is.EqualTo(Paper));
        }

        [Test]
        public void AGradientBackgroundIsNotFlat()
        {
            recorder.NoteFill(Screen, Paper);
            recorder.NoteGradient(new RectangleF(50, 50, 300, 200));

            Draw("Hello", Ink);

            Assert.That(recorder.End().Single().Background.Kind, Is.EqualTo(UiBackgroundKind.Gradient));
        }

        [Test]
        public void TextDrawnInTheOverImageScopeIsOverAPictureWhateverIsRecordedBehindIt()
        {
            recorder.NoteFill(Screen, Paper);

            using (recorder.Enter(UiTextRecorder.ScopeKind.OverImage)) Draw("Title", Colour4.White);
            Draw("Plain", Ink);
            var records = recorder.End();

            Assert.That(records.Single(r => r.Text == "Title").Background.Kind, Is.EqualTo(UiBackgroundKind.Image));
            Assert.That(records.Single(r => r.Text == "Plain").Background.Kind, Is.EqualTo(UiBackgroundKind.Flat));
        }

        [Test]
        public void TheShadowCopiesOfATextAreNotTextsOfTheirOwn()
        {
            recorder.NoteFill(Screen, Paper);

            using (recorder.Enter(UiTextRecorder.ScopeKind.Shadow))
            {
                Draw("Title", new Colour4(0f, 0f, 0f, 0.22f), top: 102f);
                Draw("Title", new Colour4(0f, 0f, 0f, 0.38f), top: 101f);
            }
            Draw("Title", Colour4.White);

            Assert.That(recorder.End().Select(r => r.Colour), Is.EqualTo(new[] { UiPainter.Over(Colour4.White, Paper) }));
        }

        [Test]
        public void AScrimDrawnOverATextDimsItAndMarksItInactive()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Hello", Ink);
            var scrim = new Colour4(0.9f, 0.9f, 0.9f, 0.62f);
            recorder.NoteFill(new RectangleF(50, 50, 300, 200), scrim);

            var record = recorder.End().Single();

            Assert.That(record.Inactive, Is.True);
            Assert.That(record.Background.Colour, Is.EqualTo(UiPainter.Over(scrim, Paper)));
            Assert.That(record.Colour, Is.EqualTo(UiPainter.Over(scrim, Ink)));
        }

        [Test]
        public void ADimLayerOverTheWholeCanvasTakesTheTextBehindItOutOfScoring()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Behind the modal", Ink);
            recorder.NoteFill(Screen, new Colour4(0f, 0f, 0f, 0.5f));

            var record = recorder.End().Single();

            Assert.That(record.Background.Kind, Is.EqualTo(UiBackgroundKind.BehindOverlay));
            Assert.That(record.Background.IsFlat, Is.False);
        }

        [Test]
        public void ATextDrawnAfterTheDimLayerIsNotBehindIt()
        {
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFill(Screen, new Colour4(0f, 0f, 0f, 0.5f));
            Draw("On the modal", Ink);

            Assert.That(recorder.End().Single().Background.Kind, Is.Not.EqualTo(UiBackgroundKind.BehindOverlay));
        }

        [Test]
        public void ADimLayerThatDoesNotCoverTheWholeCanvasOnlyDimsTheTextInPlace()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Disabled row", Ink);
            recorder.NoteFill(new RectangleF(0, 0, 1920, 600), new Colour4(0.9f, 0.9f, 0.9f, 0.62f));

            var record = recorder.End().Single();

            Assert.That(record.Background.IsFlat, Is.True);
            Assert.That(record.Inactive, Is.True);
        }

        [Test]
        public void AnOpaqueFullCanvasFillDrawnAfterATextStillHidesIt()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Covered", Ink);
            recorder.NoteFill(Screen, Colour4.Black);

            Assert.That(recorder.End(), Is.Empty);
        }

        [Test]
        public void AFaultIsLoggedOnceAndRemembered()
        {
            Assert.That(recorder.Faulted, Is.False);

            recorder.Fault("ERR_UI_AUDIT_FAILED", new InvalidOperationException("boom"));
            recorder.Fault("ERR_UI_AUDIT_FAILED", new InvalidOperationException("again"));

            Assert.That(recorder.Faulted, Is.True);
        }

        [Test]
        public void AFaintWashDrawnOverATextDoesNotMakeItInactive()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Hello", Ink);
            recorder.NoteFill(Screen, new Colour4(0f, 0f, 0f, 0.04f));

            Assert.That(recorder.End().Single().Inactive, Is.False);
        }

        [Test]
        public void AScrimThatCoversOnlyPartOfATextLeavesItAlone()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Hello", Ink);
            recorder.NoteFill(new RectangleF(0, 0, 130, 1080), new Colour4(0f, 0f, 0f, 0.8f));

            var record = recorder.End().Single();

            Assert.That(record.Inactive, Is.False);
            Assert.That(record.Colour.R, Is.EqualTo(Ink.R).Within(1e-5));
        }

        [Test]
        public void ATextSomethingOpaqueWasDrawnOverAfterwardsIsLeftOut()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Hidden", Ink);
            recorder.NoteFill(new RectangleF(50, 50, 300, 200), Colour4.Black);

            Assert.That(recorder.End(), Is.Empty);
        }

        [Test]
        public void ATextCutByAFittingCallCarriesItsOriginalAndItsRole()
        {
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFit("A rather long value", "A rather…", UiTextRole.DropdownValue);

            Draw("A rather…", Ink);
            var record = recorder.End().Single();

            Assert.That(record.Cut, Is.True);
            Assert.That(record.Original, Is.EqualTo("A rather long value"));
            Assert.That(record.Role, Is.EqualTo(UiTextRole.DropdownValue));
            Assert.That(record.Text, Is.EqualTo("A rather…"));
        }

        [Test]
        public void ATextThatFittedIsNotCut()
        {
            recorder.NoteFill(Screen, Paper);
            recorder.NoteFit("Short", "Short", UiTextRole.DropdownValue);

            Draw("Short", Ink);

            Assert.That(recorder.End().Single().Cut, Is.False);
        }

        [Test]
        public void ARecordHoldsTheLineBoxSizeFaceAndBodyHeight()
        {
            recorder.NoteFill(Screen, Paper);
            var glyph = Glyph(width: 80f);
            recorder.NoteLine(glyph, "Hello", 18f, FontFace.Mono, FontWeight.Medium, 17.2f);
            recorder.NoteDraw(glyph, 120f, 340f, Ink);

            var record = recorder.End().Single();

            Assert.That(record.Box, Is.EqualTo(new RectangleF(120f, 340f, 80f, 24f)));
            Assert.That((record.FontSize, record.Face, record.Weight, record.BodyHeight), Is.EqualTo((18f, FontFace.Mono, FontWeight.Medium, 17.2f)));
        }

        [Test]
        public void AGlyphTheRecorderNeverSawFetchedIsCountedNotAudited()
        {
            recorder.NoteFill(Screen, Paper);

            recorder.NoteDraw(Glyph(), 100f, 100f, Ink);

            Assert.That(recorder.End(), Is.Empty);
            Assert.That(recorder.Unattributed, Is.EqualTo(1));
        }

        [Test]
        public void InvisibleAndBlankTextsAreNotRecorded()
        {
            recorder.NoteFill(Screen, Paper);

            Draw("Invisible", new Colour4(0f, 0f, 0f, 0f));
            Draw("   ", Ink);

            Assert.That(recorder.End(), Is.Empty);
        }

        [Test]
        public void BeginForgetsTheLastFrame()
        {
            recorder.NoteFill(Screen, Paper);
            Draw("Old", Ink);
            recorder.NoteFit("Longer", "Long…", UiTextRole.Button);

            recorder.Begin();
            recorder.NoteFill(Screen, Colour4.Black);
            Draw("Long…", Colour4.White);
            var record = recorder.End().Single();

            Assert.That(record.Cut, Is.False);
            Assert.That(record.Background.Colour, Is.EqualTo(Colour4.Black));
        }
    }
}
