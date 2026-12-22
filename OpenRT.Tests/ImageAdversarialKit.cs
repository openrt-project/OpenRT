using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using OpenRT.Graphics;

namespace OpenRT.Tests
{
    /// <summary>
    /// What the image adversarial suites share: fixed seeds, a bounded property runner that shrinks a failing input, a watchdog
    /// that names a call that never returns, and builders for files <see cref="TestImages"/> does not write: a GIF of any size and
    /// palette, an animated WebP and PNG, a PNG from raw chunks, and an icon that wraps a PNG.
    /// </summary>
    internal static class ImageAdversarialKit
    {
        /// <summary>The hang limit of every adversarial image test.</summary>
        public const int TimeLimitMs = HangGuard.LimitMs;

        /// <summary>Generated inputs per property.</summary>
        public const int Runs = 1_000;

        // The watchdog fires before the test's own limit, so the report names the call that never returned.
        public const int WatchdogMs = HangGuard.LimitMs - 10_000;

        // Stops the search for a smaller failing input, and only that: the property has failed by then, and the report has to
        // be written before the watchdog fires.
        private const int ShrinkTimeMs = 10_000;
        private const int ShrinkBudget = 300;
        private const ulong BaseSeed = 20_261_129UL;

        public static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public sealed record PngChunk(string Type, byte[] Data, int Offset);

        public static Random Rng(int run, int domain)
        {
            ulong mixed = SplitMix64(BaseSeed ^ ((ulong)(uint)domain << 32) ^ (uint)run);
            return new Random(unchecked((int)(mixed ^ (mixed >> 32))));
        }

        /// <summary>
        /// Runs <paramref name="body"/> on its own thread and fails the test with the failure it returns, with any exception it
        /// throws, or, when it does not return before the watchdog fires, with the last call it announced through its
        /// argument. .NET cannot stop a thread, so a call that never returns keeps its thread until the test process ends.
        /// </summary>
        public static void Guarded(string name, Func<Action<string>, string?> body)
        {
            var state = new GuardState();
            // Windows defaults worker threads to a 1 MiB stack (vs 8 MiB on Linux); reserve 4 MiB on Windows
            // so native Skia/libjpeg calls in adversarial decoding tests do not trip STATUS_STACK_OVERFLOW.
            int maxStackSize = OperatingSystem.IsWindows() ? 4 * 1024 * 1024 : 0;
            var thread = new Thread(() =>
            {
                try
                {
                    state.Failure = body(call => state.Current = call);
                }
                catch (Exception ex)
                {
                    state.Failure = $"unhandled {ex.GetType().FullName} during {state.Current}: {ex.Message}\n{ex.StackTrace}";
                }
            }, maxStackSize)
            {
                IsBackground = true,
                Name = "image adversarial: " + name
            };
            thread.Start();
            var limit = TimeSpan.FromMilliseconds(Math.Min(WatchdogMs, HangGuard.Limit.TotalMilliseconds));
            if (!thread.Join(limit)) HangGuard.Fail($"{name} to return from: {state.Current}", limit);
            if (state.Failure != null)
                Assert.Fail($"{name}: {state.Failure}");
        }

        /// <summary>
        /// Checks <paramref name="check"/> on <paramref name="runs"/> seeded inputs and returns null, or the first failure shrunk
        /// through <paramref name="shrink"/> to the smallest input that still fails, described with its seed domain and run.
        /// </summary>
        public static string? ForAll<T>(
            string property, int domain, Func<Random, T> generate, Func<T, PropertyFailure?> check,
            Func<T, IEnumerable<T>> shrink, Func<T, string> describe, Action<string> running, int runs = Runs)
        {
            for (int run = 0; run < runs; run++)
            {
                T sample = generate(Rng(run, domain));
                running($"{property}, run {run}: {describe(sample)}");
                PropertyFailure? failure = SafeCheck(check, sample);
                if (failure == null) continue;

                int replays = 0;
                bool smaller = true;
                var clock = Stopwatch.StartNew();
                while (smaller && replays < ShrinkBudget && clock.ElapsedMilliseconds < ShrinkTimeMs)
                {
                    smaller = false;
                    foreach (T candidate in shrink(sample))
                    {
                        if (replays >= ShrinkBudget || clock.ElapsedMilliseconds >= ShrinkTimeMs) break;
                        replays++;
                        running($"{property}, shrinking run {run}: {describe(candidate)}");
                        PropertyFailure? next = SafeCheck(check, candidate);
                        if (next == null) continue;
                        sample = candidate;
                        failure = next;
                        smaller = true;
                        break;
                    }
                }

                return $"{property} failed at run {run} (seed domain {domain}, {replays} shrink replays).\n" +
                    $"Minimal counterexample: {describe(sample)}\nFailure: [{failure.Kind}] {failure.Detail}";
            }

            return null;
        }

