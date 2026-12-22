using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using System.Text;

namespace OpenRT.Formats
{
    /// <summary>An unknown CBOR map entry preserved as its exact encoded key and value bytes.</summary>
    public readonly record struct CborRawEntry(ReadOnlyMemory<byte> EncodedKey, ReadOnlyMemory<byte> EncodedValue);

    /// <summary>
    /// Helpers over <see cref="System.Formats.Cbor"/> enforcing OpenRT's deterministic CBOR encoding on write and
    /// structural bounds (single root item, definite lengths, depth limit, remaining-bytes bounds, finite floats) on read.
    /// </summary>
    public static class DeterministicCbor
    {
        /// <summary>Default maximum container/tag nesting depth permitted by OpenRT formats.</summary>
        public const int DefaultMaxDepth = 8;

        /// <summary>Creates a canonical writer enforcing RFC 8949 section 4.2.1 deterministic encoding.</summary>
        public static CborWriter CreateWriter() =>
            new(CborConformanceMode.Canonical, convertIndefiniteLengthEncodings: false, allowMultipleRootLevelValues: false);

        /// <summary>
        /// Creates a reader for a single CBOR root item. When <paramref name="requireCanonical"/> is false (the default
        /// for OpenRT readers), valid non-deterministic encodings are accepted while duplicate map keys and invalid UTF-8
        /// are still rejected.
        /// </summary>
        public static CborReader CreateReader(ReadOnlyMemory<byte> data, bool requireCanonical = false) =>
            new(data, requireCanonical ? CborConformanceMode.Canonical : CborConformanceMode.Strict, allowMultipleRootLevelValues: false);

        /// <summary>Encodes a single root CBOR item using a canonical <see cref="CborWriter"/>.</summary>
        public static byte[] Encode(Action<CborWriter> write)
        {
            ArgumentNullException.ThrowIfNull(write);
            var writer = CreateWriter();
            write(writer);
            if (writer.CurrentDepth != 0)
                throw new InvalidOperationException("ERR_CBOR_INVALID: CBOR container was not closed before encoding.");

            byte[] encoded = writer.Encode();
            if (encoded.Length == 0)
                throw new InvalidOperationException("ERR_CBOR_EMPTY: no root CBOR item was written.");

            return encoded;
        }

        /// <summary>
        /// Validates that <paramref name="value"/> is finite and normalises <c>-0.0</c> to <c>+0.0</c>.
        /// </summary>
        public static double NormalizeFloat(double value)
        {
            if (!double.IsFinite(value))
                throw new ArgumentException("ERR_CBOR_FLOAT_NON_FINITE: CBOR floating-point value must be finite.", nameof(value));

            return value == 0.0 ? 0.0 : value;
        }

        /// <summary>
        /// Writes a finite IEEE-754 float in its shortest lossless width, normalising <c>-0.0</c> to <c>+0.0</c>
        /// (<c>0xF90000</c>).
        /// </summary>
        public static void WriteFiniteDouble(CborWriter writer, double value)
        {
            ArgumentNullException.ThrowIfNull(writer);
            writer.WriteDouble(NormalizeFloat(value));
        }

        /// <summary>Reads a CBOR float (half, single, or double) and rejects NaN, infinity, or non-float items.</summary>
        public static double ReadFiniteDouble(CborReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            if (state is not (CborReaderState.HalfPrecisionFloat or CborReaderState.SinglePrecisionFloat or CborReaderState.DoublePrecisionFloat))
                throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR floating-point value, found {state}.");

            double value = WrapCborRead(() => reader.ReadDouble());
            if (!double.IsFinite(value))
                throw new InvalidDataException("ERR_CBOR_FLOAT_NON_FINITE: CBOR floating-point value cannot be NaN or infinity.");

            return value;
        }

        /// <summary>Reads a CBOR integer or float as a finite <see cref="double"/>.</summary>
        public static double ReadFiniteNumber(CborReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            return state switch
            {
                CborReaderState.UnsignedInteger => WrapCborRead(() => (double)reader.ReadUInt64()),
                CborReaderState.NegativeInteger => WrapCborRead(() => -1.0 - reader.ReadCborNegativeIntegerRepresentation()),
                CborReaderState.HalfPrecisionFloat or CborReaderState.SinglePrecisionFloat or CborReaderState.DoublePrecisionFloat => ReadFiniteDouble(reader),
                _ => throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR number, found {state}.")
            };
        }

