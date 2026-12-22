using System;
using System.IO;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class BassSampleChannelPlaybackTest
    {
        [Test]
        public void TestChannelPlayResult()
        {
            var audioManager = new AudioManager();
            string root = TestContext.CurrentContext.TestDirectory;
            var parent = Directory.GetParent(root);
            string? rawAssets = null;
            for (int i = 0; i < 5 && parent != null; i++)
            {
                string candidate = Path.Combine(parent.FullName, "raw_web_assets");
                if (Directory.Exists(candidate)) { rawAssets = candidate; break; }
                parent = parent.Parent;
            }

            if (rawAssets == null)
                Assert.Ignore("raw_web_assets is not present in this checkout.");
            string soundPath = Path.Combine(rawAssets, "sounds", "hitsound.wav");
            if (!File.Exists(soundPath))
                Assert.Ignore($"Sample not found at {soundPath}.");
            var ch = audioManager.LoadSample("hitsound", soundPath);
            Assert.That(ch, Is.Not.Null);

            for (int i = 0; i < 5; i++)
            {
                audioManager.PlaySample("hitsound");
                var err = Bass.LastError;
                Console.WriteLine($"Play {i}: BASS LastError: {err}");
            }
        }
    }
}
