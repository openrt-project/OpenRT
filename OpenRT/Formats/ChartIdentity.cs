using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Security.Cryptography;

namespace OpenRT.Formats
{
    /// <summary>
    /// Computes chart identities from raw CBOR byte slices of a map's timing points (<c>map[17]</c>) and each chart's
    /// play map (<c>map[18][i][4]</c>), as specified in <c>docs/formats/ortm.md</c>.
    /// </summary>
    public static class ChartIdentity
    {
        public const int MapKeyTimingPoints = 17;
        public const int MapKeyCharts = 18;
        public const int ChartKeyPlay = 4;
        public const int DigestByteLength = 32;
        public const int HexLength = 64;

        private const int StackBufferLimit = 4096;

        /// <summary>
        /// Computes the raw 32-byte SHA-256 digest of <paramref name="timingPointsBytes"/> followed directly by
        /// <paramref name="playMapBytes"/> with no separator or re-encoding.
        /// </summary>
        public static byte[] ComputeHash(ReadOnlySpan<byte> timingPointsBytes, ReadOnlySpan<byte> playMapBytes)
        {
            byte[] digest = new byte[DigestByteLength];
            long totalLength = (long)timingPointsBytes.Length + playMapBytes.Length;

            if (totalLength <= StackBufferLimit)
            {
                Span<byte> combined = stackalloc byte[(int)totalLength];
                timingPointsBytes.CopyTo(combined);
                playMapBytes.CopyTo(combined[timingPointsBytes.Length..]);
                SHA256.HashData(combined, digest);
                return digest;
            }

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hasher.AppendData(timingPointsBytes);
            hasher.AppendData(playMapBytes);
            hasher.GetHashAndReset(digest);
            return digest;
        }

        /// <summary>
        /// Computes the 64-character lowercase hexadecimal chart identity from raw <paramref name="timingPointsBytes"/>
        /// and <paramref name="playMapBytes"/>.
        /// </summary>
        public static string Compute(ReadOnlySpan<byte> timingPointsBytes, ReadOnlySpan<byte> playMapBytes) =>
            Convert.ToHexStringLower(ComputeHash(timingPointsBytes, playMapBytes));

        /// <summary>
        /// Computes the 64-character lowercase hexadecimal chart identity directly from in-memory model objects using
        /// the exact canonical CBOR encoders used by <see cref="OrtmPackage.EncodeMapCbor"/>.
        /// A package hashes every chart against its one shared timing list, so a mounted measure chart can have another
        /// identity there.
        /// </summary>
        public static string ComputeFromModel(IReadOnlyList<OrtmTimingPoint> mapTimingPoints, OrtmPlay play)
        {
            ArgumentNullException.ThrowIfNull(mapTimingPoints);
            ArgumentNullException.ThrowIfNull(play);
            if (mapTimingPoints.Count == 0)
                throw new InvalidDataException("ERR_ORTM_FIELD_INVALID: map must contain at least one timing point.");
            if (mapTimingPoints.Count > OrtmPackage.MaxTimingPoints)
                throw new InvalidDataException($"ERR_ORTM_LIMIT_EXCEEDED: timing point count {mapTimingPoints.Count} exceeds limit {OrtmPackage.MaxTimingPoints}.");

            byte[] timingPointsBytes = OrtmPackage.EncodeTimingPoints(mapTimingPoints);
            byte[] playMapBytes = OrtmPackage.EncodePlayMap(play, chartIndex: 0);
            return Compute(timingPointsBytes, playMapBytes);
        }

