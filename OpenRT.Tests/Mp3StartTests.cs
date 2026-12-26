using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;

namespace OpenRT.Tests
{
    /// <summary>
    /// Where the sound of an MP3 lies once decoded, which charts are timed against. The files are made up: silent frames with
    /// one sounding frame, so that its place is known to the sample.
    /// </summary>
    [TestFixture]
    public class Mp3StartTests
    {
        private const int FrameBytes = 417;
        private const int FrameSamples = 1152;
        private const int SoundingFrame = 4;
        private const int Frames = 20;

        // A decoder gives no sound of a frame before that frame's own first sample.
        private const int SoundingFrom = SoundingFrame * FrameSamples;

        // What a LAME header states here, and the decoder's own delay that goes with it.
        private const int LameDelay = 576;
        private const int DecoderDelay = 529;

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

        [TestCase(null, false, TestName = "an MP3 without a header starts with the sound as encoded")]
        [TestCase("Xing", false, TestName = "a Xing header without a delay takes nothing off")]
        [TestCase("Info", false, TestName = "an Info header without a delay takes nothing off")]
        [TestCase(null, true, TestName = "an iTunSMPB tag takes nothing off")]
        public void AFileThatStatesNoEncoderDelayKeepsItsStart(string? header, bool itunes)
        {
            byte[] file = Mp3(header, lame: false, itunes);

            Assert.That(SoundStart(file), Is.InRange(SoundingFrom, SoundingFrom + FrameSamples - 1), "a key sound");
            Assert.That(TrackSoundStart(file), Is.InRange(SoundingFrom, SoundingFrom + FrameSamples - 1), "a song");
        }

        [TestCase("Xing")]
        [TestCase("Info")]
        public void ALameHeadersDelayIsTakenOff(string header)
        {
            byte[] plain = Mp3(null, lame: false, itunes: false);
            byte[] lame = Mp3(header, lame: true, itunes: false);

            Assert.That(SoundStart(plain) - SoundStart(lame), Is.EqualTo(LameDelay + DecoderDelay).Within(2), "a key sound");
            Assert.That(TrackSoundStart(plain) - TrackSoundStart(lame), Is.EqualTo(LameDelay + DecoderDelay).Within(2), "a song");
        }

        // FFmpeg writes its own name where LAME writes its name, and the delay in the same place.
        [Test]
        public void TheDelayInAHeaderFFmpegWroteIsTakenOff()
        {
            byte[] plain = Mp3(null, lame: false, itunes: false);
            byte[] ffmpeg = Mp3("Info", lame: true, itunes: false, encoder: "Lavc57.10");

            Assert.That(SoundStart(plain) - SoundStart(ffmpeg), Is.EqualTo(LameDelay + DecoderDelay).Within(2), "a key sound");
            Assert.That(TrackSoundStart(plain) - TrackSoundStart(ffmpeg), Is.EqualTo(LameDelay + DecoderDelay).Within(2), "a song");
        }

        // The first sample of a key sound that reaches a twentieth of its loudest.
        private static int SoundStart(byte[] file)
        {
            Pcm sound = PcmAudio.TryDecode(file, 60, CancellationToken.None)!.Value;
            var samples = new float[sound.Frames];
            for (int i = 0; i < samples.Length; i++) samples[i] = sound.Samples[i * sound.Channels];
            return Onset(samples);
        }

        // The same for a stream read from a file, as a song is.
        private static int TrackSoundStart(byte[] file)
        {
            int stream = AudioManager.OpenStream(new MemoryStream(file), BassFlags.Decode | BassFlags.Prescan | BassFlags.Float);
            Assert.That(stream, Is.Not.Zero, () => Bass.LastError.ToString());
            var samples = new List<float>();
            var chunk = new float[4096];
            int bytes;
            while ((bytes = Bass.ChannelGetData(stream, chunk, chunk.Length * sizeof(float))) > 0)
                samples.AddRange(chunk.AsSpan(0, bytes / sizeof(float)));
            Bass.StreamFree(stream);
            return Onset(samples.ToArray());
        }

