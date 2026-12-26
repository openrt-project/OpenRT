using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenRT.Audio;

namespace OpenRT.MapDownloads
{
    /// <summary>
    /// The part of a listed map's music that a preview plays, read without the rest of the file. An MP3 of one bit rate is read
    /// from the preview point on, which decodes from anywhere. Every other file needs its beginning to be decoded, so it is read
    /// from its start to a little past the preview.
    /// </summary>
    /// <param name="Bytes">A file, or a piece of one, that the audio library can play from memory.</param>
    /// <param name="StartMs">Where in <paramref name="Bytes"/> the preview starts.</param>
    public sealed record PreviewClip(byte[] Bytes, double StartMs)
    {
        /// <summary>How long a preview plays.</summary>
        public const double PlayMs = 10_000.0;

        /// <summary>The most that is ever read of one file for a preview.</summary>
        public const int MaxBytes = 24 * 1024 * 1024;

        // A little more than is played, for the frames a decoder needs to find its place.
        private const double ReadMs = PlayMs + 2_000.0;
        private const int HeadBytes = 64 * 1024;
        private const int SpareBytes = 192 * 1024;
        private const double SpareShare = 1.15;
        private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

        /// <summary>Reads the preview of the music with this hash. Only a cancelled read throws.</summary>
        /// <param name="previewMs">Where the map says the preview starts; null when it names no place.</param>
        /// <param name="lengthSeconds">How long the map is, which tells how far into the file the preview lies.</param>
        public static async Task<MapAnswer<PreviewClip>> ReadAsync(IMapServer server, string sha256, double? previewMs, long lengthSeconds,
            CancellationToken cancel)
        {
            var found = await server.AddressAsync(sha256, cancel).ConfigureAwait(false);
            if (found is MapAnswer<Uri>.Failed refused) return new MapAnswer<PreviewClip>.Failed(refused.Failure);
            var address = ((MapAnswer<Uri>.Ok)found).Value;

            double lengthMs = Math.Clamp(lengthSeconds, 0L, 86_400L) * 1000.0;
            double start = previewMs is double asked && asked > 0.0 && double.IsFinite(asked)
                ? Math.Min(asked, lengthMs > 0.0 ? lengthMs : asked)
                : MusicTiming.PreviewPoint(0.0, lengthMs);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeLimit);
            try
            {
                var opened = await server.OpenFileAsync(address, 0, null, deadline.Token).ConfigureAwait(false);
                if (opened is MapAnswer<MapContent>.Failed failed) return new MapAnswer<PreviewClip>.Failed(failed.Failure);
                using var content = ((MapAnswer<MapContent>.Ok)opened).Value;

                var head = new MemoryStream();
                await ReadInto(content.Content, head, HeadBytes, deadline.Token).ConfigureAwait(false);

                if (ConstantByteRate(head.GetBuffer().AsSpan(0, (int)head.Length)) is (long first, int perSecond))
                {
                    long from = first + (long)(start / 1000.0 * perSecond);
                    if (from > head.Length && (content.Length is not long size || from < size))
                    {
                        var part = await server.OpenFileAsync(address, from, content.Tag, deadline.Token).ConfigureAwait(false);
                        if (part is MapAnswer<MapContent>.Failed unread) return new MapAnswer<PreviewClip>.Failed(unread.Failure);
                        using var window = ((MapAnswer<MapContent>.Ok)part).Value;
                        // A server that sends the whole file again is read as a file of another kind is.
                        if (window.From == from)
                        {
                            var piece = new MemoryStream();
                            int most = (int)Math.Min(MaxBytes, (long)(ReadMs / 1000.0 * perSecond) + 4096);
                            await ReadInto(window.Content, piece, most, deadline.Token).ConfigureAwait(false);
                            return new MapAnswer<PreviewClip>.Ok(new PreviewClip(piece.ToArray(), 0.0));
                        }
                    }
                }

                int need = MaxBytes;
                if (content.Length is long total && lengthMs > 0.0)
                {
                    double share = Math.Min(1.0, (start + ReadMs) / lengthMs);
                    need = (int)Math.Min(Math.Min(total, MaxBytes), (long)(total * share * SpareShare) + SpareBytes);
                }
                await ReadInto(content.Content, head, need, deadline.Token).ConfigureAwait(false);
                return new MapAnswer<PreviewClip>.Ok(new PreviewClip(head.ToArray(), start));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                return new MapAnswer<PreviewClip>.Failed(new MapFailure(MapFault.Unreachable, "ERR_MAPS_TIMEOUT", "no preview in time"));
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                return new MapAnswer<PreviewClip>.Failed(new MapFailure(MapFault.Unreachable, "ERR_MAPS_UNREACHABLE", ex.Message));
            }
        }

