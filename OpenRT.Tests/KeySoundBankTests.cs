using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeySoundBankTests
    {
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp() => audio = OpenAudio();

        [TearDown]
        public void TearDown() => audio.Dispose();

        [Test]
        public void LoadsEverySoundOffTheCallingThreadAndReportsProgress()
        {
            short[] mono = Sine(440, 1000);
            short[] stereo = Enumerable.Range(0, 600).Select(i => (short)(i * 7)).ToArray();
            var caller = Thread.CurrentThread;
            var readOnCaller = false;
            int inside = 0, mostInside = 0;
            var sources = Enumerable.Range(1, 12).Select(id => new KeySoundSource(id, () =>
            {
                readOnCaller |= Thread.CurrentThread == caller;
                mostInside = Math.Max(mostInside, Interlocked.Increment(ref inside));
                Thread.Sleep(5);
                Interlocked.Decrement(ref inside);
                return id == 2 ? Wave(stereo, channels: 2) : Wave(mono);
            })).ToList();
            // The same id again is ignored.
            sources.Add(Source(1, Wave(Sine(880, 50))));
            var reports = new RecordingProgress();

            using var bank = KeySoundBank.LoadAsync(audio, sources, progress: reports, workers: 4).GetAwaiter().GetResult()!;

            Assert.That(bank.LoadedCount, Is.EqualTo(12));
            Assert.That(bank.SkippedCount, Is.Zero);
            Assert.That(bank.MemoryBytes, Is.EqualTo(11 * 1000 * 2 + 600 * 2));
            Assert.That(SampleOf(bank, 1).Samples, Is.EqualTo(mono));
            Assert.That(SampleOf(bank, 2).Samples, Is.EqualTo(stereo));
            Assert.That(SampleOf(bank, 2).Channels, Is.EqualTo(2));
            Assert.That(reports.Seen, Is.EqualTo(Enumerable.Range(1, 12).Select(done => (done, 12))));
            Assert.That(readOnCaller, Is.False);
            Assert.That(mostInside, Is.EqualTo(1), "reads overlapped");
        }

        // How often the next test collects memory. Each collection stops every thread that runs .NET code while the whole heap
        // is walked, so collecting until the loading ends takes as long as the loading happens to get between the collections:
        // seconds or many minutes, more with a larger heap. This many, with room for the threads between them, catch a
        // callback that is collected too early.
        private const int Collections = 200;

        // BASS calls the free callbacks of a stream newest first, and the newest is ManagedBass's own, which lets go of the
        // others: a collection at that moment takes a callback BASS is about to call. So the game must give no stream one.
        [Test, NonParallelizable] // Collects the whole process's memory in a loop.
        public void SoundsLoadAndFreeOnManyThreadsWhileMemoryIsCollected()
        {
            byte[] file = Wave(Sine(440, 441));
            // A low rate keeps the silence that stretching adds short, so stretched streams are freed often too.
            var sound = new Pcm(new short[80], 1, 8000);
            var sources = Enumerable.Range(1, 400).Select(id => Source(id, file)).ToList();
            var collector = new Thread(() =>
            {
                for (int i = 0; i < Collections; i++)
                {
                    GC.Collect();
                    // Long enough for the other threads to make and free streams before the next one.
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true };
            var failures = new ConcurrentQueue<string>();
            // Every way the game opens a file in memory, on two threads each, for as long as memory is collected.
            var freeing = Enumerable.Range(0, 6).Select(index => new Thread(() =>
            {
                // An exception that leaves a thread ends the whole test run.
                try
                {
                    do
                    {
                        bool made;
                        switch (index % 3)
                        {
                            case 0: made = PcmAudio.TryDecode(file, 1.0, CancellationToken.None) != null; break;
                            case 1: made = PcmAudio.TryStretch(sound, 1.5, CancellationToken.None) != null; break;
                            default:
                                using (var track = AudioManager.OpenMemoryTrack(file, BassFlags.Decode, out _)) made = track != null;
                                break;
                        }
                        if (!made) throw new InvalidOperationException("BASS made no stream.");
                    } while (collector.IsAlive);
                }
                catch (Exception ex)
                {
                    failures.Enqueue($"thread {index}: {ex}");
                }
            })
            { IsBackground = true }).ToList();
            collector.Start();
            foreach (var thread in freeing) thread.Start();
            try
            {
                // With the pitch kept at another speed, each sound has a stream that decodes it and one that stretches it.
                using var bank = KeySoundBank.LoadAsync(audio, sources, rate: 1.5, preservePitch: true, workers: 8).GetAwaiter().GetResult()!;
                Assert.That(bank.LoadedCount, Is.EqualTo(sources.Count));
            }
            finally
            {
                HangGuard.Until(() => !collector.IsAlive && freeing.All(thread => !thread.IsAlive), "the threads to end");
            }
            Assert.That(failures, Is.Empty);
        }

        [Test]
        public void DecodesEightBitAndOtherSampleRates()
        {
            short[] eightBit = { 0, 256 * 64, -256 * 64, 256 * 127, -256 * 128 };

            using var bank = Load(audio,
                Source(1, Wave(eightBit, bits: 8)),
                Source(2, Wave(Sine(440, 500, rate: 22050), rate: 22050)));

            Assert.That(SampleOf(bank, 1).Samples, Is.EqualTo(eightBit));
            Assert.That(SampleOf(bank, 2).Frequency, Is.EqualTo(22050));
            Assert.That(SampleOf(bank, 2).Samples, Has.Length.EqualTo(500));
        }

        [Test]
        public void KeepsTheFirstTwoChannelsAndCutsOffASoundPastTheLimit()
        {
            short[] four = Enumerable.Range(0, 400).Select(i => (short)(i * 11)).ToArray();
            const int rate = 1000;
            int limit = (int)(KeySoundBank.MaxSoundSeconds * rate);

            using var bank = Load(audio,
                Source(1, Wave(four, channels: 4)),
                Source(2, Wave(new short[limit + 1000], rate: rate)));

            Assert.That(SampleOf(bank, 1).Channels, Is.EqualTo(2));
            Assert.That(SampleOf(bank, 1).Samples, Is.EqualTo(four.Where((_, i) => i % 4 < 2)));
            Assert.That(SampleOf(bank, 2).Samples, Has.Length.EqualTo(limit));
        }

        [Test]
        public void WithoutADeviceThereIsNoBankAndNoTrack()
        {
            using var silent = new AudioManager(999);
            Assert.That(silent.IsInitialized, Is.False);

            var load = KeySoundBank.LoadAsync(silent, new[] { Source(1, Wave(Sine(440, 100))) });

            Assert.That(load.GetAwaiter().GetResult(), Is.Null);
            Assert.That(silent.LoadTrack(Wave(Sine(440, 100))), Is.Null);
        }

        [TestCase(24)]
        [TestCase(32)]
        public void DecodesTwentyFourBitAndFloatFiles(int bits)
        {
            short[] samples = { 0, 32767, -32768, 12345, -12345, 1, -1 };

            using var bank = Load(audio, Source(1, Wave(samples, bits: bits)));

            Assert.That(SampleOf(bank, 1).Samples, Is.EqualTo(samples));
        }

        [Test]
        public void DecodesASoundLongerThanItsFirstBuffer()
        {
            short[] samples = Enumerable.Range(0, 3_000_000).Select(i => (short)(i % 30011)).ToArray();

            using var bank = Load(audio, Source(1, Wave(samples)));

            Assert.That(SampleOf(bank, 1).Samples, Is.EqualTo(samples));
        }

        [TestCase(1.0)]
        [TestCase(0.25)]
        public void SkipsASoundAtARateAbove192Kilohertz(double rate)
        {
            using var bank = Load(audio, rate, true,
                Source(1, Wave(Sine(440, 1000, rate: 192000), rate: 192000)),
                Source(2, Wave(Sine(440, 1000), rate: 192001)),
                Source(3, Wave(Sine(440, 1000), rate: 4_000_000)));

            Assert.That(bank.LoadedCount, Is.EqualTo(1));
            Assert.That(bank.DamagedCount, Is.EqualTo(2));
        }

        [Test]
        public void ASoundKeepsNoMoreSamplesThanTenMinutesOf48KilohertzStereo()
        {
            byte[] file = PcmAudio.NewWave(PcmAudio.MaxSamples / 2 + 1000, 2, 192000);

            var sound = PcmAudio.TryDecode(file, KeySoundBank.MaxSoundSeconds, CancellationToken.None)!.Value;

            Assert.That(sound.Samples, Has.Length.EqualTo(PcmAudio.MaxSamples));
        }

        // At 1x a sound of 1000 samples takes 2000 bytes; kept pitch at half speed adds a stretched copy of 4000.
        [TestCase(1.0, 4000)]
        [TestCase(0.5, 12000)]
        public void RefusesAChartWhoseSoundsPassTheMemoryLimit(double rate, long needed)
        {
            byte[] file = Wave(Sine(440, 1000));
            var sources = new[] { Source(1, file), Source(2, file) };
            int before = Bass.HandleCount;

            using (var fits = KeySoundBank.LoadWithinAsync(needed, audio, sources, rate).GetAwaiter().GetResult()!)
                Assert.That(fits.MemoryBytes, Is.EqualTo(needed));
            var load = KeySoundBank.LoadWithinAsync(needed - 1, audio, sources, rate);

            Assert.That(() => load.GetAwaiter().GetResult(),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("ERR_AUDIO_KEYSOUND_LIMIT_EXCEEDED"));
            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        [Test]
        public void AFileNameNoFileCanHaveCountsAsDamaged()
        {
            using var bank = Load(audio,
                new KeySoundSource(1, () => File.ReadAllBytes("no\0such.wav")),
                Source(2, Wave(Sine(440, 100))));

            Assert.That(bank.LoadedCount, Is.EqualTo(1));
            Assert.That(bank.DamagedCount, Is.EqualTo(1));
        }

        [Test]
        public void AnUnreadableFileDoesNotStopTheOtherWorker()
        {
            // The worker that failed waits for the other one, so that the other normally reads after the failure.
            var failed = new ManualResetEventSlim();
            var readAfterwards = new ManualResetEventSlim();
            int failedOn = 0;
            byte[] wave = Wave(Sine(440, 100));
            var sources = new List<KeySoundSource>
            {
                new(1, () =>
                {
                    failedOn = Environment.CurrentManagedThreadId;
                    failed.Set();
                    throw new IOException("unreadable");
                })
            };
            sources.AddRange(Enumerable.Range(2, 8).Select(id => new KeySoundSource(id, () =>
            {
                if (failed.IsSet) readAfterwards.Set();
                return wave;
            })));
            var betweenFiles = new CallingProgress(() =>
            {
                failed.Wait();
                if (Environment.CurrentManagedThreadId != failedOn) return;
                // Once and not for ever: the load reports under a lock, which the other worker needs first if it read before
                // the failure.
                failedOn = 0;
                readAfterwards.Wait(TimeSpan.FromSeconds(5));
            });

            var load = KeySoundBank.LoadAsync(audio, sources, progress: betweenFiles, workers: 2);

            Assert.That(load.Wait(TimeSpan.FromMinutes(1)), Is.True, "the other worker never got to read");
            using var bank = load.Result!;
            Assert.That((bank.LoadedCount, bank.DamagedCount), Is.EqualTo((8, 1)));
        }

        private sealed class CallingProgress(Action call) : IProgress<(int Done, int Total)>
        {
            public void Report((int Done, int Total) value) => call();
        }

        [Test]
        public void APlayThatCannotStartReturnsNoChannel()
        {
            using var bank = Load(audio, Source(1, Wave(Sine(440, 44100))));
            Assert.That(Bass.Pause(), Is.True);
            try
            {
                Assert.That(bank.Play(1), Is.Zero);
            }
            finally
            {
                Bass.Start();
            }
        }

        [Test]
        public void SkipsAndCountsMissingAndDamagedFiles()
        {
            byte[] good = Wave(Sine(440, 500));

            using var bank = Load(audio,
                Source(1, good),
                new KeySoundSource(2, () => null),
                new KeySoundSource(3, () => throw new FileNotFoundException()),
                new KeySoundSource(4, () => throw new DirectoryNotFoundException()),
                Source(5, "this is not audio at all"u8.ToArray()),
                Source(6, Array.Empty<byte>()),
                Source(7, Wave(Array.Empty<short>())),
                new KeySoundSource(8, () => throw new InvalidDataException()),
                new KeySoundSource(9, () => throw new IOException()),
                new KeySoundSource(10, () => throw new UnauthorizedAccessException()),
                Source(11, good));

            Assert.That(bank.LoadedCount, Is.EqualTo(2));
            Assert.That(bank.MissingCount, Is.EqualTo(3));
            Assert.That(bank.DamagedCount, Is.EqualTo(6));
            Assert.That(bank.SkippedCount, Is.EqualTo(9));
            Assert.That(bank.Play(2), Is.Zero);
            Assert.That(bank.Play(5), Is.Zero);
            Assert.That(bank.Play(11), Is.Not.Zero);
        }

        [Test]
        public void CancellingHalfWayFreesWhatWasLoaded()
        {
            byte[] file = Wave(Sine(440, 500));
            using var cancel = new CancellationTokenSource();
            int reads = 0, handlesAtCancel = 0;
            int before = Bass.HandleCount;
            var sources = Enumerable.Range(1, 40).Select(id => new KeySoundSource(id, () =>
            {
                if (Interlocked.Increment(ref reads) == 20)
                {
                    handlesAtCancel = Bass.HandleCount;
                    cancel.Cancel();
                }
                return file;
            })).ToList();

            var load = KeySoundBank.LoadAsync(audio, sources, cancellationToken: cancel.Token, workers: 2);

            Assert.That(() => load.GetAwaiter().GetResult(), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(handlesAtCancel, Is.GreaterThan(before), "nothing was loaded when the load was cancelled");
            Assert.That(reads, Is.EqualTo(20), "files were still read after the cancel");
            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        [Test]
        public void AFailingReadFreesWhatWasLoaded()
        {
            byte[] file = Wave(Sine(440, 500));
            int before = Bass.HandleCount;
            var sources = Enumerable.Range(1, 8)
                .Select(id => new KeySoundSource(id, () => id == 6 ? throw new InvalidOperationException("reader bug") : file))
                .ToList();

            var load = KeySoundBank.LoadAsync(audio, sources, workers: 1);

            Assert.That(() => load.GetAwaiter().GetResult(), Throws.InstanceOf<AggregateException>());
            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        [TestCase(1.0, true)]
        [TestCase(1.5, true)]
        [TestCase(1.5, false)]
        public void DisposingFreesEveryHandle(double rate, bool preservePitch)
        {
            byte[] file = Wave(Sine(440, 44100));
            int before = Bass.HandleCount;

            var bank = Load(audio, rate, preservePitch, Source(1, file), Source(2, file), Source(3, file), Source(4, file));

            // One sample each: the streams used to decode and to stretch are gone.
            Assert.That(Bass.HandleCount, Is.EqualTo(before + 4));
            int ringing = bank.Play(1);
            Assert.That(Bass.ChannelIsActive(ringing), Is.EqualTo(PlaybackState.Playing));

            bank.Dispose();

            Assert.That(Bass.HandleCount, Is.EqualTo(before));
            Assert.That(Bass.ChannelIsActive(ringing), Is.EqualTo(PlaybackState.Stopped));
            Assert.That(bank.Play(1), Is.Zero);
            Assert.That(bank.MemoryBytes, Is.Zero);
            Assert.That(bank.Dispose, Throws.Nothing);
            Assert.That(bank.StopAll, Throws.Nothing);
        }

        [Test]
        public void AFurtherPlayTakesOverTheVoiceThatPlayedLongest()
        {
            using var bank = Load(audio, Source(1, Wave(Sine(440, 44100 * 60))));
            var channels = new int[KeySoundBank.Voices];
            for (int i = 0; i < channels.Length; i++)
            {
                channels[i] = bank.Play(1);
                // Far enough apart that each voice has played a different time.
                Thread.Sleep(30);
            }
            Assert.That(channels, Is.Unique);
            Assert.That(channels.Select(Bass.ChannelIsActive), Is.All.EqualTo(PlaybackState.Playing));

            int extra = bank.Play(1);

            Assert.That(extra, Is.Not.Zero);
            Assert.That(Bass.ChannelIsActive(extra), Is.EqualTo(PlaybackState.Playing));
            Assert.That(Bass.ChannelIsActive(channels[0]), Is.EqualTo(PlaybackState.Stopped));
            Assert.That(channels.Skip(1).Select(Bass.ChannelIsActive), Is.All.EqualTo(PlaybackState.Playing));
        }

        [Test]
        public void PlaysAtTheGivenVolume()
        {
            using var bank = Load(audio, Source(1, Wave(Sine(440, 44100))));

            int channel = bank.Play(1, 0.25f);

            Assert.That(Bass.ChannelGetAttribute(channel, ChannelAttribute.Volume, out float volume), Is.True);
            Assert.That(volume, Is.EqualTo(0.25f));
            Assert.That(bank.Play(1, 0f), Is.Zero);
            Assert.That(bank.Play(1, float.NaN), Is.Zero);
            Assert.That(bank.Play(99), Is.Zero);
        }

        [Test]
        public void PlayingAllocatesNothing()
        {
            using var bank = Load(audio, Source(1, Wave(Sine(440, 44100))));
            for (int i = 0; i < 200; i++) bank.Play(1, 0.5f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) bank.Play(1, 0.5f);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.Zero);
        }

        [Test]
        public void StopAllSilencesEveryVoiceAndKeepsTheSounds()
        {
            byte[] file = Wave(Sine(440, 44100 * 3));
            using var bank = Load(audio, Source(1, file), Source(2, file));
            int first = bank.Play(1), second = bank.Play(2);

            bank.StopAll();

            Assert.That(Bass.ChannelIsActive(first), Is.EqualTo(PlaybackState.Stopped));
            Assert.That(Bass.ChannelIsActive(second), Is.EqualTo(PlaybackState.Stopped));
            Assert.That(Bass.ChannelIsActive(bank.Play(1)), Is.EqualTo(PlaybackState.Playing));
        }

        [TestCase(1.5)]
        [TestCase(0.75)]
        public void PitchFollowingSpeedPlaysTheSameSamplesFasterOrSlower(double rate)
        {
            short[] tone = Sine(441, 44100);

            using var bank = Load(audio, rate, false, Source(1, Wave(tone)));

            var (samples, frequency, _) = SampleOf(bank, 1);
            Assert.That(samples, Is.EqualTo(tone));
            Assert.That(frequency, Is.EqualTo((int)(44100 * rate)));
            Assert.That(CrossingFrequency(samples, frequency), Is.EqualTo(441 * rate).Within(1.0));
            Assert.That(bank.MemoryBytes, Is.EqualTo(44100 * 2));
        }

        [TestCase(1.5)]
        [TestCase(0.75)]
        public void KeptPitchStretchesEachSoundToItsNewLength(double rate)
        {
            short[] tone = Sine(441, 44100);

            using var bank = Load(audio, rate, true, Source(1, Wave(tone)));

            var (samples, frequency, _) = SampleOf(bank, 1);
            Assert.That(frequency, Is.EqualTo(44100));
            Assert.That(samples, Has.Length.EqualTo((int)Math.Round(44100 / rate)));
            Assert.That(CrossingFrequency(samples, frequency), Is.EqualTo(441).Within(441 * 0.02));
            // The tone fills the new length to its end.
            Assert.That(samples.Skip(samples.Length * 9 / 10).Max(), Is.GreaterThan(8000));
            // The unstretched form is kept for the mixer.
            Assert.That(bank.MemoryBytes, Is.EqualTo((samples.Length + tone.Length) * 2));
        }

        private sealed class RecordingProgress : IProgress<(int Done, int Total)>
        {
            public List<(int, int)> Seen { get; } = new();

            public void Report((int Done, int Total) value) => Seen.Add(value);
        }
    }
}