        private static int Onset(float[] samples)
        {
            float peak = 0;
            foreach (float sample in samples) peak = Math.Max(peak, Math.Abs(sample));
            Assert.That(peak, Is.GreaterThan(0.1f), "the file holds a sound");
            return Array.FindIndex(samples, sample => Math.Abs(sample) >= peak / 20);
        }

        private static byte[] Mp3(string? header, bool lame, bool itunes, string encoder = "LAME3.100")
        {
            var file = new List<byte>();
            if (itunes) file.AddRange(ITunSmpb());
            if (header != null) file.AddRange(Header(header, lame, encoder));
            for (int i = 0; i < Frames; i++) file.AddRange(Frame(i == SoundingFrame));
            return file.ToArray();
        }

        // One MPEG-1 layer III frame, mono, 128 kbit/s at 44.1 kHz (ISO/IEC 11172-3): silent, or with 200 spectral lines of
        // the value 1 in its first granule, whose Huffman codes and signs in table 1 are all zero bits.
        private static byte[] Frame(bool sounding)
        {
            var frame = new byte[FrameBytes];
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0xC0]).CopyTo(frame);
            if (!sounding) return frame;

            int bit = 32;
            void Put(int value, int bits)
            {
                for (int i = bits - 1; i >= 0; i--, bit++)
                    if (((value >> i) & 1) != 0) frame[bit / 8] |= (byte)(0x80 >> (bit % 8));
            }

            Put(0, 9 + 5 + 4); // main_data_begin, private_bits, scfsi
            Put(500, 12); // part2_3_length
            Put(100, 9); // big_values
            Put(180, 8); // global_gain
            Put(0, 5); // scalefac_compress, window_switching_flag
            Put(1, 5);
            Put(1, 5);
            Put(1, 5); // table_select
            Put(15, 4);
            Put(7, 3); // region counts
            return frame;
        }

        // The silent frame some encoders put first, with a Xing or Info tag and, for LAME, its delay and padding
        // (http://gabriel.mp3-tech.org/mp3infotag.html).
        private static byte[] Header(string tag, bool lame, string encoder)
        {
            byte[] frame = Frame(sounding: false);
            const int at = 21; // after the frame header and the side information of a mono frame
            Encoding.ASCII.GetBytes(tag).CopyTo(frame, at);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 4), 0x0F); // frames, bytes, contents, quality follow
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 8), Frames);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 12), (Frames + 1) * FrameBytes);
            for (int i = 0; i < 100; i++) frame[at + 16 + i] = (byte)(i * 255 / 100);
            if (!lame) return frame;

            const int extension = at + 120;
            const int padding = 1000;
            Encoding.ASCII.GetBytes(encoder).CopyTo(frame, extension);
            frame[extension + 21] = LameDelay >> 4;
            frame[extension + 22] = (LameDelay & 15) << 4 | padding >> 8;
            frame[extension + 23] = unchecked((byte)padding);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(extension + 28), (Frames + 1) * FrameBytes);
            int crc = 0;
            for (int i = 0; i < extension + 34; i++)
            {
                crc ^= frame[i];
                for (int b = 0; b < 8; b++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xA001 : crc >> 1;
            }
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(extension + 34), (ushort)crc);
            return frame;
        }

        // An ID3v2.3 tag with the comment iTunes writes, stating 2112 samples of delay.
        private static byte[] ITunSmpb()
        {
            byte[] body = Encoding.ASCII.GetBytes(
                "\0engiTunSMPB\0 00000000 00000840 000001CA 0000000000004000 00000000 00000000 00000000 00000000 00000000 00000000 00000000 00000000");
            var tag = new byte[20 + body.Length];
            "ID3"u8.CopyTo(tag);
            tag[3] = 3;
            int size = tag.Length - 10;
            tag[8] = (byte)(size >> 7);
            tag[9] = (byte)(size & 127);
            "COMM"u8.CopyTo(tag.AsSpan(10));
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(14), body.Length);
            body.CopyTo(tag, 20);
            return tag;
        }
    }
}
