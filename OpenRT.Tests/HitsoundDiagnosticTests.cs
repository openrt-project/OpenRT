using System;
using System.Buffers.Binary;
using System.IO;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class HitsoundDiagnosticTests
    {
        [Test]
        public void TestHitsoundLoadingAndVolume()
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

            string? tempSoundPath = null;
            string soundPath;
            if (rawAssets != null && File.Exists(Path.Combine(rawAssets, "sounds", "hitsound.wav")))
            {
                soundPath = Path.Combine(rawAssets, "sounds", "hitsound.wav");
            }
            else
            {
                // Clean CI checkouts omit untracked raw_web_assets; synthesize a minimal 16-bit PCM WAV instead.
                tempSoundPath = Path.Combine(Path.GetTempPath(), $"openrt-hitsound-{Guid.NewGuid():N}.wav");
                WriteMinimalPcmWav(tempSoundPath);
                soundPath = tempSoundPath;
            }

            try
            {
                Assert.That(File.Exists(soundPath), Is.True, $"File not found: {soundPath}");
                Assert.That(audioManager.GetEffectiveHitsoundVolume(), Is.GreaterThan(0.0f));

                if (!audioManager.IsInitialized)
                    Assert.Ignore("Headless runner has no available BASS audio device.");

                var sample = audioManager.LoadSample("hitsound", soundPath);
                Assert.That(sample, Is.Not.Null);

                audioManager.PlaySample("hitsound");
            }
            finally
            {
                if (tempSoundPath != null && File.Exists(tempSoundPath))
                {
                    try { File.Delete(tempSoundPath); } catch (IOException) { }
                }
            }
        }

        private static void WriteMinimalPcmWav(string path)
        {
            const int sampleRate = 44100;
            const short channels = 1;
            const short bitsPerSample = 16;
            const int sampleCount = 256;
            int dataBytes = sampleCount * channels * (bitsPerSample / 8);
            byte[] wav = new byte[44 + dataBytes];

            "RIFF"u8.CopyTo(wav.AsSpan(0, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4, 4), 36 + dataBytes);
            "WAVE"u8.CopyTo(wav.AsSpan(8, 4));
            "fmt "u8.CopyTo(wav.AsSpan(12, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16, 4), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20, 2), 1); // PCM
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22, 2), channels);
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24, 4), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28, 4), sampleRate * channels * (bitsPerSample / 8));
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32, 2), (short)(channels * (bitsPerSample / 8)));
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34, 2), bitsPerSample);
            "data"u8.CopyTo(wav.AsSpan(36, 4));
            BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40, 4), dataBytes);
            File.WriteAllBytes(path, wav);
        }
    }
}
