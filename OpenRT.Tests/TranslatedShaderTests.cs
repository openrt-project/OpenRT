using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using OpenRT.Graphics.Shaders;
using OpenRT.Snapshots;
using Veldrid;
using Veldrid.SPIRV;

namespace OpenRT.Tests
{
    /// <summary>
    /// The game loads shaders that were translated ahead of time. These tests translate <see cref="ShaderSources"/> again and
    /// hold the checked-in files to the result, for every backend and without a graphics device, so a shader cannot change
    /// without them. They are skipped on Windows and Linux on ARM, where the translator has no library.
    /// </summary>
    [TestFixture]
    public class TranslatedShaderTests
    {
        private const string Renew = "dotnet test OpenRT.slnx --filter Name=RenewTheTranslatedShaders";

        private static readonly GraphicsBackend[] Backends =
        {
            GraphicsBackend.Direct3D11, GraphicsBackend.Vulkan, GraphicsBackend.OpenGL, GraphicsBackend.OpenGLES, GraphicsBackend.Metal
        };

        [TestCaseSource(nameof(Backends))]
        public void TheGameLoadsWhatTheTranslatorMakes(GraphicsBackend backend)
        {
            foreach (var kind in Enum.GetValues<FragmentShaderKind>())
            {
                ShaderDescription[] translated = Translate(backend, kind);
                ShaderDescription[] loaded = TranslatedShaders.Describe(backend, kind);

                Assert.That(loaded.Select(d => (d.Stage, d.EntryPoint, d.Debug)), Is.EqualTo(translated.Select(d => (d.Stage, d.EntryPoint, d.Debug))));
                for (int i = 0; i < translated.Length; i++)
                {
                    string message = $"The {translated[i].Stage} shader checked in for {backend} ({kind}) is not what ShaderSources " +
                        $"translates to. Renew the files and commit them: {Renew}";
                    // Text is compared as text, so that the failure shows the line that differs.
                    if (backend == GraphicsBackend.Vulkan)
                        Assert.That(loaded[i].ShaderBytes, Is.EqualTo(translated[i].ShaderBytes), message);
                    else
                        Assert.That(Encoding.UTF8.GetString(loaded[i].ShaderBytes), Is.EqualTo(Encoding.UTF8.GetString(translated[i].ShaderBytes)), message);
                }
            }
        }

        // Microsoft's compiler can refuse an instruction that reads neighbouring pixels inside a loop, and the game compiles
        // these shaders only when it starts on Direct3D. The translator makes a loop of a function with an early return.
        [Test]
        public void TheDirect3DShaderTakesNoScreenDerivativeInsideALoop([Values] FragmentShaderKind kind)
        {
            string fragment = Encoding.UTF8.GetString(TranslatedShaders.Describe(GraphicsBackend.Direct3D11, kind)[1].ShaderBytes);
            var blocks = new Stack<bool>();
            bool loopOpens = false;
            var inside = new List<string>();
            int derivatives = 0;

            foreach (var (line, number) in fragment.Split('\n').Select((line, index) => (line.Trim(), index + 1)))
            {
                loopOpens |= line == "do" || line.StartsWith("for (", StringComparison.Ordinal) || line.StartsWith("while (", StringComparison.Ordinal);
                if (line.Contains("ddx", StringComparison.Ordinal) || line.Contains("ddy", StringComparison.Ordinal)
                    || line.Contains("fwidth(", StringComparison.Ordinal) || line.Contains(".Sample(", StringComparison.Ordinal))
                {
                    derivatives++;
                    if (blocks.Contains(true)) inside.Add($"{number}: {line}");
                }

                foreach (char c in line)
                {
                    if (c == '{')
                    {
                        blocks.Push(loopOpens);
                        loopOpens = false;
                    }
                    else if (c == '}')
                    {
                        blocks.Pop();
                    }
                }
            }

            Assert.That(derivatives, Is.GreaterThan(0), "the search finds the shader's derivatives");
            Assert.That(inside, Is.Empty);
        }

