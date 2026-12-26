using NUnit.Framework;
using OpenRT.Graphics.Batches;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests
{
    [TestFixture]
    public class QuadBatchDisposalTests
    {
        // Enough copying that the graphics card is still at work when the batch is disposed.
        private const uint BufferBytes = 32 * 1024 * 1024;
        private const int Copies = 48;

        [OneTimeSetUp]
        public void OneTimeSetUp() => UiCapture.EnsureVulkanLoader();

        [Test]
        public void ItsBuffersAreReleasedOnlyOnceTheGraphicsCardIsDone()
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            var device = canvas!.Device;
            var factory = device.ResourceFactory;
            using var from = factory.CreateBuffer(new BufferDescription(BufferBytes, BufferUsage.VertexBuffer));
            using var to = factory.CreateBuffer(new BufferDescription(BufferBytes, BufferUsage.VertexBuffer));
            using var commands = factory.CreateCommandList();
            using var done = factory.CreateFence(signaled: false);
            var batch = new QuadBatch(device, (_, _, _, _) => { });
            // The batch's own uploads are finished, so that a batch that does not wait fails here and does not crash the driver.
            device.WaitForIdle();
            commands.Begin();
            for (int i = 0; i < Copies; i++) commands.CopyBuffer(from, 0, to, 0, BufferBytes);
            commands.End();
            device.SubmitCommands(commands, done);

            Assume.That(done.Signaled, Is.False, "the copies ended before the batch was disposed");
            batch.Dispose();
            bool finished = done.Signaled;

            device.WaitForIdle();
            Assert.That(finished, Is.True, "the buffers were released while the graphics card was still at work");
        }

        [Test]
        public void ARendererCanBeDisposedTwice()
        {
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();
            if (canvas == null) Assert.Ignore("Headless Vulkan device unavailable.");
            canvas!.Renderer.Dispose();
            Assert.DoesNotThrow(canvas.Renderer.Dispose);
        }
    }
}
