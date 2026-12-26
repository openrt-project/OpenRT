using System;
using NUnit.Framework;
using OpenRT.Graphics;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// What a frame of a play asks of the font atlas again and again. Needs a graphics device, so it is skipped where none can
    /// be created.
    /// </summary>
    [TestFixture]
    public class HudNumberFrameTests
    {
        private const uint Width = 1280;
        private const uint Height = 720;

        private GraphicsDevice? device;
        private OffscreenTarget? target;
        private VeldridRenderer? renderer;

        [OneTimeSetUp]
        public void CreateDevice()
        {
            UiCapture.EnsureVulkanLoader();
            if (!HeadlessVulkanGuard.CanCreateDevice()) Assert.Ignore("No graphics device can be created here.");

            device = GraphicsDevice.CreateVulkan(new GraphicsDeviceOptions
            {
                PreferStandardClipSpaceYDirection = true,
                PreferDepthRangeZeroToOne = true
            });
            target = new OffscreenTarget(device, Width, Height);
            renderer = new VeldridRenderer(device, (int)Width, (int)Height, target.Framebuffer.OutputDescription);
        }

        [OneTimeTearDown]
        public void DisposeDevice()
        {
            renderer?.Dispose();
            target?.Dispose();
            device?.Dispose();
        }

        [Test]
        public void AKeptTextIsAskedForAgainWithoutAllocating()
        {
            var atlas = renderer!.FontAtlas;
            var first = atlas.GetOrCreateText("Q", 20f, true);

            bool same = true;
            long least = long.MaxValue;
            // The runtime allocates once or twice while it is still compiling the calls, so the leanest round counts.
            for (int round = 0; round < 40 && least > 0; round++)
            {
                if (round > 0) Thread.Sleep(50);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) same &= ReferenceEquals(atlas.GetOrCreateText("Q", 20f, true), first);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Assert.That(least, Is.Zero, "bytes allocated by 1,000 asks");
            Assert.That(same, Is.True);
        }
    }
}
