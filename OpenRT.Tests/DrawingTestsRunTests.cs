using System;
using NUnit.Framework;
using OpenRT.UI.Preview;

namespace OpenRT.Tests
{
    /// <summary>
    /// Tests that draw skip themselves on a computer without a graphics driver. That is right for a developer's computer
    /// and hides everything on a build machine, where nobody looks at skipped tests. A machine that is meant to draw says
    /// so with <c>OPENRT_TESTS_DRAW=1</c>, and this test fails there when it cannot.
    /// </summary>
    [TestFixture]
    public class DrawingTestsRunTests
    {
        private const string Variable = "OPENRT_TESTS_DRAW";

        [Test]
        public void AMachineMeantToDrawCanDraw()
        {
            if (Environment.GetEnvironmentVariable(Variable) != "1")
                Assert.Pass($"{Variable} is not set: this computer may skip the tests that draw.");

            UiCapture.EnsureVulkanLoader();
            using var canvas = Stage3UiAuditTests.HeadlessCanvas.TryCreate();

            Assert.That(canvas, Is.Not.Null,
                $"{Variable} is set, but no graphics device can be created, so every test that draws is skipped. " +
                "Install a Vulkan driver, such as the package mesa-vulkan-drivers on Ubuntu.");
        }
    }
}
