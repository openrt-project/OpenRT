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
        public void TearDown()
        {
            SlowOutput.WaitForTheEnd(audio);
            audio.UseDevice();
            Bass.Start();
            audio.Dispose();
        }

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
        public void ADeviceThatIsOpenedAnewMayRefuseTheShortBufferToo()
        {
            var tried = new List<int>();
            try
            {
                bool started = AudioOutput.Restart(audio.Device, () => false, () =>
                {
                    tried.Add(Bass.GetConfig(BassOption.DeviceBufferLength));
                    return tried.Count > 1;
                });

                Assert.That(started, Is.True);
                Assert.That(tried, Has.Count.EqualTo(2));
                Assert.That(tried[0], Is.EqualTo(AudioOutput.BufferMs));
                Assert.That(tried[1], Is.GreaterThan(AudioOutput.BufferMs));
            }
            finally
            {
                Bass.Configure(BassOption.DeviceBufferLength, AudioOutput.BufferMs);
            }
        }

        // What BASS does to a device that goes away.
        private void StopTheOutput()
        {
            audio.UseDevice();
            Assert.That(Bass.Pause(), Is.True);
        }

        // One attempt at the given time, up to its result, which is not taken over.
        private static void Try(AudioManager manager, double nowMs)
        {
            manager.RestoreOutput(nowMs);
            SlowOutput.WaitForTheEnd(manager);
        }

        [Test]
        public void AStoppedOutputIsStartedAgainAndTheMusicGoesOn()
        {
            using var track = audio.LoadTrack(Silence())!;
            track.Play();
            HangGuard.Until(() => track.CurrentTime > 50, "the track to play");
            StopTheOutput();

            Assert.That(track.IsPlaying, Is.False);
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((true, false)), "the output was found stopped");
            Try(audio, 1000);
            Assert.That(audio.HasOutput, Is.False, "the result is taken over in one step");
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((false, true)));

            Assert.That(track.IsPlaying, Is.True);
            double from = track.CurrentTime;
            HangGuard.Until(() => track.CurrentTime > from + 50, "the track to go on");
            Assert.That(audio.FollowOutput(), Is.False, "nothing is stopped any more");
        }

        [Test]
        public void AnOutputThatStaysAwayIsFoundAtOnceAndTriedTwiceASecond()
        {
            int tries = 0;
            audio.RestartDevice = _ =>
            {
                tries++;
                // An error of this thread, which no other thread can read.
                Bass.ChannelPlay(0);
                return false;
            };
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((false, true)));
            Try(audio, 900);
            Assert.That(tries, Is.Zero, "an output that runs is left alone");
            StopTheOutput();
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((true, false)));

            string[] lines = ConsoleLog.LinesWith("ERR_AUDIO", () =>
            {
                foreach (var (at, expected) in new[] { (1000.0, 1), (1499.0, 1), (1500.0, 2), (1999.0, 2), (2000.0, 3) })
                {
                    Try(audio, at);
                    Assert.That((audio.FollowOutput(), audio.HasOutput, tries), Is.EqualTo((false, false, expected)), $"at {at} ms");
                }
            });
            Assert.That(lines, Has.Length.EqualTo(1), "a log line at every try would fill the log");
            Assert.That(lines[0], Does.EndWith(nameof(Errors.Handle)));

            audio.RestartDevice = device => AudioOutput.Restart(device);
            Try(audio, 9000);
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((false, true)));
        }

        [Test]
        public void AnOutputThatStopsAgainAfterEachStartIsTriedTwiceASecondAndToldOnce()
        {
            int tries = 0;
            audio.RestartDevice = _ =>
            {
                tries++;
                return true;
            };
            StopTheOutput();
            Assert.That(audio.FollowOutput(), Is.True);

            foreach (var (at, expected) in new[] { (1000.0, 1), (1001.0, 1), (1499.0, 1), (1500.0, 2) })
            {
                Try(audio, at);
                Assert.That((audio.FollowOutput(), audio.HasOutput, tries), Is.EqualTo((false, false, expected)), $"at {at} ms");
            }
        }

        [Test]
        public void AnOutputThatRunsForAMomentBetweenTwoStopsIsStillTriedTwiceASecond()
        {
            int tries = 0;
            audio.RestartDevice = device =>
            {
                tries++;
                return AudioOutput.Restart(device);
            };
            foreach (var (at, expected) in new[] { (1000.0, 1), (1499.0, 1), (1500.0, 2) })
            {
                if (audio.HasOutput)
                {
                    StopTheOutput();
                    Assert.That(audio.FollowOutput(), Is.True, "each loss is told");
                }
                Try(audio, at);
                audio.FollowOutput();
                Assert.That(tries, Is.EqualTo(expected), $"at {at} ms");
            }
        }

        [Test]
        public void WhatATrackIsToldDuringAnAttemptIsDoneOnceItsResultIsTakenOver()
        {
            using var slow = new SlowOutput(audio);
            using var plays = audio.LoadTrack(Silence())!;
            using var paused = audio.LoadTrack(Silence())!;
            var freed = audio.LoadTrack(Silence())!;
            foreach (var track in new[] { plays, paused, freed }) Assert.That(track.Play(), Is.True);
            HangGuard.Until(() => plays.CurrentTime > 50, "the tracks to play");
            StopTheOutput();
            audio.FollowOutput();
            audio.RestoreOutput(1000);
            slow.WaitForAttempt();

            plays.CurrentTime = 4000;
            plays.Fade = 0.5f;
            plays.SetRate(1.5);
            paused.Pause();
            freed.Stop();
            freed.Dispose();
            Assert.That((plays.CurrentTime, plays.Rate, plays.IsPlaying, plays.IsStopped, plays.Play()), Is.EqualTo((4000.0, 1.5, false, false, false)));
            Assert.That(audio.LoadTrack(Silence()), Is.Null, "no track is opened beside the attempt");
            Assert.That(Bass.ChannelGetInfo(freed.ChannelHandle, out _), Is.True, "nothing is freed beside the attempt");
            Assert.That(Bass.ChannelGetPosition(plays.ChannelHandle), Is.LessThan(Bass.ChannelSeconds2Bytes(plays.ChannelHandle, 4.0)));

            slow.LetGo();
            Assert.That(plays.IsPlaying, Is.False, "nothing is heard before the result is taken over");
            audio.FollowOutput();

            Assert.That((plays.IsPlaying, paused.IsPlaying), Is.EqualTo((true, false)));
            Assert.That(plays.CurrentTime, Is.GreaterThanOrEqualTo(3999.0));
            Assert.That(plays.Volume, Is.EqualTo(0.5f * audio.GetEffectiveMusicVolume()).Within(1e-4f));
            Bass.ChannelGetAttribute(plays.ChannelHandle, ChannelAttribute.Tempo, out float tempo);
            Assert.That(tempo, Is.EqualTo(50f).Within(0.1f));
            Assert.That(Bass.ChannelGetInfo(freed.ChannelHandle, out _), Is.False);
        }

        [Test]
        public void ATrackPlaysOnAfterAttemptsThatFailed()
        {
            using var track = audio.LoadTrack(Silence())!;
            track.Play();
            StopTheOutput();
            audio.FollowOutput();
            audio.RestartDevice = _ => false;
            for (int i = 1; i <= 3; i++)
            {
                Try(audio, i * 1000);
                audio.FollowOutput();
                Assert.That(track.IsPlaying, Is.False);
            }

            // The device starts without the game.
            Bass.Start();
            Assert.That((audio.FollowOutput(), audio.HasOutput), Is.EqualTo((false, true)));

            Assert.That(track.IsPlaying, Is.True);
        }

        [Test]
        public void AManagerDisposedDuringAnAttemptWaitsForNothingAndFreesNothing()
        {
            using var slow = new SlowOutput(audio);
            var track = audio.LoadTrack(Silence())!;
            StopTheOutput();
            audio.FollowOutput();
            audio.RestoreOutput(1000);
            slow.WaitForAttempt();

            audio.Dispose();

            Assert.That((audio.IsOpeningOutput, Bass.ChannelGetInfo(track.ChannelHandle, out _)), Is.EqualTo((true, true)));
            slow.LetGo();
            audio.Dispose();
            Assert.That(Bass.ChannelGetInfo(track.ChannelHandle, out _), Is.False, "after the attempt everything goes");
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

                string[] lines = ConsoleLog.LinesWith("ERR_AUDIO", () =>
                {
                    Try(early, 1000);
                    early.FollowOutput();
                });
                Assert.That((early.HasOutput, lines), Is.EqualTo((false, Array.Empty<string>())), "a log line at every try would fill the log");

                AudioManager.DefaultDevice = AudioManager.NoSoundDevice;
                Try(early, 2999);
                early.FollowOutput();
                Assert.That(early.HasOutput, Is.False, "it is looked for every two seconds");
                Try(early, 3000);
                early.FollowOutput(join: false);
                Assert.That((early.HasOutput, early.LoadTrack(Silence())), Is.EqualTo((false, (AudioTrack?)null)), "it waits to be taken over");
                Assert.That((early.FollowOutput(), early.HasOutput), Is.EqualTo((false, true)));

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