        public static string Hex(ReadOnlySpan<byte> bytes, int max = 48) =>
            bytes.Length <= max ? Convert.ToHexString(bytes) : Convert.ToHexString(bytes[..max]) + $"... ({bytes.Length} bytes)";

        /// <summary>Status, size and a hash of the pixels: equal digests mean equal answers.</summary>
        public static string Digest(ImageReadStatus status, RgbaImage? image) =>
            image == null ? status.ToString() : $"{status} {image.Width}x{image.Height} #{PixelHash(image):X16}";

        public static ulong PixelHash(RgbaImage image)
        {
            ulong hash = 14_695_981_039_346_656_037UL;
            foreach (byte b in MemoryMarshal.AsBytes(image.Pixels.AsSpan()))
            {
                hash ^= b;
                hash *= 1_099_511_628_211UL;
            }

            return hash;
        }

        /// <summary>
        /// The first pixel where <paramref name="actual"/> differs from <paramref name="expected"/>, or null. Without
        /// <paramref name="colourUnderTransparency"/>, a pixel expected fully transparent only needs to be fully transparent.
        /// </summary>
        public static string? FirstDifference(RgbaImage expected, RgbaImage actual, bool colourUnderTransparency = true)
        {
            if (expected.Width != actual.Width || expected.Height != actual.Height)
                return $"the size is {actual.Width}x{actual.Height}, expected {expected.Width}x{expected.Height}";
            for (int i = 0; i < expected.Pixels.Length; i++)
            {
                RgbaPixel want = expected.Pixels[i];
                RgbaPixel got = actual.Pixels[i];
                bool same = !colourUnderTransparency && want.A == 0 ? got.A == 0 : want == got;
                if (!same) return $"pixel ({i % expected.Width}, {i / expected.Width}) is {got}, expected {want}";
            }

            return null;
        }

        public static RgbaImage Copy(RgbaImage image) => new((RgbaPixel[])image.Pixels.Clone(), image.Width, image.Height);

        /// <summary>Pseudo-random pixels from a fixed seed, alpha from <paramref name="minAlpha"/> to 255 with both ends common.</summary>
        public static RgbaImage RandomPixels(int width, int height, int seed, int minAlpha)
        {
            var rng = new Random(seed);
            var image = new RgbaImage(width, height);
            for (int i = 0; i < image.Pixels.Length; i++)
            {
                int roll = rng.Next(8);
                int alpha = roll == 0 ? minAlpha : roll == 1 ? 255 : rng.Next(minAlpha, 256);
                image.Pixels[i] = new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), (byte)alpha);
            }

