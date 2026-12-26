using System;
using System.Collections.Generic;
using System.IO;
using ManagedBass;
using BassOption = ManagedBass.Configuration;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// How the output device is opened. The "No sound" device has no buffer, so what is heard is not measured
    /// here, only what BASS is told and what it reports.
    /// </summary>
    [TestFixture, NonParallelizable]
    public class AudioOutputTests
    {
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp()
        {
            audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            audio.UseDevice();
        }

        [TearDown]
        public void TearDown() => audio?.Dispose();

        [Test]
        public void TheDeviceIsAskedForAShortBufferThatKeepsRunning()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Bass.GetConfig(BassOption.DeviceBufferLength), Is.EqualTo(AudioOutput.BufferMs));
                Assert.That(AudioOutput.BufferMs, Is.EqualTo(2 * Bass.GetConfig(BassOption.DevicePeriod)));
                Assert.That(Bass.GetConfig(BassOption.DevNonStop), Is.EqualTo(1), "the device does not stop in silence");
                // -1 where BASS has no such option.
                Assert.That(Bass.GetConfig((BassOption)70), Is.AnyOf(0, -1), "a timeout does not pause the device");
            });
        }

        [TestCase(null, AudioOutput.BufferMs)]
        [TestCase("", AudioOutput.BufferMs)]
        [TestCase("60", 60)]
        [TestCase("0", AudioOutput.BufferMs)]
        [TestCase("-40", AudioOutput.BufferMs)]
        [TestCase("forty", AudioOutput.BufferMs)]
        public void APlayerCanAskForAnotherBuffer(string? value, int expected) =>
            Assert.That(AudioOutput.RequestedBuffer(value), Is.EqualTo(expected));

        [Test]
        public void ADeviceThatRefusesTheShortBufferIsOpenedWithBassesOwn()
        {
            var tried = new List<int>();
            try
            {
                bool opened = AudioOutput.Open(audio.Device, () =>
                {
                    tried.Add(Bass.GetConfig(BassOption.DeviceBufferLength));
                    return tried.Count > 1;
                });

                Assert.That(opened, Is.True);
                Assert.That(tried, Has.Count.EqualTo(2));
                Assert.That(tried[0], Is.EqualTo(AudioOutput.BufferMs));
                Assert.That(tried[1], Is.GreaterThan(AudioOutput.BufferMs));
            }
            finally
            {
                Bass.Configure(BassOption.DeviceBufferLength, AudioOutput.BufferMs);
            }
        }

        [Test]
        public void TheLogTellsTheDelayAndNeverTheDevicesName()
        {
            var written = new StringWriter();
            TextWriter console = Console.Out;
            Console.SetOut(written);
            try
            {
                AudioOutput.Open(audio.Device, () => true);
            }
            finally
            {
                Console.SetOut(console);
            }

            Assert.That(written.ToString(), Does.Match(
                @"^\[INFO\] audio output: no sound, \w[\w ]*, \d+ Hz, period 10 ms, buffer 20 ms, delay \d+ ms, smallest buffer \d+ ms\r?\n$"));
        }
    }
}