        /// <summary>
        /// Enters a definite-length CBOR array after checking depth and remaining-bytes bounds before allocation.
        /// </summary>
        public static int ReadDefiniteArrayLength(CborReader reader, int maxDepth = DefaultMaxDepth)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            if (state != CborReaderState.StartArray)
                throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR array, found {state}.");

            if (reader.CurrentDepth + 1 > maxDepth)
                throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");

            int? length = WrapCborRead(() => reader.ReadStartArray());
            if (length is null)
                throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR arrays are not allowed.");

            if (length.Value > reader.BytesRemaining)
                throw new InvalidDataException($"ERR_CBOR_LENGTH_EXCEEDS_REMAINING: array length {length.Value} exceeds remaining {reader.BytesRemaining} bytes.");

            return length.Value;
        }

        /// <summary>
        /// Enters a definite-length CBOR map after checking depth and remaining-bytes bounds before allocation.
        /// </summary>
        public static int ReadDefiniteMapLength(CborReader reader, int maxDepth = DefaultMaxDepth)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            if (state != CborReaderState.StartMap)
                throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR map, found {state}.");

            if (reader.CurrentDepth + 1 > maxDepth)
                throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");

            int? length = WrapCborRead(() => reader.ReadStartMap());
            if (length is null)
                throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR maps are not allowed.");

            if ((long)length.Value * 2L > reader.BytesRemaining)
                throw new InvalidDataException($"ERR_CBOR_LENGTH_EXCEEDS_REMAINING: map length {length.Value} exceeds remaining {reader.BytesRemaining} bytes.");

