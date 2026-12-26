using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using OpenRT.Threading;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Veldrid;

namespace OpenRT.Graphics.Textures
{
    public class Texture2D : IDisposable
    {
        public Texture DeviceTexture { get; }
        public TextureView TextureView { get; }
        public ResourceSet? ResourceSet { get; internal set; }
        public bool IsDisposed { get; private set; }
        public uint Width => DeviceTexture.Width;
        public uint Height => DeviceTexture.Height;

        public Texture2D(Texture deviceTexture, TextureView textureView)
        {
            DeviceTexture = deviceTexture;
            TextureView = textureView;
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            ResourceSet?.Dispose();
            ResourceSet = null;
            TextureView.Dispose();
            DeviceTexture.Dispose();
        }
    }

    public class TextureManager : IDisposable
    {
        private readonly GraphicsDevice graphicsDevice;
        private readonly ResourceFactory factory;
        private readonly object syncRoot = new();
        public Texture2D WhitePixel { get; }

        /// <summary>
        /// What one frame may upload of art and text that were prepared on worker threads. Every source joins it
        /// (<see cref="OpenRT.UI.Kit.UploadBudget.Join"/>) with <see cref="Frame"/>, so together they stay within its caps.
        /// </summary>
        public OpenRT.UI.Kit.UploadBudget Uploads { get; } = new();

        // Command lists already submitted may still sample a texture for a few frames, so a released texture
        // is disposed only after this many more frames have begun.
        private const int FramesInFlight = 3;
        private readonly Queue<(Texture2D Texture, long Frame)> released = new();
        private long frame;
        private long created, createdBytes;

        /// <summary>How many textures have been made of pixels, and of how many bytes. Readable from any thread.</summary>
        internal long Created => Interlocked.Read(ref created);

        /// <inheritdoc cref="Created"/>
        internal long CreatedBytes => Interlocked.Read(ref createdBytes);

        public TextureManager(GraphicsDevice graphicsDevice)
        {
            this.graphicsDevice = graphicsDevice;
            factory = graphicsDevice.ResourceFactory;

            lock (syncRoot)
            {
                // Create 1x1 White Pixel Texture
                Texture tex = factory.CreateTexture(TextureDescription.Texture2D(1, 1, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));
                TextureView view = factory.CreateTextureView(tex);
                WhitePixel = new Texture2D(tex, view);

                byte[] whiteData = new byte[] { 255, 255, 255, 255 };
                graphicsDevice.UpdateTexture(tex, whiteData, 0, 0, 0, 1, 1, 1, 0, 0);
            }
        }

        public Texture2D CreateFromImage(Image<Rgba32> image)
        {
            uint width = (uint)image.Width;
            uint height = (uint)image.Height;

            byte[] pixelData = new byte[width * height * 4];
            image.CopyPixelDataTo(pixelData);

            return CreateFromPixels(pixelData, width, height);
        }

        /// <summary>
        /// A texture of <paramref name="image"/>, its straight-alpha pixels uploaded straight from the image's own array: no second
        /// copy is made on the calling (draw) thread. The image must not be written to while this runs.
        /// </summary>
        public Texture2D CreateFromImage(RgbaImage image)
        {
            ArgumentNullException.ThrowIfNull(image);
            return CreateFromBytes(MemoryMarshal.AsBytes(image.Pixels.AsSpan()), (uint)image.Width, (uint)image.Height);
        }

        /// <summary>
        /// A texture of <paramref name="width"/>×<paramref name="height"/> pixels from <paramref name="pixelData"/>, four bytes (RGBA) per
        /// pixel in rows from the top. Taking the bytes rather than an image lets a worker thread do the conversion, so the
        /// draw thread only creates and fills the texture.
        /// </summary>
        public Texture2D CreateFromPixels(byte[] pixelData, uint width, uint height) => CreateFromBytes(pixelData, width, height);

        private Texture2D CreateFromBytes(ReadOnlySpan<byte> pixelData, uint width, uint height)
        {
            // The wait for another thread's upload is part of it.
            using var part = TickWatch.Within("upload a texture");
            Interlocked.Increment(ref created);
            Interlocked.Add(ref createdBytes, pixelData.Length);
            lock (syncRoot)
            {
                Texture texture = factory.CreateTexture(TextureDescription.Texture2D(
                    width, height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled));

                // A fill or a view that fails must not leave the device texture behind: nothing owns it yet.
                try
                {
                    graphicsDevice.UpdateTexture(texture, pixelData, 0, 0, 0, width, height, 1, 0, 0);
                    TextureView view = factory.CreateTextureView(texture);
                    return new Texture2D(texture, view);
                }
                catch
                {
                    // Its upload may still be queued.
                    graphicsDevice.WaitForIdle();
                    texture.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// Disposes <paramref name="texture"/> once the GPU can no longer be using it: a texture drawn this frame is
        /// still referenced by submitted command lists, so it goes a few frames later (see <see cref="BeginFrame"/>).
        /// </summary>
        public void Release(Texture2D texture)
        {
            lock (syncRoot) released.Enqueue((texture, frame));
        }

        /// <summary>How many frames have begun; callers that must act once per frame compare it with the value they saw last.</summary>
        public long Frame
        {
            get { lock (syncRoot) return frame; }
        }

        /// <summary>Called by the renderer as each frame begins: disposes the textures released long enough ago.</summary>
        public void BeginFrame()
        {
            lock (syncRoot)
            {
                frame++;
                if (released.Count == 0 || frame - released.Peek().Frame <= FramesInFlight) return;
                using var part = TickWatch.Within("free old textures");
                while (released.Count > 0 && frame - released.Peek().Frame > FramesInFlight)
                    released.Dequeue().Texture.Dispose();
            }
        }

        public void Dispose()
        {
            lock (syncRoot)
            {
                while (released.Count > 0) released.Dequeue().Texture.Dispose();
                WhitePixel.Dispose();
            }
        }
    }
}