        /// <summary>
        /// Slices the exact stored CBOR bytes of <c>map[17]</c> (<c>timingPoints</c>) and each chart's <c>map[18][i][4]</c>
        /// (<c>play</c>) directly from <paramref name="mapCborBytes"/> without re-encoding, returning one 64-character
        /// lowercase hexadecimal identity per chart in listed order.
        /// </summary>
        public static IReadOnlyList<string> ExtractChartIdentities(
            ReadOnlyMemory<byte> mapCborBytes,
            int maxDepth = DeterministicCbor.DefaultMaxDepth)
        {
            DeterministicCbor.Validate(mapCborBytes, maxDepth, requireCanonical: false);

            var reader = DeterministicCbor.CreateReader(mapCborBytes, requireCanonical: false);
            if (reader.PeekState() != CborReaderState.StartMap)
                throw new InvalidDataException($"ERR_ORTM_CBOR_INVALID: map.cbor root must be a CBOR map, found {reader.PeekState()}.");

            int rootCount = DeterministicCbor.ReadDefiniteMapLength(reader, maxDepth);
            ReadOnlyMemory<byte>? timingPointsBytes = null;
            List<ReadOnlyMemory<byte>>? playMaps = null;

            for (int i = 0; i < rootCount; i++)
            {
                if (reader.PeekState() != CborReaderState.UnsignedInteger)
                {
                    reader.SkipValue();
                    reader.SkipValue();
                    continue;
                }

                ulong key = reader.ReadUInt64();
                if (key == MapKeyTimingPoints)
                {
                    if (reader.PeekState() != CborReaderState.StartArray)
                        throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map key {MapKeyTimingPoints} (timingPoints) must be a CBOR array.");
                    timingPointsBytes = reader.ReadEncodedValue();
                }
                else if (key == MapKeyCharts)
                {
                    playMaps = ReadChartPlayMaps(reader, maxDepth);
                }
                else
                {
                    reader.SkipValue();
                }
            }

            reader.ReadEndMap();

            if (timingPointsBytes is null)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map.cbor is missing key {MapKeyTimingPoints} (timingPoints).");
            if (playMaps is null)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map.cbor is missing key {MapKeyCharts} (charts).");

            var identities = new string[playMaps.Count];
            ReadOnlySpan<byte> timingSpan = timingPointsBytes.Value.Span;
            for (int i = 0; i < playMaps.Count; i++)
                identities[i] = Compute(timingSpan, playMaps[i].Span);

            return identities;
        }

        private static List<ReadOnlyMemory<byte>> ReadChartPlayMaps(CborReader reader, int maxDepth)
        {
            if (reader.PeekState() != CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_ORTM_FIELD_INVALID: map key {MapKeyCharts} (charts) must be a CBOR array.");

            int chartCount = DeterministicCbor.ReadDefiniteArrayLength(reader, maxDepth);
            var playMaps = new List<ReadOnlyMemory<byte>>(chartCount);

            for (int i = 0; i < chartCount; i++)
            {
                if (reader.PeekState() != CborReaderState.StartMap)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart at index {i} must be a CBOR map.");

                int fieldCount = DeterministicCbor.ReadDefiniteMapLength(reader, maxDepth);
                ReadOnlyMemory<byte>? playBytes = null;

                for (int j = 0; j < fieldCount; j++)
                {
                    if (reader.PeekState() != CborReaderState.UnsignedInteger)
                    {
                        reader.SkipValue();
                        reader.SkipValue();
                        continue;
                    }

                    ulong fieldKey = reader.ReadUInt64();
                    if (fieldKey == ChartKeyPlay)
                    {
                        if (reader.PeekState() != CborReaderState.StartMap)
                            throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart {i} key {ChartKeyPlay} (play) must be a CBOR map.");
                        playBytes = reader.ReadEncodedValue();
                    }
                    else
                    {
                        reader.SkipValue();
                    }
                }

                reader.ReadEndMap();
                if (playBytes is null)
                    throw new InvalidDataException($"ERR_ORTM_CHART_INVALID: chart at index {i} is missing key {ChartKeyPlay} (play).");

                playMaps.Add(playBytes.Value);
            }

            reader.ReadEndArray();
            return playMaps;
        }
    }
}