        // Adds to `into` until it holds `most` bytes or the content ends.
        private static async Task ReadInto(Stream from, MemoryStream into, int most, CancellationToken cancel)
        {
            var buffer = new byte[16 * 1024];
            while (into.Length < most)
            {
                int read = await from.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, most - into.Length)), cancel).ConfigureAwait(false);
                if (read == 0) return;
                into.Write(buffer, 0, read);
            }
        }

        /// <summary>
        /// Where the sound of an MP3 of one bit rate begins and how many bytes a second of it takes; null for anything else,
        /// including an MP3 whose rate varies (ISO/IEC 11172-3 frame header, with the Xing and VBRI headers that mark a varying
        /// rate).
        /// </summary>
        internal static (long First, int BytesPerSecond)? ConstantByteRate(ReadOnlySpan<byte> head)
        {
            int first = 0;
            if (head.Length > 10 && head[0] == 'I' && head[1] == 'D' && head[2] == '3')
            {
                // The size of an ID3v2 tag is four bytes of seven bits each.
                int size = (head[6] & 0x7F) << 21 | (head[7] & 0x7F) << 14 | (head[8] & 0x7F) << 7 | (head[9] & 0x7F);
                first = 10 + size + ((head[5] & 0x10) != 0 ? 10 : 0);
            }
            if (Frame(head, first) is not { } frame) return null;
            // A second frame where the first says it ends: two bytes that look like a header are otherwise found by chance.
            if (Frame(head, first + frame.Length) is null && Frame(head, first + frame.Length + 1) is null) return null;
            var inside = head.Slice(first, Math.Min(frame.Length, head.Length - first));
            if (inside.IndexOf("Xing"u8) >= 0 || inside.IndexOf("VBRI"u8) >= 0) return null;
            return (first, frame.KilobitsPerSecond * 125);
        }

        private static readonly int[] Mpeg1Rates = { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] Mpeg2Rates = { 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

        private static (int KilobitsPerSecond, int Length)? Frame(ReadOnlySpan<byte> head, int at)
        {
            if (at < 0 || at + 4 > head.Length || head[at] != 0xFF || (head[at + 1] & 0xE0) != 0xE0) return null;
            int version = head[at + 1] >> 3 & 3, layer = head[at + 1] >> 1 & 3;
            int rate = head[at + 2] >> 4, frequency = head[at + 2] >> 2 & 3, padding = head[at + 2] >> 1 & 1;
            // Layer III only; 1 is a reserved version, rate 0 is free format and 15 is not a rate.
            if (version == 1 || layer != 1 || rate is 0 or 15 || frequency == 3) return null;
            bool one = version == 3;
            int kilobits = (one ? Mpeg1Rates : Mpeg2Rates)[rate - 1];
            int hertz = (frequency == 0 ? 44_100 : frequency == 1 ? 48_000 : 32_000) / (one ? 1 : version == 2 ? 2 : 4);
            return (kilobits, (one ? 144 : 72) * kilobits * 1000 / hertz + padding);
        }
    }
}