            return image;
        }

        public static RgbaPixel[] RandomPalette(Random rng)
        {
            var palette = new RgbaPixel[256];
            for (int i = 0; i < palette.Length; i++)
                palette[i] = new RgbaPixel((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 255);
            return palette;
        }

        public static byte[] RandomIndices(Random rng, int count)
        {
            var indices = new byte[count];
            rng.NextBytes(indices);
            return indices;
        }

        /// <summary>
        /// A GIF89a with a 256-entry global palette and one frame per entry of <paramref name="frames"/>, each declared as the whole
        /// <paramref name="width"/>×<paramref name="height"/> screen and holding the palette indices given, however many they are.
        /// </summary>
        public static byte[] Gif(int width, int height, RgbaPixel[] palette, IReadOnlyList<byte[]> frames, int transparentIndex = -1)
        {
            var file = new List<byte>("GIF89a"u8.ToArray());
            AddLittleEndian16(file, width);
            AddLittleEndian16(file, height);

            // Global colour table of 256 entries (size field 7) at a colour resolution of 8 bits.
            file.Add(0xF7);
            file.Add(0x00);
            file.Add(0x00);
            for (int i = 0; i < 256; i++)
            {
                file.Add(palette[i].R);
                file.Add(palette[i].G);
                file.Add(palette[i].B);
            }

            foreach (byte[] indices in frames)
            {
                byte transparency = (byte)(transparentIndex >= 0 ? 0x01 : 0x00);
                file.AddRange(new byte[] { 0x21, 0xF9, 0x04, transparency, 0x0A, 0x00, (byte)Math.Max(0, transparentIndex), 0x00 });
                file.Add(0x2C);
                AddLittleEndian16(file, 0);
                AddLittleEndian16(file, 0);
                AddLittleEndian16(file, width);
                AddLittleEndian16(file, height);
                file.Add(0x00);
                file.Add(8);
                byte[] lzw = UncompressedLzw(indices);
                for (int at = 0; at < lzw.Length; at += 255)
                {
                    int length = Math.Min(255, lzw.Length - at);
                    file.Add((byte)length);
                    file.AddRange(lzw.AsSpan(at, length).ToArray());
                }

                file.Add(0x00);
            }

            file.Add(0x3B);
            return file.ToArray();
        }

        /// <summary>The picture a GIF frame of these indices shows: palette colours, opaque, and transparent at the transparent index.</summary>
        public static RgbaImage GifPicture(int width, int height, RgbaPixel[] palette, byte[] indices, int transparentIndex = -1)
        {
            var image = new RgbaImage(width, height);
            for (int i = 0; i < image.Pixels.Length; i++)
            {
                RgbaPixel colour = palette[indices[i]];
                image.Pixels[i] = indices[i] == transparentIndex ? default : new RgbaPixel(colour.R, colour.G, colour.B, 255);
            }

            return image;
        }

        public static List<PngChunk> PngChunks(byte[] png)
        {
            var chunks = new List<PngChunk>();
            int at = PngSignature.Length;
            while (at + 12 <= png.Length)
            {
                long length = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
                if (at + 12 + length > png.Length) break;
                chunks.Add(new PngChunk(Encoding.ASCII.GetString(png, at + 4, 4), png.AsSpan(at + 8, (int)length).ToArray(), at));
                at += 12 + (int)length;
            }

            return chunks;
        }

        /// <summary>A PNG of the signature and these chunks, each with its true length and a correct checksum.</summary>
        public static byte[] PngOf(params (string Type, byte[] Data)[] chunks)
        {
            var file = new List<byte>(PngSignature);
            foreach ((string type, byte[] data) in chunks) AddChunk(file, type, data);
            return file.ToArray();
        }

        public static void AddChunk(List<byte> file, string type, byte[] data)
        {
            byte[] typeBytes = Encoding.ASCII.GetBytes(type);
            var length = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
            file.AddRange(length);
            file.AddRange(typeBytes);
            file.AddRange(data);
            var crc = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(crc, TestImages.Crc32(typeBytes.Concat(data).ToArray()));
            file.AddRange(crc);
        }

        /// <summary>A real PNG of <paramref name="picture"/> whose header chunk declares <paramref name="declaredHeight"/> rows instead, checksum fixed.</summary>
        public static byte[] PngDeclaringHeight(RgbaImage picture, int declaredHeight)
        {
            List<PngChunk> chunks = PngChunks(TestImages.Png(picture));
            byte[] header = chunks.Single(c => c.Type == "IHDR").Data;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), declaredHeight);
            return PngOf(chunks.Select(c => (c.Type, c.Data)).ToArray());
        }

        /// <summary>
        /// A two-frame animated PNG: the default image is <paramref name="first"/>, which is also frame 0, and frame 1 is
        /// <paramref name="second"/>'s compressed data in one frame-data chunk. Both pictures must have the same size.
        /// </summary>
        public static byte[] AnimatedPng(RgbaImage first, RgbaImage second)
        {
            List<PngChunk> a = PngChunks(TestImages.Png(first));
            List<PngChunk> b = PngChunks(TestImages.Png(second));
            var chunks = new List<(string, byte[])> { ("IHDR", a.Single(c => c.Type == "IHDR").Data) };
            var animation = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(animation, 2);
            chunks.Add(("acTL", animation));
            chunks.Add(("fcTL", FrameControl(0, first.Width, first.Height)));
            chunks.AddRange(a.Where(c => c.Type == "IDAT").Select(c => ("IDAT", c.Data)));
            chunks.Add(("fcTL", FrameControl(1, second.Width, second.Height)));
            var sequence = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(sequence, 2);
            chunks.Add(("fdAT", sequence.Concat(b.Where(c => c.Type == "IDAT").SelectMany(c => c.Data)).ToArray()));
            chunks.Add(("IEND", Array.Empty<byte>()));
            return PngOf(chunks.ToArray());
        }

        /// <summary>
        /// A two-frame animated WebP: an extended header with the animation flag, a transparent background, and two full-canvas
        /// lossless frames that ask for no blending, so frame 0 shows exactly <paramref name="first"/>.
        /// </summary>
        public static byte[] AnimatedWebp(RgbaImage first, RgbaImage second)
        {
            var body = new List<byte>("WEBP"u8.ToArray());
            var header = new byte[10];
            header[0] = 0x02;
            WriteLittleEndian24(header, 4, first.Width - 1);
            WriteLittleEndian24(header, 7, first.Height - 1);
            AddRiffChunk(body, "VP8X", header);
            AddRiffChunk(body, "ANIM", new byte[6]);
            AddRiffChunk(body, "ANMF", AnimationFrame(first));
            AddRiffChunk(body, "ANMF", AnimationFrame(second));
            return Riff(body);
        }

        /// <summary>A RIFF file around <paramref name="body"/>, which starts with its form type.</summary>
        public static byte[] Riff(List<byte> body)
        {
            var file = new List<byte>("RIFF"u8.ToArray());
            var size = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(size, body.Count);
            file.AddRange(size);
            file.AddRange(body);
            return file.ToArray();
        }

        /// <summary>The lossless bitstream chunk of a WebP file: its four-character code, size, payload and padding.</summary>
        public static byte[] Vp8lChunk(byte[] webp)
        {
            for (int at = 12; at + 8 <= webp.Length;)
            {
                int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(at + 4));
                int padded = size + (size & 1);
                if (webp.AsSpan(at, 4).SequenceEqual("VP8L"u8)) return webp.AsSpan(at, Math.Min(webp.Length - at, 8 + padded)).ToArray();
                at += 8 + padded;
            }

            throw new InvalidOperationException("ERR_TEST_WEBP_NO_LOSSLESS_CHUNK: the encoder wrote no VP8L chunk.");
        }

        public static void AddRiffChunk(List<byte> body, string fourCc, byte[] data)
        {
            body.AddRange(Encoding.ASCII.GetBytes(fourCc));
            var size = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
            body.AddRange(size);
            body.AddRange(data);
            if ((data.Length & 1) != 0) body.Add(0);
        }

        /// <summary>An icon (or, with <paramref name="cursor"/>, a cursor) directory of one entry whose image is <paramref name="png"/>.</summary>
        public static byte[] IconWrapping(byte[] png, int side, bool cursor)
        {
            var file = new byte[22 + png.Length];
            file[2] = (byte)(cursor ? 2 : 1);
            file[4] = 1;
            file[6] = (byte)side;
            file[7] = (byte)side;
            if (!cursor)
            {
                file[10] = 1;
                file[12] = 32;
            }

            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(14), png.Length);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(18), 22);
            png.CopyTo(file, 22);
            return file;
        }

        /// <summary>The offset of the 0xFF that starts the first segment before the scan whose marker matches, walking by lengths.</summary>
        public static int JpegSegment(byte[] jpeg, Func<byte, bool> matches)
        {
            int at = 2;
            while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF)
            {
                byte marker = jpeg[at + 1];
                if (matches(marker)) return at;
                if (marker == 0xDA) break;
                at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            }

            throw new InvalidOperationException("ERR_TEST_JPEG_SEGMENT_MISSING: no such segment before the scan.");
        }

        public static int JpegFrame(byte[] jpeg) => JpegSegment(jpeg, marker => marker is 0xC0 or 0xC1 or 0xC2);

        /// <summary>The offset of the first entropy-coded byte, right after the start-of-scan segment.</summary>
        public static int JpegScanData(byte[] jpeg)
        {
            int scan = JpegSegment(jpeg, marker => marker == 0xDA);
            return scan + 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(scan + 2));
        }

        private static PropertyFailure? SafeCheck<T>(Func<T, PropertyFailure?> check, T value)
        {
            try
            {
                return check(value);
            }
            catch (Exception ex)
            {
                return new PropertyFailure("unhandled " + ex.GetType().FullName, $"{ex.Message}\n{ex.StackTrace}");
            }
        }

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E37_79B9_7F4A_7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58_476D_1CE4_E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D0_49BB_1331_11EBUL;
            return x ^ (x >> 31);
        }

        /// <summary>
        /// LZW data that needs no compressor: every index is its own 9-bit code, and a clear code follows every 250 of them, so
        /// the decoder's table stays below 512 entries and the code width never grows.
        /// </summary>
        private static byte[] UncompressedLzw(byte[] indices)
        {
            const int clear = 256;
            const int end = 257;
            const int codeBits = 9;
            var output = new List<byte>();
            int buffer = 0;
            int bits = 0;

            void Emit(int code)
            {
                buffer |= code << bits;
                bits += codeBits;
                while (bits >= 8)
                {
                    output.Add((byte)buffer);
                    buffer >>= 8;
                    bits -= 8;
                }
            }

            Emit(clear);
            int sinceClear = 0;
            foreach (byte index in indices)
            {
                if (sinceClear == 250)
                {
                    Emit(clear);
                    sinceClear = 0;
                }

                Emit(index);
                sinceClear++;
            }

            Emit(end);
            if (bits > 0) output.Add((byte)buffer);
            return output.ToArray();
        }

        private static byte[] FrameControl(int sequence, int width, int height)
        {
            // Sequence, width, height, x and y offsets 0, a delay of 1/10 s, no disposal, source blending.
            var data = new byte[26];
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(0), sequence);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), width);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(8), height);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 10);
            return data;
        }

        private static byte[] AnimationFrame(RgbaImage picture)
        {
            // Offsets 0, the frame's size less one, 100 ms, and flags 0x02: no blending onto the canvas, no disposal.
            byte[] bitstream = Vp8lChunk(TestImages.WebpLossless(picture));
            var frame = new byte[16 + bitstream.Length];
            WriteLittleEndian24(frame, 6, picture.Width - 1);
            WriteLittleEndian24(frame, 9, picture.Height - 1);
            WriteLittleEndian24(frame, 12, 100);
            frame[15] = 0x02;
            bitstream.CopyTo(frame, 16);
            return frame;
        }

        private static void AddLittleEndian16(List<byte> file, int value)
        {
            file.Add((byte)value);
            file.Add((byte)(value >> 8));
        }

        private static void WriteLittleEndian24(byte[] target, int offset, int value)
        {
            target[offset] = (byte)value;
            target[offset + 1] = (byte)(value >> 8);
            target[offset + 2] = (byte)(value >> 16);
        }

        private sealed class GuardState
        {
            public volatile string Current = "(nothing started)";
            public string? Failure;
        }
    }
}
