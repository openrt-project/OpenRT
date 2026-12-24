using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Threading;
using ManagedBass;
using ManagedBass.Fx;

namespace OpenRT.Audio
{
    /// <summary>16-bit PCM in memory, one or two channels, interleaved.</summary>
    internal readonly record struct Pcm(short[] Samples, int Channels, int Rate)
    {
        public int Frames => Samples.Length / Channels;
    }

    /// <summary>Decoding, stretching and wrapping PCM with BASS. No call here plays anything; every call is thread-safe.</summary>
    /// <remarks>
    /// A stream over a file in memory is opened with a pointer to the pinned bytes, never with ManagedBass's <c>byte[]</c>
    /// overload. That overload unpins from a free callback of the stream. BASS calls such callbacks newest first, and the newest
    /// is ManagedBass's own, which drops the only reference to the one that unpins: a garbage collection between the two
    /// makes BASS call a collected delegate, which throws or ends the process.
    /// </remarks>
    internal static class PcmAudio
    {
        /// <summary>The size of the header <see cref="NewWave"/> writes before the samples.</summary>
        public const int WaveHeaderBytes = 44;

        private const int ChunkSamples = 16384;
        private const int StretchPaddingMs = 500;

        // The rate stands in the file's header, so a limit in seconds alone would not bound memory.
        private const int MaxRate = 192000;

        /// <summary>
        /// The most samples one sound keeps: ten minutes of 48 kHz stereo, 115 MB. Several workers decode at once before a bank
        /// can count what they made.
        /// </summary>
        public const int MaxSamples = 600 * 48000 * 2;

        // A length is only a claim until the audio is decoded, so the buffer grows with what really comes.
        private const int MaxFirstSamples = 1 << 21;

        /// <summary>
        /// Decodes an audio file held in memory, or returns null when BASS cannot read it, it holds no audio, or its rate is
        /// above 192 kHz. Channels beyond the second are dropped, and audio beyond <paramref name="maxSeconds"/> or
        /// <see cref="MaxSamples"/> is cut off.
        /// </summary>
        public static Pcm? TryDecode(byte[] file, double maxSeconds, CancellationToken cancellationToken)
        {
            if (file.Length == 0) return null;
            // Disposed after the stream is freed, so BASS never reads unpinned bytes.
            using var pin = new GCPin(file);
            // Decoding as float gives the same scale whatever resolution the file stores.
            int stream = Bass.CreateStream(pin.Pointer, 0, file.Length, BassFlags.Decode | BassFlags.Float | BassFlags.Prescan);
            if (stream == 0) return null;

            float[] chunk = ArrayPool<float>.Shared.Rent(ChunkSamples);
            try
            {
                if (!Bass.ChannelGetInfo(stream, out var info) || info.Channels < 1 || info.Frequency is < 1 or > MaxRate) return null;

                int sourceChannels = info.Channels;
                int channels = Math.Min(sourceChannels, 2);
                long limit = Math.Min((long)(maxSeconds * info.Frequency) * channels, MaxSamples);
                long estimate = Bass.ChannelGetLength(stream) / sizeof(float) / sourceChannels * channels;
                short[] samples = new short[Math.Clamp(estimate, channels, Math.Min(limit, MaxFirstSamples))];
                int count = 0;
                // Whole frames only, so that a chunk never splits one.
                int chunkBytes = ChunkSamples / sourceChannels * sourceChannels * sizeof(float);

                while (count < limit)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int bytes = Bass.ChannelGetData(stream, chunk, chunkBytes);
                    if (bytes <= 0) break;

                    int frames = bytes / sizeof(float) / sourceChannels;
                    int added = (int)Math.Min(frames * (long)channels, limit - count);
                    if (count + added > samples.Length)
                        Array.Resize(ref samples, (int)Math.Min(limit, Math.Max(count + added, samples.Length * 2L)));

                    for (int i = 0; i < added; i++)
                        samples[count + i] = ToShort(chunk[i / channels * sourceChannels + i % channels]);
                    count += added;
                }

                if (count == 0) return null;
                if (count != samples.Length) Array.Resize(ref samples, count);
                return new Pcm(samples, channels, info.Frequency);
            }
            finally
            {
                ArrayPool<float>.Shared.Return(chunk);
                Bass.StreamFree(stream);
            }
        }

