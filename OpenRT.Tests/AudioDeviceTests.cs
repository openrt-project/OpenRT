using System;
using System.IO;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    [TestFixture]
    public class AudioDeviceTests
    {
        [Test]
        public void TestTheSuiteOpensTheNoSoundDevice()
        {
            Assert.That(AudioManager.DefaultDevice, Is.EqualTo(AudioManager.NoSoundDevice));

            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            Assert.That(audio.Device, Is.EqualTo(AudioManager.NoSoundDevice));
            Assert.That(audio.DeviceName, Is.EqualTo("No sound"));
        }

        [Test]
        public void TestATrackLoadedOnAWorkerThreadPlaysOnTheManagersDevice()
        {
            // Only the "No sound" device is open, so this cannot tell a worker that was switched to the manager's device from one
            // that was already on it; it checks that a load off the main thread works and ends up on that device.
            using var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");

            string tone = Path.Combine(Path.GetTempPath(), $"openrt-device-{Guid.NewGuid():N}.wav");
            WriteSilence(tone);
            try
            {
                int loadedOn = -2;
                var worker = new System.Threading.Thread(() =>
                {
                    // A thread that never chose a device, as a track-loading worker never has.
                    using var track = audio.LoadTrack(tone);
                    if (track != null) loadedOn = Bass.ChannelGetDevice(track.ChannelHandle);
                });
                worker.Start();
                worker.Join();

                Assert.That(loadedOn, Is.EqualTo(audio.Device));
            }
            finally
            {
                File.Delete(tone);
            }
        }

        private static void WriteSilence(string path)
        {
            const int sampleRate = 44100;
            const int samples = sampleRate / 4;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write("RIFF"u8.ToArray());
            writer.Write(36 + samples * 2);
            writer.Write("WAVEfmt "u8.ToArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8.ToArray());
            writer.Write(samples * 2);
            for (int i = 0; i < samples; i++) writer.Write((short)0);
        }
    }
}