            return length.Value;
        }

        /// <summary>Reads a definite-length UTF-8 text string up to <paramref name="maxUtf8Bytes"/> bytes.</summary>
        public static string ReadDefiniteTextString(CborReader reader, int maxUtf8Bytes = int.MaxValue)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            if (state == CborReaderState.StartIndefiniteLengthTextString)
                throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR text strings are not allowed.");
            if (state != CborReaderState.TextString)
                throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR text string, found {state}.");

            string text = WrapCborRead(() => reader.ReadTextString());
            if (Encoding.UTF8.GetByteCount(text) > maxUtf8Bytes)
                throw new InvalidDataException($"ERR_CBOR_LIMIT_EXCEEDED: text string exceeds {maxUtf8Bytes} UTF-8 bytes.");

            return text;
        }

        /// <summary>Reads a definite-length byte string up to <paramref name="maxBytes"/> bytes.</summary>
        public static byte[] ReadDefiniteByteString(CborReader reader, int maxBytes = int.MaxValue)
        {
            ArgumentNullException.ThrowIfNull(reader);
            var state = WrapCborRead(() => reader.PeekState());
            if (state == CborReaderState.StartIndefiniteLengthByteString)
                throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR byte strings are not allowed.");
            if (state != CborReaderState.ByteString)
                throw new InvalidDataException($"ERR_CBOR_TYPE_MISMATCH: expected CBOR byte string, found {state}.");

            byte[] bytes = WrapCborRead(() => reader.ReadByteString());
            if (bytes.Length > maxBytes)
                throw new InvalidDataException($"ERR_CBOR_LIMIT_EXCEEDED: byte string exceeds {maxBytes} bytes.");

            return bytes;
        }

        /// <summary>
        /// Reads and validates one complete CBOR value as its exact raw stored bytes for unknown-key preservation.
        /// </summary>
        public static ReadOnlyMemory<byte> ReadRawValue(CborReader reader, int maxDepth = DefaultMaxDepth)
        {
            ArgumentNullException.ThrowIfNull(reader);
            int remainingDepth = maxDepth - reader.CurrentDepth;
            if (remainingDepth < 0)
                throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");

            ReadOnlyMemory<byte> raw = WrapCborRead(() => reader.ReadEncodedValue());
            Validate(raw, remainingDepth, reader.ConformanceMode == CborConformanceMode.Canonical);
            return raw;
        }

        /// <summary>
        /// Writes a definite-length CBOR map with sorted unsigned integer keys, merging known fields with preserved
        /// raw unknown fields.
        /// </summary>
        public static void WriteSortedUIntMap(
            CborWriter writer,
            IEnumerable<(ulong Key, Action<CborWriter> WriteValue)> knownFields,
            IReadOnlyDictionary<ulong, ReadOnlyMemory<byte>>? unknownFields = null,
            IEnumerable<CborRawEntry>? extraUnknownEntries = null)
        {
            ArgumentNullException.ThrowIfNull(writer);
            ArgumentNullException.ThrowIfNull(knownFields);

            var uintEntries = new List<(ulong Key, Action<CborWriter>? WriteKnown, ReadOnlyMemory<byte> RawValue)>();
            foreach (var (key, writeValue) in knownFields)
            {
                ArgumentNullException.ThrowIfNull(writeValue);
                uintEntries.Add((key, writeValue, default));
            }
            if (unknownFields != null)
            {
                foreach (var (key, rawValue) in unknownFields)
                    uintEntries.Add((key, null, rawValue));
            }

            uintEntries.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 1; i < uintEntries.Count; i++)
            {
                if (uintEntries[i].Key == uintEntries[i - 1].Key)
                    throw new ArgumentException($"ERR_CBOR_DUPLICATE_KEY: duplicate CBOR map key {uintEntries[i].Key}.");
            }
            List<CborRawEntry>? extras = extraUnknownEntries is null ? null : new List<CborRawEntry>(extraUnknownEntries);
            writer.WriteStartMap(uintEntries.Count + (extras?.Count ?? 0));
            foreach (var (key, writeKnown, rawValue) in uintEntries)
            {
                writer.WriteUInt64(key);
                if (writeKnown != null)
                    writeKnown(writer);
                else
                    writer.WriteEncodedValue(rawValue.Span);
            }
            if (extras != null)
            {
                foreach (var extra in extras)
                {
                    writer.WriteEncodedValue(extra.EncodedKey.Span);
                    writer.WriteEncodedValue(extra.EncodedValue.Span);
                }
            }
            writer.WriteEndMap();
        }

        /// <summary>
        /// Validates that <paramref name="data"/> holds exactly one complete CBOR item with definite lengths,
        /// nesting depth at most <paramref name="maxDepth"/>, valid UTF-8, unique map keys, and lengths bounded
        /// by remaining bytes.
        /// </summary>
        public static void Validate(ReadOnlyMemory<byte> data, int maxDepth = DefaultMaxDepth, bool requireCanonical = false)
        {
            if (maxDepth < 0)
                throw new ArgumentOutOfRangeException(nameof(maxDepth), maxDepth, "ERR_CBOR_DEPTH_EXCEEDED: maxDepth cannot be negative.");
            if (data.IsEmpty)
                throw new InvalidDataException("ERR_CBOR_EMPTY: CBOR payload is empty.");

            var reader = CreateReader(data, requireCanonical);
            ValidateValue(reader, data, 0, maxDepth, requireCanonical);

            if (reader.BytesRemaining != 0)
                throw new InvalidDataException($"ERR_CBOR_TRAILING_BYTES: unexpected {reader.BytesRemaining} trailing bytes after root CBOR item.");
            if (WrapCborRead(() => reader.PeekState()) != CborReaderState.Finished)
                throw new InvalidDataException("ERR_CBOR_INVALID: incomplete CBOR root item.");
        }

        private static void ValidateValue(CborReader reader, ReadOnlyMemory<byte> rootData, int currentDepth, int maxDepth, bool requireCanonical)
        {
            int offset = rootData.Length - reader.BytesRemaining;
            CheckItemHeaderBounds(rootData.Span[offset..]);

            var state = WrapCborRead(() => reader.PeekState());
            switch (state)
            {
                case CborReaderState.StartArray:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");
                    int count = ReadDefiniteArrayLength(reader, maxDepth);
                    for (int i = 0; i < count; i++)
                        ValidateValue(reader, rootData, nextDepth, maxDepth, requireCanonical);
                    WrapCborRead(() => reader.ReadEndArray());
                    break;
                }
                case CborReaderState.StartMap:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");
                    int count = ReadDefiniteMapLength(reader, maxDepth);
                    for (int i = 0; i < count; i++)
                    {
                        ValidateValue(reader, rootData, nextDepth, maxDepth, requireCanonical);
                        ValidateValue(reader, rootData, nextDepth, maxDepth, requireCanonical);
                    }
                    WrapCborRead(() => reader.ReadEndMap());
                    break;
                }
                case CborReaderState.Tag:
                {
                    int nextDepth = currentDepth + 1;
                    if (nextDepth > maxDepth)
                        throw new InvalidDataException($"ERR_CBOR_DEPTH_EXCEEDED: CBOR nesting depth exceeds limit {maxDepth}.");
                    WrapCborRead(() => reader.ReadTag());
                    ValidateValue(reader, rootData, nextDepth, maxDepth, requireCanonical);
                    break;
                }
                case CborReaderState.StartIndefiniteLengthByteString:
                case CborReaderState.StartIndefiniteLengthTextString:
                    throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR strings are not allowed.");
                case CborReaderState.UnsignedInteger:
                case CborReaderState.NegativeInteger:
                case CborReaderState.ByteString:
                case CborReaderState.TextString:
                case CborReaderState.SimpleValue:
                case CborReaderState.Null:
                case CborReaderState.Boolean:
                    WrapCborRead(() => reader.SkipValue());
                    break;
                case CborReaderState.HalfPrecisionFloat:
                case CborReaderState.SinglePrecisionFloat:
                case CborReaderState.DoublePrecisionFloat:
                    if (requireCanonical)
                    {
                        ReadOnlyMemory<byte> rawSlice = WrapCborRead(() => reader.ReadEncodedValue());
                        var floatReader = CreateReader(rawSlice, requireCanonical: true);
                        double value = ReadFiniteDouble(floatReader);
                        byte[] canonicalFloat = Encode(w => WriteFiniteDouble(w, value));
                        if (!rawSlice.Span.SequenceEqual(canonicalFloat))
                            throw new InvalidDataException("ERR_CBOR_INVALID: non-canonical float encoding.");
                    }
                    else
                    {
                        WrapCborRead(() => reader.SkipValue());
                    }
                    break;
                default:
                    throw new InvalidDataException($"ERR_CBOR_INVALID: unexpected CBOR state {state}.");
            }
        }

        private static void CheckItemHeaderBounds(ReadOnlySpan<byte> remaining)
        {
            if (remaining.IsEmpty)
                throw new InvalidDataException("ERR_CBOR_TRUNCATED: unexpected end of CBOR payload.");

            byte initial = remaining[0];
            int majorType = initial >> 5;
            int additionalInfo = initial & 0x1F;

            if (additionalInfo == 31)
            {
                if (majorType is 2 or 3 or 4 or 5)
                    throw new InvalidDataException("ERR_CBOR_INDEFINITE_LENGTH: indefinite-length CBOR items are not allowed.");
                throw new InvalidDataException("ERR_CBOR_INVALID: unexpected CBOR additional info 31.");
            }

            if (additionalInfo >= 28)
                throw new InvalidDataException($"ERR_CBOR_INVALID: reserved CBOR additional info {additionalInfo}.");

            int headerBytes = additionalInfo switch
            {
                < 24 => 1,
                24 => 2,
                25 => 3,
                26 => 5,
                27 => 9,
                _ => 1
            };

            if (remaining.Length < headerBytes)
                throw new InvalidDataException("ERR_CBOR_TRUNCATED: truncated CBOR item header.");

            ulong argument = additionalInfo switch
            {
                < 24 => (ulong)additionalInfo,
                24 => remaining[1],
                25 => BinaryPrimitives.ReadUInt16BigEndian(remaining.Slice(1, 2)),
                26 => BinaryPrimitives.ReadUInt32BigEndian(remaining.Slice(1, 4)),
                27 => BinaryPrimitives.ReadUInt64BigEndian(remaining.Slice(1, 8)),
                _ => 0
            };

            ulong payloadRemaining = (ulong)(remaining.Length - headerBytes);
            if (majorType is 2 or 3 or 4 && argument > payloadRemaining)
                throw new InvalidDataException($"ERR_CBOR_LENGTH_EXCEEDS_REMAINING: CBOR item length {argument} exceeds remaining {payloadRemaining} bytes.");
            if (majorType == 5 && argument > payloadRemaining / 2)
                throw new InvalidDataException($"ERR_CBOR_LENGTH_EXCEEDS_REMAINING: CBOR map length {argument} exceeds remaining {payloadRemaining} bytes.");
        }

        private static T WrapCborRead<T>(Func<T> read)
        {
            try
            {
                return read();
            }
            catch (CborContentException ex)
            {
                throw MapCborContentException(ex);
            }
        }

        private static void WrapCborRead(Action read)
        {
            try
            {
                read();
            }
            catch (CborContentException ex)
            {
                throw MapCborContentException(ex);
            }
        }

        private static InvalidDataException MapCborContentException(CborContentException ex)
        {
            if (ex.Message.Contains("exceeds available buffer size", StringComparison.OrdinalIgnoreCase))
                return new InvalidDataException($"ERR_CBOR_LENGTH_EXCEEDS_REMAINING: {ex.Message}", ex);
            return new InvalidDataException($"ERR_CBOR_INVALID: {ex.Message}", ex);
        }
    }
}
