using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using OpenRT.Beatmaps;
using OpenRT.Formats;

namespace OpenRT.Rating
{
    /// <summary>
    /// Compact 16-byte or 32-byte binary key for <c>chart_ratings.rating_key</c> and in-memory lookups.
    /// Identified charts use 32 bytes: the first 16 bytes of <c>chart_hash</c> (enabling primary-key prefix
    /// lookups by chart identity) followed by a 16-byte rating input digest covering <see cref="RatingHash"/>,
    /// overall difficulty, tempo, and timing points. Unidentified charts use a 16-byte digest of their place
    /// key and rating inputs.
    /// </summary>
    public readonly struct RatingKey : IEquatable<RatingKey>, IComparable<RatingKey>
    {
        public const int ShortLength = 16;
        public const int FullLength = 32;

        private readonly ulong w0;
        private readonly ulong w1;
        private readonly ulong w2;
        private readonly ulong w3;
        private readonly byte length;

        private RatingKey(ulong w0, ulong w1, ulong w2, ulong w3, byte length)
        {
            this.w0 = w0;
            this.w1 = w1;
            this.w2 = w2;
            this.w3 = w3;
            this.length = length;
        }

        /// <summary>Byte length of this key: 16 or 32 (0 for <c>default</c>).</summary>
        public int Length => length;

        /// <summary>Whether this key holds a valid 16-byte or 32-byte value.</summary>
        public bool IsValid => length is ShortLength or FullLength;

        /// <summary>Constructs a key from 16 or 32 raw bytes.</summary>
        public static RatingKey FromBytes(ReadOnlySpan<byte> bytes)
        {
            if (!TryFromBytes(bytes, out var key))
                throw new ArgumentException($"ERR_RATING_KEY_LENGTH: rating_key must be {ShortLength} or {FullLength} bytes, got {bytes.Length}.", nameof(bytes));
            return key;
        }

        /// <summary>Tries to construct a key from 16 or 32 raw bytes.</summary>
        public static bool TryFromBytes(ReadOnlySpan<byte> bytes, out RatingKey key)
        {
            if (bytes.Length == ShortLength)
            {
                key = new RatingKey(
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(0, 8)),
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8, 8)),
                    0UL,
                    0UL,
                    ShortLength);
                return true;
            }
            if (bytes.Length == FullLength)
            {
                key = new RatingKey(
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(0, 8)),
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8, 8)),
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(16, 8)),
                    BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(24, 8)),
                    FullLength);
                return true;
            }
            key = default;
            return false;
        }

        /// <summary>Tries to parse a 32-char or 64-char hex string into a <see cref="RatingKey"/>.</summary>
        public static bool TryFromHex(ReadOnlySpan<char> hex, out RatingKey key)
        {
            key = default;
            if (hex.Length != ShortLength * 2 && hex.Length != FullLength * 2)
                return false;

            Span<byte> buf = stackalloc byte[hex.Length / 2];
            if (Convert.FromHexString(hex, buf, out _, out int written) != OperationStatus.Done || written != buf.Length)
                return false;
            return TryFromBytes(buf, out key);
        }

        /// <summary>Copies the key bytes into a newly allocated array (16 or 32 bytes).</summary>
        public byte[] ToBytes()
        {
            if (!IsValid)
                return Array.Empty<byte>();
            byte[] bytes = new byte[length];
            WriteBytes(bytes);
            return bytes;
        }

        /// <summary>Writes the key bytes into <paramref name="destination"/>.</summary>
        public void WriteBytes(Span<byte> destination)
        {
            if (!IsValid || destination.Length < length)
                throw new ArgumentException("ERR_RATING_KEY_BUFFER: destination buffer is too small.", nameof(destination));

            BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(0, 8), w0);
            BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(8, 8), w1);
            if (length == FullLength)
            {
                BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(16, 8), w2);
                BinaryPrimitives.WriteUInt64BigEndian(destination.Slice(24, 8), w3);
            }
        }

        /// <summary>Lowercase hexadecimal representation (32 or 64 characters).</summary>
        public string ToHex()
        {
            if (!IsValid)
                return "";
            Span<byte> buf = stackalloc byte[length];
            WriteBytes(buf);
            return Convert.ToHexStringLower(buf);
        }

        /// <summary>Whether the first 16 bytes match the 16-byte prefix of <paramref name="chartHash"/>.</summary>
        public bool MatchesChartHashPrefix(string chartHash)
        {
            if (length != FullLength || !TryWriteChartHashPrefix(chartHash, stackalloc byte[ShortLength], out ulong p0, out ulong p1))
                return false;
            return w0 == p0 && w1 == p1;
        }

        /// <summary>
        /// Whether bytes 16..23 match the first 8 bytes of a 32-char hex <paramref name="ratingHash"/>
        /// (satisfied by both raw <c>chartHash:ratingHash</c> keys and input-keyed <see cref="FromDifficulty"/> keys).
        /// </summary>
        public bool MatchesSuffixHex(string ratingHash)
        {
            if (length != FullLength || string.IsNullOrEmpty(ratingHash) || ratingHash.Length != ShortLength * 2)
                return false;
            Span<byte> buf = stackalloc byte[ShortLength];
            if (Convert.FromHexString(ratingHash, buf, out _, out int written) != OperationStatus.Done || written != ShortLength)
                return false;
            return w2 == BinaryPrimitives.ReadUInt64BigEndian(buf.Slice(0, 8));
        }

        /// <summary>
        /// Computes the inclusive lower bound and exclusive upper bound for a SQLite primary-key prefix range scan
        /// over all 32-byte keys belonging to <paramref name="chartHash"/>. <paramref name="upperExclusive"/> is null
        /// only when the 16-byte prefix is all <c>0xFF</c>.
        /// </summary>
        public static bool TryChartHashPrefixRange(string chartHash, out byte[] lowerInclusive, out byte[]? upperExclusive)
        {
            lowerInclusive = Array.Empty<byte>();
            upperExclusive = null;
            if (!NotesIdentity.IsValidHex(chartHash))
                return false;

            byte[] low = new byte[ShortLength];
            if (Convert.FromHexString(chartHash.AsSpan(0, ShortLength * 2), low, out _, out int written) != OperationStatus.Done
                || written != ShortLength)
            {
                return false;
            }

            byte[] high = (byte[])low.Clone();
            bool overflow = true;
            for (int i = high.Length - 1; i >= 0; i--)
            {
                if (high[i] < 0xFF)
                {
                    high[i]++;
                    overflow = false;
                    break;
                }
                high[i] = 0x00;
            }

            lowerInclusive = low;
            upperExclusive = overflow ? null : high;
            return true;
        }

        /// <summary>
        /// Computes the compact binary key for <paramref name="difficulty"/> including its rating inputs
        /// (overall difficulty, tempo BPM, timing digest, and <see cref="BeatmapDifficulty.RatingHash"/>)
        /// without allocating intermediate strings.
        /// </summary>
        public static RatingKey FromDifficulty(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            Span<byte> timingDigest = stackalloc byte[ShortLength];
            bool hasTiming = TryWriteDifficultyTimingDigest(difficulty, timingDigest);
            double rawOd = difficulty.OverallDifficulty;
            double? rawBpm = RawTempoOf(difficulty);

            if (NotesIdentity.IsValidHex(difficulty.ChartHash))
            {
                return BuildIdentified(
                    difficulty.ChartHash,
                    difficulty.RatingHash ?? "",
                    rawOd,
                    rawBpm,
                    hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty,
                    includeInputs: true);
            }

            if (!string.IsNullOrEmpty(difficulty.ChartHash))
            {
                return BuildHashedKey(
                    difficulty.ChartHash,
                    difficulty.RatingHash ?? "",
                    rawOd,
                    rawBpm,
                    hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty,
                    includeInputs: true);
            }

            return FromPlace(difficulty, rawOd, rawBpm, hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty);
        }

        /// <summary>
        /// Computes the 16-byte place-based key for <paramref name="difficulty"/> (archive/folder + entry/name)
        /// combined with its rating inputs, without allocating a combined place string.
        /// </summary>
        public static RatingKey FromPlace(BeatmapDifficulty difficulty)
        {
            ArgumentNullException.ThrowIfNull(difficulty);
            Span<byte> timingDigest = stackalloc byte[ShortLength];
            bool hasTiming = TryWriteDifficultyTimingDigest(difficulty, timingDigest);
            return FromPlace(
                difficulty,
                difficulty.OverallDifficulty,
                RawTempoOf(difficulty),
                hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty);
        }

        private static RatingKey FromPlace(
            BeatmapDifficulty difficulty,
            double rawOd,
            double? rawBpm,
            ReadOnlySpan<byte> timingDigest)
        {
            string container = difficulty.ParentSet?.ArchivePath ?? difficulty.ParentSet?.FolderPath ?? "";
            string entry = difficulty.EntryName ?? difficulty.Name ?? "";

            int containerLen = Encoding.UTF8.GetByteCount(container);
            int entryLen = Encoding.UTF8.GetByteCount(entry);
            // "k2\0" (3) + container + "|" (1) + entry + "\0" (1) + input block (36 max)
            int totalLen = 3 + containerLen + 1 + entryLen + 1 + 36;
            byte[]? rented = totalLen > 512 ? ArrayPool<byte>.Shared.Rent(totalLen) : null;
            Span<byte> buf = rented != null ? rented.AsSpan(0, totalLen) : stackalloc byte[totalLen];
            try
            {
                int pos = 0;
                buf[pos++] = (byte)'k';
                buf[pos++] = (byte)'2';
                buf[pos++] = 0;
                pos += Encoding.UTF8.GetBytes(container, buf.Slice(pos));
                buf[pos++] = (byte)'|';
                pos += Encoding.UTF8.GetBytes(entry, buf.Slice(pos));
                buf[pos++] = 0;
                pos += WriteInputBlock(buf.Slice(pos), rawOd, rawBpm, timingDigest);

                Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buf.Slice(0, pos), digest);
                return FromBytes(digest.Slice(0, ShortLength));
            }
            finally
            {
                if (rented != null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        }

        /// <summary>
        /// Deterministically derives a binary key from a string key alone: raw 32-char or 64-char hex
        /// (<see cref="ToHex"/> or bare <c>chart_hash</c>), <c>chartHash:ratingHash</c>, or a place key.
        /// </summary>
        public static RatingKey FromString(string key)
        {
            ArgumentNullException.ThrowIfNull(key);

            if (TryFromHex(key, out var parsed))
                return parsed;

            int colon = key.IndexOf(':');
            if (colon >= 0)
            {
                string primary = key[..colon];
                if (NotesIdentity.IsValidHex(primary))
                {
                    return BuildIdentified(
                        primary,
                        key[(colon + 1)..],
                        null,
                        null,
                        ReadOnlySpan<byte>.Empty,
                        includeInputs: false);
                }
            }

            return BuildHashedKey(
                key,
                "",
                null,
                null,
                ReadOnlySpan<byte>.Empty,
                includeInputs: false);
        }

        /// <summary>
        /// Derives an input-keyed binary key for a legacy JSON cache entry that carries validated rating inputs
        /// (overall difficulty, tempo BPM, or timing hash). Returns false for failed or input-less entries so they
        /// resolve through <see cref="RatingCache"/>'s JSON entry lookup without key mismatch.
        /// </summary>
        internal static bool TryFromJsonEntry(string key, ChartRatings ratings, out RatingKey ratingKey)
        {
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(ratings);
            ratingKey = default;

            if (ratings.Failed)
                return false;

            bool hasInputs = ratings.OverallDifficulty.HasValue
                || ratings.TempoBpm.HasValue
                || !string.IsNullOrEmpty(ratings.TimingHash);
            if (!hasInputs)
                return false;

            Span<byte> timingDigest = stackalloc byte[ShortLength];
            bool hasTiming = false;
            if (!string.IsNullOrEmpty(ratings.TimingHash))
            {
                if (ratings.TimingHash.Length == ShortLength * 2
                    && Convert.FromHexString(ratings.TimingHash, timingDigest, out _, out int written) == OperationStatus.Done
                    && written == ShortLength)
                {
                    hasTiming = true;
                }
                else
                {
                    Span<byte> rawHash = stackalloc byte[SHA256.HashSizeInBytes];
                    byte[] bytes = Encoding.UTF8.GetBytes(ratings.TimingHash);
                    SHA256.HashData(bytes, rawHash);
                    rawHash.Slice(0, ShortLength).CopyTo(timingDigest);
                    hasTiming = true;
                }
            }

            int colon = key.IndexOf(':');
            string primary = colon >= 0 ? key[..colon] : key;
            string ratingHash = colon >= 0 ? key[(colon + 1)..] : (ratings.RatingHash ?? "");

            if (NotesIdentity.IsValidHex(primary))
            {
                ratingKey = BuildIdentified(
                    primary,
                    ratingHash,
                    ratings.OverallDifficulty,
                    ratings.TempoBpm,
                    hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty,
                    includeInputs: true);
                return true;
            }

            ratingKey = BuildHashedKey(
                key,
                colon < 0 ? (ratings.RatingHash ?? "") : "",
                ratings.OverallDifficulty,
                ratings.TempoBpm,
                hasTiming ? timingDigest : ReadOnlySpan<byte>.Empty,
                includeInputs: true);
            return true;
        }

        private static RatingKey BuildIdentified(
            string chartHash,
            string ratingHash,
            double? rawOd,
            double? rawBpm,
            ReadOnlySpan<byte> timingDigest,
            bool includeInputs)
        {
            Span<byte> full = stackalloc byte[FullLength];
            TryWriteChartHashPrefix(chartHash, full.Slice(0, ShortLength), out _, out _);

            Span<byte> rhBytes = stackalloc byte[ShortLength];
            bool validRatingHashHex = ratingHash.Length == ShortLength * 2
                && Convert.FromHexString(ratingHash, rhBytes, out _, out int written) == OperationStatus.Done
                && written == ShortLength;

            if (!includeInputs && validRatingHashHex)
            {
                rhBytes.CopyTo(full.Slice(ShortLength, ShortLength));
                return FromBytes(full);
            }

            int rhLen = Encoding.UTF8.GetByteCount(ratingHash);
            int totalLen = 3 + rhLen + 1 + (includeInputs ? 36 : 0);
            byte[]? rented = totalLen > 512 ? ArrayPool<byte>.Shared.Rent(totalLen) : null;
            Span<byte> buf = rented != null ? rented.AsSpan(0, totalLen) : stackalloc byte[totalLen];
            try
            {
                int pos = 0;
                buf[pos++] = (byte)'v';
                buf[pos++] = includeInputs ? (byte)'2' : (byte)'1';
                buf[pos++] = 0;
                pos += Encoding.UTF8.GetBytes(ratingHash, buf.Slice(pos));
                buf[pos++] = 0;
                if (includeInputs)
                    pos += WriteInputBlock(buf.Slice(pos), rawOd, rawBpm, timingDigest);

                Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buf.Slice(0, pos), digest);
                if (includeInputs && validRatingHashHex)
                {
                    rhBytes.Slice(0, 8).CopyTo(full.Slice(ShortLength, 8));
                    digest.Slice(0, 8).CopyTo(full.Slice(ShortLength + 8, 8));
                }
                else
                {
                    digest.Slice(0, ShortLength).CopyTo(full.Slice(ShortLength, ShortLength));
                }
                return FromBytes(full);
            }
            finally
            {
                if (rented != null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private static RatingKey BuildHashedKey(
            string primary,
            string ratingHash,
            double? rawOd,
            double? rawBpm,
            ReadOnlySpan<byte> timingDigest,
            bool includeInputs)
        {
            int primaryLen = Encoding.UTF8.GetByteCount(primary);
            int rhLen = Encoding.UTF8.GetByteCount(ratingHash);
            int totalLen = 3 + primaryLen + (rhLen > 0 ? 1 + rhLen : 0) + 1 + (includeInputs ? 36 : 0);
            byte[]? rented = totalLen > 512 ? ArrayPool<byte>.Shared.Rent(totalLen) : null;
            Span<byte> buf = rented != null ? rented.AsSpan(0, totalLen) : stackalloc byte[totalLen];
            try
            {
                int pos = 0;
                buf[pos++] = (byte)'k';
                buf[pos++] = includeInputs ? (byte)'2' : (byte)'1';
                buf[pos++] = 0;
                pos += Encoding.UTF8.GetBytes(primary, buf.Slice(pos));
                if (rhLen > 0)
                {
                    buf[pos++] = (byte)':';
                    pos += Encoding.UTF8.GetBytes(ratingHash, buf.Slice(pos));
                }
                buf[pos++] = 0;
                if (includeInputs)
                    pos += WriteInputBlock(buf.Slice(pos), rawOd, rawBpm, timingDigest);

                Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buf.Slice(0, pos), digest);
                return FromBytes(digest.Slice(0, ShortLength));
            }
            finally
            {
                if (rented != null)
                    ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private static int WriteInputBlock(Span<byte> dest, double? od, double? bpm, ReadOnlySpan<byte> timingDigest)
        {
            int pos = 0;
            pos += WriteTaggedDouble(dest.Slice(pos), od);
            pos += WriteTaggedDouble(dest.Slice(pos), bpm);
            if (timingDigest.Length == ShortLength)
            {
                dest[pos++] = 1;
                timingDigest.CopyTo(dest.Slice(pos, ShortLength));
                pos += ShortLength;
            }
            else
            {
                dest[pos++] = 0;
            }
            return pos;
        }

        private static int WriteTaggedDouble(Span<byte> dest, double? value)
        {
            if (value is not double d)
            {
                dest[0] = 0;
                return 1;
            }
            if (double.IsFinite(d))
            {
                dest[0] = 1;
                BinaryPrimitives.WriteDoubleBigEndian(dest.Slice(1, 8), d == 0.0 ? 0.0 : d);
                return 9;
            }
            dest[0] = double.IsNaN(d) ? (byte)2 : double.IsPositiveInfinity(d) ? (byte)3 : (byte)4;
            return 1;
        }

        private static bool TryWriteChartHashPrefix(string chartHash, Span<byte> dest16, out ulong p0, out ulong p1)
        {
            p0 = 0;
            p1 = 0;
            if (!NotesIdentity.IsValidHex(chartHash))
                return false;
            if (Convert.FromHexString(chartHash.AsSpan(0, ShortLength * 2), dest16, out _, out int written) != OperationStatus.Done
                || written != ShortLength)
            {
                return false;
            }
            p0 = BinaryPrimitives.ReadUInt64BigEndian(dest16.Slice(0, 8));
            p1 = BinaryPrimitives.ReadUInt64BigEndian(dest16.Slice(8, 8));
            return true;
        }

        private static double? RawTempoOf(BeatmapDifficulty difficulty)
        {
            BeatmapMeta? meta = difficulty.ParentSet?.Meta;
            if (meta != null)
            {
                if (!double.IsFinite(meta.Bpm))
                    return meta.Bpm;
                if (meta.TimingPoints is { Count: > 0 } metaPoints)
                    return RatingCache.InputTempoOf(difficulty);
                return meta.Bpm > 0.0 ? meta.Bpm : 120.0;
            }
            return RatingCache.InputTempoOf(difficulty);
        }

        private static bool TryWriteDifficultyTimingDigest(BeatmapDifficulty difficulty, Span<byte> dest16)
        {
            BeatmapMeta? meta = difficulty.ParentSet?.Meta;
            if (meta != null)
                return RatingHash.TryWriteTimingDigest(meta, dest16);

            if (difficulty.ChartTimingPoints is { Count: > 0 } chartPoints)
                return RatingHash.TryWriteTimingDigest(chartPoints, dest16);
            if (difficulty.TimingPoints is { Count: > 0 } diffPoints)
                return RatingHash.TryWriteTimingDigest(diffPoints, dest16);
            return RatingHash.TryWriteTimingDigest(Array.Empty<TimingPoint>(), dest16);
        }

        public bool Equals(RatingKey other) =>
            length == other.length && w0 == other.w0 && w1 == other.w1 && w2 == other.w2 && w3 == other.w3;

        public override bool Equals(object? obj) => obj is RatingKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(w0, w1, w2, w3, length);

        public int CompareTo(RatingKey other)
        {
            int cmp = w0.CompareTo(other.w0);
            if (cmp != 0) return cmp;
            cmp = w1.CompareTo(other.w1);
            if (cmp != 0) return cmp;
            if (length != other.length) return length.CompareTo(other.length);
            cmp = w2.CompareTo(other.w2);
            if (cmp != 0) return cmp;
            return w3.CompareTo(other.w3);
        }

        public static bool operator ==(RatingKey left, RatingKey right) => left.Equals(right);
        public static bool operator !=(RatingKey left, RatingKey right) => !left.Equals(right);
        public override string ToString() => ToHex();
    }
}
