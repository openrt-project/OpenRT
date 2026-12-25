using System.Numerics;
using System.Text.RegularExpressions;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Framework.Graphics;
using OpenRT.Graphics;
using OpenRT.Graphics.Batches;
using OpenRT.Graphics.Shaders;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>
    /// Where the processor draws the picture, every pixel pays for the size of the fragment shader that draws it. These
    /// tests hold the code of the layered shapes out of the shader that draws everything else, and the drawing order across
    /// the two. The tests that draw need a graphics device and are skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class FragmentShaderTests
    {
        private static readonly Colour4 Under = new(1f, 0f, 0f, 1f);
        private static readonly Colour4 Note = new(0f, 1f, 0f, 1f);
        private static readonly Colour4 Over = new(0f, 0f, 1f, 1f);

        private Stage3UiAuditTests.HeadlessCanvas? canvas;

        [OneTimeSetUp]
        public void CreateCanvas()
        {
            UiCapture.EnsureVulkanLoader();
            canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
        }

        [OneTimeTearDown]
        public void DisposeCanvas() => canvas?.Dispose();

        private Stage3UiAuditTests.HeadlessCanvas Canvas()
        {
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            return canvas!;
        }

        private static string[] FunctionsOf(FragmentShaderKind kind) => Regex
            .Matches(ShaderSources.Fragment(kind), @"^(?:void|float|vec[234]) (\w+)\(", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value)
            .ToArray();

        [Test]
        public void TheShaderOfTheSingleShapesHoldsNoneOfTheLayeredCode()
        {
            string[] layeredOnly =
            {
                "layeredShape", "noteLayers", "ringedLayers", "mineLayers", "borderedLayers", "formDistance", "sdArrow",
                "sdRoundDiamond", "unpackColour"
            };

            Assert.That(FunctionsOf(FragmentShaderKind.Layered), Is.SupersetOf(layeredOnly), "the names are those of the layered code");
            Assert.That(FunctionsOf(FragmentShaderKind.Single).Intersect(layeredOnly), Is.Empty);
        }

        [Test]
        public void AFragmentShaderHoldsOnlyWhatItCalls([Values] FragmentShaderKind kind)
        {
            string source = ShaderSources.Fragment(kind);
            string[] functions = FunctionsOf(kind);

            Assert.That(functions, Does.Contain("main").And.Unique);
            // A name that stands once is the function's own definition.
            Assert.That(functions.Where(name => name != "main" && Regex.Matches(source, $@"\b{name}\(").Count < 2), Is.Empty);
        }

        [Test]
        public void ARunEndsWhereTheShaderChanges()
        {
            var renderer = Canvas().Renderer;
            var white = renderer.TextureManager.WhitePixel;
            var runs = new List<(FragmentShaderKind Shader, uint Indices, uint First)>();
            using var batch = new QuadBatch(Canvas().Device, (shader, _, indices, first) => runs.Add((shader, indices, first)));
            var quad = Quad.FromRectangle(0f, 0f, 10f, 10f);
            Assert.That(LayeredShapes.TryNote(new Vector2(20f, 20f), 16f, LayeredForm.Circle, 0, Vector4.One, 1f, 1f, 1f, out var note));

            batch.AddQuad(white, quad, Under);
            batch.AddLayered(white, note);
            batch.AddLayered(white, note);
            batch.AddQuad(white, quad, Over);
            batch.Flush();

            Assert.That(runs, Is.EqualTo(new[]
            {
                (FragmentShaderKind.Single, 6u, 0u),
                (FragmentShaderKind.Layered, 12u, 6u),
                (FragmentShaderKind.Single, 6u, 18u)
            }));
        }

        private RgbaPixel[] Picture(Action<VeldridRenderer> draw)
        {
            var renderer = Canvas().Renderer;
            renderer.Begin(Canvas().Target.Framebuffer);
            draw(renderer);
            renderer.End(present: false);
            Canvas().Device.WaitForIdle();
            return Canvas().Target.ReadPixels();
        }

        [Test]
        public void ALayeredNoteLiesOverWhatWasDrawnBeforeItAndUnderWhatFollows()
        {
            var under = Quad.FromRectangle(100f, 100f, 200f, 200f);
            var over = new RectangleF(200f, 100f, 200f, 200f);
            void DrawUnder(VeldridRenderer r) => r.DrawQuad(under, Under);
            void DrawNote(VeldridRenderer r) =>
                r.DrawNoteShape(LayeredForm.Circle, 0, new Vector2(200f, 200f), 160f, Note, 4f, 2f, 1f);
            void DrawOver(VeldridRenderer r) => r.DrawQuad(Quad.FromRectangle(over.X, over.Y, over.Width, over.Height), Over);

            var bare = Picture(DrawUnder);
            var noted = Picture(r => { DrawUnder(r); DrawNote(r); });
            var covered = Picture(r => { DrawUnder(r); DrawOver(r); });
            var all = Picture(r => { DrawUnder(r); DrawNote(r); DrawOver(r); });

            Assert.That(Canvas().Renderer.DrewWith(FragmentShaderKind.Single));
            Assert.That(Canvas().Renderer.DrewWith(FragmentShaderKind.Layered));

            int width = (int)UiCapture.Width;
            int inNote = 200 * width + 160;
            Assert.That(noted[inNote], Is.Not.EqualTo(bare[inNote]), "the note is drawn over the first quad");

            int wrong = 0;
            for (int i = 0; i < all.Length; i++)
            {
                float x = i % width + 0.5f;
                float y = i / width + 0.5f;
                bool underTheSecondQuad = x > over.X && x < over.Right && y > over.Y && y < over.Bottom;
                if (!all[i].Equals(underTheSecondQuad ? covered[i] : noted[i])) wrong++;
            }
            Assert.That(wrong, Is.Zero);
        }

        [TestCase("default-dark-songselect-empty")]
        [TestCase("default-dark-songselect-loaded")]
        [TestCase("settings-page-dark")]
        public void AMenuFrameIsDrawnWithTheShaderOfTheSingleShapesOnly(string name)
        {
            var shared = Canvas();
            string root = Path.Combine(Path.GetTempPath(), "openrt-menu-shader-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using var audio = new AudioManager(AudioManager.NoSoundDevice);
                var scene = UiCapture.Scenes(PreviewData.Samples(), shared.Images, audio, root).First(s => s.Name == name);

                shared.Renderer.Begin(shared.Target.Framebuffer, scene.Clear);
                scene.Draw(shared.Renderer);
                shared.Renderer.End(present: false);

                Assert.That(shared.Renderer.DrewWith(FragmentShaderKind.Single));
                Assert.That(shared.Renderer.DrewWith(FragmentShaderKind.Layered), Is.False);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
