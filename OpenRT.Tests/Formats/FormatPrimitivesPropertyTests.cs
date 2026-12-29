using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Formats.Cbor;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenRT.Formats;

namespace OpenRT.Tests.Formats
{
    [TestFixture]
    public class FormatPrimitivesPropertyTests
    {
        private const int PropertyIterations = 1000;
        private const long TimeoutBudgetMs = HangGuard.LimitMs;
        private const ulong BaseSeed = 20261121UL;

        private string root = "";

        private enum KnownValueKind
        {
            UInt64,
            Int64,
            Text,
            Bytes,
            FiniteDouble,
            Bool
        }

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "openrt-prop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }

        private static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }

        private static Random CreateIterationRng(int run, int domainTag)
        {
            ulong mixed = SplitMix64(BaseSeed ^ ((ulong)(uint)domainTag << 32) ^ (uint)run);
            return new Random(unchecked((int)(mixed ^ (mixed >> 32))));
        }

        private static void AssertWithinTimeBudget(Stopwatch sw, int run, string stage)
        {
            Assert.That(
                sw.ElapsedMilliseconds,
                Is.LessThan(TimeoutBudgetMs),
                HangGuard.Message($"the property test '{stage}' to finish; it stopped at iteration {run}"));
        }

        private static ulong NextUInt64(Random rng)
        {
            return rng.Next(5) switch
            {
                0 => (ulong)rng.Next(0, 24),
                1 => (ulong)rng.Next(24, 256),
                2 => (ulong)rng.Next(256, 65536),
                3 => (uint)rng.Next(),
                _ => ((ulong)(uint)rng.Next() << 32) | (uint)rng.Next()
            };
        }

        private static long NextSignedInt64(Random rng)
        {
            ulong raw = NextUInt64(rng);
            return unchecked((long)raw);
        }

        private static double NextFiniteDouble(Random rng)
        {
            while (true)
            {
                long bits = ((long)(uint)rng.Next() << 32) | (uint)rng.Next();
                if ((bits & 0x7FF0_0000_0000_0000L) == 0x7FF0_0000_0000_0000L)
                    continue;
                return BitConverter.Int64BitsToDouble(bits);
            }
        }

        private static string RandomUtf8Text(Random rng, int maxChars)
        {
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 _-./;:";
            string[] unicodePool = { "é", "日", "本", "語", "♪", "★", "\U00010151" };
            int count = rng.Next(0, maxChars + 1);
            var sb = new StringBuilder(count * 2);
            for (int i = 0; i < count; i++)
            {
                if (rng.Next(6) == 0)
                    sb.Append(unicodePool[rng.Next(unicodePool.Length)]);
                else
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
            }
            return sb.ToString();
        }

        private static byte[] GenerateCanonicalCborValue(Random rng, int maxSubDepth)
        {
            int limit = maxSubDepth <= 0 ? 7 : 10;
            int choice = rng.Next(limit);
            return DeterministicCbor.Encode(w =>
            {
                switch (choice)
                {
                    case 0: w.WriteUInt64(NextUInt64(rng)); break;
                    case 1: w.WriteInt64(NextSignedInt64(rng)); break;
                    case 2: w.WriteTextString(RandomUtf8Text(rng, 16)); break;
                    case 3:
                        byte[] bytes = new byte[rng.Next(0, 24)];
                        rng.NextBytes(bytes);
                        w.WriteByteString(bytes);
                        break;
                    case 4: DeterministicCbor.WriteFiniteDouble(w, rng.Next(8) == 0 ? -0.0 : NextFiniteDouble(rng)); break;
                    case 5: w.WriteBoolean(rng.Next(2) == 0); break;
                    case 6: w.WriteNull(); break;
                    case 7:
                        int len = rng.Next(0, 4);
                        w.WriteStartArray(len);
                        for (int i = 0; i < len; i++)
                            w.WriteEncodedValue(GenerateCanonicalCborValue(rng, maxSubDepth - 1));
                        w.WriteEndArray();
                        break;
                    case 8:
                        int entries = rng.Next(0, 4);
                        var keys = new HashSet<ulong>();
                        while (keys.Count < entries)
                            keys.Add(NextUInt64(rng));
                        w.WriteStartMap(entries);
                        foreach (ulong k in keys)
                        {
                            w.WriteUInt64(k);
                            w.WriteEncodedValue(GenerateCanonicalCborValue(rng, maxSubDepth - 1));
                        }
                        w.WriteEndMap();
                        break;
                    default:
                        w.WriteTag((CborTag)(ulong)rng.Next(0, 32));
                        w.WriteEncodedValue(GenerateCanonicalCborValue(rng, maxSubDepth - 1));
                        break;
                }
            });
        }