        // Direct3D matches a fragment shader's inputs to the vertex shader's outputs by their places, and the translation
        // drops the inputs a shader does not read. A gap would shift the ones after it.
        [Test]
        public void TheDirect3DShaderReadsTheFirstInputsOfTheVertexShader([Values] FragmentShaderKind kind)
        {
            string fragment = Encoding.UTF8.GetString(TranslatedShaders.Describe(GraphicsBackend.Direct3D11, kind)[1].ShaderBytes);
            string inputs = Regex.Match(fragment, @"struct SPIRV_Cross_Input\s*\{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;

            int[] places = Regex.Matches(inputs, @": TEXCOORD(\d+);").Select(match => int.Parse(match.Groups[1].Value)).ToArray();

            Assert.That(places, Is.Not.Empty);
            Assert.That(places, Is.EqualTo(Enumerable.Range(0, places.Length)));
        }

        // Where the processor draws the picture, every pixel of a menu pays for this shader's size.
        [Test]
        public void TheShaderOfTheSingleShapesStaysSmall()
        {
            int bytes = TranslatedShaders.Describe(GraphicsBackend.Vulkan, FragmentShaderKind.Single)[1].ShaderBytes.Length;

            Assert.That(bytes, Is.LessThanOrEqualTo(20 * 1024),
                "A shape that needs much code gets a fragment shader of its own: docs/testing.md, \"Translated shaders\".");
        }

        [Test]
        public void ABackendWithoutShadersIsReported()
        {
            var error = Assert.Throws<NotSupportedException>(
                () => TranslatedShaders.Describe((GraphicsBackend)byte.MaxValue, FragmentShaderKind.Single));

            Assert.That(error!.Message, Does.StartWith("ERR_GRAPHICS_BACKEND_UNSUPPORTED"));
        }

        [Test, Explicit("Writes the translated shaders into the source tree")]
        public void RenewTheTranslatedShaders()
        {
            string? root = SourceCheckout.FindRoot(AppContext.BaseDirectory);
            Assert.That(root, Is.Not.Null, "the files are written into the source checkout");
            string folder = Path.Combine(root!, "OpenRT", "Graphics", "Shaders", "Translated");
            Directory.CreateDirectory(folder);

            foreach (GraphicsBackend backend in Backends)
            {
                string extension = backend switch
                {
                    GraphicsBackend.Vulkan => "spv",
                    GraphicsBackend.Direct3D11 => "hlsl",
                    GraphicsBackend.OpenGL => "glsl",
                    GraphicsBackend.OpenGLES => "essl",
                    _ => "msl"
                };
                foreach (var kind in Enum.GetValues<FragmentShaderKind>())
                {
                    ShaderDescription[] pair = Translate(backend, kind);
                    // The vertex shader is the same beside every fragment shader; the test above holds each pair to it.
                    File.WriteAllBytes(Path.Combine(folder, $"Vertex.{extension}"), pair[0].ShaderBytes);
                    File.WriteAllBytes(Path.Combine(folder, $"{TranslatedShaders.FragmentFile(kind)}.{extension}"), pair[1].ShaderBytes);
                }
            }
        }

        /// <summary>
        /// What <c>CreateFromSpirv</c> of Veldrid.SPIRV hands to a factory of this backend: the translated code, the entry
        /// point's name and the compile options.
        /// </summary>
        private static ShaderDescription[] Translate(GraphicsBackend backend, FragmentShaderKind kind)
        {
            if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 && !OperatingSystem.IsMacOS())
                Assert.Ignore("Veldrid.SPIRV has no library for Windows or Linux on ARM.");

            var factory = new RecordingFactory(backend);
            factory.CreateFromSpirv(
                new ShaderDescription(ShaderStages.Vertex, Encoding.UTF8.GetBytes(ShaderSources.VertexShader), "main"),
                new ShaderDescription(ShaderStages.Fragment, Encoding.UTF8.GetBytes(ShaderSources.Fragment(kind)), "main"));
            return factory.Shaders.ToArray();
        }

        /// <summary>
        /// A factory of any backend that needs no graphics device: it keeps what it is asked to make a shader from and makes
        /// nothing. A Shader cannot be subclassed outside Veldrid, so it answers null.
        /// </summary>
        private sealed class RecordingFactory : ResourceFactory
        {
            // Creating a shader asks the device's features what the stage needs; with every feature off, vertex and fragment pass.
            public RecordingFactory(GraphicsBackend backend)
                : base((GraphicsDeviceFeatures)RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDeviceFeatures))) => BackendType = backend;

            public override GraphicsBackend BackendType { get; }
            public List<ShaderDescription> Shaders { get; } = new();

            protected override Shader CreateShaderCore(ref ShaderDescription description)
            {
                Shaders.Add(description);
                return null!;
            }

            protected override Pipeline CreateGraphicsPipelineCore(ref GraphicsPipelineDescription description) => throw new NotSupportedException();
            public override Pipeline CreateComputePipeline(ref ComputePipelineDescription description) => throw new NotSupportedException();
            public override Framebuffer CreateFramebuffer(ref FramebufferDescription description) => throw new NotSupportedException();
            protected override Texture CreateTextureCore(ulong nativeTexture, ref TextureDescription description) => throw new NotSupportedException();
            protected override Texture CreateTextureCore(ref TextureDescription description) => throw new NotSupportedException();
            protected override TextureView CreateTextureViewCore(ref TextureViewDescription description) => throw new NotSupportedException();
            protected override DeviceBuffer CreateBufferCore(ref BufferDescription description) => throw new NotSupportedException();
            protected override Sampler CreateSamplerCore(ref SamplerDescription description) => throw new NotSupportedException();
            public override CommandList CreateCommandList(ref CommandListDescription description) => throw new NotSupportedException();
            public override ResourceLayout CreateResourceLayout(ref ResourceLayoutDescription description) => throw new NotSupportedException();
            public override ResourceSet CreateResourceSet(ref ResourceSetDescription description) => throw new NotSupportedException();
            public override Fence CreateFence(bool signaled) => throw new NotSupportedException();
            public override Swapchain CreateSwapchain(ref SwapchainDescription description) => throw new NotSupportedException();
        }
    }
}
