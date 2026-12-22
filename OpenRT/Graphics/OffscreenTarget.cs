using System;
using Veldrid;

namespace OpenRT.Graphics
{
    /// <summary>
    /// A colour target that frames can be drawn into without a window, and read back as a PNG.
    /// </summary>
    public sealed class OffscreenTarget : IDisposable
    {
        private readonly GraphicsDevice device;
        private readonly Texture colour;
        private readonly Texture staging;

        private readonly bool blueFirst;

        public Framebuffer Framebuffer { get; }
        public uint Width { get; }
        public uint Height { get; }

        /// <param name="format">The colour format; a renderer drawing to the window needs the window's own
        /// (often B8G8R8A8), since its pipeline is built for that format.</param>
        public OffscreenTarget(GraphicsDevice device, uint width, uint height, PixelFormat format = PixelFormat.R8_G8_B8_A8_UNorm)
        {
            this.device = device;
            Width = width;
            Height = height;
            blueFirst = format is PixelFormat.B8_G8_R8_A8_UNorm or PixelFormat.B8_G8_R8_A8_UNorm_SRgb;

            var factory = device.ResourceFactory;
            colour = factory.CreateTexture(TextureDescription.Texture2D(width, height, 1, 1, format, TextureUsage.RenderTarget | TextureUsage.Sampled));
            staging = factory.CreateTexture(TextureDescription.Texture2D(width, height, 1, 1, format, TextureUsage.Staging));
            Framebuffer = factory.CreateFramebuffer(new FramebufferDescription(null, colour));
        }

        /// <summary>Copies the last submitted frame to the CPU and writes it as a PNG.</summary>
        public void SavePng(string path) => SavePng(ReadPixels(), path);

        /// <summary>Writes pixels read by <see cref="ReadPixels"/> as a PNG.</summary>
        public void SavePng(RgbaPixel[] pixels, string path) => PngFile.Write(path, pixels, (int)Width, (int)Height);

        /// <summary>
        /// Copies the last submitted frame to the CPU: opaque pixels in row order, top row first, in the order a PNG holds them.
        /// </summary>
        public RgbaPixel[] ReadPixels()
        {
            using (var commands = device.ResourceFactory.CreateCommandList())
            {
                commands.Begin();
                commands.CopyTexture(colour, staging);
                commands.End();
                device.SubmitCommands(commands);
            }
            device.WaitForIdle();

            var pixels = new RgbaPixel[Width * Height];
            MappedResource mapped = device.Map(staging, MapMode.Read);
            try
            {
                // Rows can be padded: copy each row from its pitch-aligned start.
                unsafe
                {
                    byte* source = (byte*)mapped.Data;
                    fixed (RgbaPixel* destination = pixels)
                    {
                        for (uint row = 0; row < Height; row++)
                        {
                            Buffer.MemoryCopy(source + row * mapped.RowPitch, destination + row * Width, Width * 4, Width * 4);
                        }
                    }
                }
            }
            finally
            {
                device.Unmap(staging);
            }

            // Alpha blending also blends the target's alpha channel, leaving translucent pixels that an
            // image viewer would show over its own backdrop. A window ignores alpha, so the PNG does too.
            for (int i = 0; i < pixels.Length; i++)
            {
                if (blueFirst) (pixels[i].R, pixels[i].B) = (pixels[i].B, pixels[i].R);
                pixels[i].A = 255;
            }

            // OpenGL stores render targets bottom row first (Vulkan, Direct3D and Metal top row first).
            if (!device.IsUvOriginTopLeft)
            {
                var row = new RgbaPixel[Width];
                for (uint top = 0, bottom = Height - 1; top < bottom; top++, bottom--)
                {
                    Array.Copy(pixels, top * Width, row, 0, Width);
                    Array.Copy(pixels, bottom * Width, pixels, top * Width, Width);
                    Array.Copy(row, 0, pixels, bottom * Width, Width);
                }
            }

            return pixels;
        }

        public void Dispose()
        {
            Framebuffer.Dispose();
            staging.Dispose();
            colour.Dispose();
        }
    }
}