        [Test]
        public void DeterministicCbor_UIntKeyedMapsRoundTripMixedKnownAndUnknownRawKeys()
        {
            var sw = Stopwatch.StartNew();
            for (int run = 0; run < PropertyIterations; run++)
            {
                AssertWithinTimeBudget(sw, run, nameof(DeterministicCbor_UIntKeyedMapsRoundTripMixedKnownAndUnknownRawKeys));
                var rng = CreateIterationRng(run, domainTag: 1);

                int uintCount = rng.Next(0, 12);
                var usedUIntKeys = new HashSet<ulong>();
                while (usedUIntKeys.Count < uintCount)
                    usedUIntKeys.Add(NextUInt64(rng));

                var knownExpected = new Dictionary<ulong, (KnownValueKind Kind, object Value)>();
                var knownWriters = new List<(ulong Key, Action<CborWriter> WriteValue)>();
                var unknownRaw = new Dictionary<ulong, ReadOnlyMemory<byte>>();

                foreach (ulong key in usedUIntKeys)
                {
                    if (rng.Next(2) == 0)
                    {
                        var kind = (KnownValueKind)rng.Next(6);
                        object val = kind switch
                        {
                            KnownValueKind.UInt64 => NextUInt64(rng),
                            KnownValueKind.Int64 => NextSignedInt64(rng),
                            KnownValueKind.Text => RandomUtf8Text(rng, 20),
                            KnownValueKind.Bytes => RandomBytes(rng, 24),
                            KnownValueKind.FiniteDouble => rng.Next(6) == 0 ? -0.0 : NextFiniteDouble(rng),
                            _ => rng.Next(2) == 0
                        };
                        knownExpected[key] = (kind, val);
                        knownWriters.Add((key, CreateKnownWriter(kind, val)));
                    }
                    else
                    {
                        unknownRaw[key] = GenerateCanonicalCborValue(rng, maxSubDepth: 5);
                    }
                }

                var extras = BuildExtraRawEntries(rng);
                byte[] encoded = DeterministicCbor.Encode(w =>
                    DeterministicCbor.WriteSortedUIntMap(w, knownWriters, unknownRaw, extras));

                Assert.That(() => DeterministicCbor.Validate(encoded, requireCanonical: true), Throws.Nothing);

                var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
                int mapCount = DeterministicCbor.ReadDefiniteMapLength(reader);
                Assert.That(mapCount, Is.EqualTo(knownExpected.Count + unknownRaw.Count + extras.Count));

                var decodedKnownWriters = new List<(ulong Key, Action<CborWriter> WriteValue)>();
                var decodedUnknown = new Dictionary<ulong, ReadOnlyMemory<byte>>();
                var decodedExtras = new List<CborRawEntry>();
                bool hasPrevUInt = false;
                ulong prevUInt = 0;

                for (int i = 0; i < mapCount; i++)
                {
                    if (reader.PeekState() == CborReaderState.UnsignedInteger)
                    {
                        ulong k = reader.ReadUInt64();
                        if (hasPrevUInt)
                            Assert.That(k, Is.GreaterThan(prevUInt), $"Unsorted uint key at run {run}.");
                        hasPrevUInt = true;
                        prevUInt = k;

                        if (knownExpected.TryGetValue(k, out var expected))
                        {
                            object actual = ReadAndAssertKnownValue(reader, expected.Kind, expected.Value, run, k);
                            decodedKnownWriters.Add((k, CreateKnownWriter(expected.Kind, actual)));
                        }
                        else
                        {
                            ReadOnlyMemory<byte> rawVal = DeterministicCbor.ReadRawValue(reader);
                            Assert.That(rawVal.Span.SequenceEqual(unknownRaw[k].Span), Is.True, $"Unknown key {k} mutated at run {run}.");
                            decodedUnknown[k] = rawVal;
                        }
                    }
                    else
                    {
                        ReadOnlyMemory<byte> rawKey = DeterministicCbor.ReadRawValue(reader);
                        ReadOnlyMemory<byte> rawVal = DeterministicCbor.ReadRawValue(reader);
                        decodedExtras.Add(new CborRawEntry(rawKey, rawVal));
                    }
                }

                reader.ReadEndMap();
                Assert.That(decodedKnownWriters, Has.Count.EqualTo(knownExpected.Count));
                Assert.That(decodedUnknown, Has.Count.EqualTo(unknownRaw.Count));
                Assert.That(decodedExtras, Has.Count.EqualTo(extras.Count));

                byte[] reencoded = DeterministicCbor.Encode(w =>
                    DeterministicCbor.WriteSortedUIntMap(w, decodedKnownWriters, decodedUnknown, decodedExtras));
                Assert.That(reencoded, Is.EqualTo(encoded), $"Round-trip bytes drifted at run {run}.");
            }
        }

        private static byte[] RandomBytes(Random rng, int maxLength)
        {
            byte[] bytes = new byte[rng.Next(0, maxLength + 1)];
            rng.NextBytes(bytes);
            return bytes;
        }

        private static Action<CborWriter> CreateKnownWriter(KnownValueKind kind, object value) => kind switch
        {
            KnownValueKind.UInt64 => w => w.WriteUInt64((ulong)value),
            KnownValueKind.Int64 => w => w.WriteInt64((long)value),
            KnownValueKind.Text => w => w.WriteTextString((string)value),
            KnownValueKind.Bytes => w => w.WriteByteString((byte[])value),
            KnownValueKind.FiniteDouble => w => DeterministicCbor.WriteFiniteDouble(w, (double)value),
            _ => w => w.WriteBoolean((bool)value)
        };

        private static List<CborRawEntry> BuildExtraRawEntries(Random rng)
        {
            var extras = new List<CborRawEntry>();
            if (rng.Next(2) == 0)
                return extras;

            int count = rng.Next(1, 4);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            while (extras.Count < count)
            {
                byte[] rawKey = rng.Next(2) == 0
                    ? DeterministicCbor.Encode(w => w.WriteInt64(-rng.Next(1, 500)))
                    : DeterministicCbor.Encode(w => w.WriteTextString("ext_" + RandomUtf8Text(rng, 8)));

                if (seenKeys.Add(Convert.ToHexStringLower(rawKey)))
                    extras.Add(new CborRawEntry(rawKey, GenerateCanonicalCborValue(rng, maxSubDepth: 5)));
            }
            return extras;
        }

