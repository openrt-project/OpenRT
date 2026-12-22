using System;
using System.IO;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>Synthetic sounds and the ways the key sound tests read audio back.</summary>
    internal static class KeySoundTestKit
    {
        public const int Rate = 44100;

        public static AudioManager OpenAudio()
        {
            var audio = new AudioManager();
            if (!audio.IsInitialized) Assert.Ignore("BASS is not available in this test environment");
            return audio;
        }

        public static KeySoundSource Source(int id, byte[] file) => new(id, () => file);

        public static KeySoundBank Load(AudioManager audio, params KeySoundSource[] sources) => Load(audio, 1.0, true, sources);

        public static KeySoundBank Load(AudioManager audio, double rate, bool preservePitch, params KeySoundSource[] sources) =>
            KeySoundBank.LoadAsync(audio, sources, rate, preservePitch).GetAwaiter().GetResult()!;

        /// <summary>
        /// A WAV file of <paramref name="samples"/>, given as 16-bit values and stored as 8, 16 or 24-bit PCM, or as 32-bit
        /// float.
        /// </summary>
        public static byte[] Wave(short[] samples, int channels = 1, int rate = Rate, int bits = 16)
        {
            var file = new MemoryStream();
            using (var writer = new BinaryWriter(file))
            {
                int dataBytes = samples.Length * bits / 8;
                writer.Write("RIFF"u8.ToArray());
                writer.Write(36 + dataBytes);
                writer.Write("WAVEfmt "u8.ToArray());
                writer.Write(16);
                writer.Write((short)(bits == 32 ? 3 : 1));
                writer.Write((short)channels);
                writer.Write(rate);
                writer.Write(rate * channels * bits / 8);
                writer.Write((short)(channels * bits / 8));
                writer.Write((short)bits);
                writer.Write("data"u8.ToArray());
                writer.Write(dataBytes);
                foreach (short sample in samples)
                {
                    switch (bits)
                    {
                        case 8:
                            writer.Write((byte)((sample >> 8) + 128));
                            break;
                        case 16:
                            writer.Write(sample);
                            break;
                        case 24:
                            writer.Write((byte)0);
                            writer.Write(sample);
                            break;
                        case 32:
                            writer.Write(sample / 32768f);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException(nameof(bits), bits, "no such WAV format");
                    }
                }
            }
            return file.ToArray();
        }

        public static short[] Sine(double hertz, int frames, int rate = Rate, double amplitude = 0.5)
        {
            var samples = new short[frames];
            for (int i = 0; i < frames; i++)
                samples[i] = (short)Math.Round(Math.Sin(2 * Math.PI * hertz * i / rate) * amplitude * 32767);
            return samples;
        }

        public static short[] Constant(short value, int frames)
        {
            var samples = new short[frames];
            Array.Fill(samples, value);
            return samples;
        }

        /// <summary>Silence, then a burst that starts at full swing, so its first sample is unambiguous.</summary>
        public static short[] Click(int silentFrames, int burstFrames)
        {
            var samples = new short[silentFrames + burstFrames];
            for (int i = 0; i < burstFrames; i++)
                samples[silentFrames + i] = (short)Math.Round(Math.Cos(2 * Math.PI * 1000 * i / Rate) * 26000);
            return samples;
        }

        /// <summary>What the BASS sample of a bank's sound holds.</summary>
        public static (short[] Samples, int Frequency, int Channels) SampleOf(KeySoundBank bank, int id)
        {
            int sample = bank.SampleHandle(id);
            var info = Bass.SampleGetInfo(sample);
            var samples = new short[info.Length / sizeof(short)];
            Assert.That(Bass.SampleGetData(sample, samples), Is.True, $"SampleGetData: {Bass.LastError}");
            return (samples, info.Frequency, info.Channels);
        }

        /// <summary>The frequency of a tone, from the upward zero crossings of its middle four fifths.</summary>
        public static double CrossingFrequency(short[] mono, int sampleRate)
        {
            int first = -1, last = -1, crossings = 0;
            for (int i = mono.Length / 10 + 1; i < mono.Length * 9 / 10; i++)
            {
                if (mono[i - 1] >= 0 || mono[i] < 0) continue;
                if (first < 0) first = i;
                else crossings++;
                last = i;
            }
            Assert.That(crossings, Is.GreaterThan(0), "the tone never crosses zero");
            return crossings * (double)sampleRate / (last - first);
        }
    }
}
