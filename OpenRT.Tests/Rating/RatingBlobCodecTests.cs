using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenRT.Rating;

namespace OpenRT.Tests.Rating
{
    [TestFixture]
    public class RatingBlobCodecTests
    {
        [Test]
        public void VersionFixtureExamplesMatchExactEncodedBytes()
        {
            string fixturePath = FindFixturePath("rating-blob", RatingBlobCodec.Version, "examples.json");
            var doc = JObject.Parse(File.ReadAllText(fixturePath));

            foreach (JObject entry in doc["mainBlobs"]!.Children<JObject>())
            {
                string name = entry["name"]!.Value<string>()!;
                var state = Enum.Parse<MainBlobState>(entry["state"]!.Value<string>()!);
                uint present = entry["presentMask"]!.Value<uint>();
                uint unrated = entry["unratedMask"]!.Value<uint>();
                uint failed = entry["failedSpeedMask"]!.Value<uint>();
                uint[] values = entry["values"]!.Select(v => v.Value<uint>()).ToArray();
                string expectedHex = entry["hex"]!.Value<string>()!;

                var data = new MainBlobData(state, present, unrated, failed, values);
                byte[] encoded = RatingBlobCodec.EncodeMainBlob(data);
                Assert.That(Convert.ToHexStringLower(encoded), Is.EqualTo(expectedHex), name);

                Assert.That(RatingBlobCodec.TryDecodeMainBlob(encoded, out var decoded), Is.True, name);
                Assert.That(decoded.State, Is.EqualTo(state), name);
                Assert.That(decoded.PresentMask, Is.EqualTo(present), name);
                Assert.That(decoded.UnratedMask, Is.EqualTo(unrated), name);
                Assert.That(decoded.FailedSpeedMask, Is.EqualTo(failed), name);
                Assert.That(decoded.Values, Is.EqualTo(values), name);
            }

            foreach (JObject entry in doc["playSkillsets"]!.Children<JObject>())
            {
                string name = entry["name"]!.Value<string>()!;
                int slotCount = entry["slotCount"]!.Value<int>();
                ushort expectedMask = entry["slotMask"]!.Value<ushort>();
                uint[] values = entry["values"]!.Select(v => v.Value<uint>()).ToArray();
                string expectedHex = entry["hex"]!.Value<string>()!;

                byte[]? encoded = RatingBlobCodec.EncodePlaySkillsets(values);
                Assert.That(encoded, Is.Not.Null, name);
                Assert.That(Convert.ToHexStringLower(encoded!), Is.EqualTo(expectedHex), name);

                Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(encoded!, slotCount, out ushort mask, out uint[] decoded), Is.True, name);
                Assert.That(mask, Is.EqualTo(expectedMask), name);
                Assert.That(decoded, Is.EqualTo(values), name);
            }
        }

