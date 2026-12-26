using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using OpenRT.Gameplay.Drawables;
using OpenRT.Gameplay.Scoring;
using OpenRT.Graphics;
using OpenRT.Skinning;
using OpenRT.UI.Preview;
using Veldrid;

namespace OpenRT.Tests.Gameplay
{
    /// <summary>
    /// The numbers a judged note changes, drawn by the real HUD into a real frame: once every digit has been shown, a new score,
    /// accuracy, count and combo cost no memory. Needs a graphics device, so it is skipped where none can be created.
    /// </summary>
    [TestFixture]
    public class HudNumberFrameTests
    {
        private const uint Width = 1280;
        private const uint Height = 720;
        private const int Hits = 200;

        private string folder = "";
        private GraphicsDevice? device;
        private OffscreenTarget? target;
        private VeldridRenderer? renderer;
        private SkinManager skins = null!;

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

        [SetUp]
        public void SetUp()
        {
            folder = Path.Combine(Path.GetTempPath(), "openrt-hud-numbers-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            skins = new SkinManager(folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        private static VsrgJudgeSummary Summary(int score, double accuracy, int combo, int count) =>
            new(score, 0, accuracy, combo, combo, count, count / 2 + 1, count / 3, count / 5, count / 7, count / 11, 0, 0, count, 0.0, 0.0,
                Array.Empty<VsrgJudgeEvent>());

        // Every digit in every readout.
        private static readonly VsrgJudgeSummary[] FirstSight =
        {
            Summary(1234567, 12.34, 1234, 1234), Summary(89012345, 56.78, 5678, 5678), Summary(90909090, 90.99, 9090, 9090)
        };

        private static VsrgJudgeSummary[] NewValues(Random random) => Enumerable.Range(0, Hits)
            .Select(_ => Summary(random.Next(0, 100_000_000), random.Next(0, 10001) / 100.0, random.Next(1, 10000), random.Next(0, 10000)))
            .ToArray();

        /// <param name="sideRoom">The room beside the lanes: none for the wide layout, little for the smaller numbers and the counts over lines.</param>
        [TestCase(null)]
        [TestCase(120f)]
        public void AHitAllocatesNothingForItsNumbers(float? sideRoom)
        {
            var playfield = new VsrgPlayfieldDrawable(skins, new ScoreProcessor());
            var hud = playfield.ScoreHUD;
            hud.SongTitle = "Artist - Song";
            hud.DifficultyName = "Hard";
            hud.SideRoom = sideRoom;

            long Frame(VsrgJudgeSummary summary)
            {
                renderer!.Begin(target!.Framebuffer);
                long before = GC.GetAllocatedBytesForCurrentThread();
                hud.SetVsrgOverride(summary);
                hud.Draw(renderer);
                playfield.ComposeCombo(renderer.FontAtlas, summary.Combo).Draw(renderer, 600f, 300f, OpenRT.Framework.Graphics.Colour4.White);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                renderer.End(present: false);
                device!.WaitForIdle();
                return allocated;
            }

            var random = new Random(17);
            foreach (var summary in FirstSight) Frame(summary);
            foreach (var summary in NewValues(random).Take(20)) Frame(summary);

            long least = long.MaxValue;
            // Code the runtime has not compiled fully yet boxes the numbers, so the leanest round counts.
            for (int round = 0; round < 40 && least > 0; round++)
            {
                if (round > 0) Thread.Sleep(50);
                var values = NewValues(random);
                long sum = 0;
                foreach (var summary in values) sum += Frame(summary);
                least = Math.Min(least, sum);
            }

            Assert.That(least, Is.Zero, $"bytes allocated by {Hits} frames with a hit");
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
