using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace OpenRT.Rating
{
    /// <summary>Top-level state recorded in byte 1 of a packed <c>main_blob</c>.</summary>
    public enum MainBlobState : byte
    {
        /// <summary>Calculated speeds follow in the present-speeds mask and packed column.</summary>
        Rated = 0,

        /// <summary>Chart could not be read or rated; no masks or columns follow.</summary>
        Failed = 1,

        /// <summary>Chart is not supported by this calculator; no masks or columns follow.</summary>
        Unsupported = 2
    }

    /// <summary>Decoded contents of a packed <c>chart_ratings.main_blob</c> (layout 1).</summary>
    public readonly record struct MainBlobData(
        MainBlobState State,
        uint PresentMask,
        uint UnratedMask,
        uint FailedSpeedMask,
        uint[] Values)
    {
        /// <summary>Bitmask of speeds that have a numeric value in <see cref="Values"/>.</summary>
        public uint RatedMask => PresentMask & ~UnratedMask & ~FailedSpeedMask;

        /// <summary>Creates a whole-chart failed sentinel blob payload.</summary>
        public static MainBlobData FailedSentinel => new(MainBlobState.Failed, 0u, 0u, 0u, Array.Empty<uint>());

        /// <summary>Creates a whole-chart unsupported sentinel blob payload.</summary>
        public static MainBlobData UnsupportedSentinel => new(MainBlobState.Unsupported, 0u, 0u, 0u, Array.Empty<uint>());
    }

    /// <summary>Decoded contents of a packed <c>chart_ratings.skill_blob</c>.</summary>
    public readonly record struct SkillBlobData(ushort SlotMask, uint[]?[] SlotColumns);

    /// <summary>
    /// Deterministic bit-packed binary codec for <c>chart_ratings.main_blob</c>, <c>chart_ratings.skill_blob</c>,
    /// and <c>plays.chart_skillsets</c> (layout 1, documented in <c>docs/formats/rating-blob.md</c>).
    /// </summary>
    public static class RatingBlobCodec
    {
        /// <summary>Dated version of the packed rating blob layout (<c>docs/versions/rating-blob.md</c>).</summary>
        public const string Version = "2026-12-31";

        /// <summary>Layout identifier stored in byte 0 of <c>main_blob</c>.</summary>
        public const byte LayoutVersion = 1;

        /// <summary>Number of speeds on the 0.50x..2.00x grid in 0.05x steps.</summary>
        public const int GridSpeedCount = 31;

        /// <summary>Bitmask with all 31 grid speeds set.</summary>
        public const uint AllGridSpeedsMask = (1u << GridSpeedCount) - 1u;

        /// <summary>Maximum number of slots addressable by a 16-bit slot mask.</summary>
        public const int MaxSlotCount = 16;

        /// <summary>Maximum quantized thousandths value encodable in 20 bits (1048.575).</summary>
        public const uint MaxColumnValue = (1u << 20) - 1u;

        private const byte StateMask = 0x03;
        private const byte FlagHasUnratedMask = 0x04;
        private const byte FlagHasFailedSpeedMask = 0x08;
        private const byte ValidFlagsMask = StateMask | FlagHasUnratedMask | FlagHasFailedSpeedMask;

        private const int MaxRiceK = 14;
        private const int RiceEscapeQuotient = 12;
        private const int RiceEscapeBits = 26;
        private const int FirstValueBits = 20;
        private const int FirstDiffBits = 22;

        /// <summary>Maps a playback rate on the 0.50x..2.00x (0.05x step) grid to its index 0..30.</summary>
        public static bool TryGetSpeedIndex(double rate, out int index)
        {
            index = -1;
            if (!double.IsFinite(rate))
                return false;

            double scaled = (rate - 0.50) / 0.05;
            int rounded = (int)Math.Round(scaled);
            if ((uint)rounded >= GridSpeedCount)
                return false;

            double exact = (500 + 50 * rounded) / 1000.0;
            if (Math.Abs(rate - exact) > ChartRatings.RateTolerance)
                return false;

            index = rounded;
            return true;
        }

        /// <summary>Returns the exact playback rate for grid index <paramref name="index"/> (0..30).</summary>
        public static double SpeedAtIndex(int index)
        {
            if ((uint)index >= GridSpeedCount)
                throw new ArgumentOutOfRangeException(nameof(index), index, "ERR_RATING_BLOB_SPEED_INDEX: grid index must be 0..30.");
            return (500 + 50 * index) / 1000.0;
        }

        /// <summary>Quantizes a non-negative finite rating into thousandths, matching <see cref="ShownRating.Hundredths"/> when divided by 10.</summary>
        public static bool TryQuantizeThousandths(double value, out uint quantized)
        {
            quantized = 0;
            if (!double.IsFinite(value) || value < 0.0)
                return false;

            double scaled = Math.Floor(value * 1000.0 + 1e-8);
            if (scaled < 0.0 || scaled > MaxColumnValue)
                return false;

            quantized = (uint)scaled;
            return true;
        }

        /// <summary>Converts quantized thousandths back into a double rating value.</summary>
        public static double DequantizeThousandths(uint quantized) => quantized / 1000.0;

        /// <summary>Quantizes a non-negative finite rating into integer units of <c>10^-decimals</c> (floored, matching display truncation).</summary>
        public static bool TryQuantizeDecimals(double value, int decimals, out uint quantized)
        {
            quantized = 0;
            if (!double.IsFinite(value) || value < 0.0 || decimals is < 0 or > 6)
                return false;

            double scale = Pow10(decimals);
            double scaled = Math.Floor(value * scale + 1e-9);
            if (scaled < 0.0 || scaled > int.MaxValue)
                return false;

            quantized = (uint)scaled;
            return true;
        }

        /// <summary>Converts an integer value in <c>10^-decimals</c> back into a double.</summary>
        public static double DequantizeDecimals(uint quantized, int decimals) =>
            decimals is >= 0 and <= 6 ? quantized / Pow10(decimals) : quantized;

        private static double Pow10(int decimals) => decimals switch
        {
            0 => 1.0,
            1 => 10.0,
            2 => 100.0,
            3 => 1_000.0,
            4 => 10_000.0,
            5 => 100_000.0,
            6 => 1_000_000.0,
            _ => Math.Pow(10.0, decimals)
        };

        /// <summary>Encodes <paramref name="data"/> into layout 1 <c>main_blob</c> bytes.</summary>
        public static byte[] EncodeMainBlob(MainBlobData data)
        {
            if (data.State is MainBlobState.Failed or MainBlobState.Unsupported)
                return new[] { LayoutVersion, (byte)data.State };

            if (data.State != MainBlobState.Rated)
                throw new ArgumentOutOfRangeException(nameof(data), data.State, "ERR_RATING_BLOB_STATE_INVALID: unknown main_blob state.");
            if ((data.PresentMask & ~AllGridSpeedsMask) != 0u)
                throw new ArgumentOutOfRangeException(nameof(data), data.PresentMask, "ERR_RATING_BLOB_MASK_INVALID: present mask has bits above 30.");
            if ((data.UnratedMask & ~data.PresentMask) != 0u)
                throw new ArgumentException("ERR_RATING_BLOB_MASK_INVALID: unrated mask must be a subset of present mask.", nameof(data));
            if ((data.FailedSpeedMask & ~data.PresentMask) != 0u)
                throw new ArgumentException("ERR_RATING_BLOB_MASK_INVALID: failed speed mask must be a subset of present mask.", nameof(data));
            if ((data.UnratedMask & data.FailedSpeedMask) != 0u)
                throw new ArgumentException("ERR_RATING_BLOB_MASK_INVALID: unrated and failed speed masks must not overlap.", nameof(data));

            uint ratedMask = data.RatedMask;
            int expectedValues = BitOperations.PopCount(ratedMask);
            uint[] values = data.Values ?? Array.Empty<uint>();
            if (values.Length != expectedValues)
            {
                throw new ArgumentException(
                    $"ERR_RATING_BLOB_COUNT_MISMATCH: expected {expectedValues} rated values for mask 0x{ratedMask:X8}, got {values.Length}.",
                    nameof(data));
            }

            byte[] column = EncodeColumn(values);
            bool hasUnrated = data.UnratedMask != 0u;
            bool hasFailed = data.FailedSpeedMask != 0u;

            byte stateByte = (byte)MainBlobState.Rated;
            if (hasUnrated) stateByte |= FlagHasUnratedMask;
            if (hasFailed) stateByte |= FlagHasFailedSpeedMask;

            int headerLen = 2 + 4 + (hasUnrated ? 4 : 0) + (hasFailed ? 4 : 0);
            byte[] output = new byte[headerLen + column.Length];
            output[0] = LayoutVersion;
            output[1] = stateByte;
            int offset = 2;
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset, 4), data.PresentMask);
            offset += 4;
            if (hasUnrated)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset, 4), data.UnratedMask);
                offset += 4;
            }
            if (hasFailed)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset, 4), data.FailedSpeedMask);
                offset += 4;
            }

            column.CopyTo(output.AsSpan(offset));
            return output;
        }

        /// <summary>Decodes layout 1 <c>main_blob</c> bytes, rejecting truncated, malformed, or trailing-garbage payloads.</summary>
        public static bool TryDecodeMainBlob(ReadOnlySpan<byte> blob, out MainBlobData data)
        {
            data = default;
            if (blob.Length < 2 || blob[0] != LayoutVersion)
                return false;

            byte stateByte = blob[1];
            if ((stateByte & ~ValidFlagsMask) != 0)
                return false;

            byte rawState = (byte)(stateByte & StateMask);
            if (rawState == (byte)MainBlobState.Failed)
            {
                if (stateByte != (byte)MainBlobState.Failed || blob.Length != 2)
                    return false;
                data = MainBlobData.FailedSentinel;
                return true;
            }
            if (rawState == (byte)MainBlobState.Unsupported)
            {
                if (stateByte != (byte)MainBlobState.Unsupported || blob.Length != 2)
                    return false;
                data = MainBlobData.UnsupportedSentinel;
                return true;
            }
            if (rawState != (byte)MainBlobState.Rated)
                return false;

            bool hasUnrated = (stateByte & FlagHasUnratedMask) != 0;
            bool hasFailed = (stateByte & FlagHasFailedSpeedMask) != 0;
            int headerLen = 2 + 4 + (hasUnrated ? 4 : 0) + (hasFailed ? 4 : 0);
            if (blob.Length < headerLen)
                return false;

            int offset = 2;
            uint presentMask = BinaryPrimitives.ReadUInt32LittleEndian(blob.Slice(offset, 4));
            offset += 4;
            if ((presentMask & ~AllGridSpeedsMask) != 0u)
                return false;

            uint unratedMask = 0u;
            if (hasUnrated)
            {
                unratedMask = BinaryPrimitives.ReadUInt32LittleEndian(blob.Slice(offset, 4));
                offset += 4;
                if (unratedMask == 0u || (unratedMask & ~presentMask) != 0u)
                    return false;
            }

            uint failedSpeedMask = 0u;
            if (hasFailed)
            {
                failedSpeedMask = BinaryPrimitives.ReadUInt32LittleEndian(blob.Slice(offset, 4));
                offset += 4;
                if (failedSpeedMask == 0u || (failedSpeedMask & ~presentMask) != 0u || (failedSpeedMask & unratedMask) != 0u)
                    return false;
            }

            uint ratedMask = presentMask & ~unratedMask & ~failedSpeedMask;
            int ratedCount = BitOperations.PopCount(ratedMask);
            if (!TryDecodeColumn(blob.Slice(offset), ratedCount, out uint[] values))
                return false;

            data = new MainBlobData(MainBlobState.Rated, presentMask, unratedMask, failedSpeedMask, values);
            return true;
        }

        /// <summary>Encodes non-zero slot columns into <c>chart_ratings.skill_blob</c>, or returns null when no slot has a positive value.</summary>
        public static byte[]? EncodeSkillBlob(IReadOnlyList<uint[]?> slotColumns)
        {
            ArgumentNullException.ThrowIfNull(slotColumns);
            if (slotColumns.Count > MaxSlotCount)
                throw new ArgumentOutOfRangeException(nameof(slotColumns), slotColumns.Count, $"ERR_RATING_BLOB_SLOTS_EXCEEDED: at most {MaxSlotCount} slots are supported.");

            ushort slotMask = 0;
            var encodedCols = new List<byte[]>(slotColumns.Count);
            int? expectedLen = null;

            for (int s = 0; s < slotColumns.Count; s++)
            {
                uint[]? col = slotColumns[s];
                if (col == null || col.Length == 0)
                    continue;

                if (expectedLen.HasValue && col.Length != expectedLen.Value)
                    throw new ArgumentException("ERR_RATING_BLOB_SLOT_LENGTH_MISMATCH: all present skill columns must have equal length.", nameof(slotColumns));

                bool anyPositive = false;
                for (int i = 0; i < col.Length; i++)
                {
                    if (col[i] > 0u)
                    {
                        anyPositive = true;
                        break;
                    }
                }
                if (!anyPositive)
                    continue;

                expectedLen ??= col.Length;
                slotMask |= (ushort)(1u << s);
                encodedCols.Add(EncodeColumn(col));
            }

            if (slotMask == 0)
                return null;

            int totalBytes = 2;
            for (int i = 0; i < encodedCols.Count; i++)
                totalBytes += VarintByteLength((uint)encodedCols[i].Length) + encodedCols[i].Length;

            byte[] output = new byte[totalBytes];
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(0, 2), slotMask);
            int offset = 2;
            for (int i = 0; i < encodedCols.Count; i++)
            {
                byte[] col = encodedCols[i];
                offset += WriteVarint(output.AsSpan(offset), (uint)col.Length);
                col.CopyTo(output.AsSpan(offset));
                offset += col.Length;
            }
            return output;
        }

        /// <summary>Decodes <c>chart_ratings.skill_blob</c> into per-slot thousandths columns of length <paramref name="valueCount"/>.</summary>
        public static bool TryDecodeSkillBlob(ReadOnlySpan<byte> blob, int valueCount, int slotCount, out SkillBlobData data)
        {
            data = default;
            if (valueCount <= 0 || slotCount <= 0 || slotCount > MaxSlotCount || blob.Length < 2)
                return false;

            ushort slotMask = BinaryPrimitives.ReadUInt16LittleEndian(blob.Slice(0, 2));
            if (slotMask == 0)
                return false;
            uint validMask = slotCount == MaxSlotCount ? 0xFFFFu : (1u << slotCount) - 1u;
            if ((slotMask & ~validMask) != 0u)
                return false;

            var columns = new uint[]?[slotCount];
            int offset = 2;
            for (int s = 0; s < slotCount; s++)
            {
                if ((slotMask & (1u << s)) == 0u)
                    continue;

                if (!TryReadVarint(blob, ref offset, out uint colLen) || colLen > (uint)(blob.Length - offset))
                    return false;

                ReadOnlySpan<byte> colSlice = blob.Slice(offset, (int)colLen);
                offset += (int)colLen;
                if (!TryDecodeColumn(colSlice, valueCount, out uint[] values))
                    return false;

                bool anyPositive = false;
                for (int i = 0; i < values.Length; i++)
                {
                    if (values[i] > 0u)
                    {
                        anyPositive = true;
                        break;
                    }
                }
                if (!anyPositive)
                    return false;

                columns[s] = values;
            }

            if (offset != blob.Length)
                return false;

            data = new SkillBlobData(slotMask, columns);
            return true;
        }

        /// <summary>
        /// Encodes per-play slot values into <c>plays.chart_skillsets</c> (<c>u16</c> slot mask + unsigned LEB128 varint per
        /// non-zero slot). Returns null when every slot is zero.
        /// </summary>
        public static byte[]? EncodePlaySkillsets(ReadOnlySpan<uint> slotValues)
        {
            if (slotValues.Length > MaxSlotCount)
                throw new ArgumentOutOfRangeException(nameof(slotValues), slotValues.Length, $"ERR_RATING_BLOB_SLOTS_EXCEEDED: at most {MaxSlotCount} slots are supported.");

            ushort slotMask = 0;
            int totalBytes = 2;
            for (int s = 0; s < slotValues.Length; s++)
            {
                if (slotValues[s] == 0u)
                    continue;
                slotMask |= (ushort)(1u << s);
                totalBytes += VarintByteLength(slotValues[s]);
            }

            if (slotMask == 0)
                return null;

            byte[] output = new byte[totalBytes];
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(0, 2), slotMask);
            int offset = 2;
            for (int s = 0; s < slotValues.Length; s++)
            {
                if ((slotMask & (1u << s)) != 0u)
                    offset += WriteVarint(output.AsSpan(offset), slotValues[s]);
            }
            return output;
        }

        /// <summary>Encodes Mania <see cref="SkillsetRatings"/> into <c>plays.chart_skillsets</c> using <paramref name="calc"/>'s slots and decimals.</summary>
        public static byte[]? EncodePlaySkillsets(CalcInfo calc, SkillsetRatings skillsets)
        {
            ArgumentNullException.ThrowIfNull(calc);
            if (calc.Slots.Count == 0 || !skillsets.HasAnyPositive)
                return null;

            Span<double> raw = stackalloc double[calc.Slots.Count];
            Span<uint> quantized = stackalloc uint[calc.Slots.Count];
            RatingCatalog.ExtractManiaSlotValues(calc.Slots, skillsets, raw);
            for (int i = 0; i < raw.Length; i++)
                quantized[i] = TryQuantizeDecimals(raw[i], calc.Decimals, out uint q) ? q : 0u;
            return EncodePlaySkillsets(quantized);
        }

        /// <summary>Encodes RhythmTyper <see cref="SkillValues"/> into <c>plays.chart_skillsets</c> using <paramref name="calc"/>'s slots and decimals.</summary>
        public static byte[]? EncodePlaySkillsets(CalcInfo calc, SkillValues skills)
        {
            ArgumentNullException.ThrowIfNull(calc);
            if (calc.Slots.Count == 0)
                return null;

            Span<double> raw = stackalloc double[calc.Slots.Count];
            Span<uint> quantized = stackalloc uint[calc.Slots.Count];
            RatingCatalog.ExtractTypingSlotValues(calc.Slots, skills, raw);
            for (int i = 0; i < raw.Length; i++)
                quantized[i] = TryQuantizeDecimals(raw[i], calc.Decimals, out uint q) ? q : 0u;
            return EncodePlaySkillsets(quantized);
        }

        /// <summary>Decodes <c>plays.chart_skillsets</c> into a dense array of length <paramref name="slotCount"/>.</summary>
        public static bool TryDecodePlaySkillsets(ReadOnlySpan<byte> blob, int slotCount, out ushort slotMask, out uint[] slotValues)
        {
            slotMask = 0;
            slotValues = Array.Empty<uint>();
            if (slotCount <= 0 || slotCount > MaxSlotCount || blob.Length < 2)
                return false;

            slotMask = BinaryPrimitives.ReadUInt16LittleEndian(blob.Slice(0, 2));
            if (slotMask == 0)
                return false;
            uint validMask = slotCount == MaxSlotCount ? 0xFFFFu : (1u << slotCount) - 1u;
            if ((slotMask & ~validMask) != 0u)
                return false;

            var values = new uint[slotCount];
            int offset = 2;
            for (int s = 0; s < slotCount; s++)
            {
                if ((slotMask & (1u << s)) == 0u)
                    continue;
                if (!TryReadVarint(blob, ref offset, out uint val) || val == 0u)
                    return false;
                values[s] = val;
            }

            if (offset != blob.Length)
                return false;

            slotValues = values;
            return true;
        }

        /// <summary>
        /// Encodes a column of quantized thousandths values using 4-bit <c>k</c>, 20-bit <c>q[0]</c>,
        /// 22-bit zigzag first diff, and Golomb-Rice second diffs (MSB-first, zero-padded to whole bytes).
        /// </summary>
        public static byte[] EncodeColumn(ReadOnlySpan<uint> values)
        {
            int count = values.Length;
            if (count == 0)
                return Array.Empty<byte>();

            for (int i = 0; i < count; i++)
            {
                if (values[i] > MaxColumnValue)
                    throw new ArgumentOutOfRangeException(nameof(values), values[i], $"ERR_RATING_BLOB_VALUE_OUT_OF_RANGE: value {values[i]} exceeds {MaxColumnValue}.");
            }

            int bestK = 0;
            int totalBits = 4 + FirstValueBits;
            if (count >= 2)
                totalBits += FirstDiffBits;

            Span<ulong> secondDiffs = count >= 3
                ? (count <= 256 ? stackalloc ulong[count - 2] : new ulong[count - 2])
                : Span<ulong>.Empty;
            if (count >= 3)
            {
                for (int i = 2; i < count; i++)
                {
                    long d2 = (long)values[i] - 2L * values[i - 1] + values[i - 2];
                    secondDiffs[i - 2] = ZigZagEncode(d2);
                }

                int bestDiffBits = int.MaxValue;
                for (int k = 0; k <= MaxRiceK; k++)
                {
                    int bits = 0;
                    for (int i = 0; i < secondDiffs.Length; i++)
                    {
                        ulong q = secondDiffs[i] >> k;
                        bits += q < RiceEscapeQuotient ? (int)q + 1 + k : RiceEscapeQuotient + RiceEscapeBits;
                    }
                    if (bits < bestDiffBits)
                    {
                        bestDiffBits = bits;
                        bestK = k;
                    }
                }
                totalBits += bestDiffBits;
            }

            byte[] output = new byte[(totalBits + 7) >> 3];
            var writer = new BitWriter(output);
            writer.WriteBits((ulong)bestK, 4);
            writer.WriteBits(values[0], FirstValueBits);

            if (count >= 2)
            {
                long d1 = (long)values[1] - (long)values[0];
                writer.WriteBits(ZigZagEncode(d1), FirstDiffBits);
            }

            for (int i = 0; i < secondDiffs.Length; i++)
            {
                ulong z = secondDiffs[i];
                ulong q = z >> bestK;
                if (q < RiceEscapeQuotient)
                {
                    if (q > 0)
                        writer.WriteOnes((int)q);
                    writer.WriteBits(0UL, 1);
                    if (bestK > 0)
                        writer.WriteBits(z & ((1UL << bestK) - 1UL), bestK);
                }
                else
                {
                    writer.WriteOnes(RiceEscapeQuotient);
                    writer.WriteBits(z, RiceEscapeBits);
                }
            }

            return output;
        }

        /// <summary>Decodes a packed column of <paramref name="count"/> thousandths values, verifying exact length and bounds.</summary>
        public static bool TryDecodeColumn(ReadOnlySpan<byte> bytes, int count, out uint[] values)
        {
            values = Array.Empty<uint>();
            if (count < 0)
                return false;
            if (count == 0)
                return bytes.Length == 0;

            var reader = new BitReader(bytes);
            if (!reader.TryReadBits(4, out ulong rawK) || rawK > MaxRiceK)
                return false;
            int k = (int)rawK;
            if (count <= 2 && k != 0)
                return false;

            if (!reader.TryReadBits(FirstValueBits, out ulong q0) || q0 > MaxColumnValue)
                return false;

            var result = new uint[count];
            result[0] = (uint)q0;

            if (count >= 2)
            {
                if (!reader.TryReadBits(FirstDiffBits, out ulong z1))
                    return false;
                long v1 = (long)result[0] + ZigZagDecode(z1);
                if (v1 < 0 || v1 > MaxColumnValue)
                    return false;
                result[1] = (uint)v1;
            }

            for (int i = 2; i < count; i++)
            {
                int ones = 0;
                while (ones < RiceEscapeQuotient)
                {
                    if (!reader.TryReadBit(out int bit))
                        return false;
                    if (bit == 0)
                        break;
                    ones++;
                }

                ulong z;
                if (ones == RiceEscapeQuotient)
                {
                    if (!reader.TryReadBits(RiceEscapeBits, out z) || (z >> k) < RiceEscapeQuotient)
                        return false;
                }
                else
                {
                    ulong rem = 0;
                    if (k > 0 && !reader.TryReadBits(k, out rem))
                        return false;
                    z = ((ulong)ones << k) | rem;
                }

                long d2 = ZigZagDecode(z);
                long vi = 2L * result[i - 1] - result[i - 2] + d2;
                if (vi < 0 || vi > MaxColumnValue)
                    return false;
                result[i] = (uint)vi;
            }

            if (!reader.TryFinishExact())
                return false;

            values = result;
            return true;
        }

        private static ulong ZigZagEncode(long value) => (ulong)((value << 1) ^ (value >> 63));

        private static long ZigZagDecode(ulong encoded) => (long)(encoded >> 1) ^ -(long)(encoded & 1UL);

        private static int VarintByteLength(uint value)
        {
            int len = 1;
            while (value >= 0x80u)
            {
                value >>= 7;
                len++;
            }
            return len;
        }

        private static int WriteVarint(Span<byte> dest, uint value)
        {
            int written = 0;
            while (value >= 0x80u)
            {
                dest[written++] = (byte)((value & 0x7Fu) | 0x80u);
                value >>= 7;
            }
            dest[written++] = (byte)value;
            return written;
        }

        private static bool TryReadVarint(ReadOnlySpan<byte> src, ref int offset, out uint value)
        {
            value = 0;
            int shift = 0;
            for (int i = 0; i < 5; i++)
            {
                if (offset >= src.Length)
                    return false;
                byte b = src[offset++];
                if (i == 4 && (b & 0xF0) != 0)
                    return false;
                if (i > 0 && b == 0)
                    return false;
                value |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    return true;
                shift += 7;
            }
            return false;
        }

        private ref struct BitWriter
        {
            private readonly Span<byte> buffer;
            private int bitPos;

            public BitWriter(Span<byte> buffer)
            {
                this.buffer = buffer;
                bitPos = 0;
            }

            public void WriteOnes(int count)
            {
                WriteBits((1UL << count) - 1UL, count);
            }

            public void WriteBits(ulong value, int count)
            {
                for (int i = count - 1; i >= 0; i--)
                {
                    if (((value >> i) & 1UL) != 0UL)
                        buffer[bitPos >> 3] |= (byte)(1 << (7 - (bitPos & 7)));
                    bitPos++;
                }
            }
        }

        private ref struct BitReader
        {
            private readonly ReadOnlySpan<byte> buffer;
            private int bitPos;
            private readonly int totalBits;

            public BitReader(ReadOnlySpan<byte> buffer)
            {
                this.buffer = buffer;
                bitPos = 0;
                totalBits = buffer.Length * 8;
            }

            public bool TryReadBit(out int bit)
            {
                if (bitPos >= totalBits)
                {
                    bit = 0;
                    return false;
                }
                bit = (buffer[bitPos >> 3] >> (7 - (bitPos & 7))) & 1;
                bitPos++;
                return true;
            }

            public bool TryReadBits(int count, out ulong value)
            {
                value = 0;
                if (bitPos + count > totalBits)
                    return false;

                for (int i = 0; i < count; i++)
                {
                    int b = (buffer[bitPos >> 3] >> (7 - (bitPos & 7))) & 1;
                    value = (value << 1) | (uint)b;
                    bitPos++;
                }
                return true;
            }

            public bool TryFinishExact()
            {
                int remainingInByte = (8 - (bitPos & 7)) & 7;
                for (int i = 0; i < remainingInByte; i++)
                {
                    if (!TryReadBit(out int padBit) || padBit != 0)
                        return false;
                }
                return (bitPos >> 3) == buffer.Length;
            }
        }
    }
}
