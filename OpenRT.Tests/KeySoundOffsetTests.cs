using System;
using System.Collections.Generic;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using static OpenRT.Tests.KeySoundMixerTests;
using static OpenRT.Tests.KeySoundTestKit;

namespace OpenRT.Tests
{
    /// <summary>
    /// A note sound and the mixed track must put the same sound at the same moment. Both are rendered into memory through BASS
    /// decoding streams: the note from the sample a key press plays, the track through the stream that plays it. This covers
    /// decoding, mixing and stretching. It does not cover the delay of an output device.
    /// </summary>
    [TestFixture]
    public class KeySoundOffsetTests
    {
        private const int SilentFrames = 441;
        private const double EventMs = 1000.0;

        private AudioManager audio = null!;

        [SetUp]
        public void SetUp() => audio = OpenAudio();

        [TearDown]
        public void TearDown() => audio.Dispose();

        // With the pitch following the speed both play their samples unchanged, faster. The tempo stream of the track, even at
        // no change of tempo, puts a sound one sample frame late, and its filter leaves a ripple some 80 dB down before it,
        // which the threshold of -50 dB passes over.
        [TestCase(1.0, true)]
        [TestCase(1.5, false)]
        [TestCase(0.75, false)]
        public void ANoteSoundAndTheTrackAgreeToOneSampleFrame(double rate, bool preservePitch)
        {
            var (noteMs, trackMs) = Onsets(rate, preservePitch, threshold: 100);

            Assert.That(noteMs, Is.EqualTo(SilentFrames * 1000.0 / Rate / rate).Within(0.001));
            Assert.That(trackMs - EventMs / rate, Is.EqualTo(noteMs).Within(1.1 * 1000.0 / Rate / rate));
        }

        // The tempo processor cuts audio into windows and lays them down again, which moves a sound by up to some 25 ms in a
        // long track at these speeds. The start of a lone sound lies in its first window and stays nearly in place.
        [TestCase(1.5)]
        [TestCase(0.75)]
        public void WithKeptPitchANoteSoundAndTheTrackAgreeWithinTheStretching(double rate)
        {
            var (noteMs, trackMs) = Onsets(rate, true, threshold: 2000);

            Assert.That(noteMs, Is.EqualTo(SilentFrames * 1000.0 / Rate / rate).Within(5.0));
            Assert.That(trackMs - EventMs / rate, Is.EqualTo(noteMs).Within(30.0));
        }

        [Test]
        public void TheMixedTrackPlaysPausesSeeksAndChangesSpeedLikeAMusicFile()
        {
            using var bank = Load(audio, Source(1, Wave(Sine(440, 44100 * 2))));
            var mix = Mix(bank, new[] { new KeySoundEvent(0, 1) });
            int before = Bass.HandleCount;
            var track = audio.LoadTrack(mix.Wave)!;
            try
            {
                Assert.That(track.Length, Is.EqualTo(2000).Within(1.0));
                Assert.That(track.MixGain, Is.EqualTo(audio.GetEffectiveMusicVolume()));

                track.Play();
                Assert.That(track.IsPlaying, Is.True);
                // Waits for the position rather than for a time, which a busy machine would stretch.
                Assert.That(() => track.CurrentTime, Is.GreaterThan(50).After(10_000, 10));

                track.Pause();
                Assert.That(track.IsPlaying, Is.False);

                track.CurrentTime = 1200;
                Assert.That(track.CurrentTime, Is.EqualTo(1200).Within(1.0));

                track.SetRate(1.5, preservePitch: true);
                Assert.That(Bass.ChannelGetAttribute(track.ChannelHandle, ChannelAttribute.Tempo, out float tempo), Is.True);
                Assert.That(tempo, Is.EqualTo(50f));
                track.SetRate(1.5, preservePitch: false);
                Bass.ChannelGetAttribute(track.ChannelHandle, ChannelAttribute.Frequency, out float frequency);
                Assert.That(frequency, Is.EqualTo(66150f));
            }
            finally
            {
                track.Dispose();
            }
            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        [Test]
        public void BytesThatAreNoAudioGiveNoTrackAndLeaveNoHandle()
        {
            int before = Bass.HandleCount;

            Assert.That(audio.LoadTrack("this is not audio at all"u8.ToArray()), Is.Null);

            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        [Test]
        public void AFailedTrackKeepsTheReasonBassGave()
        {
            byte[] stereo = Wave(Sine(440, 100), channels: 2);
            int before = Bass.HandleCount;

            // A 3D stream needs a mono source and a device opened for 3D, so the tempo stream cannot be made.
            using AudioTrack? made = AudioManager.OpenMemoryTrack(stereo, BassFlags.Bass3D, out Errors error);

            Assert.That(made, Is.Null);
            Assert.That(error, Is.Not.EqualTo(Errors.OK));
            Assert.That(Bass.HandleCount, Is.EqualTo(before));
        }

        /// <summary>
        /// The first sound of a note, in real milliseconds from the press, and of the same note placed at
        /// <see cref="EventMs"/> in the track, in real milliseconds from its start.
        /// </summary>
        private (double NoteMs, double TrackMs) Onsets(double rate, bool preservePitch, int threshold)
        {
            using var bank = Load(audio, rate, preservePitch, Source(1, Wave(Click(SilentFrames, 4410))));
            var mix = Mix(bank, new[] { new KeySoundEvent(EventMs, 1) });

            int note = Bass.SampleGetChannel(bank.SampleHandle(1), BassFlags.SampleChannelStream | BassFlags.Decode);
            Assert.That(note, Is.Not.Zero, $"SampleGetChannel: {Bass.LastError}");
            using AudioTrack? music = AudioManager.OpenMemoryTrack(mix.Wave, BassFlags.Decode, out Errors error);
            Assert.That(music, Is.Not.Null, $"OpenMemoryTrack: {error}");
            int track = music!.ChannelHandle;
            // What SetRate does to the playing track; a decoding stream ignores a change of its frequency, so the other pitch
            // mode shows only in the time its samples take.
            if (preservePitch && rate != 1.0) Bass.ChannelSetAttribute(track, ChannelAttribute.Tempo, (float)((rate - 1.0) * 100.0));

            try
            {
                Assert.That(Bass.ChannelGetInfo(note, out var noteInfo), Is.True);
                double noteRate = noteInfo.Frequency;
                double trackRate = Rate * (preservePitch ? 1.0 : rate);
                return (Onset(note, noteInfo.Channels, threshold) * 1000.0 / noteRate, Onset(track, 2, threshold) * 1000.0 / trackRate);
            }
            finally
            {
                Bass.StreamFree(note);
            }
        }

        /// <summary>The frame of the first sample louder than <paramref name="threshold"/>.</summary>
        private static int Onset(int decodingStream, int channels, int threshold)
        {
            var samples = new List<short>();
            var chunk = new short[8192];
            int bytes;
            while ((bytes = Bass.ChannelGetData(decodingStream, chunk, chunk.Length * sizeof(short))) > 0)
                samples.AddRange(new ArraySegment<short>(chunk, 0, bytes / sizeof(short)));

            int first = samples.FindIndex(sample => Math.Abs((int)sample) > threshold);
            Assert.That(first, Is.GreaterThanOrEqualTo(0), "the stream is silent");
            return first / channels;
        }
    }
}
