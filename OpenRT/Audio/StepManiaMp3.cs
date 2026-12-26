using System;
using System.IO;

namespace OpenRT.Audio
{
    /// <summary>
    /// Makes BASS decode an MP3 into the samples that StepMania's and Etterna's reader makes of it, which their charts are
    /// timed against. That reader takes nothing off the start for the encoder's or the decoder's delay, and plays the silent
    /// frame in which an encoder writes an <c>Info</c> tag. Of these header frames it leaves out only one with a <c>Xing</c>
    /// tag, in a frame without a checksum (<c>RageSoundReader_MP3.cpp</c>, <c>handle_first_frame</c>,
    /// https://github.com/etternagame/etterna). BASS learns both the delay and the header frame from the file's first frame,
    /// so changing a few bytes of that frame as they are read gives the same start, at any speed and after any seek, with no
    /// offset added to a time anywhere.
    /// </summary>
    internal static class StepManiaMp3
    {
        // How far past the ID3v2 tags the first frame is looked for.
        private const int SearchBytes = 64 * 1024;

        // The longest layer III frame, 320 kbit/s at 32 kHz with padding, is 1441 bytes.
        private const int LongestFrame = 1441;

        private static readonly int[] Mpeg1Kilobits = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
        private static readonly int[] Mpeg2Kilobits = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };
        private static readonly int[] Mpeg1Rates = { 44100, 48000, 32000 };

        private readonly record struct Frame(int Size, int SideInfoBytes, bool Checksum);

        /// <summary>
        /// <paramref name="file"/> as BASS is to read it for a chart of StepMania's: itself when nothing in it needs changing,
        /// which includes every file that is no MP3 and one that cannot be read. The result owns <paramref name="file"/> and
        /// stands at its start.
        /// </summary>
        public static Stream Read(Stream file)
        {
            try
            {
                var change = FindChange(file);
                file.Position = 0;
                return change is { } found ? new ChangedStream(file, found.Offset, found.Bytes) : file;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // BASS meets the same file next and says what is wrong with it.
                Console.WriteLine($"[WARN] ERR_AUDIO_HEADER_UNREADABLE: {ex.GetType().Name}");
                if (file.CanSeek) file.Position = 0;
                return file;
            }
        }

        // The bytes to put over the file's own, and where.
        private static (long Offset, byte[] Bytes)? FindChange(Stream file)
        {
            long start = AfterTags(file);
            var data = new byte[SearchBytes + LongestFrame + 4];
            file.Position = start;
            int length = file.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            ReadOnlySpan<byte> bytes = data.AsSpan(0, length);

            // Other formats hold byte pairs that look like the start of a frame.
            if (bytes.StartsWith("OggS"u8) || bytes.StartsWith("RIFF"u8) || bytes.StartsWith("fLaC"u8)) return null;

            for (int at = 0; at < Math.Min(SearchBytes, length); at++)
            {
                if (!TryReadFrame(bytes, at, out Frame frame)) continue;
                // A real frame is followed by the next one; a chance match inside other bytes is not.
                if (at + frame.Size + 4 <= length && !TryReadFrame(bytes, at + frame.Size, out _)) continue;

                if (HeaderChange(bytes[at..Math.Min(length, at + frame.Size)], frame) is not { } change) return null;
                return (start + at + change.Offset, change.Bytes);
            }
            return null;
        }