        private static object ReadAndAssertKnownValue(CborReader reader, KnownValueKind kind, object expected, int run, ulong key)
        {
            switch (kind)
            {
                case KnownValueKind.UInt64:
                    ulong u = reader.ReadUInt64();
                    Assert.That(u, Is.EqualTo((ulong)expected), $"Key {key} mismatch at run {run}.");
                    return u;
                case KnownValueKind.Int64:
                    long l = reader.ReadInt64();
                    Assert.That(l, Is.EqualTo((long)expected), $"Key {key} mismatch at run {run}.");
                    return l;
                case KnownValueKind.Text:
                    string s = DeterministicCbor.ReadDefiniteTextString(reader);
                    Assert.That(s, Is.EqualTo((string)expected), $"Key {key} mismatch at run {run}.");
                    return s;
                case KnownValueKind.Bytes:
                    byte[] b = DeterministicCbor.ReadDefiniteByteString(reader);
                    Assert.That(b, Is.EqualTo((byte[])expected), $"Key {key} mismatch at run {run}.");
                    return b;
                case KnownValueKind.FiniteDouble:
                    double d = DeterministicCbor.ReadFiniteDouble(reader);
                    double normExpected = DeterministicCbor.NormalizeFloat((double)expected);
                    Assert.That(
                        BitConverter.DoubleToInt64Bits(d),
                        Is.EqualTo(BitConverter.DoubleToInt64Bits(normExpected)),
                        $"Key {key} float bit mismatch at run {run}.");
                    return d;
                default:
                    bool flag = reader.ReadBoolean();
                    Assert.That(flag, Is.EqualTo((bool)expected), $"Key {key} mismatch at run {run}.");
                    return flag;
            }
        }

        [Test]
        public void DeterministicCbor_FiniteDoublesSubnormalsAndNegativeZeroCanonicalRoundTrip()
        {
            var sw = Stopwatch.StartNew();
            double[] edgeCases =
            {
                -0.0,
                0.0,
                1.0,
                -1.0,
                double.MinValue,
                double.MaxValue,
                double.Epsilon,
                -double.Epsilon,
                (double)Half.MaxValue,
                (double)Half.MinValue,
                (double)Half.Epsilon,
                -(double)Half.Epsilon,
                (double)float.MaxValue,
                (double)float.MinValue,
                (double)float.Epsilon,
                -(double)float.Epsilon,
                BitConverter.Int64BitsToDouble(0x0010_0000_0000_0000L),
                BitConverter.Int64BitsToDouble(0x000F_FFFF_FFFF_FFFFL)
            };

            foreach (double edge in edgeCases)
                VerifyFiniteDoubleRoundTrip(edge, run: -1);

            for (int run = 0; run < PropertyIterations; run++)
            {
                AssertWithinTimeBudget(sw, run, nameof(DeterministicCbor_FiniteDoublesSubnormalsAndNegativeZeroCanonicalRoundTrip));
                var rng = CreateIterationRng(run, domainTag: 2);
                double candidate = (run % 16) switch
                {
                    0 => -0.0,
                    1 => BitConverter.Int64BitsToDouble(((long)rng.Next(0, 2) << 63) | ((long)rng.Next(1, 1024))),
                    2 => (double)BitConverter.UInt16BitsToHalf((ushort)rng.Next(0, 0x7C00)),
                    3 => (double)BitConverter.Int32BitsToSingle(rng.Next(0, 0x7F80_0000)),
                    _ => NextFiniteDouble(rng)
                };
                VerifyFiniteDoubleRoundTrip(candidate, run);
            }

            foreach (double nonFinite in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                Assert.That(
                    () => DeterministicCbor.Encode(w => DeterministicCbor.WriteFiniteDouble(w, nonFinite)),
                    Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_CBOR_FLOAT_NON_FINITE"));
            }
        }

        private static void VerifyFiniteDoubleRoundTrip(double value, int run)
        {
            byte[] encoded = DeterministicCbor.Encode(w => DeterministicCbor.WriteFiniteDouble(w, value));
            Assert.That(() => DeterministicCbor.Validate(encoded, requireCanonical: true), Throws.Nothing, $"Validate failed at run {run}.");

            var reader = DeterministicCbor.CreateReader(encoded, requireCanonical: true);
            double decoded = DeterministicCbor.ReadFiniteDouble(reader);
            long expectedBits = BitConverter.DoubleToInt64Bits(value == 0.0 ? 0.0 : value);
            Assert.That(
                BitConverter.DoubleToInt64Bits(decoded),
                Is.EqualTo(expectedBits),
                $"Double bit mismatch for {value:R} at run {run}.");

            if (value == 0.0)
                Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo("f90000"));

            byte[] reencoded = DeterministicCbor.Encode(w => DeterministicCbor.WriteFiniteDouble(w, decoded));
            Assert.That(reencoded, Is.EqualTo(encoded), $"Float re-encode not idempotent at run {run}.");
        }

        [Test]
        public void DeterministicCbor_ValidateRejectsCorruptTruncatedIndefiniteOverDepthWithoutCrashing()
        {
            var sw = Stopwatch.StartNew();
            byte[][] indefiniteSamples =
            {
                Convert.FromHexString("5f4101ff"),
                Convert.FromHexString("7f6161ff"),
                Convert.FromHexString("9f01ff"),
                Convert.FromHexString("bf0102ff")
            };

            for (int run = 0; run < PropertyIterations; run++)
            {
                AssertWithinTimeBudget(sw, run, nameof(DeterministicCbor_ValidateRejectsCorruptTruncatedIndefiniteOverDepthWithoutCrashing));
                var rng = CreateIterationRng(run, domainTag: 3);
                bool canonical = (run & 1) == 0;

                byte[] valid = GenerateCanonicalCborValue(rng, maxSubDepth: 4);
                int cut = rng.Next(0, valid.Length);
                AssertCborValidationRejected(valid[..cut], DeterministicCbor.DefaultMaxDepth, canonical, run, "truncated");

                byte[] trailing = new byte[valid.Length + rng.Next(1, 8)];
                valid.CopyTo(trailing, 0);
                rng.NextBytes(trailing.AsSpan(valid.Length));
                AssertCborValidationRejected(trailing, DeterministicCbor.DefaultMaxDepth, canonical, run, "trailing");

                byte[] indefSample = indefiniteSamples[rng.Next(indefiniteSamples.Length)];
                byte[] nestedIndef = rng.Next(2) == 0 ? indefSample : new byte[] { 0x81 }.Concat(indefSample).ToArray();
                AssertCborValidationRejected(nestedIndef, DeterministicCbor.DefaultMaxDepth, canonical, run, "indefinite");

                int overDepth = DeterministicCbor.DefaultMaxDepth + rng.Next(1, 16);
                var depthBytes = new List<byte>(overDepth * 2 + 1);
                for (int d = 0; d < overDepth; d++)
                {
                    int containerType = rng.Next(3);
                    if (containerType == 0) depthBytes.Add(0x81);
                    else if (containerType == 1) { depthBytes.Add(0xA1); depthBytes.Add(0x00); }
                    else depthBytes.Add(0xC1);
                }
                depthBytes.Add(0x00);
                AssertCborValidationRejected(depthBytes.ToArray(), DeterministicCbor.DefaultMaxDepth, canonical, run, "over-depth");

                byte[] hugeLen = BuildHugeLengthPayload(rng);
                AssertCborValidationRejected(hugeLen, DeterministicCbor.DefaultMaxDepth, canonical, run, "huge-length");

                byte[] fuzz = new byte[rng.Next(0, 96)];
                rng.NextBytes(fuzz);
                if (fuzz.Length > 0 && rng.Next(3) == 0)
                {
                    byte[] nastyHeaders = { 0x1C, 0x1D, 0x1E, 0x1F, 0x5B, 0x7B, 0x9B, 0xBB, 0xDF, 0xF8, 0xFC, 0xFF };
                    fuzz[0] = nastyHeaders[rng.Next(nastyHeaders.Length)];
                }
                try
                {
                    DeterministicCbor.Validate(fuzz, DeterministicCbor.DefaultMaxDepth, canonical);
                }
                catch (InvalidDataException ex)
                {
                    Assert.That(ex.Message, Does.StartWith("ERR_CBOR_"), $"Missing ERR_CBOR_ prefix at fuzz run {run}: {ex.Message}");
                }
            }
        }

