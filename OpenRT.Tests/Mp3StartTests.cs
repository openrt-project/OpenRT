using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using ManagedBass;
using NUnit.Framework;
using OpenRT.Audio;
using OpenRT.Formats;

namespace OpenRT.Tests
{
    /// <summary>
    /// Where the sound of an MP3 lies once decoded, which charts are timed against, as the game decodes it and as it does for
    /// a StepMania chart. The files are made up: silent frames with one sounding frame, so that its place is known to the
    /// sample.
    /// </summary>
    [TestFixture]
    public class Mp3StartTests
    {
        private const int FrameBytes = 417;
        internal const int FrameSamples = 1152;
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

        // StepMania's and Etterna's reader takes no delay off, plays the frame of an Info or a VBRI tag as silence, and leaves
        // out the one of a Xing tag unless that frame has a checksum. The places are those its own reader gives.
        [TestCase(null, false, false, 0, TestName = "for StepMania an MP3 without a header starts as it is")]
        [TestCase("Xing", false, false, 0, TestName = "for StepMania a Xing frame is not played")]
        [TestCase("Xing", true, false, 0, TestName = "for StepMania a Xing header's delay is not taken off")]
        [TestCase("Info", false, false, FrameSamples, TestName = "for StepMania an Info frame is played")]
        [TestCase("Info", true, false, FrameSamples, TestName = "for StepMania an Info header's delay is not taken off")]
        [TestCase("Xing", true, true, FrameSamples, TestName = "for StepMania a Xing frame with a checksum is played")]
        [TestCase("Info", true, true, FrameSamples, TestName = "for StepMania an Info frame with a checksum is played")]
        [TestCase("VBRI", false, false, FrameSamples, TestName = "for StepMania a VBRI frame is played")]
        public void AStepManiaSongStartsWhereItsGameHasIt(string? header, bool lame, bool checksum, int later)
        {
            int plain = TrackSoundStart(Mp3(null, lame: false, itunes: false));

            byte[] file = Mp3(header, lame, itunes: false, checksum);

            Assert.That(StepManiaSoundStart(file, from: 0), Is.EqualTo(plain + later).Within(2), "from the start");
            Assert.That(StepManiaSoundStart(file, from: SoundingFrom - FrameSamples), Is.EqualTo(plain + later).Within(2), "after a seek");
        }

        // A cover picture can hold bytes that look like the start of a frame, ahead of the real one.
        [Test]
        public void ForStepManiaTheHeaderIsFoundBehindACoverPicture()
        {
            var picture = new byte[80_000];
            for (int i = 0; i < picture.Length; i += 4) Frame(sounding: false).AsSpan(0, 4).CopyTo(picture.AsSpan(i));
            var file = new List<byte>(Id3("APIC", picture));
            file.AddRange(Mp3("Info", lame: true, itunes: false));

            int plain = TrackSoundStart(Mp3(null, lame: false, itunes: false));

            Assert.That(StepManiaSoundStart(file.ToArray(), from: 0), Is.EqualTo(plain + FrameSamples).Within(2));
        }

        // Each layout of a frame keeps the tag at another place: MPEG-1, 2 and 2.5, in stereo and in mono.
        [TestCase(0xFB, 0x90, 0x00, 417, 36, TestName = "the Info tag of an MPEG-1 stereo frame is found")]
        [TestCase(0xF3, 0x80, 0x00, 208, 21, TestName = "the Info tag of an MPEG-2 stereo frame is found")]
        [TestCase(0xF3, 0x80, 0xC0, 208, 13, TestName = "the Info tag of an MPEG-2 mono frame is found")]
        [TestCase(0xE3, 0x80, 0xC0, 417, 13, TestName = "the Info tag of an MPEG-2.5 mono frame is found")]
        public void TheHeaderTagIsFoundInEveryFrameLayout(int second, int third, int fourth, int size, int tag)
        {
            var frame = new byte[size];
            ((ReadOnlySpan<byte>)[0xFF, (byte)second, (byte)third, (byte)fourth]).CopyTo(frame);
            var file = new byte[size * 2];
            frame.CopyTo(file, 0);
            frame.CopyTo(file, size);
            "Info"u8.CopyTo(file.AsSpan(tag));
            byte[] expected = (byte[])file.Clone();
            expected.AsSpan(tag, 4).Clear();

            using var read = StepManiaMp3.Read(new MemoryStream(file));

            Assert.That(ReadAll(read), Is.EqualTo(expected));
        }

        [TestCase("OggS\0\0 made up", TestName = "an OGG file is read as it is")]
        [TestCase("RIFF\0\0\0\0WAVE made up", TestName = "a WAV file is read as it is")]
        [TestCase("fLaC made up", TestName = "a FLAC file is read as it is")]
        [TestCase("ID3", TestName = "a cut off tag is read as it is")]
        [TestCase("", TestName = "an empty file is read as it is")]
        public void WhatIsNoMp3IsNotChanged(string content)
        {
            var file = new MemoryStream(Encoding.ASCII.GetBytes(content));

            Assert.That(StepManiaMp3.Read(file), Is.SameAs(file));
            Assert.That(file.Position, Is.Zero);
        }

        [Test]
        public void AnMp3WithoutAHeaderTagIsNotChanged()
        {
            var file = new MemoryStream(Mp3(null, lame: false, itunes: true));

            Assert.That(StepManiaMp3.Read(file), Is.SameAs(file));
            Assert.That(file.Position, Is.Zero);
        }

