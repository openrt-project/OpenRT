using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    [TestFixture]
    public class KeySoundMixerTests
    {
        private AudioManager audio = null!;

        [SetUp]
        public void SetUp() => audio = OpenAudio();

        [TearDown]
        public void TearDown() => audio.Dispose();

        [Test]
        public void OverlappingSoundsMatchASlowReferenceMix()
        {
            var random = new Random(7);
            // Sound i has i % 2 + 1 channels and its own length.
            var sounds = Enumerable.Range(0, 7)
                .Select(i => Enumerable.Range(0, (300 + i * 977) * (i % 2 + 1)).Select(_ => (short)random.Next(-6000, 6000)).ToArray())
                .ToArray();
            var sources = sounds.Select((samples, i) => Source(i, Wave(samples, channels: i % 2 + 1))).ToArray();
            var events = Enumerable.Range(0, 200)
                .Select(_ => new KeySoundEvent(random.NextDouble() * 500 - 20, random.Next(sounds.Length), (float)random.NextDouble()))
                .ToArray();
            using var bank = Load(audio, sources);

            var mix = Mix(bank, events, workers: 4);

            int length = events.Max(e => Frame(e.TimeMs) + sounds[e.SoundId].Length / (e.SoundId % 2 + 1));
            var sum = new double[length * 2];
            foreach (var e in events)
            {
                int channels = e.SoundId % 2 + 1;
                short[] samples = sounds[e.SoundId];
                for (int i = 0; i < samples.Length / channels; i++)
                {
                    int at = Frame(e.TimeMs) + i;
                    if (at < 0) continue;
                    sum[at * 2] += samples[i * channels] / 32768.0 * e.Volume;
                    sum[at * 2 + 1] += samples[i * channels + channels - 1] / 32768.0 * e.Volume;
                }
            }
            double gain = 1.0 / Math.Max(1.0, sum.Max(Math.Abs));
            short[] mixed = Samples(mix);

            Assert.That(mixed, Has.Length.EqualTo(sum.Length));
            Assert.That(mix.Gain, Is.EqualTo(gain).Within(1e-4));
            int furthest = Enumerable.Range(0, sum.Length)
                .Max(i => Math.Abs(mixed[i] - (int)Math.Clamp(Math.Round(sum[i] * gain * 32768.0), -32768, 32767)));
            Assert.That(furthest, Is.LessThanOrEqualTo(1));
            Assert.That(Mix(bank, events, workers: 1).Wave, Is.EqualTo(mix.Wave));
            Assert.That(Mix(bank, events, workers: 7).Wave, Is.EqualTo(mix.Wave));
        }

        [Test]
        public void ResamplesOtherRatesThroughEveryOriginalSample()
        {
            short[] tone = Sine(500, 11025, rate: 22050);
            using var bank = Load(audio, Source(1, Wave(tone, rate: 22050)));

            var mix = Mix(bank, new[] { new KeySoundEvent(0, 1) });

            short[] left = Samples(mix).Where((_, i) => i % 2 == 0).ToArray();
            Assert.That(left, Has.Length.EqualTo(22050));
            Assert.That(left.Where((_, i) => i % 2 == 0), Is.EqualTo(tone));
            Assert.That(CrossingFrequency(left, Rate), Is.EqualTo(500).Within(1.0));
            // Between two source samples the curve stays close to the tone itself.
            short[] exact = Sine(500, 22050);
            Assert.That(Enumerable.Range(2, 22000).Max(i => Math.Abs(left[i] - exact[i])), Is.LessThan(40));
        }

        [Test]
        public void APeakPastFullScaleScalesTheTrackAndTheBank()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(24576, 44100))));
            Assert.That(bank.Gain, Is.EqualTo(1f));

            var mix = Mix(bank, new[] { new KeySoundEvent(0, 1), new KeySoundEvent(500, 1) });

            short[] samples = Samples(mix);
            Assert.That(mix.Gain, Is.EqualTo(2f / 3f).Within(1e-6));
            Assert.That(samples[0], Is.EqualTo(16384).Within(1), "one sound alone is scaled with the rest");
            Assert.That(samples[30000 * 2], Is.EqualTo(32767), "the overlap reaches full scale without wrapping");
            Assert.That(bank.Gain, Is.EqualTo(mix.Gain));
            int channel = bank.Play(1, 0.6f);
            Bass.ChannelGetAttribute(channel, ChannelAttribute.Volume, out float volume);
            Assert.That(volume, Is.EqualTo(0.4f).Within(1e-6));
        }

        [Test]
        public void ATrackWithinFullScaleKeepsItsSamples()
        {
            short[] tone = Sine(440, 4000, amplitude: 1.0);
            using var bank = Load(audio, Source(1, Wave(tone)));

            var mix = Mix(bank, new[] { new KeySoundEvent(0, 1) });

            Assert.That(mix.Gain, Is.EqualTo(1f));
            Assert.That(Samples(mix).Where((_, i) => i % 2 == 0), Is.EqualTo(tone));
            Assert.That(Samples(mix).Where((_, i) => i % 2 == 1), Is.EqualTo(tone));
        }

        [Test]
        public void NoteSoundsSetTheLevelAndTheLengthWhetherOrNotTheyAreInTheTrack()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(24576, 4410))), Source(2, Wave(Constant(16384, 4410))));
            var background = new[] { new KeySoundEvent(0, 1) };
            var notes = new[] { new KeySoundEvent(0, 2), new KeySoundEvent(200, 2, 0.5f) };

            var without = Mix(bank, background, notes, includeNotes: false);
            var with = Mix(bank, background, notes, includeNotes: true);

            Assert.That(without.Gain, Is.EqualTo(0.8f).Within(1e-6));
            Assert.That(with.Gain, Is.EqualTo(without.Gain));
            Assert.That(bank.Gain, Is.EqualTo(without.Gain));
            Assert.That(without.LengthMs, Is.EqualTo(300).Within(1e-9));
            Assert.That(with.LengthMs, Is.EqualTo(without.LengthMs));
            Assert.That(Samples(without)[0], Is.EqualTo(19661).Within(1), "the background alone");
            Assert.That(Samples(with)[0], Is.EqualTo(32767).Within(1));
            Assert.That(Samples(without)[Frame(250) * 2], Is.Zero);
            Assert.That(Samples(with)[Frame(250) * 2], Is.EqualTo(6554).Within(1));
        }

        [Test]
        public void RunsToTheLastSoundOrToTheLengthAskedFor()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(1000, 4410))), Source(2, Wave(Constant(500, 44100))));
            // The last sound to start is not the last to end.
            var events = new[] { new KeySoundEvent(0, 2), new KeySoundEvent(500, 1) };

            var natural = Mix(bank, events);
            var longer = Mix(bank, events, lengthMs: 2000);
            var shorter = Mix(bank, events, lengthMs: 250);

            Assert.That(natural.LengthMs, Is.EqualTo(1000).Within(1e-9));
            Assert.That(Samples(natural), Has.Length.EqualTo(44100 * 2));
            Assert.That(longer.LengthMs, Is.EqualTo(2000).Within(1e-9));
            Assert.That(Samples(longer)[..(44100 * 2)], Is.EqualTo(Samples(natural)));
            Assert.That(Samples(longer)[(44100 * 2)..], Is.All.Zero);
            Assert.That(shorter.LengthMs, Is.EqualTo(250).Within(1e-9));
            Assert.That(Samples(shorter), Is.EqualTo(Samples(natural)[..(11025 * 2)]));
        }

        [Test]
        public void LeavesOutEventsWithoutASoundOrATime()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(1000, 441))), new KeySoundSource(2, () => null));

            var mix = Mix(bank,
                new[] { new KeySoundEvent(0, 1), new KeySoundEvent(5000, 2), new KeySoundEvent(9000, 3) },
                new[] { new KeySoundEvent(double.NaN, 1) },
                includeNotes: true);

            Assert.That(mix.MixedCount, Is.EqualTo(1));
            Assert.That(mix.SkippedCount, Is.EqualTo(3));
            Assert.That(mix.LengthMs, Is.EqualTo(10).Within(1e-9));
        }

        [Test]
        public void LeavesOutEventsPastTheEndOfTheLongestTrack()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(1000, 441))));

            var mix = Mix(bank, new[] { new KeySoundEvent(0, 1), new KeySoundEvent(1e12, 1), new KeySoundEvent(30 * 60 * 1000.0, 1) });

            Assert.That(mix.LengthMs, Is.EqualTo(10).Within(1e-9));
            Assert.That(mix.MixedCount, Is.EqualTo(1));
            Assert.That(mix.SkippedCount, Is.EqualTo(2));
        }

        [Test]
        public void AChartWithoutSoundsStillGivesATrack()
        {
            using var bank = Load(audio);

            var mix = Mix(bank, Array.Empty<KeySoundEvent>());

            Assert.That(Samples(mix), Is.EqualTo(new short[2]));
            using var track = audio.LoadTrack(mix.Wave);
            Assert.That(track, Is.Not.Null);
        }

        [Test]
        public void MixesTheLargestEventCountConvertingEachSoundOnce()
        {
            const int sounds = 509;
            const int entries = 77002;
            const int frames = 64;
            byte[] file = Wave(Constant(100, frames));
            using var bank = Load(audio, Enumerable.Range(0, sounds).Select(id => Source(id, file)).ToArray());
            var events = Enumerable.Range(0, entries).Select(i => new KeySoundEvent(i * 0.5, i % sounds)).ToArray();

            var mix = Mix(bank, events, workers: 4);

            Assert.That(mix.MixedCount, Is.EqualTo(entries));
            Assert.That(mix.SkippedCount, Is.Zero);
            Assert.That(mix.FramesAdded, Is.EqualTo((long)entries * frames));
            Assert.That(mix.SoundsConverted, Is.EqualTo(sounds));
        }

        [Test]
        public void CancellingHalfWayThroughTheEventsStopsTheMix()
        {
            using var bank = Load(audio, Source(1, Wave(Constant(100, 64))));
            using var cancel = new CancellationTokenSource();
            var events = new ActingList(20000, 10000, cancel.Cancel);

            var mix = KeySoundMixer.MixAsync(bank, events, cancellationToken: cancel.Token);

            Assert.That(() => mix.GetAwaiter().GetResult(), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(events.Reads, Is.LessThan(20000), "the mix read on after the cancel");
            Assert.That(bank.Gain, Is.EqualTo(1f));
        }

        [Test]
        public void ADisposedBankCannotBeMixed()
        {
            var bank = Load(audio, Source(1, Wave(Constant(100, 64))));
            bank.Dispose();

            Assert.That(() => Mix(bank, new[] { new KeySoundEvent(0, 1) }), Throws.InstanceOf<ObjectDisposedException>());
        }

        [Test]
        public void ABankDisposedDuringAMixEndsIt()
        {
            var bank = Load(audio, Source(1, Wave(Constant(100, 64))));
            var events = new ActingList(20000, 10000, bank.Dispose);

            var mix = KeySoundMixer.MixAsync(bank, events);

            Assert.That(() => mix.GetAwaiter().GetResult(), Throws.InstanceOf<ObjectDisposedException>());
        }

        internal static KeySoundMix Mix(
            KeySoundBank bank,
            KeySoundEvent[] background,
            KeySoundEvent[]? notes = null,
            bool includeNotes = false,
            double? lengthMs = null,
            int workers = 0) =>
            KeySoundMixer.MixAsync(bank, background, notes, includeNotes, lengthMs, workers: workers).GetAwaiter().GetResult();

        /// <summary>The samples of a mixed track, interleaved stereo, after the 44 bytes of its WAV header.</summary>
        private static short[] Samples(KeySoundMix mix)
        {
            var samples = new short[(mix.Wave.Length - 44) / sizeof(short)];
            Buffer.BlockCopy(mix.Wave, 44, samples, 0, samples.Length * sizeof(short));
            return samples;
        }

        private static int Frame(double timeMs) => (int)Math.Round(timeMs * 44.1);

        /// <summary>A list of events that does something when the reader reaches a given one.</summary>
        private sealed class ActingList : IReadOnlyList<KeySoundEvent>
        {
            private readonly int actAt;
            private readonly Action act;

            public ActingList(int count, int actAt, Action act)
            {
                Count = count;
                this.actAt = actAt;
                this.act = act;
            }

            public int Count { get; }
            public int Reads { get; private set; }

            public KeySoundEvent this[int index]
            {
                get
                {
                    Reads++;
                    if (index == actAt) act();
                    return new KeySoundEvent(index, 1);
                }
            }

            public IEnumerator<KeySoundEvent> GetEnumerator() => Enumerable.Range(0, Count).Select(i => this[i]).GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