        private static byte[] BuildHugeLengthPayload(Random rng)
        {
            byte majorPrefix = (byte)(rng.Next(4) switch { 0 => 0x40, 1 => 0x60, 2 => 0x80, _ => 0xA0 });
            byte[] buf = new byte[9 + rng.Next(0, 4)];
            buf[0] = (byte)(majorPrefix | 27);
            ulong forgedLen = ((ulong)(uint)rng.Next(1, int.MaxValue) << 32) | (uint)rng.Next(100, int.MaxValue);
            BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(1, 8), forgedLen);
            return buf;
        }

        private static void AssertCborValidationRejected(byte[] payload, int maxDepth, bool requireCanonical, int run, string kind)
        {
            try
            {
                DeterministicCbor.Validate(payload, maxDepth, requireCanonical);
                Assert.Fail($"Expected ERR_CBOR_* rejection for {kind} payload at run {run}: {Convert.ToHexStringLower(payload)}");
            }
            catch (InvalidDataException ex)
            {
                Assert.That(ex.Message, Does.StartWith("ERR_CBOR_"), $"Unexpected message for {kind} at run {run}: {ex.Message}");
            }
        }

        [Test]
        public void PackageArchive_MultiRoundResavePreservesUnknownBinaryEntriesAcrossStoreAndDeflate()
        {
            var sw = Stopwatch.StartNew();
            for (int run = 0; run < PropertyIterations; run++)
            {
                AssertWithinTimeBudget(sw, run, nameof(PackageArchive_MultiRoundResavePreservesUnknownBinaryEntriesAcrossStoreAndDeflate));
                var rng = CreateIterationRng(run, domainTag: 4);

                int unknownCount = rng.Next(2, 5);
                var unknowns = new List<(string Name, byte[] Data, CompressionLevel Level)>(unknownCount);
                for (int i = 0; i < unknownCount; i++)
                {
                    string name = i % 2 == 0
                        ? $"extras/日本語_{i}/blob...{run}.bin"
                        : $"café/raw_{i}_{run}.dat";
                    int len = (run % 50 == 0 && i == 0) ? 4096 : rng.Next(0, 384);
                    byte[] data = new byte[len];
                    rng.NextBytes(data);
                    var level = rng.Next(2) == 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    unknowns.Add((name, data, level));
                }

                byte[] initialMap = RandomBytes(rng, 128);
                byte[] tempEntry = RandomBytes(rng, 64);
                byte[] updatedMap = RandomBytes(rng, 128);
                byte[] round3Entry = RandomBytes(rng, 64);
                string round3Text = "note-" + RandomUtf8Text(rng, 16);

                byte[] round1Bytes;
                using (var ms1 = new MemoryStream())
                {
                    using (var pkg = PackageArchive.Create())
                    {
                        pkg.SetEntry("map.cbor", initialMap, CompressionLevel.Optimal);
                        pkg.SetEntry("temp.dat", tempEntry, CompressionLevel.NoCompression);
                        foreach (var (name, data, level) in unknowns)
                            pkg.SetEntry(name, data, level);
                        pkg.Save(ms1);
                    }
                    round1Bytes = ms1.ToArray();
                }

                Dictionary<string, ushort> initialMethods = ReadAndVerifyZipEntryMetadata(round1Bytes);
                foreach (var (name, data, level) in unknowns)
                {
                    if (data.Length > 0)
                        Assert.That(initialMethods[name], Is.EqualTo(level == CompressionLevel.NoCompression ? (ushort)0 : (ushort)8));
                }

                byte[] round2Bytes;
                using (var ms2 = new MemoryStream())
                {
                    using (var pkg = PackageArchive.Open(new MemoryStream(round1Bytes)))
                    {
                        pkg.SetEntry("map.cbor", updatedMap, CompressionLevel.Optimal);
                        Assert.That(pkg.RemoveEntry("temp.dat"), Is.True);
                        pkg.SetText("added/note.txt", "r2");
                        pkg.Save(ms2);
                    }
                    round2Bytes = ms2.ToArray();
                }

                byte[] round3Bytes;
                using (var ms3 = new MemoryStream())
                {
                    using (var pkg = PackageArchive.Open(new MemoryStream(round2Bytes)))
                    {
                        pkg.SetEntry("round3.bin", round3Entry, CompressionLevel.NoCompression);
                        pkg.SetText("added/note.txt", round3Text);
                        pkg.Save(ms3);
                    }
                    round3Bytes = ms3.ToArray();
                }

                Dictionary<string, ushort> finalMethods = ReadAndVerifyZipEntryMetadata(round3Bytes);
                using var reopened = PackageArchive.Open(new MemoryStream(round3Bytes));
                Assert.That(reopened.Contains("temp.dat"), Is.False);
                Assert.That(reopened.ReadAllBytes("map.cbor"), Is.EqualTo(updatedMap));
                Assert.That(reopened.ReadAllBytes("round3.bin"), Is.EqualTo(round3Entry));
                Assert.That(reopened.ReadText("added/note.txt"), Is.EqualTo(round3Text));
                foreach (var (name, data, _) in unknowns)
                {
                    Assert.That(reopened.ReadAllBytes(name), Is.EqualTo(data), $"Unknown entry '{name}' drifted at run {run}.");
                    Assert.That(finalMethods[name], Is.EqualTo(initialMethods[name]), $"Compression method changed for '{name}' at run {run}.");
                }
            }

            VerifyDiskMultiRoundResave();
        }

        private void VerifyDiskMultiRoundResave()
        {
            string path = Path.Combine(root, "multi-disk.ortm");
            byte[] storeBlob = { 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0xFF, 0x13, 0x37 };
            byte[] deflateBlob = Enumerable.Range(0, 512).Select(i => (byte)(i * 31)).ToArray();

            using (var init = PackageArchive.Create())
            {
                init.SetEntry("map.cbor", new byte[] { 0xA0 }, CompressionLevel.Optimal);
                init.SetEntry("unknown/store.bin", storeBlob, CompressionLevel.NoCompression);
                init.SetEntry("unknown/deflate.bin", deflateBlob, CompressionLevel.Optimal);
                init.Save(path);
            }

            using (var live = PackageArchive.Open(path))
            {
                for (int round = 1; round <= 8; round++)
                {
                    live.SetEntry("map.cbor", new byte[] { (byte)round, 0x42 }, CompressionLevel.Optimal);
                    if (round % 2 == 1)
                        live.SetText("transient.txt", $"r{round}");
                    else
                        live.RemoveEntry("transient.txt");
                    live.Save(path);
                    Assert.That(File.Exists(path + ".tmp"), Is.False);
                    Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"), Is.Empty);
                }
            }

            byte[] finalRaw = File.ReadAllBytes(path);
            Dictionary<string, ushort> methods = ReadAndVerifyZipEntryMetadata(finalRaw);
            Assert.That(methods["unknown/store.bin"], Is.EqualTo((ushort)0));
            Assert.That(methods["unknown/deflate.bin"], Is.EqualTo((ushort)8));

            using var reopened = PackageArchive.Open(path);
            Assert.That(reopened.ReadAllBytes("unknown/store.bin"), Is.EqualTo(storeBlob));
            Assert.That(reopened.ReadAllBytes("unknown/deflate.bin"), Is.EqualTo(deflateBlob));
            Assert.That(reopened.ReadAllBytes("map.cbor"), Is.EqualTo(new byte[] { 8, 0x42 }));
            Assert.That(reopened.Contains("transient.txt"), Is.False);
        }

        private static Dictionary<string, ushort> ReadAndVerifyZipEntryMetadata(byte[] zipBytes)
        {
            int eocd = zipBytes.Length - 22;
            while (eocd >= 0)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(eocd, 4)) == 0x06054b50u)
                {
                    ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(eocd + 20, 2));
                    if (eocd + 22 + commentLen == zipBytes.Length)
                        break;
                }
                eocd--;
            }
            Assert.That(eocd, Is.GreaterThanOrEqualTo(0));

            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(eocd + 10, 2));
            int cd = (int)BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(eocd + 16, 4));
            var methods = new Dictionary<string, ushort>(StringComparer.Ordinal);

            for (int i = 0; i < count; i++)
            {
                ushort cdGpbf = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 8, 2));
                ushort cdMethod = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 10, 2));
                ushort nameLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 28, 2));
                ushort extraLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 30, 2));
                ushort commentLen = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(cd + 32, 2));
                int lfh = (int)BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(cd + 42, 4));
                string name = Encoding.UTF8.GetString(zipBytes, cd + 46, nameLen);

                ushort lfhGpbf = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(lfh + 6, 2));
                ushort lfhMethod = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(lfh + 8, 2));

                Assert.That(cdGpbf & 0x0800, Is.EqualTo(0x0800), $"CD UTF-8 flag missing for '{name}'.");
                Assert.That(lfhGpbf & 0x0800, Is.EqualTo(0x0800), $"LFH UTF-8 flag missing for '{name}'.");
                Assert.That(lfhMethod, Is.EqualTo(cdMethod), $"Method mismatch for '{name}'.");
                methods[name] = cdMethod;
                cd += 46 + nameLen + extraLen + commentLen;
            }
            return methods;
        }

        [Test]
        public async Task PackageArchive_ConcurrentReadersAndDuplicateTraversalRejectionFuzzing()
        {
            var sw = Stopwatch.StartNew();
            string sharedPath = Path.Combine(root, "shared-concurrent.ortm");
            byte[] mapPayload = new byte[256];
            byte[] audioPayload = new byte[1024];
            new Random(12345).NextBytes(mapPayload);
            new Random(67890).NextBytes(audioPayload);

            using (var pkg = PackageArchive.Create())
            {
                pkg.SetEntry("map.cbor", mapPayload, CompressionLevel.Optimal);
                pkg.SetEntry("extras/audio.bin", audioPayload, CompressionLevel.NoCompression);
                pkg.Save(sharedPath);
            }

            var readerErrors = new ConcurrentQueue<string>();
            Task[] readerTasks = Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
            {
                for (int i = 0; i < 64; i++)
                {
                    if (sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                    {
                        readerErrors.Enqueue(HangGuard.Message("the concurrent readers to finish"));
                        return;
                    }
                    try
                    {
                        using var opened = PackageArchive.Open(sharedPath);
                        if (!opened.ReadAllBytes("map.cbor").AsSpan().SequenceEqual(mapPayload))
                            readerErrors.Enqueue($"Worker {worker} iter {i}: map.cbor mismatch.");
                        if (!opened.ReadAllBytes("extras/audio.bin").AsSpan().SequenceEqual(audioPayload))
                            readerErrors.Enqueue($"Worker {worker} iter {i}: audio.bin mismatch.");
                    }
                    catch (Exception ex)
                    {
                        readerErrors.Enqueue($"Worker {worker} iter {i}: {ex.GetType().Name}: {ex.Message}");
                    }
                }
            })).ToArray();
            await Task.WhenAll(readerTasks);
            Assert.That(readerErrors, Is.Empty);

            var fuzzErrors = new ConcurrentQueue<string>();
            Parallel.For(0, PropertyIterations, run =>
            {
                if (sw.ElapsedMilliseconds >= TimeoutBudgetMs)
                {
                    fuzzErrors.Enqueue(HangGuard.Message($"the fuzzing to finish; it stopped at run {run}"));
                    return;
                }
                var rng = CreateIterationRng(run, domainTag: 5);
                try
                {
                    RunSinglePackageRejectionFuzz(rng, run);
                }
                catch (Exception ex)
                {
                    fuzzErrors.Enqueue($"Run {run}: {ex.GetType().Name}: {ex.Message}");
                }
            });
            Assert.That(fuzzErrors, Is.Empty);
            AssertWithinTimeBudget(sw, PropertyIterations, nameof(PackageArchive_ConcurrentReadersAndDuplicateTraversalRejectionFuzzing));
        }

        private static void RunSinglePackageRejectionFuzz(Random rng, int run)
        {
            switch (run % 5)
            {
                case 0:
                {
                    string[] unsafeTemplates =
                    {
                        "..",
                        "../escape.bin",
                        $"sub_{run}/../escape.bin",
                        $"sub_{run}/..",
                        $"/abs_{run}.bin",
                        $"dir_{run}\\file.bin",
                        $"a_{run}//b.bin",
                        $"null\0_{run}.bin",
                        ""
                    };
                    string badName = unsafeTemplates[rng.Next(unsafeTemplates.Length)];
                    using (var pkg = PackageArchive.Create())
                    {
                        Assert.That(
                            () => pkg.SetEntry(badName, new byte[] { 1 }),
                            Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));
                        Assert.That(
                            () => pkg.SetEntry($"dir_{run}/", new byte[] { 1 }),
                            Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));
                    }

                    byte[] badZip = BuildRawZipBytes((Encoding.UTF8.GetBytes(badName), Array.Empty<byte>(), 0x0800, 0, 0, 0));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(badZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));

                    byte[] nonEmptyDirZip = BuildRawZipBytes((Encoding.UTF8.GetBytes($"dir_{run}/"), new byte[] { 1 }, 0x0800, 0, 1, 1));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(nonEmptyDirZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_INVALID"));
                    break;
                }
                case 1:
                {
                    int charCount = 86 + rng.Next(0, 30);
                    string overlong = new string('水', charCount);
                    using (var pkg = PackageArchive.Create())
                    {
                        Assert.That(
                            () => pkg.SetEntry(overlong, new byte[] { 1 }),
                            Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_TOO_LONG"));
                    }
                    byte[] badZip = BuildRawZipBytes((Encoding.UTF8.GetBytes(overlong), Array.Empty<byte>(), 0x0800, 0, 0, 0));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(badZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_NAME_TOO_LONG"));
                    break;
                }
                case 2:
                {
                    byte[] name = Encoding.UTF8.GetBytes($"dup/entry_{run}.bin");
                    byte[] dupZip = BuildRawZipBytes(
                        (name, new byte[] { 1 }, 0x0800, 0, 1, 1),
                        (name, new byte[] { 2, 3 }, 0x0800, 0, 2, 2));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(dupZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_DUPLICATE"));
                    break;
                }
                case 3:
                {
                    byte[] name = Encoding.UTF8.GetBytes($"noutf8_{run}.bin");
                    byte[] noFlagZip = BuildRawZipBytes((name, new byte[] { 1 }, 0x0000, 0, 1, 1));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(noFlagZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_ENTRY_UTF8_FLAG_MISSING"));
                    break;
                }
                default:
                {
                    byte[] name = Encoding.UTF8.GetBytes($"badflags_{run}.bin");
                    bool testEncrypted = rng.Next(2) == 0;
                    ushort gpbf = testEncrypted ? (ushort)(rng.Next(2) == 0 ? 0x0801 : 0x0840) : (ushort)0x0800;
                    ushort method = testEncrypted ? (ushort)0 : (ushort)(rng.Next(2) == 0 ? 9 : 14);
                    string code = testEncrypted ? "ERR_PACKAGE_ENTRY_ENCRYPTED" : "ERR_PACKAGE_COMPRESSION_UNSUPPORTED";
                    byte[] badZip = BuildRawZipBytes((name, new byte[] { 1 }, gpbf, method, 1, 1));
                    Assert.That(
                        () => PackageArchive.Open(new MemoryStream(badZip)),
                        Throws.TypeOf<InvalidDataException>().With.Message.Contain(code));
                    break;
                }
            }
        }

        private static byte[] BuildRawZipBytes(
            params (byte[] NameBytes, byte[] Payload, ushort Gpbf, ushort Method, uint UncompSize, uint CompSize)[] entries)
        {
            using var ms = new MemoryStream();
            var cdRecords = new List<byte[]>();
            foreach (var (nameBytes, payload, gpbf, method, uncompSize, compSize) in entries)
            {
                uint localOffset = (uint)ms.Position;
                byte[] lfh = new byte[30 + nameBytes.Length];
                BinaryPrimitives.WriteUInt32LittleEndian(lfh.AsSpan(0, 4), 0x04034b50u);
                BinaryPrimitives.WriteUInt16LittleEndian(lfh.AsSpan(4, 2), 20);
                BinaryPrimitives.WriteUInt16LittleEndian(lfh.AsSpan(6, 2), gpbf);
                BinaryPrimitives.WriteUInt16LittleEndian(lfh.AsSpan(8, 2), method);
                BinaryPrimitives.WriteUInt32LittleEndian(lfh.AsSpan(18, 4), compSize);
                BinaryPrimitives.WriteUInt32LittleEndian(lfh.AsSpan(22, 4), uncompSize);
                BinaryPrimitives.WriteUInt16LittleEndian(lfh.AsSpan(26, 2), (ushort)nameBytes.Length);
                nameBytes.CopyTo(lfh.AsSpan(30));
                ms.Write(lfh);
                ms.Write(payload);

                byte[] cd = new byte[46 + nameBytes.Length];
                BinaryPrimitives.WriteUInt32LittleEndian(cd.AsSpan(0, 4), 0x02014b50u);
                BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(4, 2), 20);
                BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(6, 2), 20);
                BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(8, 2), gpbf);
                BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(10, 2), method);
                BinaryPrimitives.WriteUInt32LittleEndian(cd.AsSpan(20, 4), compSize);
                BinaryPrimitives.WriteUInt32LittleEndian(cd.AsSpan(24, 4), uncompSize);
                BinaryPrimitives.WriteUInt16LittleEndian(cd.AsSpan(28, 2), (ushort)nameBytes.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(cd.AsSpan(42, 4), localOffset);
                nameBytes.CopyTo(cd.AsSpan(46));
                cdRecords.Add(cd);
            }

            uint cdOffset = (uint)ms.Position;
            uint cdSize = 0;
            foreach (byte[] cd in cdRecords)
            {
                ms.Write(cd);
                cdSize += (uint)cd.Length;
            }

            byte[] eocd = new byte[22];
            BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(0, 4), 0x06054b50u);
            BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(8, 2), (ushort)entries.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(10, 2), (ushort)entries.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(12, 4), cdSize);
            BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(16, 4), cdOffset);
            ms.Write(eocd);
            return ms.ToArray();
        }

        private static byte[] CompressRawDeflate(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        [Test]
        public void PackageArchive_ForgedHeaderSizesAndStreamingZipBombTruncationFuzzing()
        {
            var sw = Stopwatch.StartNew();
            byte[] bombCompressed = CompressRawDeflate(new byte[100_000]);
            byte[] bombName = Encoding.UTF8.GetBytes("bomb.bin");

            for (int run = 0; run < PropertyIterations; run++)
            {
                AssertWithinTimeBudget(sw, run, nameof(PackageArchive_ForgedHeaderSizesAndStreamingZipBombTruncationFuzzing));
                var rng = CreateIterationRng(run, domainTag: 6);

                switch (run % 5)
                {
                    case 0:
                    {
                        long limit = 1024 + rng.Next(0, 65_536);
                        uint forgedUncomp = (uint)(limit + rng.Next(1, 500_000));
                        byte[] forged = BuildRawZipBytes((bombName, new byte[] { 1 }, 0x0800, 0, forgedUncomp, 1));
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(forged), maxUnpackedBytes: limit),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));
                        break;
                    }
                    case 1:
                    {
                        uint partA = 0x4000_0001u + (uint)rng.Next(0, 1024);
                        uint partB = 0x4000_0001u + (uint)rng.Next(0, 1024);
                        byte[] forged = BuildRawZipBytes(
                            (Encoding.UTF8.GetBytes("a.bin"), new byte[] { 1 }, 0x0800, 0, partA, 1),
                            (Encoding.UTF8.GetBytes("b.bin"), new byte[] { 2 }, 0x0800, 0, partB, 1));
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(forged)),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));
                        break;
                    }
                    case 2:
                    {
                        uint forgedSmall = (uint)rng.Next(1, 32);
                        byte[] bombZip = BuildRawZipBytes((bombName, bombCompressed, 0x0800, 8, forgedSmall, (uint)bombCompressed.Length));
                        long truncLimit = 4096 + rng.Next(0, 32_768);
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(bombZip), maxUnpackedBytes: truncLimit),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_SIZE_EXCEEDED"));
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(bombZip), maxUnpackedBytes: 150_000),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
                        break;
                    }
                    case 3:
                    {
                        int cutLen = Math.Max(1, rng.Next(1, Math.Max(2, bombCompressed.Length - 4)));
                        byte[] truncatedDeflate = bombCompressed[..cutLen];
                        byte[] forged = BuildRawZipBytes((bombName, truncatedDeflate, 0x0800, 8, 100_000u, (uint)truncatedDeflate.Length));
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(forged), maxUnpackedBytes: 150_000),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
                        break;
                    }
                    default:
                    {
                        byte[] raw = new byte[rng.Next(4, 32)];
                        rng.NextBytes(raw);
                        uint forgedComp = (uint)(raw.Length + rng.Next(1, 200));
                        byte[] forged = BuildRawZipBytes((bombName, raw, 0x0800, 0, (uint)raw.Length, forgedComp));
                        Assert.That(
                            () => PackageArchive.Open(new MemoryStream(forged)),
                            Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
                        break;
                    }
                }
            }
        }

        [Test]
        public void PackageArchive_OpenRejectsForgedLocalHeaderOffsetWhenCentralDirectoryPrecedesMinimumHeaderSize()
        {
            byte[] forged = new byte[69];
            BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(0, 4), 0x02014b50u);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(4, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(6, 2), 20);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(8, 2), 0x0800);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(28, 2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(42, 4), 50u);
            forged[46] = (byte)'a';

            BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(47, 4), 0x06054b50u);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(55, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(forged.AsSpan(57, 2), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(59, 4), 47u);
            BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(63, 4), 0u);

            Assert.That(
                () => PackageArchive.Open(new MemoryStream(forged)),
                Throws.TypeOf<InvalidDataException>().With.Message.Contain("ERR_PACKAGE_INVALID"));
        }

        [Test]
        public void FormatKeys_BijectionAcross0To40AndCaseInsensitiveParsing()
        {
            var sw = Stopwatch.StartNew();
            var rtmKeys = new HashSet<string>(StringComparer.Ordinal);
            var rtrKeys = new HashSet<string>(StringComparer.Ordinal);
            var rtsKeys = new HashSet<string>(StringComparer.Ordinal);
            var playfieldKeys = new HashSet<string>(StringComparer.Ordinal);

            for (int k = 0; k < FormatKeys.KeyCount; k++)
            {
                Assert.That(FormatKeys.IsValidKey(k), Is.True);
                string rtm = FormatKeys.ToRtmKey(k);
                string rtr = FormatKeys.ToRtrKey(k);
                string rts = FormatKeys.ToRtsKey(k);
                string pf = FormatKeys.ToPlayfieldKey(k);

                Assert.That(rtmKeys.Add(rtm), Is.True, $"Duplicate .rtm key for {k}.");
                Assert.That(rtrKeys.Add(rtr), Is.True, $"Duplicate .rtr key for {k}.");
                Assert.That(rtsKeys.Add(rts), Is.True, $"Duplicate .rts key for {k}.");
                Assert.That(playfieldKeys.Add(pf), Is.True, $"Duplicate playfield key for {k}.");

                Assert.That(FormatKeys.FromRhythmTyper(rtm), Is.EqualTo((byte)k));
                Assert.That(FormatKeys.FromRhythmTyper(rtr), Is.EqualTo((byte)k));
                Assert.That(FormatKeys.FromRhythmTyper(rts), Is.EqualTo((byte)k));
                Assert.That(FormatKeys.FromPlayfield(pf), Is.EqualTo((byte)k));
            }

            Assert.That(rtmKeys, Has.Count.EqualTo(FormatKeys.KeyCount));
            Assert.That(rtrKeys, Has.Count.EqualTo(FormatKeys.KeyCount));
            Assert.That(rtsKeys, Has.Count.EqualTo(FormatKeys.KeyCount));
            Assert.That(playfieldKeys, Has.Count.EqualTo(FormatKeys.KeyCount));

            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            CultureInfo turkish = CultureInfo.GetCultureInfo("tr-TR");
            try
            {
                for (int run = 0; run < PropertyIterations; run++)
                {
                    AssertWithinTimeBudget(sw, run, nameof(FormatKeys_BijectionAcross0To40AndCaseInsensitiveParsing));
                    var rng = CreateIterationRng(run, domainTag: 9);
                    CultureInfo.CurrentCulture = (run & 1) == 0 ? turkish : CultureInfo.InvariantCulture;

                    int k = rng.Next(0, FormatKeys.KeyCount);
                    string[] variants =
                    {
                        RandomAsciiCase(rng, FormatKeys.ToRtmKey(k)),
                        RandomAsciiCase(rng, FormatKeys.ToRtsKey(k)),
                        RandomAsciiCase(rng, FormatKeys.ToPlayfieldKey(k))
                    };
                    foreach (string variant in variants)
                    {
                        Assert.That(FormatKeys.TryFromRhythmTyper(variant, out byte parsedRt), Is.True, $"Failed parse '{variant}' at run {run}.");
                        Assert.That(parsedRt, Is.EqualTo((byte)k));
                        Assert.That(FormatKeys.TryFromPlayfield(variant, out byte parsedPf), Is.True, $"Failed playfield parse '{variant}' at run {run}.");
                        Assert.That(parsedPf, Is.EqualTo((byte)k));
                        Assert.That(FormatKeys.ToRtmKey(parsedRt), Is.EqualTo(FormatKeys.ToRtmKey(k)));
                        Assert.That(FormatKeys.ToRtsKey(parsedRt), Is.EqualTo(FormatKeys.ToRtsKey(k)));
                        Assert.That(FormatKeys.ToPlayfieldKey(parsedPf), Is.EqualTo(FormatKeys.ToPlayfieldKey(k)));
                    }

                    string[] badInputs = { "", "  ", "enter", "tab", " q", "q ", "-1", "41", "[", "]", "=", "\\", "\0", "é", "spaces" };
                    string bad = badInputs[rng.Next(badInputs.Length)];
                    Assert.That(FormatKeys.TryParse(bad, out _), Is.False);
                    Assert.That(() => FormatKeys.FromRhythmTyper(bad), Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_FORMAT_KEY_INVALID"));
                    Assert.That(() => FormatKeys.FromPlayfield(bad), Throws.TypeOf<ArgumentException>().With.Message.Contain("ERR_FORMAT_KEY_INVALID"));

                    int outOfRange = rng.Next(2) == 0 ? -rng.Next(1, 1000) : FormatKeys.KeyCount + rng.Next(0, 1000);
                    Assert.That(FormatKeys.IsValidKey(outOfRange), Is.False);
                    Assert.That(() => FormatKeys.ToRtmKey(outOfRange), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
                    Assert.That(() => FormatKeys.ToRtrKey(outOfRange), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
                    Assert.That(() => FormatKeys.ToRtsKey(outOfRange), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
                    Assert.That(() => FormatKeys.ToPlayfieldKey(outOfRange), Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contain("ERR_FORMAT_KEY_OUT_OF_RANGE"));
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        private static string RandomAsciiCase(Random rng, string input)
        {
            char[] chars = input.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= 'a' and <= 'z' || chars[i] is >= 'A' and <= 'Z')
                    chars[i] = rng.Next(2) == 0 ? char.ToLowerInvariant(chars[i]) : char.ToUpperInvariant(chars[i]);
            }
            return new string(chars);
        }
    }
}