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
    /// How the output device is opened and started again. The "No sound" device has no buffer, so what is heard is not measured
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
        public void TheDeviceThatFollowsTheSystemsDefaultIsAskedForBeforeOpening()
        {
            var set = new List<(BassOption, int)>();
            var setBeforeOpening = new List<(BassOption, int)>();

            AudioOutput.Open(audio.Device, () =>
            {
                setBeforeOpening.AddRange(set);
                return true;
            }, (option, value) => set.Add((option, value)));

            Assert.That(setBeforeOpening, Does.Contain((BassOption.IncludeDefaultDevice, 1)));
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
                @"^\[INFO\] audio output: no sound, \w[\w ]*, \d+ Hz, asked for a 10 ms period and a 20 ms buffer, delay \d+ ms, smallest buffer \d+ ms\r?\n$"));
        }

        [Test]
        public void AStoppedOutputIsStartedAgainAndTheMusicGoesOn()
        {
            using var track = audio.LoadTrack(Silence())!;
            track.Play();
            HangGuard.Until(() => track.CurrentTime > 50, "the track to play");
            // What BASS does to a device that goes away.
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Assert.That(track.IsPlaying, Is.False);

                Assert.That(audio.RestoreOutput(1000), Is.True, "the output was found stopped");

                Assert.That(track.IsPlaying, Is.True);
                double from = track.CurrentTime;
                HangGuard.Until(() => track.CurrentTime > from + 50, "the track to go on");
                Assert.That(audio.RestoreOutput(2000), Is.False, "nothing is stopped any more");
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void AnOutputThatStaysAwayIsFoundAtOnceAndTriedTwiceASecond()
        {
            int tries = 0;
            audio.RestartDevice = _ =>
            {
                tries++;
                return false;
            };
            Assert.That((audio.RestoreOutput(1000), audio.HasOutput), Is.EqualTo((false, true)));
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Assert.That((audio.RestoreOutput(1001), audio.HasOutput, tries), Is.EqualTo((true, false, 1)));
                Assert.That((audio.RestoreOutput(1500), tries), Is.EqualTo((false, 1)), "told once, and not tried again yet");
                Assert.That((audio.RestoreOutput(1501), tries), Is.EqualTo((false, 2)));
                Assert.That((audio.RestoreOutput(9000, keepTrying: false), tries), Is.EqualTo((false, 2)));

                audio.RestartDevice = AudioOutput.Restart;
                Assert.That((audio.RestoreOutput(9001), audio.HasOutput), Is.EqualTo((false, true)));
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void AnOutputThatWasNotThereIsLookedForUntilItIs()
        {
            // No computer has as many devices.
            AudioManager.DefaultDevice = 99;
            try
            {
                using var early = new AudioManager();
                Assert.That((early.IsInitialized, early.HasOutput), Is.EqualTo((false, false)));

                string[] lines = ConsoleLog.LinesWith("ERR_AUDIO", () => early.RestoreOutput(1000));
                Assert.That((early.HasOutput, lines), Is.EqualTo((false, Array.Empty<string>())), "a log line at every try would fill the log");

                AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
                early.RestoreOutput(2999);
                Assert.That(early.HasOutput, Is.False, "it is looked for every two seconds");
                early.RestoreOutput(3000, keepTrying: false);
                Assert.That(early.HasOutput, Is.False);
                Assert.That((early.RestoreOutput(3000), early.HasOutput), Is.EqualTo((false, true)));

                using var track = early.LoadTrack(Silence())!;
                Assert.That(track.Play(), Is.True);
            }
            finally
            {
                AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
                Bass.Configure(BassOption.DeviceBufferLength, AudioOutput.BufferMs);
            }
        }

        // Ten seconds of silence, as a WAV file in memory.
        private static byte[] Silence() => PcmAudio.NewWave(441000, 1, 44100);
    }
}
