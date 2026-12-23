using System.Text;
using System.Text.RegularExpressions;
using OpenRT.Graphics;
using OpenRT.Graphics.Shaders;
using Veldrid;
using Veldrid.SPIRV;

namespace OpenRT.Tests
{
    /// <summary>
    /// What the game relies on to draw with Metal, checked on any system: where the translated shader looks for its buffers, and
    /// that the pipeline puts them there. Nothing is drawn, so it cannot tell whether a Mac shows the game.
    /// </summary>
    [TestFixture]
    public class MetalShaderTests
    {
        [Test]
        public void TheProjectionIsTheFirstBufferAndTheVerticesComeAfterIt()
        {
            string vertexShader = SpirvCompilation.CompileVertexFragment(Encoding.UTF8.GetBytes(ShaderSources.VertexShader),
                Encoding.UTF8.GetBytes(ShaderSources.FragmentShader), CrossCompileTarget.MSL).VertexShader;

            // The translator drops the names, so the projection is known by being the only buffer.
            Assert.That(Regex.Matches(vertexShader, @"\[\[buffer\((\d+)\)\]\]").Select(m => m.Groups[1].Value), Is.EqualTo(new[] { "0" }), vertexShader);

            var pipeline = VeldridRenderer.DescribePipeline(Array.Empty<ResourceLayout>(), Array.Empty<Shader>(), default);

            Assert.That(pipeline.ResourceBindingModel, Is.EqualTo(ResourceBindingModel.Improved), "the model that leaves buffer 0 to the projection");
        }
    }
}