        [Test]
        public void SpeedGridMapsAll31SpeedsAndRejectsOffGridRates()
        {
            for (int i = 0; i < RatingBlobCodec.GridSpeedCount; i++)
            {
                double rate = RatingBlobCodec.SpeedAtIndex(i);
                Assert.That(RatingBlobCodec.TryGetSpeedIndex(rate, out int found), Is.True);
                Assert.That(found, Is.EqualTo(i));
            }

            Assert.That(RatingBlobCodec.TryGetSpeedIndex(0.75, out int htIdx), Is.True);
            Assert.That(htIdx, Is.EqualTo(5));
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(1.00, out int nmIdx), Is.True);
            Assert.That(nmIdx, Is.EqualTo(10));
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(1.50, out int dtIdx), Is.True);
            Assert.That(dtIdx, Is.EqualTo(20));

            Assert.That(RatingBlobCodec.TryGetSpeedIndex(0.45, out _), Is.False);
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(2.05, out _), Is.False);
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(1.02, out _), Is.False);
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(double.NaN, out _), Is.False);
            Assert.That(RatingBlobCodec.TryGetSpeedIndex(double.PositiveInfinity, out _), Is.False);
        }

        [Test]
        public void MainBlobRoundTrips1Speed2Speed3Speed31SpeedAndSpecialStates()
        {
            // Failed and Unsupported sentinels
            foreach (var sentinel in new[] { MainBlobData.FailedSentinel, MainBlobData.UnsupportedSentinel })
            {
                byte[] bytes = RatingBlobCodec.EncodeMainBlob(sentinel);
                Assert.That(bytes.Length, Is.EqualTo(2));
                Assert.That(RatingBlobCodec.TryDecodeMainBlob(bytes, out var decoded), Is.True);
                Assert.That(decoded.State, Is.EqualTo(sentinel.State));
                Assert.That(decoded.Values, Is.Empty);
            }

            // 1, 2, 3, and 31 speeds
            uint mask1 = 1u << 10;
            uint mask2 = (1u << 10) | (1u << 20);
            uint mask3 = (1u << 5) | (1u << 10) | (1u << 20);
            uint mask31 = RatingBlobCodec.AllGridSpeedsMask;

            var cases = new[]
            {
                new MainBlobData(MainBlobState.Rated, 0u, 0u, 0u, Array.Empty<uint>()),
                new MainBlobData(MainBlobState.Rated, mask1, 0u, 0u, new[] { 15_432u }),
                new MainBlobData(MainBlobState.Rated, mask2, 0u, 0u, new[] { 15_432u, 22_890u }),
                new MainBlobData(MainBlobState.Rated, mask3, 0u, 0u, new[] { 11_250u, 15_432u, 22_890u }),
                new MainBlobData(MainBlobState.Rated, mask3, 1u << 10, 1u << 20, new[] { 11_250u }),
                new MainBlobData(MainBlobState.Rated, mask3, mask3, 0u, Array.Empty<uint>()),
                new MainBlobData(
                    MainBlobState.Rated,
                    mask31,
                    0u,
                    0u,
                    Enumerable.Range(0, 31).Select(i => (uint)(8_000 + i * 743 + (i % 4 == 0 ? -120 : 35))).ToArray())
            };

            foreach (var original in cases)
            {
                byte[] encoded = RatingBlobCodec.EncodeMainBlob(original);
                Assert.That(RatingBlobCodec.TryDecodeMainBlob(encoded, out var decoded), Is.True);
                Assert.That(decoded.State, Is.EqualTo(original.State));
                Assert.That(decoded.PresentMask, Is.EqualTo(original.PresentMask));
                Assert.That(decoded.UnratedMask, Is.EqualTo(original.UnratedMask));
                Assert.That(decoded.FailedSpeedMask, Is.EqualTo(original.FailedSpeedMask));
                Assert.That(decoded.Values, Is.EqualTo(original.Values));
            }
        }

        [Test]
        public void ColumnRoundTripsBoundaryAndEscapeValuesBitExactly()
        {
            uint max = RatingBlobCodec.MaxColumnValue;
            uint[][] edgeColumns =
            {
                Array.Empty<uint>(),
                new[] { 0u },
                new[] { max },
                new[] { 0u, max },
                new[] { max, 0u },
                new[] { 0u, max, 0u, max, 0u, max },
                Enumerable.Repeat(0u, 31).ToArray(),
                Enumerable.Repeat(max, 31).ToArray(),
                Enumerable.Range(0, 31).Select(i => (uint)(i * 1000)).ToArray(),
                Enumerable.Range(0, 31).Select(i => i % 2 == 0 ? 0u : max).ToArray()
            };

            foreach (uint[] col in edgeColumns)
            {
                byte[] encoded = RatingBlobCodec.EncodeColumn(col);
                Assert.That(RatingBlobCodec.TryDecodeColumn(encoded, col.Length, out uint[] decoded), Is.True);
                Assert.That(decoded, Is.EqualTo(col));
            }
        }

        [Test]
        public void SkillBlobAndPlaySkillsetsRoundTripAll8SlotsAndBoundaryVarints()
        {
            var cols = new uint[]?[8];
            for (int s = 0; s < 8; s++)
            {
                if (s == 3)
                {
                    cols[s] = new uint[31]; // all zero -> omitted from slot mask
                    continue;
                }
                cols[s] = Enumerable.Range(0, 31).Select(i => (uint)((s + 1) * 2_000 + i * 315)).ToArray();
            }

            byte[]? skillBlob = RatingBlobCodec.EncodeSkillBlob(cols);
            Assert.That(skillBlob, Is.Not.Null);
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(skillBlob!, 31, 8, out var decodedSkill), Is.True);
            Assert.That(decodedSkill.SlotMask, Is.EqualTo(0b1111_0111));
            for (int s = 0; s < 8; s++)
            {
                if (s == 3)
                    Assert.That(decodedSkill.SlotColumns[s], Is.Null);
                else
                    Assert.That(decodedSkill.SlotColumns[s], Is.EqualTo(cols[s]));
            }

            // All-zero skill columns yield null.
            Assert.That(RatingBlobCodec.EncodeSkillBlob(new uint[]?[] { new uint[3], null }), Is.Null);

            // Play skillsets with varint boundary values.
            uint[] playValues = { 0u, 1u, 127u, 128u, 16_383u, 16_384u, 2_097_151u, uint.MaxValue };
            byte[]? playBlob = RatingBlobCodec.EncodePlaySkillsets(playValues);
            Assert.That(playBlob, Is.Not.Null);
            Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(playBlob!, 8, out ushort playMask, out uint[] decodedPlay), Is.True);
            Assert.That(playMask, Is.EqualTo(0b1111_1110));
            Assert.That(decodedPlay, Is.EqualTo(playValues));

            Assert.That(RatingBlobCodec.EncodePlaySkillsets(new uint[8]), Is.Null);
        }

        [Test]
        public void RandomizedRoundTripPropertyHoldsAcross2000Curves()
        {
            var rng = new Random(20261229);
            for (int c = 0; c < 2000; c++)
            {
                uint presentMask = 0u;
                int mode = c % 4;
                if (mode == 0)
                {
                    presentMask = RatingBlobCodec.AllGridSpeedsMask;
                }
                else if (mode == 1)
                {
                    presentMask = (1u << 5) | (1u << 10) | (1u << 20);
                }
                else if (mode == 2)
                {
                    presentMask = 1u << rng.Next(0, RatingBlobCodec.GridSpeedCount);
                }
                else
                {
                    presentMask = (uint)rng.Next(1, int.MaxValue) & RatingBlobCodec.AllGridSpeedsMask;
                }

                uint unratedMask = 0u;
                uint failedMask = 0u;
                for (int bit = 0; bit < RatingBlobCodec.GridSpeedCount; bit++)
                {
                    uint m = 1u << bit;
                    if ((presentMask & m) == 0u) continue;
                    int roll = rng.Next(20);
                    if (roll == 0) unratedMask |= m;
                    else if (roll == 1) failedMask |= m;
                }

                int ratedCount = BitOperations.PopCount(presentMask & ~unratedMask & ~failedMask);
                var values = new uint[ratedCount];
                int curveStyle = rng.Next(4);
                uint current = (uint)rng.Next(0, 50_000);
                for (int i = 0; i < ratedCount; i++)
                {
                    values[i] = curveStyle switch
                    {
                        0 => current = (uint)Math.Clamp((long)current + rng.Next(100, 1500), 0, RatingBlobCodec.MaxColumnValue),
                        1 => current = (uint)Math.Clamp((long)current + rng.Next(-4000, 5000), 0, RatingBlobCodec.MaxColumnValue),
                        2 => (uint)rng.Next(0, (int)RatingBlobCodec.MaxColumnValue + 1),
                        _ => current
                    };
                }

                var main = new MainBlobData(MainBlobState.Rated, presentMask, unratedMask, failedMask, values);
                byte[] mainBytes = RatingBlobCodec.EncodeMainBlob(main);
                Assert.That(RatingBlobCodec.TryDecodeMainBlob(mainBytes, out var decodedMain), Is.True, $"case {c}");
                Assert.That(decodedMain.PresentMask, Is.EqualTo(presentMask), $"case {c}");
                Assert.That(decodedMain.UnratedMask, Is.EqualTo(unratedMask), $"case {c}");
                Assert.That(decodedMain.FailedSpeedMask, Is.EqualTo(failedMask), $"case {c}");
                Assert.That(decodedMain.Values, Is.EqualTo(values), $"case {c}");

                if (ratedCount > 0 && c % 5 == 0)
                {
                    var skillCols = new uint[]?[8];
                    for (int s = 0; s < 8; s++)
                    {
                        if (rng.Next(3) == 0) continue;
                        skillCols[s] = new uint[ratedCount];
                        for (int i = 0; i < ratedCount; i++)
                            skillCols[s]![i] = (uint)rng.Next(0, 60_000);
                    }
                    byte[]? sb = RatingBlobCodec.EncodeSkillBlob(skillCols);
                    if (sb != null)
                    {
                        Assert.That(RatingBlobCodec.TryDecodeSkillBlob(sb, ratedCount, 8, out var decSkill), Is.True, $"skill case {c}");
                        for (int s = 0; s < 8; s++)
                        {
                            bool expectedPresent = skillCols[s] != null && skillCols[s]!.Any(v => v > 0u);
                            Assert.That(decSkill.SlotColumns[s] != null, Is.EqualTo(expectedPresent), $"skill case {c} slot {s}");
                            if (expectedPresent)
                                Assert.That(decSkill.SlotColumns[s], Is.EqualTo(skillCols[s]), $"skill case {c} slot {s}");
                        }
                    }
                }
            }
        }

        [Test]
        public void DecodersRejectCorruptTruncatedAndNonCanonicalBlobs()
        {
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(Array.Empty<byte>(), out _), Is.False);
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1 }, out _), Is.False);
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 2, 1 }, out _), Is.False); // unknown layout
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 3 }, out _), Is.False); // invalid state 3
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 1, 0 }, out _), Is.False); // trailing byte on failed
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 0x10, 0, 0, 0, 0 }, out _), Is.False); // reserved bit
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 0, 0, 0, 0, 0x80 }, out _), Is.False); // bit 31 set
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 0x04, 1, 0, 0, 0, 0, 0, 0, 0 }, out _), Is.False); // zero unrated mask when flag set
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(new byte[] { 1, 0x0C, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 }, out _), Is.False); // overlapping unrated & failed

            // Invalid k = 15 in column
            Assert.That(RatingBlobCodec.TryDecodeColumn(new byte[] { 0xF0, 0x00, 0x00 }, 1, out _), Is.False);
            // Non-zero pad bits in 2-element column (46 bits used, last 2 bits must be 0)
            byte[] valid2 = RatingBlobCodec.EncodeColumn(new[] { 1000u, 2000u });
            valid2[^1] |= 0x01;
            Assert.That(RatingBlobCodec.TryDecodeColumn(valid2, 2, out _), Is.False);

            // Trailing byte on valid main_blob
            byte[] validMain = RatingBlobCodec.EncodeMainBlob(new MainBlobData(MainBlobState.Rated, 1u << 10, 0u, 0u, new[] { 12_500u }));
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(validMain.Concat(new byte[] { 0 }).ToArray(), out _), Is.False);
            Assert.That(RatingBlobCodec.TryDecodeMainBlob(validMain[..^1], out _), Is.False);

            // Corrupt skill_blob: zero mask, out-of-range slot bit, truncated length
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(new byte[] { 0, 0 }, 1, 8, out _), Is.False);
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(new byte[] { 0, 1, 3, 0, 0, 1 }, 1, 8, out _), Is.False); // bit 8 invalid for 8 slots
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(new byte[] { 1, 0, 10, 0 }, 1, 8, out _), Is.False); // truncated

            // Non-canonical overlong LEB128 varint in play skillsets (0x81 0x00)
            Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(new byte[] { 1, 0, 0x81, 0x00 }, 8, out _, out _), Is.False);
            // Overflowing 5-byte varint (> uint.MaxValue)
            Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(new byte[] { 1, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x1F }, 8, out _, out _), Is.False);
            // Zero slotMask or zero value for a set bit in play skillsets
            Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(new byte[] { 0, 0 }, 8, out _, out _), Is.False);
            Assert.That(RatingBlobCodec.TryDecodePlaySkillsets(new byte[] { 1, 0, 0 }, 8, out _, out _), Is.False);

            // skill_blob rejects valueCount <= 0 and all-zero encoded slot columns
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(new byte[] { 1, 0, 0 }, 0, 8, out _), Is.False);
            byte[] allZeroCol = RatingBlobCodec.EncodeColumn(new[] { 0u, 0u, 0u });
            byte[] zeroSkillBlob = new byte[] { 1, 0, (byte)allZeroCol.Length }.Concat(allZeroCol).ToArray();
            Assert.That(RatingBlobCodec.TryDecodeSkillBlob(zeroSkillBlob, 3, 8, out _), Is.False);

            // Column rejects non-zero k when count <= 2
            byte[] nonZeroK1 = RatingBlobCodec.EncodeColumn(new[] { 1000u });
            nonZeroK1[0] |= 0x10; // k = 1 for count = 1
            Assert.That(RatingBlobCodec.TryDecodeColumn(nonZeroK1, 1, out _), Is.False);
            byte[] nonZeroK2 = RatingBlobCodec.EncodeColumn(new[] { 1000u, 2000u });
            nonZeroK2[0] |= 0x20; // k = 2 for count = 2
            Assert.That(RatingBlobCodec.TryDecodeColumn(nonZeroK2, 2, out _), Is.False);

            // Column rejects non-canonical escape where (z >> k) < 12:
            // k=0 (4 bits: 0000), q0=1000 (20 bits), z1=0 (22 bits), escape=12 ones, z=2 (26 bits -> (2 >> 0) < 12), 4 zero pad bits -> 88 bits (11 bytes)
            byte[] nonCanonicalEscape = BuildNonCanonicalEscapeColumn(k: 0, q0: 1000u, z1: 0UL, escapedZ: 2UL);
            Assert.That(RatingBlobCodec.TryDecodeColumn(nonCanonicalEscape, 3, out _), Is.False);
        }

        [Test]
        public void EncodeColumnHandlesLargeColumnCountsWithoutStackOverflow()
        {
            uint[] large = Enumerable.Range(0, 300).Select(i => (uint)(5_000 + i * 25 + (i % 5) * 10)).ToArray();
            byte[] encoded = RatingBlobCodec.EncodeColumn(large);
            Assert.That(RatingBlobCodec.TryDecodeColumn(encoded, large.Length, out uint[] decoded), Is.True);
            Assert.That(decoded, Is.EqualTo(large));
        }

        private static byte[] BuildNonCanonicalEscapeColumn(int k, uint q0, ulong z1, ulong escapedZ)
        {
            // 4 (k) + 20 (q0) + 22 (z1) + 12 (escape ones) + 26 (escapedZ) = 84 bits -> 11 bytes (4 zero pad bits).
            byte[] buf = new byte[11];
            int bitPos = 0;
            void WriteBits(ulong value, int count)
            {
                for (int i = count - 1; i >= 0; i--)
                {
                    if (((value >> i) & 1UL) != 0UL)
                        buf[bitPos >> 3] |= (byte)(1 << (7 - (bitPos & 7)));
                    bitPos++;
                }
            }

            WriteBits((ulong)k, 4);
            WriteBits(q0, 20);
            WriteBits(z1, 22);
            WriteBits(0xFFFUL, 12);
            WriteBits(escapedZ, 26);
            return buf;
        }

        private static string FindFixturePath(params string[] parts)
        {
            for (string? dir = TestContext.CurrentContext.TestDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(new[] { dir, "OpenRT.Tests", "Fixtures", "Versions" }.Concat(parts).ToArray());
                if (File.Exists(candidate)) return candidate;
            }
            throw new FileNotFoundException("ERR_FIXTURE_NOT_FOUND: version fixture not found.");
        }
    }
}
