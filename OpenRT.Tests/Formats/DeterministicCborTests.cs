using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.IO;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class DeterministicCborTests
    {
        [TestCase(0UL, "00")]
        [TestCase(1UL, "01")]
        [TestCase(10UL, "0a")]
        [TestCase(23UL, "17")]
        [TestCase(24UL, "1818")]
        [TestCase(25UL, "1819")]
        [TestCase(100UL, "1864")]
        [TestCase(1000UL, "1903e8")]
        [TestCase(1000000UL, "1a000f4240")]
        [TestCase(1000000000000UL, "1b000000e8d4a51000")]
        [TestCase(18446744073709551615UL, "1bffffffffffffffff")]
        public void Rfc8949AppendixAUnsignedIntegersEncodeDeterministically(ulong value, string expectedHex)
        {
            byte[] encoded = DeterministicCbor.Encode(w => w.WriteUInt64(value));
            Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo(expectedHex));
            DeterministicCbor.Validate(encoded, requireCanonical: true);
            var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
            Assert.That(reader.ReadUInt64(), Is.EqualTo(value));
        }

        [TestCase(-1L, "20")]
        [TestCase(-10L, "29")]
        [TestCase(-100L, "3863")]
        [TestCase(-1000L, "3903e7")]
        public void Rfc8949AppendixANegativeIntegersEncodeDeterministically(long value, string expectedHex)
        {
            byte[] encoded = DeterministicCbor.Encode(w => w.WriteInt64(value));
            Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo(expectedHex));
            DeterministicCbor.Validate(encoded, requireCanonical: true);
            var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
            Assert.That(reader.ReadInt64(), Is.EqualTo(value));
        }

        [TestCase(0.0, "f90000")]
        [TestCase(-0.0, "f90000")]
        [TestCase(1.0, "f93c00")]
        [TestCase(1.5, "f93e00")]
        [TestCase(65504.0, "f97bff")]
        [TestCase(5.960464477539063e-8, "f90001")]
        [TestCase(0.00006103515625, "f90400")]
        [TestCase(-4.0, "f9c400")]
        [TestCase(100000.0, "fa47c35000")]
        [TestCase(3.4028234663852886e+38, "fa7f7fffff")]
        [TestCase(1.1, "fb3ff199999999999a")]
        [TestCase(1.0e+300, "fb7e37e43c8800759c")]
        [TestCase(-4.1, "fbc010666666666666")]
        public void Rfc8949AppendixAFloatsAndNegativeZeroEncodeAsShortestLosslessWidth(double value, string expectedHex)
        {
            byte[] encoded = DeterministicCbor.Encode(w => DeterministicCbor.WriteFiniteDouble(w, value));
            Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo(expectedHex));
            DeterministicCbor.Validate(encoded, requireCanonical: true);

            var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
            double decoded = DeterministicCbor.ReadFiniteDouble(reader);
            Assert.That(decoded, Is.EqualTo(value == 0.0 ? 0.0 : value));
            Assert.That(BitConverter.DoubleToInt64Bits(decoded), Is.Not.EqualTo(BitConverter.DoubleToInt64Bits(-0.0)));
        }

        [TestCase("", "60")]
        [TestCase("a", "6161")]
        [TestCase("IETF", "6449455446")]
        [TestCase("\"\\", "62225c")]
        [TestCase("\u00fc", "62c3bc")]
        [TestCase("\u6c34", "63e6b0b4")]
        [TestCase("\U00010151", "64f0908591")]
        public void Rfc8949AppendixATextStringsEncodeDeterministically(string value, string expectedHex)
        {
            byte[] encoded = DeterministicCbor.Encode(w => w.WriteTextString(value));
            Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo(expectedHex));
            var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
            Assert.That(DeterministicCbor.ReadDefiniteTextString(reader), Is.EqualTo(value));
        }

        [Test]
        public void Rfc8949AppendixACollectionsBytesSimplesAndTagsEncodeDeterministically()
        {
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => w.WriteBoolean(false))), Is.EqualTo("f4"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => w.WriteBoolean(true))), Is.EqualTo("f5"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => w.WriteNull())), Is.EqualTo("f6"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => w.WriteByteString(Array.Empty<byte>()))), Is.EqualTo("40"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => w.WriteByteString(new byte[] { 1, 2, 3, 4 }))), Is.EqualTo("4401020304"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w => { w.WriteStartArray(0); w.WriteEndArray(); })), Is.EqualTo("80"));
            Assert.That(Convert.ToHexStringLower(DeterministicCbor.Encode(w =>
            {
                w.WriteTag((CborTag)1);
                w.WriteUInt64(1363896240);
            })), Is.EqualTo("c11a514b67b0"));

            byte[] nested = DeterministicCbor.Encode(w =>
            {
                w.WriteStartArray(3);
                w.WriteInt32(1);
                w.WriteStartArray(2);
                w.WriteInt32(2);
                w.WriteInt32(3);
                w.WriteEndArray();
                w.WriteStartArray(2);
                w.WriteInt32(4);
                w.WriteInt32(5);
                w.WriteEndArray();
                w.WriteEndArray();
            });
            Assert.That(Convert.ToHexStringLower(nested), Is.EqualTo("8301820203820405"));

            byte[] map = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(5);
                w.WriteTextString("aa"); w.WriteInt32(5);
                w.WriteInt32(-1); w.WriteInt32(3);
                w.WriteInt32(100); w.WriteInt32(2);
                w.WriteTextString("z"); w.WriteInt32(4);
                w.WriteInt32(10); w.WriteInt32(1);
                w.WriteEndMap();
            });
            Assert.That(Convert.ToHexStringLower(map), Is.EqualTo("a50a012003186402617a0462616105"));

            byte[] uintMap = DeterministicCbor.Encode(w => DeterministicCbor.WriteSortedUIntMap(w,
                new (ulong, Action<CborWriter>)[]
                {
                    (100000, cw => cw.WriteUInt64(6)),
                    (23, cw => cw.WriteUInt64(2)),
                    (0, cw => cw.WriteUInt64(0)),
                    (1000, cw => cw.WriteUInt64(5)),
                    (24, cw => cw.WriteUInt64(3)),
                    (10, cw => cw.WriteUInt64(1)),
                    (100, cw => cw.WriteUInt64(4))
                }));
            Assert.That(Convert.ToHexStringLower(uintMap), Is.EqualTo("a700000a0117021818031864041903e8051a000186a006"));
        }

        [Test]
        public void SortedUIntMapPreservesUnknownRawValuesAndSortsKeys()
        {
            byte[] source = DeterministicCbor.Encode(w =>
            {
                w.WriteStartMap(4);
                w.WriteUInt64(25);
                w.WriteStartArray(2); w.WriteTextString("extra"); w.WriteInt32(42); w.WriteEndArray();
                w.WriteUInt64(1); w.WriteTextString("one");
                w.WriteUInt64(9); w.WriteBoolean(true);
                w.WriteUInt64(0); w.WriteUInt64(1);
                w.WriteEndMap();
            });

            var reader = DeterministicCbor.CreateReader(source, requireCanonical: true);
            int count = DeterministicCbor.ReadDefiniteMapLength(reader);
            var unknown = new Dictionary<ulong, ReadOnlyMemory<byte>>();
            string? key1Value = null;
            for (int i = 0; i < count; i++)
            {
                ulong k = reader.ReadUInt64();
                if (k == 1) key1Value = DeterministicCbor.ReadDefiniteTextString(reader);
                else if (k == 0) reader.ReadUInt64();
                else unknown[k] = DeterministicCbor.ReadRawValue(reader);
            }
            reader.ReadEndMap();

            byte[] resaved = DeterministicCbor.Encode(w => DeterministicCbor.WriteSortedUIntMap(w,
                new (ulong, Action<CborWriter>)[]
                {
                    (1, cw => cw.WriteTextString(key1Value!)),
                    (0, cw => cw.WriteUInt64(1))
                },
                unknown));

            Assert.That(resaved, Is.EqualTo(source));
        }

        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void WriteFiniteDoubleRejectsNonFiniteValues(double value)
        {
            Assert.That(
                () => DeterministicCbor.Encode(w => DeterministicCbor.WriteFiniteDouble(w, value)),
                Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_CBOR_FLOAT_NON_FINITE"));
        }

        [TestCase("f97e00")]
        [TestCase("f97c00")]
        [TestCase("f9fc00")]
        [TestCase("fa7fc00000")]
        [TestCase("fb7ff8000000000000")]
        public void ReadFiniteDoubleRejectsNonFiniteEncodedFloats(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            var reader = DeterministicCbor.CreateReader(data);
            Assert.That(
                () => DeterministicCbor.ReadFiniteDouble(reader),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_FLOAT_NON_FINITE"));
        }

        [Test]
        public void EmptyAndTrailingBytePayloadsAreRejected()
        {
            Assert.That(
                () => DeterministicCbor.Validate(Array.Empty<byte>()),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_EMPTY"));

            Assert.That(
                () => DeterministicCbor.Validate(Convert.FromHexString("0102")),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_TRAILING_BYTES"));

            Assert.That(
                () => DeterministicCbor.Validate(Convert.FromHexString("a000")),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_TRAILING_BYTES"));
        }

        [TestCase("9f01ff")]
        [TestCase("bf616101ff")]
        [TestCase("5f4101ff")]
        [TestCase("7f6161ff")]
        public void IndefiniteLengthCborItemsAreRejected(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            Assert.That(
                () => DeterministicCbor.Validate(data, requireCanonical: false),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INDEFINITE_LENGTH"));
            Assert.That(
                () => DeterministicCbor.Validate(data, requireCanonical: true),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INDEFINITE_LENGTH"));
        }

        [Test]
        public void NestingDepthAtLimitPassesAndAboveLimitFails()
        {
            byte[] depth8 = Convert.FromHexString("818181818181818101");
            byte[] depth9 = Convert.FromHexString("81818181818181818101");
            byte[] tagDepth9 = Convert.FromHexString("c1c1c1c1c1c1c1c1c100");

            Assert.That(() => DeterministicCbor.Validate(depth8), Throws.Nothing);
            Assert.That(
                () => DeterministicCbor.Validate(depth9),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_DEPTH_EXCEEDED"));
            Assert.That(
                () => DeterministicCbor.Validate(tagDepth9),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_DEPTH_EXCEEDED"));

            byte[] nestedInMap = Convert.FromHexString("a101" + "818181818181818101");
            var reader = DeterministicCbor.CreateReader(nestedInMap);
            Assert.That(DeterministicCbor.ReadDefiniteMapLength(reader), Is.EqualTo(1));
            Assert.That(reader.ReadUInt64(), Is.EqualTo(1UL));
            Assert.That(
                () => DeterministicCbor.ReadRawValue(reader),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_DEPTH_EXCEEDED"));
        }

        [TestCase("9a7fffffff01")]
        [TestCase("ba000f4240a0")]
        [TestCase("7903e861")]
        [TestCase("5903e801")]
        public void StatedLengthsExceedingRemainingBytesAreRejectedBeforeAllocation(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            Assert.That(
                () => DeterministicCbor.Validate(data),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_LENGTH_EXCEEDS_REMAINING"));
        }

        [Test]
        public void DirectReadDefiniteArrayAndMapEnforceRemainingBytesBoundsBeforeAllocation()
        {
            byte[] hugeArray = Convert.FromHexString("9a7fffffff01");
            var arrayReader = DeterministicCbor.CreateReader(hugeArray);
            Assert.That(
                () => DeterministicCbor.ReadDefiniteArrayLength(arrayReader),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_LENGTH_EXCEEDS_REMAINING"));

            byte[] hugeMap = Convert.FromHexString("ba000f42400102");
            var mapReader = DeterministicCbor.CreateReader(hugeMap);
            Assert.That(
                () => DeterministicCbor.ReadDefiniteMapLength(mapReader),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_LENGTH_EXCEEDS_REMAINING"));
        }

        [TestCase("1805")]
        [TestCase("fb3ff0000000000000")]
        [TestCase("f98000")]
        [TestCase("a203010102")]
        public void NonCanonicalValidCborPassesPermissiveValidationAndFailsCanonicalValidation(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            Assert.That(() => DeterministicCbor.Validate(data, requireCanonical: false), Throws.Nothing);
            Assert.That(
                () => DeterministicCbor.Validate(data, requireCanonical: true),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
        }

        [Test]
        public void CanonicalValidationRejectsNonFiniteFloats()
        {
            Assert.That(
                () => DeterministicCbor.Validate(Convert.FromHexString("f97e00"), requireCanonical: true),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_FLOAT_NON_FINITE"));
        }

        [TestCase("a201010102")]
        [TestCase("62fffe")]
        public void DuplicateMapKeysAndInvalidUtf8AreRejectedEvenPermissively(string hex)
        {
            byte[] data = Convert.FromHexString(hex);
            Assert.That(
                () => DeterministicCbor.Validate(data, requireCanonical: false),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
        }

        [Test]
        public void ReadFiniteDoubleRejectsIntegerEncoding()
        {
            byte[] intBytes = DeterministicCbor.Encode(w => w.WriteInt32(120));
            var reader = DeterministicCbor.CreateReader(intBytes);
            Assert.That(
                () => DeterministicCbor.ReadFiniteDouble(reader),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_TYPE_MISMATCH"));
        }

        [Test]
        public void DirectReadersMapMalformedPeekStateToInvalidDataException()
        {
            byte[] malformed = { 0xFF };
            Assert.That(() => DeterministicCbor.ReadFiniteDouble(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadFiniteNumber(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadDefiniteArrayLength(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadDefiniteMapLength(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadDefiniteTextString(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadDefiniteByteString(DeterministicCbor.CreateReader(malformed)), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
            Assert.That(() => DeterministicCbor.ReadFiniteNumber(DeterministicCbor.CreateReader(new byte[] { 0x1E })), Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_CBOR_INVALID"));
        }
    }
}