        /// <summary>The length of a sound of <paramref name="frames"/> once stretched to <paramref name="rate"/> times its speed.</summary>
        public static int StretchedFrames(int frames, double rate) => Math.Max(1, (int)Math.Round(frames / rate));

        /// <summary>
        /// The sound at <paramref name="rate"/> times its speed with its pitch kept, made by the tempo processor the music uses,
        /// so a stretched sound and a track at the same speed are processed alike. Returns null when BASS cannot do it.
        /// </summary>
        public static Pcm? TryStretch(Pcm sound, double rate, CancellationToken cancellationToken)
        {
            int frames = StretchedFrames(sound.Frames, rate);
            // The processor works on windows of tens of milliseconds and would lose the end of a sound without silence after it.
            int padded = sound.Frames + sound.Rate * StretchPaddingMs / 1000;
            byte[] wave = NewWave(padded, sound.Channels, sound.Rate);
            sound.Samples.CopyTo(WaveData(wave));

            using var pin = new GCPin(wave);
            int source = Bass.CreateStream(pin.Pointer, 0, wave.Length, BassFlags.Decode);
            if (source == 0) return null;
            int tempo = BassFx.TempoCreate(source, BassFlags.Decode | BassFlags.FxFreeSource);
            if (tempo == 0)
            {
                Bass.StreamFree(source);
                return null;
            }

            short[] chunk = ArrayPool<short>.Shared.Rent(ChunkSamples);
            try
            {
                if (!Bass.ChannelSetAttribute(tempo, ChannelAttribute.Tempo, (float)((rate - 1.0) * 100.0))) return null;

                short[] samples = new short[checked(frames * sound.Channels)];
                int count = 0;
                while (count < samples.Length)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int wanted = Math.Min(ChunkSamples, samples.Length - count);
                    int bytes = Bass.ChannelGetData(tempo, chunk, wanted * sizeof(short));
                    if (bytes <= 0) break;
                    int read = Math.Min(bytes / sizeof(short), wanted);
                    Array.Copy(chunk, 0, samples, count, read);
                    count += read;
                }

                return new Pcm(samples, sound.Channels, sound.Rate);
            }
            finally
            {
                ArrayPool<short>.Shared.Return(chunk);
                Bass.StreamFree(tempo);
            }
        }

        /// <summary>A WAV file of silent 16-bit PCM in memory; write the samples through <see cref="WaveData"/>.</summary>
        public static byte[] NewWave(int frames, int channels, int rate)
        {
            int dataBytes = checked(frames * channels * sizeof(short));
            byte[] wave = new byte[checked(WaveHeaderBytes + dataBytes)];
            Span<byte> header = wave;
            "RIFF"u8.CopyTo(header);
            BinaryPrimitives.WriteInt32LittleEndian(header[4..], WaveHeaderBytes - 8 + dataBytes);
            "WAVEfmt "u8.CopyTo(header[8..]);
            BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
            BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
            BinaryPrimitives.WriteInt16LittleEndian(header[22..], (short)channels);
            BinaryPrimitives.WriteInt32LittleEndian(header[24..], rate);
            BinaryPrimitives.WriteInt32LittleEndian(header[28..], rate * channels * sizeof(short));
            BinaryPrimitives.WriteInt16LittleEndian(header[32..], (short)(channels * sizeof(short)));
            BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
            "data"u8.CopyTo(header[36..]);
            BinaryPrimitives.WriteInt32LittleEndian(header[40..], dataBytes);
            return wave;
        }

        /// <summary>The samples of a WAV made by <see cref="NewWave"/>, in the little-endian order every supported platform uses.</summary>
        public static Span<short> WaveData(byte[] wave) => MemoryMarshal.Cast<byte, short>(wave.AsSpan(WaveHeaderBytes));

        /// <summary>A float sample, where 1.0 is full scale, as 16-bit PCM; a 16-bit source comes back unchanged.</summary>
        public static short ToShort(float sample) => (short)Math.Clamp(MathF.Round(sample * 32768f), -32768f, 32767f);
    }
}
