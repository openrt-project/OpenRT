using System;
using System.IO;
using System.Linq;
using Veldrid;

namespace OpenRT.Graphics.Shaders
{
    /// <summary>
    /// The shaders of <see cref="ShaderSources"/> as each graphics backend takes them, translated ahead of time and built into
    /// the game from the folder Translated: the vertex shader, and one fragment shader for each
    /// <see cref="FragmentShaderKind"/> in the file <see cref="FragmentFile"/> names. The translator, Veldrid.SPIRV, has no
    /// library for Windows or Linux on ARM, so only the tests use it: they hold these files to what it makes of the sources,
    /// and renew them.
    /// </summary>
    public static class TranslatedShaders
    {
        /// <summary>Creates the vertex shader (element 0) and the fragment shader (element 1) for the factory's backend.</summary>
        /// <exception cref="NotSupportedException">The backend has no translation (ERR_GRAPHICS_BACKEND_UNSUPPORTED).</exception>
        public static Shader[] Create(ResourceFactory factory, FragmentShaderKind kind)
        {
            ShaderDescription[] pair = Describe(factory.BackendType, kind);
            return new[] { factory.CreateShader(ref pair[0]), factory.CreateShader(ref pair[1]) };
        }

        /// <summary>What <see cref="Create"/> hands to the factory: the vertex shader, then the fragment shader.</summary>
        internal static ShaderDescription[] Describe(GraphicsBackend backend, FragmentShaderKind kind)
        {
            // Direct3D, OpenGL and Metal take source text, Vulkan takes SPIR-V. Metal reserves the name main, so the translator
            // renames the entry point for it.
            var (extension, text, entryPoint) = backend switch
            {
                GraphicsBackend.Vulkan => ("spv", false, "main"),
                GraphicsBackend.Direct3D11 => ("hlsl", true, "main"),
                GraphicsBackend.OpenGL => ("glsl", true, "main"),
                GraphicsBackend.OpenGLES => ("essl", true, "main"),
                GraphicsBackend.Metal => ("msl", true, "main0"),
                _ => throw new NotSupportedException($"ERR_GRAPHICS_BACKEND_UNSUPPORTED: there are no shaders for {backend}.")
            };

            return new[]
            {
                new ShaderDescription(ShaderStages.Vertex, Read($"Vertex.{extension}", text), entryPoint),
                new ShaderDescription(ShaderStages.Fragment, Read($"{FragmentFile(kind)}.{extension}", text), entryPoint)
            };
        }

        /// <summary>The name, without its extension, of the translated files of a fragment shader.</summary>
        internal static string FragmentFile(FragmentShaderKind kind) => $"{kind}Fragment";

        private static byte[] Read(string file, bool text)
        {
            using Stream stream = typeof(TranslatedShaders).Assembly.GetManifestResourceStream($"OpenRT.Graphics.Shaders.Translated.{file}")
                ?? throw new InvalidOperationException($"ERR_GRAPHICS_SHADER_MISSING: {file} is not built into the game.");
            using var content = new MemoryStream();
            stream.CopyTo(content);
            byte[] bytes = content.ToArray();
            // A checkout on Windows can end the lines of a text file with CR LF, where the translator writes LF. In SPIR-V the
            // same byte is part of the program.
            return text ? bytes.Where(b => b != (byte)'\r').ToArray() : bytes;
        }
    }
}