        // Where the sound starts after the ID3v2 tags, whose pictures can run to megabytes.
        private static long AfterTags(Stream file)
        {
            long start = 0;
            var header = new byte[10];
            while (true)
            {
                file.Position = start;
                if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
                    || !header.AsSpan().StartsWith("ID3"u8))
                    return start;
                int size = (header[6] & 127) << 21 | (header[7] & 127) << 14 | (header[8] & 127) << 7 | (header[9] & 127);
                bool footer = (header[5] & 0x10) != 0;
                start += 10 + size + (footer ? 10 : 0);
            }
        }

        // A layer III frame header (ISO/IEC 11172-3 and 13818-3). Free-format frames, which state no bit rate, are not read.
        private static bool TryReadFrame(ReadOnlySpan<byte> data, int at, out Frame frame)
        {
            frame = default;
            if (at + 4 > data.Length || data[at] != 0xFF || (data[at + 1] & 0xE0) != 0xE0) return false;
            int version = data[at + 1] >> 3 & 3; // 3 is MPEG-1, 2 is MPEG-2, 0 is MPEG-2.5
            int layer = data[at + 1] >> 1 & 3; // 1 is layer III
            int bitRate = data[at + 2] >> 4;
            int sampleRate = data[at + 2] >> 2 & 3;
            if (version == 1 || layer != 1 || bitRate == 0 || bitRate == 15 || sampleRate == 3) return false;

            bool mpeg1 = version == 3;
            int hertz = Mpeg1Rates[sampleRate] >> (mpeg1 ? 0 : version == 2 ? 1 : 2);
            int padding = data[at + 2] >> 1 & 1;
            int size = (mpeg1 ? 144 : 72) * (mpeg1 ? Mpeg1Kilobits : Mpeg2Kilobits)[bitRate] * 1000 / hertz + padding;
            bool mono = data[at + 3] >> 6 == 3;
            int sideInfo = mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);
            frame = new Frame(size, sideInfo, Checksum: (data[at + 1] & 1) == 0);
            return true;
        }

        // What to change in the first frame, relative to its start; null for a frame that is plain sound to both readers.
        private static (int Offset, byte[] Bytes)? HeaderChange(ReadOnlySpan<byte> frame, Frame header)
        {
            // BASS takes a delay from Fraunhofer's tag, which stands 32 bytes after the frame header. Without its name the
            // frame is sound to BASS too.
            if (Holds(frame, 36, "VBRI"u8)) return (36, new byte[4]);

            // Encoders put the tag right after the side information, also in a frame with a checksum.
            int tag = 4 + header.SideInfoBytes;
            bool xing = Holds(frame, tag, "Xing"u8);
            if (!xing && !Holds(frame, tag, "Info"u8)) return null;

            // Without its name the frame is sound to BASS too, and BASS reads no delay from it.
            if (!xing || header.Checksum || tag + 8 > frame.Length) return (tag, new byte[4]);

            int flags = frame[tag + 7];
            int fields = tag + 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0)
                + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
            // A frame too short for the fields it states is one Etterna's reader plays.
            if (fields > frame.Length) return (tag, new byte[4]);

            // Both readers leave this frame out. What follows its fields is the encoder's block, which states the delay.
            return (fields, new byte[frame.Length - fields]);
        }

        private static bool Holds(ReadOnlySpan<byte> frame, int at, ReadOnlySpan<byte> name) =>
            at + name.Length <= frame.Length && frame.Slice(at, name.Length).SequenceEqual(name);

        /// <summary>A file with a few of its bytes replaced as they are read. It has the file's length and owns it.</summary>
        internal sealed class ChangedStream : Stream
        {
            private readonly long changeAt;
            private readonly byte[] change;

            public ChangedStream(Stream inner, long changeAt, byte[] change)
            {
                Inner = inner;
                this.changeAt = changeAt;
                this.change = change;
            }

            /// <summary>The file as it is.</summary>
            public Stream Inner { get; }

            public override bool CanRead => Inner.CanRead;
            public override bool CanSeek => Inner.CanSeek;
            public override bool CanWrite => false;
            public override long Length => Inner.Length;

            public override long Position
            {
                get => Inner.Position;
                set => Inner.Position = value;
            }

            public override int Read(Span<byte> buffer)
            {
                long at = Inner.Position;
                int read = Inner.Read(buffer);
                long from = Math.Max(at, changeAt);
                long to = Math.Min(at + read, changeAt + change.Length);
                if (from < to) change.AsSpan((int)(from - changeAt), (int)(to - from)).CopyTo(buffer[(int)(from - at)..]);
                return read;
            }

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
            public override long Seek(long offset, SeekOrigin origin) => Inner.Seek(offset, origin);
            public override void Flush() { }
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing) Inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