        [Test]
        public void AFileThatCannotBeReadIsLeftToBass()
        {
            var file = new UnreadableStream();

            Assert.That(StepManiaMp3.Read(file), Is.SameAs(file));
        }

        private sealed class UnreadableStream : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) => throw new IOException("made up");
            public override int Read(Span<byte> buffer) => throw new IOException("made up");
        }

        private static byte[] ReadAll(Stream file)
        {
            var copy = new MemoryStream();
            file.CopyTo(copy);
            return copy.ToArray();
        }

        // Where the sound lies in a song of a StepMania chart, opened from a file as the game opens it, read from a sample on.
        private static int StepManiaSoundStart(byte[] file, int from)
        {
            string path = Path.Combine(Path.GetTempPath(), "openrt-mp3-" + Guid.NewGuid().ToString("N") + ".mp3");
            File.WriteAllBytes(path, file);
            try
            {
                int stream = AudioManager.OpenFileStream(path, BassFlags.Decode | BassFlags.Prescan | BassFlags.Float, AudioReader.StepMania);
                Assert.That(stream, Is.Not.Zero, () => Bass.LastError.ToString());
                if (from > 0) Assert.That(Bass.ChannelSetPosition(stream, from * sizeof(float)), Is.True, () => Bass.LastError.ToString());
                return from + Onset(Samples(stream));
            }
            finally
            {
                File.Delete(path);
            }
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
            return Onset(Samples(stream));
        }

        // What is left of a mono stream, which this frees.
        private static float[] Samples(int stream)
        {
            var samples = new List<float>();
            var chunk = new float[4096];
            int bytes;
            while ((bytes = Bass.ChannelGetData(stream, chunk, chunk.Length * sizeof(float))) > 0)
                samples.AddRange(chunk.AsSpan(0, bytes / sizeof(float)));
            Bass.StreamFree(stream);
            return samples.ToArray();
        }

        private static int Onset(float[] samples)
        {
            float peak = 0;
            foreach (float sample in samples) peak = Math.Max(peak, Math.Abs(sample));
            Assert.That(peak, Is.GreaterThan(0.1f), "the file holds a sound");
            return Array.FindIndex(samples, sample => Math.Abs(sample) >= peak / 20);
        }

        /// <summary>A made-up MP3 of twenty frames, with or without what an encoder writes about its delay.</summary>
        internal static byte[] Mp3(string? header, bool lame, bool itunes, bool checksum = false, string encoder = "LAME3.100")
        {
            var file = new List<byte>();
            if (itunes) file.AddRange(ITunSmpb());
            if (header == "VBRI") file.AddRange(VbriHeader());
            else if (header != null) file.AddRange(Header(header, lame, encoder, checksum));
            for (int i = 0; i < Frames; i++) file.AddRange(Frame(i == SoundingFrame));
            return file.ToArray();
        }

        // The silent first frame of Fraunhofer's encoder, with its tag 32 bytes after the frame header and, as the delay, the
        // 1105 samples it states.
        private static byte[] VbriHeader()
        {
            byte[] frame = Frame(sounding: false);
            "VBRI"u8.CopyTo(frame.AsSpan(36));
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(40), 1); // version
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(42), LameDelay + DecoderDelay);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(46), (Frames + 1) * FrameBytes);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(50), Frames);
            return frame;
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
        // (http://gabriel.mp3-tech.org/mp3infotag.html). LAME puts the tag at the same place in a frame with a checksum.
        private static byte[] Header(string tag, bool lame, string encoder, bool checksum)
        {
            byte[] frame = Frame(sounding: false);
            const int at = 21; // after the frame header and the side information of a mono frame
            Encoding.ASCII.GetBytes(tag).CopyTo(frame, at);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 4), 0x0F); // frames, bytes, contents, quality follow
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 8), Frames);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(at + 12), (Frames + 1) * FrameBytes);
            for (int i = 0; i < 100; i++) frame[at + 16 + i] = (byte)(i * 255 / 100);
            if (checksum)
            {
                frame[1] = 0xFA;
                // Etterna drops a frame whose checksum is wrong. It covers header bytes 2 and 3 and the side information
                // (CRC-16 of ISO/IEC 11172-3).
                int sum = 0xFFFF;
                for (int i = 2; i < 23; i++)
                {
                    if (i is 4 or 5) continue;
                    for (int b = 7; b >= 0; b--)
                        sum = (((sum >> 15) ^ (frame[i] >> b)) & 1) != 0 ? ((sum << 1) ^ 0x8005) & 0xFFFF : (sum << 1) & 0xFFFF;
                }
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(4), (ushort)sum);
            }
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
        private static byte[] ITunSmpb() => Id3("COMM", Encoding.ASCII.GetBytes(
            "\0engiTunSMPB\0 00000000 00000840 000001CA 0000000000004000 00000000 00000000 00000000 00000000 00000000 00000000 00000000 00000000"));

        // An ID3v2.3 tag that holds one frame.
        private static byte[] Id3(string id, byte[] body)
        {
            var tag = new byte[20 + body.Length];
            "ID3"u8.CopyTo(tag);
            tag[3] = 3;
            int size = tag.Length - 10;
            for (int i = 0; i < 4; i++) tag[6 + i] = (byte)((size >> (7 * (3 - i))) & 127);
            Encoding.ASCII.GetBytes(id).CopyTo(tag, 10);
            BinaryPrimitives.WriteInt32BigEndian(tag.AsSpan(14), body.Length);
            body.CopyTo(tag, 20);
            return tag;
        }
    }
}
